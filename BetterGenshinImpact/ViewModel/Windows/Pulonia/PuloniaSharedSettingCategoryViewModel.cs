using System.Collections.Generic;
using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// A category in the left navigation of the Sharing Settings editor.
/// </summary>
public partial class PuloniaSharedSettingCategoryViewModel : ObservableObject
{
    /// <summary>Category definition. </summary>
    public PuloniaSettingCategory Category { get; }

    /// <summary>Category name. </summary>
    public string DisplayName => Category.DisplayName;

    /// <summary>All rows in the category (visible or not). </summary>
    public IReadOnlyList<PuloniaSharedSettingRowViewModel> Rows { get; }

    /// <summary>The number of items covered by the editing object in this category. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverrides))]
    private int _overrideCount;

    /// <summary>This category has coverage. </summary>
    public bool HasOverrides => OverrideCount > 0;

    /// <summary>Description of the number of affected tasks; not displayed when empty. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsageText))]
    private string? _usageText;

    /// <summary>Whether to display the description of the number of affected tasks. </summary>
    public bool HasUsageText => !string.IsNullOrEmpty(UsageText);

    /// <summary>There is no task using this category under the editing object; it is grayed out in the navigation, but it can still be set. </summary>
    [ObservableProperty] private bool _isUnused;

    /// <summary>Number of search hits; 0 when not searching. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatches))]
    private int _matchCount;

    /// <summary>Whether to display the number of search hits. </summary>
    public bool HasMatches => MatchCount > 0;

    /// <summary>Create categories. </summary>
    internal PuloniaSharedSettingCategoryViewModel(PuloniaSettingCategory category, IReadOnlyList<PuloniaSharedSettingRowViewModel> rows)
    {
        Category = category;
        Rows = rows;
    }
}
