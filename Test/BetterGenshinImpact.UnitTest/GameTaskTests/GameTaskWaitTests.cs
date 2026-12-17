using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;

namespace BetterGenshinImpact.UnitTest.GameTaskTests;

/// <summary>
/// The game waits for a stop return without initializing the application host, accessing the real window, or simulating input.
/// </summary>
public sealed class GameTaskWaitTests
{
    /// <summary>
    /// When canceled, priority is given to interrupting, and game windows that may have been released can no longer be accessed.
    /// </summary>
    [Fact]
    public void AlreadyCancelled_DoesNotAccessRuntime()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var wait = new GameTaskWait(() => throw new InvalidOperationException("不应访问窗口"), cancellation.Token);
        Assert.Throws<NormalEndException>(() => wait.Sleep(1000));
    }

    /// <summary>
    /// The long synchronization wait when the game is out of focus must be canceled without waiting for the entire delay to be completed.
    /// </summary>
    [Fact]
    public async Task LongWait_CancellationInterruptsImmediately()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = new GameTaskWait(() => { entered.TrySetResult(); return true; }, cancellation.Token);
        var execution = Task.Run(() => wait.Sleep(60000));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await Assert.ThrowsAsync<NormalEndException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    /// <summary>
    /// Tokenless calls such as screenshot retry must also end after the running environment is unbound or the game exits.
    /// </summary>
    [Theory]
    [InlineData(60000)]
    [InlineData(Timeout.Infinite)]
    public async Task LegacyWait_RuntimeLossInterruptsWithoutToken(int millisecondsTimeout)
    {
        var available = 1;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = new GameTaskWait(() =>
        {
            entered.TrySetResult();
            return Volatile.Read(ref available) == 1;
        }, CancellationToken.None);
        var execution = Task.Run(() => wait.Sleep(millisecondsTimeout));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Volatile.Write(ref available, 0);
            var exception = await Assert.ThrowsAsync<NormalEndException>(
                () => execution.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Contains("运行环境已停止", exception.Message);
        }
        finally
        {
            Volatile.Write(ref available, 0);
        }
    }

    /// <summary>
    /// A stopped environment cannot enter a new pause or focus recovery cycle.
    /// </summary>
    [Fact]
    public void StoppedRuntime_RejectsFurtherWaiting()
    {
        var wait = new GameTaskWait(() => false, CancellationToken.None);
        Assert.Throws<NormalEndException>(wait.ThrowIfStopped);
        Assert.Throws<NormalEndException>(() => wait.Sleep(0));
    }

    /// <summary>
    /// Normal circumstances allow zero latency while maintaining Thread.Sleep's constraints on illegal negative values.
    /// </summary>
    [Fact]
    public void HealthyRuntime_ZeroDelayCompletesAndInvalidDelayIsRejected()
    {
        var wait = new GameTaskWait(() => true, CancellationToken.None);
        wait.Sleep(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => wait.Sleep(-2));
    }
}
