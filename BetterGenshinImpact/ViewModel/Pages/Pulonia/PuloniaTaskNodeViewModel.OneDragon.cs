using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>A one-stop flat list display of running status; it is not persistent and does not participate in execution judgment. </summary>
public partial class PuloniaTaskNodeViewModel
{
    /// <summary>The most recent status description of this row is independent of the current editing switch. </summary>
    [ObservableProperty] private string _oneDragonStatusText = "Not yet executed";
    /// <summary>Semantic classification of status indications for this row; color determined by view resource by theme. </summary>
    [ObservableProperty] private PuloniaTaskSubtreeStatus _oneDragonStatusKind = PuloniaTaskSubtreeStatus.NotRun;

    /// <summary>The one-stop list directly displays the effective teams, strategies, times and parameter sources of this node. </summary>
    public string ConfigurationSummary => Document.GetOneDragonConfigurationSummary(this);

    /// <summary>In the one-stop setting, only non-built-in tasks are allowed to edit their display names, and built-in independent tasks retain read-only names. </summary>
    public bool CanEditOneDragonName => !PuloniaSoloTaskExecutor.IsSoloTaskType(TaskType);

    /// <summary>Refresh manifest summary bindings when parent group, parameters or presets change. </summary>
    internal void NotifyConfigurationSummaryChanged() => OnPropertyChanged(nameof(ConfigurationSummary));

    /// <summary>Aggregate the inline subtask results by the stable node ID in the address to avoid duplicate names from interoperating with each other. </summary>
    internal void UpdateOneDragonStatus(PuloniaTaskRunView? run)
    {
        // Use the full row address, and the same node ID as other plans is allowed within the reference plan; see PuloniaTaskRunClassifier for classification rules.
        OneDragonStatusKind = PuloniaTaskRunClassifier.ClassifySubtree(run, Document.RootNode.Id, Id);
        OneDragonStatusText = OneDragonStatusKind switch
        {
            PuloniaTaskSubtreeStatus.Running => "Executing",
            PuloniaTaskSubtreeStatus.Failed => "Execution failed",
            PuloniaTaskSubtreeStatus.NeedsVerification => "To be verified",
            PuloniaTaskSubtreeStatus.Completed => "Completed",
            PuloniaTaskSubtreeStatus.SkippedOrStopped => "Skipped or stopped",
            _ => "Not yet executed"
        };
    }
}
