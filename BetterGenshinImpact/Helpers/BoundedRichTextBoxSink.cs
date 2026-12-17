using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Threading;
using Serilog.Core;
using Serilog.Debugging;
using Serilog.Events;
using Serilog.Sinks.RichTextBox.Abstraction;
using Serilog.Sinks.RichTextBox.Output;
using Serilog.Sinks.RichTextBox.Themes;

namespace BetterGenshinImpact.Helpers;

/// <summary>Retain the existing Serilog rich text format and replace the infinite backlog with a bounded queue and a single asynchronous UI batch. </summary>
public sealed class BoundedRichTextBoxSink : ILogEventSink, IDisposable
{
    /// <summary>Keep newer notifications when the display event is full; it will not affect the independent file Sink. </summary>
    private readonly Channel<LogEvent> _events;
    /// <summary>Inherit the render target provided by the window. </summary>
    private readonly IRichTextBox _target;
    /// <summary>The maximum number of events per UI delivery. </summary>
    private readonly int _batchSize;
    /// <summary>Inherit the format template, theme and XML escaping of the original package. </summary>
    private readonly XamlOutputTemplateRenderer _formatter = new(RichTextBoxConsoleTheme.Literate,
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}", null);
    /// <summary>Cancel queue waiting and Dispatcher waiting in transit, without blocking UI release. </summary>
    private readonly CancellationTokenSource _stop = new();
    /// <summary>Repeatable release flag. </summary>
    private int _disposed;
    /// <summary> Owns and observes the termination of the background pump, without waiting for the UI. </summary>
    public Task Completion { get; }

    /// <summary> By default, there are a maximum of 128 events to be displayed, and a single UI batch does not exceed 16 events. </summary>
    public BoundedRichTextBoxSink(IRichTextBox target, int capacity = 128, int batchSize = 16)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        _target = target;
        _batchSize = batchSize;
        _events = Channel.CreateBounded<LogEvent>(new BoundedChannelOptions(capacity)
        { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, AllowSynchronousContinuations = false });
        Completion = Task.Run(PumpAsync);
    }

    /// <summary>The production thread only performs non-blocking delivery and does not do XAML serialization or Dispatcher synchronous waiting. </summary>
    public void Emit(LogEvent logEvent)
    {
        if (Volatile.Read(ref _disposed) == 0) _events.Writer.TryWrite(logEvent);
    }

    /// <summary>The background waits on demand, and at most one UI batch is in transit at any time; format/rendering failures do not escape to the application. </summary>
    private async Task PumpAsync()
    {
        var token = _stop.Token;
        try
        {
            while (await _events.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                var text = new StringBuilder("<Paragraph xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xml:space=\"preserve\">");
                for (var count = 0; count < _batchSize && _events.Reader.TryRead(out var item); count++)
                {
                    try
                    {
                        using var writer = new StringWriter();
                        _formatter.Format(item, writer);
                        text.Append(writer);
                    }
                    catch (Exception exception) { SelfLog.WriteLine("Overlay log formatting failed: {0}", exception); }
                }
                text.Append("</Paragraph>");
                var control = _target.RichTextBox;
                try
                {
                    await _target.BeginInvoke(DispatcherPriority.Background, new Action<string>(xaml =>
                    {
                        if (Volatile.Read(ref _disposed) != 0 || !ReferenceEquals(control, _target.RichTextBox)) return;
                        try { _target.Write(xaml); }
                        catch (Exception exception) { SelfLog.WriteLine("Overlay log rendering failed: {0}", exception); }
                    }), text.ToString()).WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception exception) { SelfLog.WriteLine("Overlay log dispatch failed: {0}", exception); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) { SelfLog.WriteLine("Overlay log pump failed: {0}", exception); }
    }

    /// <summary>The release does not wait for the Dispatcher, and queued late renderings will be rejected by themselves. </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        _events.Writer.TryComplete();
        _ = Completion.ContinueWith(_ => _stop.Dispose(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
