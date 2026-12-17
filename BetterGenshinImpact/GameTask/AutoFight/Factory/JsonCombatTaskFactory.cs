using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using System.IO;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>
/// .json Battle Strategy Factory — Create AutoFightJsonTask
/// </summary>
public class JsonCombatTaskFactory : ICombatTaskFactory
{
    /// <summary>
    /// Create automated combat tasks for JSON strategies
    /// </summary>
    /// <param name="runtime">The operating environment where the combat mission is located</param>
    /// <param name="config">Configure root </param>
    /// <returns>JSON Strategy’s Automated Combat Mission</returns>
    public ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config)
    {
        return new AutoFightJsonTask(runtime, config);
    }

    /// <summary>The policy types supported by this factory. </summary>
    public CombatStrategyKind Kinds => CombatStrategyKind.Json;
}
