using BetterGenshinImpact.Core.Input;
using System;
using BetterGenshinImpact.Core.Simulator.Extensions;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Trigger normal attack
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
[Obsolete]
public class NormalAttackHandler(GameRuntime runtime) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Execute {Text}", "Normal Attack");
        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
        await _runtime.Delay(1000, ct);
    }
}
