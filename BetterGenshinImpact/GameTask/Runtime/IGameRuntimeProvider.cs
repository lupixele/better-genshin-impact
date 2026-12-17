using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// Obtaining and closing a certain operating environment. One implementation for each operating environment, registered as a DI singleton
/// </summary>
public interface IGameRuntimeProvider
{
    GameRuntimeKind Kind { get; }

    /// <summary>
    /// Obtain the running environment: first attach to the running game, if not, start according to the strategy of this environment and then attach.
    /// Returns null if it cannot be obtained, the hint is given by the implementation. Called on the UI thread
    /// </summary>
    Task<GameRuntime?> AcquireAsync(CancellationToken ct);

    /// <summary>
    /// Close the game. Win32: End the game process; Web version: Close the host window
    /// </summary>
    /// <param name="current">The currently bound running environment, null when the screenshot is not started</param>
    void CloseGame(GameRuntime? current);
}
