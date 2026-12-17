using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Lenaia Yolo Mining
/// Format: "number of arrows, number of large cycles" or "number of arrows"
/// Example: "3" or "3,10" or "mines=3,rounds=10"
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
public class LinneaMiningHandler(GameRuntime runtime, AllConfig config) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config = config;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        var (mineCount, scanRounds) = ParseParams(waypointForTrack?.ActionParams);

        var combatScenes = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);
        if (combatScenes == null)
        {
            Logger.LogError("Team identification was not initialized successfully!");
            return;
        }

        // Cut people
        var linnea = combatScenes.SelectAvatar("Linea");
        if (linnea is not null)
        {
            linnea.TrySwitch();
            await _runtime.Delay(500, ct);
        }
        else
        {
            Logger.LogError("Linaya was not found in the team!");
            return;
        }

        await new LinneaMiningTask(_runtime, scanRounds, mineCount).Start(ct);
    }

    private static (int mineCount, int scanRounds) ParseParams(string? actionParams)
    {
        if (string.IsNullOrEmpty(actionParams)) return (LinneaMiningTask.DefaultMineCount, LinneaMiningTask.DefaultScanRounds);

        var parts = actionParams.Split(',');
        var mineCount = -1;
        var scanRounds = -1;

        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.StartsWith("mines=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(trimmed.AsSpan("mines=".Length), out var m))
            {
                mineCount = Clamp(m, 1, 999);
            }
            else if (trimmed.StartsWith("rounds=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(trimmed.AsSpan("rounds=".Length), out var r))
            {
                scanRounds = Clamp(r, 1, 999);
            }
            else if (int.TryParse(trimmed, out var num))
            {
                if (mineCount == -1)
                    mineCount = Clamp(num, 1, 999);
                else if (scanRounds == -1)
                    scanRounds = Clamp(num, 1, 999);
            }
        }

        if (mineCount == -1) mineCount = LinneaMiningTask.DefaultMineCount;
        if (scanRounds == -1) scanRounds = LinneaMiningTask.DefaultScanRounds;
        if (scanRounds < mineCount) scanRounds = mineCount;

        return (mineCount, scanRounds);
    }

    private static int Clamp(int value, int min, int max) => value <= 0 ? min : value > max ? max : value;
}
