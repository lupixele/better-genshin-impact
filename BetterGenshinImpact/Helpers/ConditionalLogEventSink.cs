using System;
using Serilog.Core;
using Serilog.Events;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// A wrapper that forwards log events to the inner sink only if the condition is met.
/// The conditions are dynamically determined each time it is written (rather than fixed when created), so switching states during operation can take effect immediately.
/// Scenario for "Mask log box: only writes when mask is enabled and log box is visible, zero UI overhead when hidden" (#3357).
/// </summary>
public sealed class ConditionalLogEventSink : ILogEventSink, IDisposable
{
    private readonly ILogEventSink _innerSink;
    private readonly Func<bool> _isEnabled;

    public ConditionalLogEventSink(ILogEventSink innerSink, Func<bool> isEnabled)
    {
        _innerSink = innerSink;
        _isEnabled = isEnabled;
    }

    public void Emit(LogEvent logEvent)
    {
        if (_isEnabled())
        {
            _innerSink.Emit(logEvent);
        }
    }

    public void Dispose()
    {
        (_innerSink as IDisposable)?.Dispose();
    }
}
