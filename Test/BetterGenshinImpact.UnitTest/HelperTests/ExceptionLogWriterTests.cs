using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BetterGenshinImpact.UnitTest.HelperTests;

/// <summary>The exception log does not rely on the service container and cannot overwrite the original exception or generate a secondary exception during shutdown. </summary>
public sealed class ExceptionLogWriterTests
{
    /// <summary>When the service container has been released, complete outer and inner exceptions will still be recorded, and the released services will not be accessed. </summary>
    [Fact]
    public void DisposedServiceProvider_DoesNotPreventLoggingOriginalException()
    {
        var sink = new RecordingSink();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        using var provider = new ServiceCollection().AddSingleton<ILogger>(logger).BuildServiceProvider();
        var writer = new ExceptionLogWriter(() => logger);
        var inner = new InvalidOperationException("热键清理失败");
        var original = new Exception("关闭失败", inner);

        provider.Dispose();
        Assert.Throws<ObjectDisposedException>(() => provider.GetService<ILogger>());
        writer.Error(original, "原始关闭异常");
        writer.Warning("异常已经记录");

        Assert.Collection(sink.Events,
            entry =>
            {
                Assert.Equal(LogEventLevel.Error, entry.Level);
                Assert.Same(original, entry.Exception);
                Assert.Same(inner, entry.Exception!.InnerException);
                Assert.Contains("原始关闭异常", entry.RenderMessage());
            },
            entry =>
            {
                Assert.Equal(LogEventLevel.Warning, entry.Level);
                Assert.Contains("异常已经记录", entry.RenderMessage());
            });
    }

    /// <summary>When the log acquisition entrance has been closed, errors and warnings cannot be thrown to global exception handling again. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnavailableLogger_DoesNotThrow(bool warning)
    {
        var writer = new ExceptionLogWriter(() => throw new ObjectDisposedException("logger"));
        var failure = Record.Exception(() => Write(writer, warning));
        Assert.Null(failure);
    }

    /// <summary>When the receiver that writes the log itself fails, exception handling recursion cannot be formed. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailingSink_DoesNotThrow(bool warning)
    {
        // AuditTo will propagate receiver exceptions directly to ensure that the root path of log writing failure is truly covered.
        var sink = new FailingSink();
        using var logger = new LoggerConfiguration().AuditTo.Sink(sink).CreateLogger();
        var writer = new ExceptionLogWriter(() => logger);
        var failure = Record.Exception(() => Write(writer, warning));
        Assert.Null(failure);
        Assert.Equal(1, sink.Attempts);
    }

    /// <summary>Call the error or warning entry, do not load the WPF application, and do not replace the global log. </summary>
    private static void Write(ExceptionLogWriter writer, bool warning)
    {
        if (warning)
            writer.Warning("关闭期间的警告");
        else
            writer.Error(new InvalidOperationException("原始异常"), "关闭期间的错误");
    }

    /// <summary>Saves log events only for assertions, no files or global log state is involved. </summary>
    private sealed class RecordingSink : ILogEventSink
    {
        /// <summary>The original event recorded in this test. </summary>
        public List<LogEvent> Events { get; } = [];

        /// <summary>Preserves the event and original exception object. </summary>
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    /// <summary>The simulated log receiver has been released and does not rely on the exit process of the real application. </summary>
    private sealed class FailingSink : ILogEventSink
    {
        /// <summary>The number of actual executions of writing to the failed path. </summary>
        public int Attempts { get; private set; }

        /// <summary> Deliberately propagate write failure and verify the final details of the exception log. </summary>
        public void Emit(LogEvent logEvent)
        {
            Attempts++;
            throw new ObjectDisposedException("sink");
        }
    }
}
