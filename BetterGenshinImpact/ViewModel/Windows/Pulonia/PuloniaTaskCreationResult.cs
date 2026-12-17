using System.Collections.Generic;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// The one-time task creation result generated after the user confirms in the creation pop-up window.
/// </summary>
public sealed class PuloniaTaskCreationResult
{
    /// <summary>
    /// After the user confirms, the complete root node of the plan tree can be inserted atomically.
    /// </summary>
    public PuloniaTask Task { get; }

    /// <summary>
    /// The setting items declared by settings_ui of the selected JS project; after the task plan is added, the script setting window will pop up accordingly. Non-JS tasks are empty.
    /// </summary>
    public IReadOnlyList<SettingItem> JavaScriptSettingItems { get; }

    /// <summary>
    /// Whether the selected JS project declares an HTML settings page; the add process opens the settings page accordingly before inserting into the task tree.
    /// </summary>
    public bool HasSettingsHtml { get; }

    /// <summary>
    /// Create immutable task creation results.
    /// </summary>
    /// <param name="task">The task root node to be inserted. </param>
    /// <param name="javaScriptSettingItems">Settings declared by JS projects; empty for non-JS tasks. </param>
    /// <param name="hasSettingsHtml">Whether the JS project declares an HTML settings page. </param>
    public PuloniaTaskCreationResult(PuloniaTask task, IReadOnlyList<SettingItem>? javaScriptSettingItems = null,
        bool hasSettingsHtml = false)
    {
        Task = task;
        JavaScriptSettingItems = javaScriptSettingItems ?? [];
        HasSettingsHtml = hasSettingsHtml;
    }
}
