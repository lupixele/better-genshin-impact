using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace BetterGenshinImpact.Helpers.Ui;

/// <summary>
/// Combine any thread and any frequency <see cref="Request"/> into an apply on the UI thread.
/// <list type="bullet">
/// <item>Solo flight: There is at most one callback to be executed at the same time</item>
/// <item> Frequency limit: The interval between two apply is not less than minInterval. If it is insufficient, it will be postponed until the interval is met before execution </item>
/// <item>No blocking: only use BeginInvoke, the caller returns immediately </item>
/// </list>
/// When there is no Dispatcher (single test environment), it is directly executed synchronously.
/// </summary>
public sealed class UiCoalescer
{
    private readonly Action _apply;
    private readonly TimeSpan _minInterval;
    private readonly DispatcherPriority _priority;
    private readonly Dispatcher? _dispatcher;

    private int _pending;

    // The following fields are only accessible on the UI thread
    private long _lastApplyTimestamp;
    private DispatcherTimer? _delayTimer;

    public UiCoalescer(Action apply, TimeSpan minInterval = default,
        DispatcherPriority priority = DispatcherPriority.Render, Dispatcher? dispatcher = null)
    {
        _apply = apply;
        _minInterval = minInterval;
        _priority = priority;
        _dispatcher = dispatcher ?? Application.Current?.Dispatcher;
    }

    /// <summary>
    /// Called from any thread. Return directly when there is a callback to be executed
    /// </summary>
    public void Request()
    {
        if (Interlocked.Exchange(ref _pending, 1) != 0)
        {
            return;
        }

        var dispatcher = _dispatcher;
        if (dispatcher == null)
        {
            Volatile.Write(ref _pending, 0);
            _apply();
            return;
        }

        if (dispatcher.HasShutdownStarted)
        {
            Volatile.Write(ref _pending, 0);
            return;
        }

        dispatcher.BeginInvoke(_priority, (Action)Run);
    }

    private void Run()
    {
        if (_minInterval > TimeSpan.Zero && _lastApplyTimestamp != 0)
        {
            var elapsed = Stopwatch.GetElapsedTime(_lastApplyTimestamp);
            if (elapsed < _minInterval)
            {
                ScheduleDelayed(_minInterval - elapsed);
                return;
            }
        }

        // Reset first and then execute: requests arriving during apply will be queued again and will not be lost.
        Volatile.Write(ref _pending, 0);
        _lastApplyTimestamp = Stopwatch.GetTimestamp();
        _apply();
    }

    private void ScheduleDelayed(TimeSpan delay)
    {
        if (_delayTimer == null)
        {
            _delayTimer = new DispatcherTimer(_priority, _dispatcher!);
            _delayTimer.Tick += (_, _) =>
            {
                _delayTimer!.Stop();
                Run();
            };
        }

        _delayTimer.Interval = delay;
        _delayTimer.Start();
    }
}
