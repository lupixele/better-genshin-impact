using System;
using System.Diagnostics;
using Serilog;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// An independent log entry for unhandled exceptions, which does not depend on the DI container; if the log facility fails during shutdown, exceptions cannot be thrown again.
/// </summary>
public sealed class ExceptionLogWriter
{
    /// <summary>Get Serilog logs that are still managed by the application, without resolving services from an IServiceProvider that may have been released. </summary>
    private readonly Func<ILogger> _getLogger;

    /// <summary>Establish an exception log entry independent of the service container life cycle. </summary>
    public ExceptionLogWriter(Func<ILogger> getLogger)
    {
        ArgumentNullException.ThrowIfNull(getLogger);
        _getLogger = getLogger;
    }

    /// <summary>Record the complete original exception, retain debugging output when the log is unavailable, and do not cause secondary unhandled exceptions. </summary>
    public void Error(Exception exception, string message)
    {
        WriteDebug(message, exception);
        try
        {
            _getLogger().Error(exception, "{ErrorMessage}", message);
        }
        catch (Exception loggingException)
        {
            WriteDebug("An exception occurred while logging the exception log, and the original exception has been preserved in the debug output.", loggingException);
        }
    }

    /// <summary>Record exception prompts. Global exception handling will not be triggered again when the log has been closed or damaged. </summary>
    public void Warning(string message)
    {
        try
        {
            _getLogger().Warning("{WarningMessage}", message);
        }
        catch (Exception loggingException)
        {
            WriteDebug(message, loggingException);
        }
    }

    /// <summary>Debug output does not borrow application services; even if a custom listener fails, it cannot override the original exception. </summary>
    private static void WriteDebug(string message, Exception exception)
    {
        try
        {
            Debug.WriteLine(message);
            Debug.WriteLine(exception);
        }
        catch
        {
            // The last resort for exception handling cannot be to call the log or service container recursively.
        }
    }
}
