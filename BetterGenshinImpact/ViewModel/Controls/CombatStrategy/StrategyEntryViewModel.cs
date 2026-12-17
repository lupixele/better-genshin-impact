using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary>A row in the policy browser, carrying the subtitle read in the background and the current selected status. </summary>
public partial class StrategyEntryViewModel : ObservableObject
{
    /// <summary>Immutable directory node. </summary>
    public CombatStrategyNode Node { get; }
    /// <summary>Folder or file icon text. </summary>
    public string Icon => Node.IsFolder ? "📁" : IsCurrent ? "✓" : "";
    /// <summary>Type or subtree count. </summary>
    public string Badge => Node.IsFolder ? $"{Node.FileCount}  ›" : HasError ? "Parse failed" : Node.Strategy?.Kind switch
    {
        CombatStrategyKind.Txt => "txt", CombatStrategyKind.Json => "JSON", _ => "Keyboard and mouse",
    };
    /// <summary> Role, recording information or search result path. </summary>
    [ObservableProperty] private string _subtitle = "";
    /// <summary>Whether parsing failed. </summary>
    [ObservableProperty] private bool _hasError;
    /// <summary>Whether it is the currently selected strategy. </summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>Create list rows. </summary>
    public StrategyEntryViewModel(CombatStrategyNode node) => Node = node;
    /// <summary>Refresh status icon. </summary>
    partial void OnIsCurrentChanged(bool value) => OnPropertyChanged(nameof(Icon));
    /// <summary>Refresh error label. </summary>
    partial void OnHasErrorChanged(bool value) => OnPropertyChanged(nameof(Badge));
}
