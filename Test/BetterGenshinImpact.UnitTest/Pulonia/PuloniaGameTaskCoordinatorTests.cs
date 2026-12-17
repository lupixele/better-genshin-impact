using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Nested detection of game task leases does not start the game and does not occupy the global task lock.
/// </summary>
public sealed class PuloniaGameTaskCoordinatorTests
{
    /// <summary>
    /// An error is reported immediately when the lease is acquired again within a task session (such as within a node executor or TaskRunner task), instead of waiting forever for a non-reentrant task lock.
    /// </summary>
    [Fact]
    public async Task AcquireAsync_InsideGameTaskSession_ThrowsImmediately()
    {
        var coordinator = new PuloniaGameTaskCoordinator(null!);
        using (GameTaskSessionScope.Enter())
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => coordinator.AcquireAsync(CancellationToken.None)).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Contains("当前已在任务会话中", error.Message);
        }
        Assert.False(GameTaskSessionScope.IsActive);
    }
}
