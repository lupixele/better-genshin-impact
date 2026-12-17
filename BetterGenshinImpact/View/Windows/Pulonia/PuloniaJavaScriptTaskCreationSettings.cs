using System;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// After creating a new JS task and before inserting the task tree, edit the script settings: open the settings page when the HTML settings page is declared, otherwise press settings_ui to open the basic form.
/// The task planning and new one-stop adding processes are the same.
/// </summary>
public static class PuloniaJavaScriptTaskCreationSettings
{
    /// <summary>Prompt box title. </summary>
    private const string DialogTitle = "Script custom settings";

    /// <summary>
    /// Edit the script settings for a new task and write the results to the task parameter settings.
    /// </summary>
    /// <param name="creation">The result of creating a pop-up window. </param>
    /// <param name="resourceBaseDirectory">The local relative path to the capability resource root directory. </param>
    /// <param name="basicFormEdited">Whether the basic form is embedded in the created pop-up window (new one-stop service); when it is true, the basic form will no longer pop up if there is no HTML settings page. </param>
    /// The window to which <param name="owner"> belongs. </param>
    /// <returns>Whether to continue adding tasks; false when the user cancels. </returns>
    public static async Task<bool> EditAsync(PuloniaTaskCreationResult creation, string? resourceBaseDirectory,
        bool basicFormEdited, Window owner)
    {
        var task = creation.Task;
        var items = creation.JavaScriptSettingItems;
        if (creation.HasSettingsHtml)
        {
            // 1. HTML settings page: Each time the page is saved, only a draft is written. After closing the window, the last saved value is used to add tasks.
            JObject? saved = null;
            string? reason;
            try
            {
                using var preview = await PuloniaTaskResourcePreviewLoader.LoadJavaScriptTaskAsync(task,
                    resourceBaseDirectory, includeSettingsPage: true);
                reason = preview.SettingsPage is { } page
                    ? JsScriptHtmlSettingsWindow.Show(new ScriptSettingsEditRequest(page, "pulonia", true,
                        () => saved ?? task.Parameters["settings"] as JObject ?? new JObject(),
                        settings => saved = settings), owner)
                    : preview.SettingsPageError;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
            }

            if (reason is null)
            {
                if (saved is null)
                    return ThemedMessageBox.Question("The setting page does not save the settings. Do you still want to add the task?", DialogTitle,
                        MessageBoxButton.YesNo) == MessageBoxResult.Yes;
                SetSettings(task, saved);
                return true;
            }

            // 2. The settings page cannot be opened: if there is no basic form, it is up to the user to decide whether to add it, otherwise the basic form will be used instead.
            if (items.Count == 0)
                return ThemedMessageBox.Warning($"Unable to open script settings page: {reason}\nAdd task anyway?", DialogTitle,
                    MessageBoxButton.YesNo) == MessageBoxResult.Yes;
            ThemedMessageBox.Warning($"Unable to open the script settings page: {reason}\nThe basic settings form will be used instead.", DialogTitle);
        }
        else if (basicFormEdited || items.Count == 0)
        {
            return true;
        }

        // 3. Basic form: No addition if canceled
        var viewModel = new PuloniaJsScriptSettingsDialogViewModel(task.Name, items,
            task.Parameters["settings"] as JObject, isCreation: true);
        if (PuloniaJsScriptSettingsDialog.Show(viewModel, owner) is not { } basicSettings)
            return false;
        SetSettings(task, basicSettings);
        return true;
    }

    /// <summary>
    /// Write task parameter settings; remove parameters when the object is empty, consistent with the basic form.
    /// </summary>
    private static void SetSettings(PuloniaTask task, JObject settings)
    {
        if (settings.Count > 0)
            task.Parameters["settings"] = settings;
        else
            task.Parameters.Remove("settings");
    }
}
