using System.Linq;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "Task" tab toolbar: Determine the new location and single operation target according to the currently selected item in the tree, and provide expansion and collapse of the entire tree.
/// The actual addition, editing, copying, and deletion still use the same set of commands used in the right-click menu.
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>
    /// The target node of "Add" and "Paste" in the toolbar: when the group is selected, it is added to the end of the group, when the task is selected, it is added to the end, and when it is not selected, it is added to the end of the plan.
    /// </summary>
    public PuloniaTaskNodeViewModel? InsertTargetNode => SelectedDocument?.SelectedNode ?? SelectedDocument?.RootNode;

    /// <summary>
    /// Target for toolbar editing, sharing settings, copying, and deleting; empty when no task is selected or only the internal root node is selected.
    /// </summary>
    public PuloniaTaskNodeViewModel? SelectedTaskNode => SelectedDocument?.SelectedNode is { IsRoot: false } node ? node : null;

    /// <summary>
    /// Whether there are currently selected tasks available for individual actions.
    /// </summary>
    public bool HasSelectedTaskNode => SelectedTaskNode is not null;

    /// <summary>
    /// Expand all groups in the current plan.
    /// </summary>
    [RelayCommand]
    private void ExpandAllNodes() => SetAllNodesExpanded(true);

    /// <summary>
    /// Collapse all groups in the current plan.
    /// </summary>
    [RelayCommand]
    private void CollapseAllNodes() => SetAllNodesExpanded(false);

    /// <summary>
    /// Unifiedly set the expansion status of all groups in the current plan; only the editor interface status is changed, the plan content is not modified, and the undo is not entered.
    /// </summary>
    /// <param name="expanded"> Whether to expand. </param>
    private void SetAllNodesExpanded(bool expanded)
    {
        if (SelectedDocument is not { } document)
            return;
        // Take a snapshot first and then set it one by one. Changes in the expansion state will not change the tree structure.
        foreach (var node in document.EnumerateNodes().Where(node => !node.IsRoot && node.HasChildren).ToList())
            node.IsExpanded = expanded;
    }

    /// <summary>
    /// Refresh the target of the toolbar button after the tree selection or the current plan changes.
    /// </summary>
    private void NotifyToolbarTargets()
    {
        OnPropertyChanged(nameof(InsertTargetNode));
        OnPropertyChanged(nameof(SelectedTaskNode));
        OnPropertyChanged(nameof(HasSelectedTaskNode));
    }
}
