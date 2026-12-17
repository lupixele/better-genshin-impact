using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// In and out of the Thousand Stars Wonderland
/// </summary>
public class EnterAndExitWonderlandHandler : IActionHandler
{
    /// <summary>
    /// Entering and exiting the Qianxingqiyu mission, binding the operating environment used for this operation
    /// </summary>
    private readonly EnterAndExitWonderlandJob _enterAndExitWonderlandJob;

    /// <summary>
    /// Create and export Qianxingqiyu processor
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public EnterAndExitWonderlandHandler(GameRuntime runtime)
    {
        _enterAndExitWonderlandJob = new EnterAndExitWonderlandJob(runtime);
    }

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        await _enterAndExitWonderlandJob.Start(ct);
    }
}
