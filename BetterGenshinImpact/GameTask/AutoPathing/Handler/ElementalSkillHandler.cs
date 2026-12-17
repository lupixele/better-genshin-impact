using BetterGenshinImpact.Core.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Trigger elemental combat skills
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
[Obsolete]
public class ElementalSkillHandler(GameRuntime runtime) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Execute {Text}", "Unleash elemental combat skills");
        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
        await _runtime.Delay(1000, ct);
    }
}
