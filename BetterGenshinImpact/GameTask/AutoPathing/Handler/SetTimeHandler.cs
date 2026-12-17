using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Adjust game time
/// </summary>
public class SetTimeHandler : IActionHandler
{
    /// <summary>
    /// Adjust the time task and bind the running environment used for this run.
    /// </summary>
    private readonly SetTimeTask _setTimeTask;

    /// <summary>
    /// Create an adjustment time handler
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public SetTimeHandler(GameRuntime runtime)
    {
        _setTimeTask = new SetTimeTask(runtime);
    }

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        if (waypointForTrack == null || string.IsNullOrEmpty(waypointForTrack.ActionParams)) return;
        
        string[] timeParts = waypointForTrack.ActionParams.Split(':');
        int hour = int.Parse(timeParts[0]);
        int minute = int.Parse(timeParts[1]);
        
        bool skipAnimation = timeParts.Length < 3 || bool.Parse(timeParts[2]);
        await _setTimeTask.DoOnce(hour, minute, ct, skipAnimation);
    }
}
