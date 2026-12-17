using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Factory;
using BetterGenshinImpact.GameTask.Common;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Auto Combat
/// </summary>
/// <param name="runtime">The operating environment used for this operation (required to create a combat mission) </param>
/// <param name="config">Configure root </param>
internal class AutoFightHandler(GameRuntime runtime, AllConfig config) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config = config;

    private readonly ILogger<AutoFightHandler> _logger = App.GetLogger<AutoFightHandler>();
    public async Task RunAsyncByScript(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        await StartFight(ct, config,waypointForTrack);
    }

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        await StartFight(ct, config,waypointForTrack);
    }

    private async Task StartFight(CancellationToken ct, object? config = null , WaypointForTrack? waypointForTrack = null)
    {
        TaskControl.Logger.LogInformation("Execute {Text}", "Auto Combat");
        // Men want to fight
        AutoFightParam taskParams = null;
        if (config is PathingPartyConfig { Enabled: true, AutoFightEnabled: true } partyConfig)
        {
            //Replace configuration with map tracking

            taskParams = GetFightAutoFightParam(partyConfig.AutoFightConfig);
        }
        else
        {
            taskParams = new AutoFightParam(_config.AutoFightConfig.StrategyName, _config.AutoFightConfig);
        }

        //Adjust pickup configuration based on monster tags
        if (waypointForTrack!=null && waypointForTrack.EnableMonsterLootSplit)
        {
           // normal mobs,elite elite,legendary legend
           //Not for elites or monsters
           if (!(waypointForTrack.MonsterTag == "elite" || waypointForTrack.MonsterTag == "legendary"))
           {
               
               if (taskParams.OnlyPickEliteDropsMode == "AllowAutoPickupForNonElite" || taskParams.OnlyPickEliteDropsMode == "DisableAutoPickupForNonElite")
               {
                   //Allow automatic pickup, i.e. just turn off pickup on the configuration immediately
                   taskParams.KazuhaPickupEnabled = false;
                   taskParams.PickDropsAfterFightEnabled = false;
                   _logger.LogInformation("The current non-elite or legendary point, turn off the combat pickup configuration!");
                   //Disable automatic pickup. In addition to turning off configuration pickup, even automatic pickup is turned off.
                   if (taskParams.OnlyPickEliteDropsMode == "DisableAutoPickupForNonElite")
                   {
                       // Directly call RunAsync (instead of ExecuteAsync) to maintain the original semantics of exception propagation when the combat task ends early.
                       await RunnerContext.Instance.StopAutoPickRunTask(
                           async () => await RunFightAsync(taskParams, ct),
                           5);
                       return;
                   }
               }

           }
            
        }
        
        // Call RunAsync directly (instead of ExecuteAsync) to maintain the original semantics of exception propagation when the combat task ends early.
        await RunFightAsync(taskParams, ct);
    }

    /// <summary>Run the battle through the unified entrance, and track and propagate exceptions to the map when it fails. </summary>
    private async Task RunFightAsync(AutoFightParam param, CancellationToken ct)
    {
        var result = await new AutoFightEntryTask(_runtime, _config).RunAsync(param, ct);
        if (result.Kind == BetterGenshinImpact.GameTask.SoloTask.SoloTaskResultKind.Failed)
            throw new InvalidOperationException(result.Message);
    }

    /// <summary>Use the independent configuration of map tracking to create combat parameters; the verification and routing of fixed strategies are handled by the unified entrance. </summary>
    private AutoFightParam GetFightAutoFightParam(AutoFightConfig config)
        => new(config.StrategyName, config);
}
