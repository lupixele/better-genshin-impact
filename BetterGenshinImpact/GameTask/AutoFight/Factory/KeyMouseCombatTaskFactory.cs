using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>Keyboard and mouse recording battle factory, independent of conditional strategies that are also JSON files. </summary>
public sealed class KeyMouseCombatTaskFactory : ICombatTaskFactory
{
    /// <summary>The policy types supported by this factory. </summary>
    public CombatStrategyKind Kinds => CombatStrategyKind.KeyMouse;

    /// <summary>Create a loop to play back battle missions recorded by keyboard and mouse. </summary>
    public ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config)
        => new AutoFightKeyMouseTask(runtime, config);
}
