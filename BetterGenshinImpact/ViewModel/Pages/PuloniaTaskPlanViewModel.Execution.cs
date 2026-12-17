using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Run submission on the "Task Schedule" page; status viewing, cancellation and continuation are moved to the shared execution record view model.
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>
    /// The execution record model that is reused within plans and global pages does not rely on editable plan content.
    /// </summary>
    public PuloniaTaskHistoryViewModel History { get; }

    /// <summary>
    /// Open the run preview: predict this execution item by item according to the current configuration or skip due to route CD; select "Start Execution" in the preview to submit the run.
    /// </summary>
    /// <param name="document">The plan to preview; when empty, the current plan is used. </param>
    [RelayCommand(CanExecute = nameof(CanRunDocument))]
    private async Task PreviewRunAsync(PuloniaTaskPlanDocumentViewModel? document)
    {
        document ??= SelectedDocument;
        if (document is null || _settingsDialogs is null || !Session.CanRunDocument(document))
            return;
        var preview = new PuloniaTaskRunPreviewViewModel(Session, document);
        if (_settingsDialogs.ShowRunPreview(preview))
            await RunPlanAsync(document);
    }

    /// <summary>
    /// Whether the current plan can be submitted for running.
    /// </summary>
    public bool CanRunPlan => Session.CanRunDocument(SelectedDocument);

    /// <summary>The card command checks its own target and is compatible with executing the current planned call when no parameters are provided. </summary>
    private bool CanRunDocument(PuloniaTaskPlanDocumentViewModel? document)
        => Session.CanRunDocument(document ?? SelectedDocument);

    /// <summary>
    /// "Run on" next to "Start Execution" in the plan header: It is displayed when the main instance has online sub-instances and is shared with the new one-stop page; the sub-instances are not displayed and the operation is submitted to this instance.
    /// </summary>
    public PuloniaRunTargetsViewModel RunTargets { get; }

    /// <summary>
    /// After saving the plan, press "Run on" to submit a run on each selected instance, and locate the new run in the execution record (prioritizing the run of this instance);
    /// Snapshots are fixed on commit, and subsequent edits will not affect this run. The page execution entry has no time limit by default; manual stop and the node's own execution policy are still in effect.
    /// </summary>
    /// <param name="document">The plan to run; when empty, the current plan is used. </param>
    [RelayCommand(CanExecute = nameof(CanRunDocument))]
    private async Task RunPlanAsync(PuloniaTaskPlanDocumentViewModel? document)
    {
        document ??= SelectedDocument;
        if (document is null || !Session.CanRunDocument(document))
            return;
        if (document.Purpose == PuloniaTaskPlanPurpose.General) SelectedDocument = document;
        var results = await RunTargets.SubmitAsync(document);
        if ((results.FirstOrDefault(result => result is { IsLocal: true, IsSuccess: true })
             ?? results.FirstOrDefault(result => result.IsSuccess)) is { RunId: { } runId })
            await History.RevealRunAsync(runId);
    }
}
