using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using System.IO;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>
/// .txt Battle Strategy Factory — Create AutoFightTask (legacy script)
/// </summary>
public class TxtCombatTaskFactory : ICombatTaskFactory
{
    /// <summary>
    /// Create automatic combat missions with txt strategy
    /// </summary>
    /// <param name="runtime">The operating environment where the combat mission is located</param>
    /// <param name="config">Configure root </param>
    /// <returns>txt Strategy’s automatic combat mission</returns>
    public ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config)
    {
        return new AutoFightTask(runtime, config);
    }

    /// <summary>The policy types supported by this factory. </summary>
    public CombatStrategyKind Kinds => CombatStrategyKind.AutoSelect | CombatStrategyKind.Txt;
}
