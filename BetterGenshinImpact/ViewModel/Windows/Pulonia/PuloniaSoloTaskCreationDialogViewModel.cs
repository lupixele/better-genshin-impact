using System;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Added a new independent task pop-up view model: fill in the name and configure the parameters through the task setting editor, and generate the task node to be inserted after confirmation.
/// Do not modify the task plan before confirmation.
/// </summary>
public partial class PuloniaSoloTaskCreationDialogViewModel : ObservableObject
{
    /// <summary>New definition of independent task capabilities. </summary>
    private readonly PuloniaTaskDefinition _definition;

    /// <summary>Pop-up window title. </summary>
    public string WindowTitle => $"Add task: {DisplayName}";

    /// <summary>Task display name. </summary>
    public string DisplayName => _definition.DisplayName;

    /// <summary>Mission Description. </summary>
    public string Description => _definition.Description;

    /// <summary>Whether to allow custom node names; independent tasks in a train maintain built-in names. </summary>
    public bool CanEditName { get; }

    /// <summary>Task setting editor: Give priority to using the exclusive setting interface of independent tasks. </summary>
    public PuloniaTaskSettingsEditorViewModel Settings { get; }

    /// <summary>Node name draft. </summary>
    [ObservableProperty]
    private string _taskName;

    /// <summary>Verification failure and other prompt messages. </summary>
    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Task node generated after confirmation; empty when canceled. </summary>
    public PuloniaTask? Result { get; private set; }

    /// <summary>Requests the host window to be closed by pressing OK (true) or Cancel (false). </summary>
    public event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Create a new independent task pop-up window view model.
    /// </summary>
    /// <param name="definition">Definition of independent task capabilities. </param>
    /// <param name="registry">Independent task registry, used to find exclusive setting interface. </param>
    /// <param name="inheritedParameters">Valid parameters for insertion position (default overlay grouping override). </param>
    /// <param name="canEditName">Whether the node name is allowed to be modified. </param>
    public PuloniaSoloTaskCreationDialogViewModel(PuloniaTaskDefinition definition, SoloTaskRegistry? registry,
        JObject inheritedParameters, bool canEditName = true)
    {
        _definition = definition;
        _taskName = definition.DisplayName;
        CanEditName = canEditName;
        Settings = PuloniaTaskSettingsEditorViewModel.Create(registry, definition, inheritedParameters);
    }

    /// <summary>
    /// Verify the name and parameters, generate a task node that only saves the changed fields and close the pop-up window.
    /// </summary>
    [RelayCommand]
    private void Confirm()
    {
        var name = CanEditName ? TaskName.Trim() : DisplayName;
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Task name cannot be empty.";
            return;
        }
        try
        {
            // Only the fields that have changed relative to the inherited values ​​are persisted, and the remaining fields continue to follow the default values ​​and grouping settings.
            Result = new PuloniaTask
            {
                Name = name,
                TaskType = _definition.TaskType,
                Parameters = Settings.CollectValidatedChanges()
            };
            RequestClose?.Invoke(this, true);
        }
        catch (Exception ex) when (ex is FormatException or Newtonsoft.Json.JsonException or PuloniaTaskValidationException)
        {
            StatusMessage = ex.Message;
        }
    }

    /// <summary>Cancel the new addition without causing any changes to the task tree. </summary>
    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(this, false);
    }
}
