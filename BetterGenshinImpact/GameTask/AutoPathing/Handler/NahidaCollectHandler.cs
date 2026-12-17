using BetterGenshinImpact.Core.Input;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Use Nasida's long press E skill to collect, scan the code in a 360° spherical shape without blind spots, only valid if `type = target`
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
public class NahidaCollectHandler(GameRuntime runtime, AllConfig config) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config = config;

    private DateTime lastETime = DateTime.MinValue;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Execute {Nhd} Press and hold E to rotate in a circle to pick up", "Nasida");

        var combatScenes = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);
        if (combatScenes == null)
        {
            Logger.LogError("Team identification was not initialized successfully!");
            return;
        }

        // Cut people
        var nahida = combatScenes.SelectAvatar("Nasida");
        if (nahida is not null)
        {
            nahida.TrySwitch();
        }
        else
        {
            Logger.LogError("No Nasida character found in the team!");
            return;
        }

        await nahida.WaitSkillCd(ct);

        var dpi = _runtime.SystemInfo.DpiScale;

        int x = (int)(400 * dpi), y = (int)(-30 * dpi);
        int i = 60;
        // Scroll down to the bottom
        InputHub.Foreground.Mouse.MoveMouseBy(0, 10000);
        await _runtime.Delay(200, ct);

        // Press and hold the E skill to scan the code without blind spots
        InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyDown);
        try
        {
            await _runtime.Delay(200, ct);

            // First, do a lap on the ground
            for (int j = 0; j < 15; j++)
            {
                InputHub.Foreground.Mouse.MoveMouseBy(x, 500);
                await _runtime.Delay(30, ct);
            }

            // Then lift and turn diagonally
            while (!ct.IsCancellationRequested && i > 0)
            {
                i--;
                if (i == 40)
                {
                    y -= (int)(20 * dpi);
                }

                InputHub.Foreground.Mouse.MoveMouseBy(x, y);
                await _runtime.Delay(30, ct);
            }
        }
        finally
        {
            // Even if it is terminated, let the button bounce back
            InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
            // Update Nasida CD
            if (!ct.IsCancellationRequested)
            {
                await _runtime.Delay(200, ct);
                var cd = nahida.AfterUseSkill();
                Logger.LogInformation("{Nhd} Press and hold E to rotate, cd: {Cd}", "Nasida", Math.Round(cd, 2));
            }
        }

        await _runtime.Delay(800, ct);
        // Restoring perspective
        InputHub.Foreground.Mouse.MiddleButtonClick();
        await _runtime.Delay(1000, ct);
    }
}