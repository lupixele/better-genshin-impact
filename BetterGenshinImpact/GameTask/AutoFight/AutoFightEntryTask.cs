using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Factory;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>
/// Unified entrance for automatic combat: After analyzing the strategy, select text, JSON, combo or keyboard and mouse implementation by type, and hand it over to the specific implementation for execution.
/// </summary>
[SoloTaskInfo(TaskId, "Auto Combat", Group = "Resin and Fighting", Order = 250)]
public class AutoFightEntryTask : ISoloTask<AutoFightParam, NoData>
{
    /// <summary>
    /// Task stability indicator
    /// </summary>
    public const string TaskId = "auto_fight";

    /// <summary>
    /// The operating environment of this battle
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create automatic combat entry tasks
    /// </summary>
    /// <param name="runtime">The operating environment where this battle is located</param>
    /// <param name="config">Configure root </param>
    public AutoFightEntryTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// After analyzing the strategy, select the corresponding combat implementation and run it. Returns Failed(strategy_not_found) when the strategy does not exist;
    /// The results and exceptions (including cancellation) of the specific implementation are passed upward unchanged.
    /// </summary>
    /// <param name="param">This battle parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Results achieved in specific battles</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoFightParam param, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The policy name (task plan) or path (old entry, JS) may be saved in the parameter, which is uniformly parsed into a path and verified for existence.
        var strategy = CombatStrategyResolver.Parse(param.CombatStrategyPath);
        if (!strategy.Exists)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.StrategyNotFound,
                $"Battle strategy does not exist: {param.CombatStrategyPath}");
        }

        // The specific implementation reads the strategy according to CombatStrategyPath, and writes back the parsed path here.
        param.CombatStrategyPath = strategy.Path;

        // Select the factory by strategy type (automatic selection / text / JSON / combo / keyboard and mouse recording), create the implementation and run it
        var factory = CombatTaskFactoryProvider.GetFactory(strategy.Kind);
        return await factory.CreateTask(_runtime, _config).RunAsync(param, ct);
    }
}
