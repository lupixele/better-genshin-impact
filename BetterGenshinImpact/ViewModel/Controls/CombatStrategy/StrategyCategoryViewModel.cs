using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary>The first-level category of the policy selector does not directly modify the host configuration. </summary>
public abstract partial class StrategyCategoryViewModel : ObservableObject
{
    /// A single strategy type corresponding to the <summary> category. </summary>
    public CombatStrategyKind Kind { get; }
    /// <summary>Category title. </summary>
    public string Title { get; }
    /// <summary> Whether it is an automatic selection. </summary>
    public bool IsAuto => Kind is CombatStrategyKind.AutoSelect or CombatStrategyKind.Combo;
    /// <summary>Level 1 group title. </summary>
    public string GroupName => IsAuto ? "automatic selection" : "Manually specify";
    /// <summary>The total number of strategies within the category. </summary>
    [ObservableProperty] private int _count;
    /// <summary>The number of search hits; null if there is no search. </summary>
    [ObservableProperty] private int? _matchCount;
    /// <summary>The quantity shown to the right of the category. </summary>
    public string CountText => IsAuto ? "" : (MatchCount ?? Count).ToString();

    /// <summary>Initialize category identifier and title. </summary>
    protected StrategyCategoryViewModel(CombatStrategyKind kind, string title)
    {
        Kind = kind;
        Title = title;
    }

    /// <summary>Refresh the first-level menu when the quantity changes. </summary>
    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(CountText));
    /// <summary>Refresh the first-level menu when the search changes. </summary>
    partial void OnMatchCountChanged(int? value) => OnPropertyChanged(nameof(CountText));

    /// <summary>Cancel background reading when closing or uninstalling. </summary>
    public virtual void CancelLoading() { }
}
