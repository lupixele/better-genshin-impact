using BetterGenshinImpact.Service.AccountRecords;

namespace BetterGenshinImpact.UnitTest.ServiceTests;

/// <summary>Verify the mutually exclusive relationship between task lock overlap, cancellation, manual submission and task startup. </summary>
public sealed class AccountRecordsInteractionGateTests
{
    /// <summary>The unified execution entry rejects locked writes and releases resources after submission failure. </summary>
    [Fact]
    public async Task ManualExecutor_BlocksBeforeActionAndReleasesAfterFailure()
    {
        var gate = new AccountRecordsInteractionGate();
        var called = false;
        using (await gate.LockForTaskAsync())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => gate.ExecuteManualAsync(() =>
            {
                called = true;
                return Task.CompletedTask;
            }));
        }
        Assert.False(called);
        await Assert.ThrowsAsync<IOException>(() => gate.ExecuteManualAsync(() => Task.FromException(new IOException("test"))));
        using var task = await gate.LockForTaskAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(gate.IsLocked);
    }
    /// <summary>Manual writing is allowed only after the last task is completed, and repeated releases will not unlock it in advance. </summary>
    [Fact]
    public async Task OverlappingTasks_BlockManualWritesUntilAllComplete()
    {
        var gate = new AccountRecordsInteractionGate();
        using var first = await gate.LockForTaskAsync();
        using var second = await gate.LockForTaskAsync();
        Assert.True(gate.IsLocked);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.EnterManualAsync());
        first.Dispose();
        first.Dispose();
        Assert.True(gate.IsLocked);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.EnterManualAsync());
        second.Dispose();
        Assert.False(gate.IsLocked);
        using var manual = await gate.EnterManualAsync();
    }

    /// <summary>The task can only be entered after the manual writing that has been started is completed to avoid a race condition between checking and writing. </summary>
    [Fact]
    public async Task TaskStart_WaitsForExistingManualCommit()
    {
        var gate = new AccountRecordsInteractionGate();
        using var manual = await gate.EnterManualAsync();
        var starting = gate.LockForTaskAsync();
        Assert.False(starting.IsCompleted);
        manual.Dispose();
        using var task = await starting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(gate.IsLocked);
    }

    /// <summary>Cancel the task when waiting for manual submission, leaving no manual operation lock. </summary>
    [Fact]
    public async Task CancelledStart_DoesNotLeaveLock()
    {
        var gate = new AccountRecordsInteractionGate();
        using var manual = await gate.EnterManualAsync();
        using var cancellation = new CancellationTokenSource();
        var starting = gate.LockForTaskAsync(cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        manual.Dispose();
        Assert.False(gate.IsLocked);
        using var next = await gate.EnterManualAsync();
    }
}
