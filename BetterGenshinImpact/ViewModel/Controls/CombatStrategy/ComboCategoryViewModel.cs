using System;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary>Automatic combo description and tree establishment status, allowing selection to be saved when the tree is not established. </summary>
public partial class ComboCategoryViewModel : StrategyCategoryViewModel
{
    /// <summary>Unified selection callback. </summary>
    private readonly Action<CombatStrategyRef> _select;
    /// <summary> Whether there is already a session established. </summary>
    [ObservableProperty] private bool _isTreeBuilt;
    /// <summary>The role list for the current session or no description has been created. </summary>
    [ObservableProperty] private string _statusText = "";

    /// <summary>Create automatic combo categories. </summary>
    public ComboCategoryViewModel(Action<CombatStrategyRef> select) : base(CombatStrategyKind.Combo, AutoFightParam.ComboStrategyName) => _select = select;

    /// <summary>Read the latest tree creation session each time it is opened. </summary>
    public void Refresh()
    {
        var session = AutoComboRuntime.Session;
        IsTreeBuilt = session != null;
        StatusText = session == null ? "⚠ The tree has not been established yet, please run the 'automatic combo tree building' first." : "Already built:" + string.Join(" · ", session.Avatars.Select(a => a.Name));
    }

    /// <summary>Use automatic combos, and the establishment status will be checked by the factory during actual operation. </summary>
    [RelayCommand]
    private void Select() => _select(CombatStrategyResolver.Parse(AutoFightParam.ComboStrategyName));
}
