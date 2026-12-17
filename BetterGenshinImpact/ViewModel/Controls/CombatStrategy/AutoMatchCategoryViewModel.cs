using System;
using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls.CombatStrategy;

/// <summary> Match category by team, the scope only includes text strategies. </summary>
public partial class AutoMatchCategoryViewModel : StrategyCategoryViewModel
{
    /// <summary>Unified selection callback. </summary>
    private readonly Action<CombatStrategyRef> _select;
    /// <summary>Callback to view the error list. </summary>
    private readonly Action _showErrors;
    /// <summary>Directory containing text strategies for all scopes and levels. </summary>
    public ObservableCollection<AutoMatchScopeViewModel> Scopes { get; } = [];
    /// <summary>The currently visible range row, for keyboard selection. </summary>
    [ObservableProperty] private AutoMatchScopeViewModel? _selectedScope;
    /// <summary>The number of parsing failures; the prompt for counting up to 200 files is displayed by MetadataStatus. </summary>
    [ObservableProperty] private string _errorSummary = "";

    /// <summary>Check progress, statistical range limits, or loading failure prompts. </summary>
    [ObservableProperty] private string _metadataStatus = "";
    /// <summary>The view entry is only displayed when there are parsing failed items. </summary>
    public bool HasErrors => ErrorSummary.Length > 0;
    /// <summary>Update the visibility of failed parsing entries. </summary>
    partial void OnErrorSummaryChanged(string value) => OnPropertyChanged(nameof(HasErrors));

    /// <summary>Create automatic matching categories. </summary>
    public AutoMatchCategoryViewModel(Action<CombatStrategyRef> select, Action showErrors)
        : base(CombatStrategyKind.AutoSelect, "Match by team")
    {
        _select = select;
        _showErrors = showErrors;
    }

    /// <summary>Select matching range. </summary>
    [RelayCommand]
    private void Select(AutoMatchScopeViewModel? scope)
    {
        if (scope != null) _select(CombatStrategyResolver.Parse(scope.Value));
    }

    /// <summary>Jump text strategy parsing failure filtering results. </summary>
    [RelayCommand]
    private void ShowErrors() => _showErrors();
}

/// <summary>One line matching range, retaining depth information to show tree indentation. </summary>
/// <param name="Node">Scope node in the directory tree. </param>
/// Whether <param name="IsCurrent"> is the current matching range. </param>
public sealed record AutoMatchScopeViewModel(CombatStrategyNode Node, bool IsCurrent)
{
    /// <summary>The range reference value to be persisted. </summary>
    public string Value => Node.RelativePath.Length == 0 ? CombatStrategyResolver.AutoSelectName : CombatStrategyResolver.AutoScopePrefix + Node.RelativePath;
    /// <summary>Scope display name, the root directory uses the business name. </summary>
    public string Name => Node.RelativePath.Length == 0 ? "All text strategies" : Node.Name;
    /// <summary>Tree display text with quantity and current tag for accessibility prompts. </summary>
    public string Title => $"{(IsCurrent ? "Selected:" : "")}{Name} · {Node.FileCount}";
    /// <summary>The indentation level of nested directories; the entire range is left-aligned with the first-level directory. </summary>
    public int Depth => Node.RelativePath.Count(c => c == '\\' || c == '/');
}
