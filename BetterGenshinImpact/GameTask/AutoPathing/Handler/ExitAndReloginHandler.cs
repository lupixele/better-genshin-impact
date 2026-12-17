using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Sign out and sign back in
/// </summary>
public class ExitAndReloginHandler : IActionHandler
{
    /// <summary>
    /// Exit and re-login the task and bind the running environment used for this run.
    /// </summary>
    private readonly ExitAndReloginJob _exitAndReloginJob;

    /// <summary>
    /// Create logout and logout handler
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public ExitAndReloginHandler(GameRuntime runtime)
    {
        _exitAndReloginJob = new ExitAndReloginJob(runtime);
    }

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        await _exitAndReloginJob.Start(ct);
    }
}
