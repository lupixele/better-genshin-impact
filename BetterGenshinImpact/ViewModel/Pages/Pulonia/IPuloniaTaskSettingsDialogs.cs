using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Entrance to shared settings, setting plans, route CD, run preview and JS script setting windows; implemented and injected by the view layer, the view model does not directly create windows or read global configuration.
/// </summary>
public interface IPuloniaTaskSettingsDialogs
{
    /// <summary>
    /// Open the sharing settings window; changes take effect immediately, and the editor is released after closing the window.
    /// </summary>
    /// <param name="editor">Shared settings editor in node mode. </param>
    void EditSharedSettings(PuloniaSharedSettingsEditorViewModel editor);

    /// <summary>
    /// Open the setting plan management window and select the specified plan.
    /// </summary>
    /// <param name="session">Edit session. </param>
    /// <param name="selectProfileId">The solution to be selected; when empty, the first one is selected. </param>
    void ManageProfiles(PuloniaPlanEditingSession session, string? selectProfileId);

    /// <summary>
    /// Open the route CD form; the draft is created by the caller and its values ​​are read by the caller after confirmation.
    /// </summary>
    /// <param name="draft">Route CD Draft. </param>
    /// <param name="isLeaf">Whether the editing object is a single map tracking task determines the form description. </param>
    /// <returns>The result is returned when confirming (Value is empty); null is returned when canceling. </returns>
    PuloniaTaskSettingsDialogResult? EditRouteCooldown(PuloniaRouteCooldownViewModel draft, bool isLeaf);

    /// <summary>
    /// Open the run preview window; after the window is closed, it returns whether the user has chosen to start execution.
    /// </summary>
    /// <param name="viewModel">Run preview. </param>
    /// <returns>True when "Start Execution" is selected. </returns>
    bool ShowRunPreview(PuloniaTaskRunPreviewViewModel viewModel);

    /// <summary>
    /// Open the JS script custom settings form; the fields are established by the caller according to the project settings_ui.
    /// </summary>
    /// <param name="viewModel">Script settings draft. </param>
    /// <returns>Return the complete settings object when confirming; return null when canceling. </returns>
    JObject? EditJavaScriptSettings(PuloniaJsScriptSettingsDialogViewModel viewModel);

    /// <summary>
    /// Open the HTML settings page implemented by the script author; each time the page is saved, it will take effect immediately through the save method in the request, and return after the window is closed.
    /// </summary>
    /// <param name="request">Setting page and reading and writing methods. </param>
    /// <returns>The reason when it cannot be opened; it is null after it is opened and closed normally. </returns>
    string? EditJavaScriptHtmlSettings(ScriptSettingsEditRequest request);
}

/// <summary>Set the confirmation result of the form. </summary>
/// <param name="Value">Parameter after editing; empty when inheritance is restored or results are carried by draft. </param>
/// <param name="RestoreInheritance">Whether the user chooses to restore inheritance. </param>
public sealed record PuloniaTaskSettingsDialogResult(JObject? Value, bool RestoreInheritance);
