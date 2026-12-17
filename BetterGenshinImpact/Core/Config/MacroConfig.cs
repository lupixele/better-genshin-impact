using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.QuickClaimReward;
using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
public partial class MacroConfig : ObservableObject
{
    /// <summary>
    ///     Additional waiting time for reinforcement under high latency
    ///     https://github.com/babalae/better-genshin-impact/issues/9
    /// </summary>
    [ObservableProperty]
    private int _enhanceWaitDelay;

    /// <summary>
    ///     F burst time interval
    /// </summary>
    [ObservableProperty]
    private int _fFireInterval = 100;

    /// <summary>
    ///     Long press F to change to F burst
    /// </summary>
    [ObservableProperty]
    private bool _fPressHoldToContinuationEnabled;

    /// <summary>
    ///     circle time interval
    /// </summary>
    [ObservableProperty]
    private int _runaroundInterval = 10;

    /// <summary>
    ///     Move the mouse in a circle to the right
    /// </summary>
    [ObservableProperty]
    private int _runaroundMouseXInterval = 500;

    /// <summary>
    ///     Space burst time interval
    /// </summary>
    [ObservableProperty]
    private int _spaceFireInterval = 100;

    /// <summary>
    ///     Long press the space to change the space burst
    /// </summary>
    [ObservableProperty]
    private bool _spacePressHoldToContinuationEnabled;

    /// <summary>
    ///     One-click combat macro enabled state
    /// </summary>
    [ObservableProperty]
    private bool _combatMacroEnabled;

    /// <summary>
    ///     One-click combat macro shortcut key mode
    /// </summary>
    [ObservableProperty]
    private string _combatMacroHotkeyMode = OneKeyFightTask.HoldOnMode;

    /// <summary>
    ///     One-click combat macro priority
    /// </summary>
    [ObservableProperty]
    private int _combatMacroPriority = 1;

    /// <summary>
    ///     One-click reward shortcut mode
    /// </summary>
    [ObservableProperty]
    private string _oneKeyClaimRewardHotkeyMode = OneKeyClaimRewardTask.ClickOnceMode;

    /// <summary>
    ///     Scroll down when you cannot find the claim icon when claiming rewards with one click.
    /// </summary>
    [ObservableProperty]
    private bool _oneKeyClaimRewardScrollDownEnabled;

    /// <summary>
    ///     Receive rewards with one click and slide the scroll wheel down
    /// </summary>
    [ObservableProperty]
    private int _oneKeyClaimRewardScrollDownAmount = 2;
}
