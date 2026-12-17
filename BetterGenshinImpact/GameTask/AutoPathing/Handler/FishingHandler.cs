using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// automatic fishing
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="config">Configure root </param>
public class FishingHandler(GameRuntime runtime, AllConfig config) : IActionHandler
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
        // Fishing: The fishing points in the route do not save key frame screenshots; when failure occurs, only the reason is recorded and the subsequent route continues.
        var result = await new AutoFishingTask(_runtime, _config)
            .RunAsync(AutoFishingTaskParam.BuildFromConfig(_config.AutoFishingConfig), ct);
        if (result.Kind == SoloTaskResultKind.Failed)
        {
            Logger.LogWarning("Automatic fishing failed: {Message}", result.Message);
        }

        await _runtime.Delay(1000, ct);
    }
}
