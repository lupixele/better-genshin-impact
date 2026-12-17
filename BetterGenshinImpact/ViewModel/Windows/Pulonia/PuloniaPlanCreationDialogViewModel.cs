using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Confirmation result of the new task plan pop-up window.
/// </summary>
/// <param name="Name">Plan name. </param>
/// <param name="ProfileId">The setting plan ID hanging on the plan root node; empty means no plan is used. </param>
public sealed record PuloniaPlanCreationResult(string Name, string? ProfileId);

/// <summary>
/// Create a new task plan pop-up window view model: fill in the plan name and select the plan-level setting scheme, and do not create a plan before confirming.
/// </summary>
public partial class PuloniaPlanCreationDialogViewModel : ObservableObject
{
    /// <summary>Selectable setting plans, the first item is "Do not use plan". </summary>
    public IReadOnlyList<PuloniaSettingsProfileOptionViewModel> ProfileOptions { get; }

    /// <summary>Instructions below the plan drop-down box; if there is no plan, it will prompt you to create a new entrance. </summary>
    public string ProfileHint => ProfileOptions.Count > 1
        ? "The settings in the plan will be passed to all tasks in the plan; they can be changed later in 'Plan Sharing Settings...'."
        : "No setup plan yet. You can right-click on the plan list and select 'Set Plan...' to create a new plan, and then select 'Plan Sharing Settings...' to select it.";

    /// <summary>Draft plan name. </summary>
    [ObservableProperty]
    private string _planName;

    /// <summary>The currently selected plan; when the drop-down box is cleared and the selection is made, it will be treated as not using the plan. </summary>
    [ObservableProperty]
    private PuloniaSettingsProfileOptionViewModel? _selectedProfileOption;

    /// <summary>Verification failure and other prompt messages. </summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Name and plan after confirmation; empty when cancelled. </summary>
    public PuloniaPlanCreationResult? Result { get; private set; }

    /// <summary>Requests the host window to be closed by pressing OK (true) or Cancel (false). </summary>
    public event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Create a new task plan pop-up window view model.
    /// </summary>
    /// <param name="defaultName">Pre-populated plan name. </param>
    /// <param name="profiles">The currently loaded setting plan. </param>
    public PuloniaPlanCreationDialogViewModel(string defaultName, IEnumerable<PuloniaSettingsProfile> profiles)
    {
        _planName = defaultName;
        // The option text is consistent with the scheme drop-down box in the sharing settings window. The scheme is not used by default.
        ProfileOptions =
        [
            new PuloniaSettingsProfileOptionViewModel(null, "Not using a scheme"),
            .. profiles.Select(profile => new PuloniaSettingsProfileOptionViewModel(profile.Id,
                $"{profile.Name}({profile.Settings.Count} items)"))
        ];
        _selectedProfileOption = ProfileOptions[0];
    }

    /// <summary>
    /// After verifying the name, record the result and close the pop-up window.
    /// </summary>
    [RelayCommand]
    private void Confirm()
    {
        var name = PlanName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Plan name cannot be empty.";
            return;
        }
        Result = new PuloniaPlanCreationResult(name, SelectedProfileOption?.Id);
        RequestClose?.Invoke(this, true);
    }

    /// <summary>Cancel the new creation and do not create a plan. </summary>
    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(this, false);
    }
}
