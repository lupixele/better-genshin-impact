using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>
/// Combat Strategy Factory Interface
/// </summary>
public interface ICombatTaskFactory
{
    /// <summary>
    /// Create a combat mission corresponding to the strategy type; combat parameters are passed in when calling RunAsync of the task
    /// </summary>
    /// <param name="runtime">The operating environment where the combat mission is located</param>
    /// <param name="config">Configure root </param>
    /// <returns>Combat mission </returns> with <see cref="AutoFightParam"/> as parameters
    ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config);

    /// <summary>
    /// The strategy type supported by this factory, which can be combined in bits
    /// </summary>
    CombatStrategyKind Kinds { get; }
}
