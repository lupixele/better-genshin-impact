using System;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// The entire copy and deletion of the task schedule list is independent of the copy and delete commands of tree nodes; file operations are completed by the editing session.
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>
    /// List operations are always based on the explicit right-click target, and busy or removed documents cannot be operated.
    /// </summary>
    private bool CanManagePlan(PuloniaTaskPlanDocumentViewModel? document) => Session.CanManagePlan(document);

    /// <summary>
    /// The current draft of the target plan is copied, added to the list under a unique name and immediately saved as a separate plan; a copy of the normal plan is then selected.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanManagePlan))]
    private async Task CopyPlanAsync(PuloniaTaskPlanDocumentViewModel? document)
    {
        if (document is null)
            return;
        var copy = await Session.CopyPlanAsync(document);
        if (copy?.Purpose == PuloniaTaskPlanPurpose.General)
            SelectedDocument = copy;
    }

    /// <summary>
    /// After confirmation, delete the plan file and move out of the editing session; select the adjacent plan when deleting the current plan.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanManagePlan))]
    private async Task DeletePlanAsync(PuloniaTaskPlanDocumentViewModel? document)
    {
        if (document is null)
            return;
        var wasSelected = ReferenceEquals(SelectedDocument, document);
        var index = Documents.IndexOf(document);
        if (!await Session.DeletePlanAsync(document) || !wasSelected)
            return;
        SelectedDocument = Documents.Count == 0 ? null : Documents[Math.Clamp(index, 0, Documents.Count - 1)];
    }
}
