using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// JS script custom settings pop-up window view model: generate a form according to the project manifest.settings_ui, and return the complete settings object after confirmation.
/// New tasks and editing configurations are shared; the pop-up window only edits drafts, and the caller decides whether to write a new task or submit it to the plan document.
/// </summary>
public partial class PuloniaJsScriptSettingsDialogViewModel : ObservableObject
{
    /// <summary>A copy of the saved settings in the task when opening the pop-up window; overwrite the form fields on it when confirming, retaining the undeclared keys of settings_ui. </summary>
    private readonly JObject _original;

    /// <summary> Whether it is a new task process; determine the title, description and confirmation button text. </summary>
    private readonly bool _isCreation;

    /// <summary>Script or task name. </summary>
    public string ScriptName { get; }

    /// <summary>Pop-up window title. </summary>
    public string WindowTitle => _isCreation ? $"Add JS script task: {ScriptName}" : $"Script custom settings: {ScriptName}";

    /// <summary>Form description. </summary>
    public string Description => _isCreation
        ? "The following settings are declared by the script and are only effective for this task; they can still be modified in 'Edit Configuration' after being added."
        : "The following settings are declared by the script and are only effective for this task; save immediately after confirmation.";

    /// <summary>Confirm button text. </summary>
    public string ConfirmText => _isCreation ? "Add task" : "OK";

    /// <summary>settings_ui The settings field declared. </summary>
    public ObservableCollection<PuloniaJsScriptSettingFieldViewModel> Fields { get; } = [];

    /// <summary>The complete settings object after confirmation; empty when cancelled. </summary>
    public JObject? Result { get; private set; }

    /// <summary>Requests the host window to be closed by pressing OK (true) or Cancel (false). </summary>
    public event EventHandler<bool>? RequestClose;

    /// <summary>
    /// Establish a script to customize the pop-up window view model.
    /// </summary>
    /// <param name="scriptName">Script or task name. </param>
    /// <param name="items">The setting items declared by project settings_ui. </param>
    /// <param name="currentSettings">The current settings of the task; when empty, all declared default values ​​will be used. </param>
    /// <param name="isCreation">Whether it is a new task process. </param>
    public PuloniaJsScriptSettingsDialogViewModel(string scriptName, IReadOnlyList<SettingItem> items,
        JObject? currentSettings, bool isCreation)
    {
        ScriptName = scriptName;
        _isCreation = isCreation;
        _original = currentSettings is null ? new JObject() : (JObject)currentSettings.DeepClone();
        foreach (var item in items)
            Fields.Add(new PuloniaJsScriptSettingFieldViewModel(item,
                string.IsNullOrWhiteSpace(item.Name) ? null : _original[item.Name]));
    }

    /// <summary>
    /// Summarize the form as a settings object and close the pop-up window.
    /// </summary>
    [RelayCommand]
    private void Confirm()
    {
        Result = BuildSettings();
        RequestClose?.Invoke(this, true);
    }

    /// <summary>Cancel editing without returning any settings. </summary>
    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(this, false);
    }

    /// <summary>
    /// Overwrite form fields on the original copy of settings: values ​​are written, no values ​​are removed; delimited items and unsupported types retain their original values.
    /// </summary>
    private JObject BuildSettings()
    {
        var settings = (JObject)_original.DeepClone();
        foreach (var field in Fields)
        {
            // The new process has rejected scripts with unsupported types; the script may have been updated when editing, and unsupported fields do not prevent other fields from being saved.
            if (field.IsSeparator || !field.IsSupported || string.IsNullOrWhiteSpace(field.Name))
                continue;
            if (field.BuildValue() is { } value)
                settings[field.Name] = value;
            else
                settings.Remove(field.Name);
        }
        return settings;
    }
}
