using BetterGenshinImpact.Core.Input;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Stop flying (falling attack)
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class StopFlyingHandler(GameRuntime runtime) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        // If there are parameters, free fall first and then resume flight.
        if (waypointForTrack != null
            && !string.IsNullOrEmpty(waypointForTrack.ActionParams)
            && int.TryParse(waypointForTrack.ActionParams, out var stopFlyingWaitTime))
        {
            InputHub.Foreground.SimulateAction(GIActions.Jump);
            await _runtime.Delay(stopFlyingWaitTime, ct);
            InputHub.Foreground.SimulateAction(GIActions.Jump);
            await _runtime.Delay(300, ct);
        }

        // Drop attack close to destination
        Logger.LogInformation("Action: Falling attack");
        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
        int i;
        for (i = 0; i < 50; i++)
        {
            using var screen = _runtime.CaptureToRectArea();
            var isFlying = Bv.GetMotionStatus(screen) == MotionStatus.Fly;
            if (isFlying)
            {
                await _runtime.Delay(300, ct);
            }
            else
            {
                break;
            }
        }

        if (i == 50)
        {
            Logger.LogWarning("Action: Falling attack. Timeout ends.");
        }
        else
        {
            Logger.LogInformation("Action: Falling Attack End");
        }
    }
}
