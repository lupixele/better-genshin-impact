using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using System;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.GameTask.AutoFight.Factory;

/// <summary>
/// Auto Combo (LLM Behavior Tree) Factory - Create AutoComboRunTask
/// Does not correspond to any strategy file: When the strategy name is AutoFightParam.ComboStrategyName, it is routed here.
/// Consume the creation session that has been built in AutoComboRuntime (it will be terminated by the factory error when it has not been created yet)
/// </summary>
public class ComboCombatTaskFactory : ICombatTaskFactory
{
    /// <summary>
    /// Create a combo behavior tree running task that consumes the current building session; prompt the user and throw an exception when the tree has not been built yet
    /// </summary>
    /// <param name="runtime">The operating environment where the combat mission is located</param>
    /// <param name="config">Configure root </param>
    /// <returns>Combo Behavior Tree Running Task</returns>
    /// <exception cref="Exception">The behavior tree has not been built yet</exception>
    public ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config)
    {
        var session = AutoComboRuntime.Session;
        if (session == null)
        {
            // Consistent with the user-guided error handling of TaskRunner.Init: pop up a Toast prompt + throw an exception to interrupt the task
            UIDispatcherHelper.Invoke(() =>
            {
                Toast.Warning("The behavior tree has not been built yet. Please run an automatic combo task first to complete the tree building.");
            });
            throw new Exception("The behavior tree has not been built yet. Please run an automatic combo task first to complete the tree building.");
        }
        return new AutoComboRunTask(runtime, config, session);
    }

    /// <summary>The policy types supported by this factory. </summary>
    public CombatStrategyKind Kinds => CombatStrategyKind.Combo;
}
