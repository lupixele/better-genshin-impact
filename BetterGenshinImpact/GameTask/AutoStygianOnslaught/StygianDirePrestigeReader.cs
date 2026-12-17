using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoStygianOnslaught;

/// <summary>
/// The progress of the dangerous war honors: the current accumulated value and the target value.
/// </summary>
/// <param name="Current">Currently accumulated critical battle honors. </param>
/// <param name="Target">The target value displayed by the game. </param>
public sealed record StygianDirePrestigeProgress(int Current, int Target);

/// <summary>
/// Read the progress of the Dangerous War in the Netherland Dangerous War interface (reserved).
/// The recognition location is the progress of the honor in the dangerous battle interface, which is expected to be called before each reward is received; the required screenshots are provided by the user before the recognition is implemented.
/// Returning null means not recognized, the caller must treat it as "unknown" instead of 0. Only the internal logic of <see cref="ReadAsync"/> is replaced after the implementation is identified.
/// </summary>
public static class StygianDirePrestigeReader
{
    /// <summary>The accumulated critical battle honors required to receive additional holy relic rewards during the chaos outbreak period. </summary>
    public const int CommendationPrestige = 1200;

    /// <summary>
    /// Read the current battle progress. There is no recognition implementation in this issue, and it will always return null.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Xunwang progress; null if not recognized. </returns>
    public static Task<StygianDirePrestigeProgress?> ReadAsync(GameRuntime runtime, CancellationToken ct)
    {
        // Reserved: Do not read the interface before recognition implementation
        return Task.FromResult<StygianDirePrestigeProgress?>(null);
    }
}
