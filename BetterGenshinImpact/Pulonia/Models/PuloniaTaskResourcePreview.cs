using System;
using System.Collections.Generic;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Model;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A resource details and recommended task name to be read on demand.
/// The warehouse JS preview holds a lease on the one-time preview directory, which is released when the interface is no longer displayed and the README file is deleted.
/// </summary>
public sealed class PuloniaTaskResourcePreview : IDisposable
{
    /// <summary>
    /// Preview directory lease; empty for local resources and non-JS previews.
    /// </summary>
    private readonly IDisposable? _lease;

    /// <summary>
    /// Detailed text displayed to users.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Recommended task name provided by resource metadata.
    /// </summary>
    public string? SuggestedName { get; }

    /// <summary>
    /// The full path of README.md of the JS project; it is read directly by the project's native Markdown control and cannot be accessed again after the preview is released.
    /// </summary>
    public string? MarkdownFilePath { get; }

    /// <summary>
    /// JS projects declare script settings through manifest.settings_ui.
    /// </summary>
    public IReadOnlyList<SettingItem> JavaScriptSettingItems { get; }

    /// <summary>
    /// Error message when the script settings file cannot be parsed; README can still be displayed independently.
    /// </summary>
    public string? JavaScriptSettingsError { get; }

    /// <summary>
    /// Whether the JS project declares the HTML settings page through manifest.settings_html.
    /// </summary>
    public bool HasSettingsHtml { get; }

    /// <summary>
    /// Prepared HTML settings page; it only exists when the settings page is required to be prepared when reading and the parsing is successful. It cannot be opened again after being released with the preview.
    /// </summary>
    public ScriptSettingsHtmlPage? SettingsPage { get; }

    /// <summary>
    /// The reason why the settings page is required to be prepared but cannot be opened.
    /// </summary>
    public string? SettingsPageError { get; }

    /// <summary>
    /// Create immutable resource previews.
    /// </summary>
    /// <param name="lease">Preview directory lease, released with this object</param>
    /// <param name="hasSettingsHtml">Whether the HTML settings page </param> is declared
    /// <param name="settingsPage">Prepared HTML settings page</param>
    /// <param name="settingsPageError">The reason why the HTML settings page cannot be opened</param>
    public PuloniaTaskResourcePreview(string text, string? suggestedName, string? markdownFilePath = null,
        IReadOnlyList<SettingItem>? javaScriptSettingItems = null, string? javaScriptSettingsError = null,
        IDisposable? lease = null, bool hasSettingsHtml = false, ScriptSettingsHtmlPage? settingsPage = null,
        string? settingsPageError = null)
    {
        Text = text;
        SuggestedName = suggestedName;
        MarkdownFilePath = markdownFilePath;
        JavaScriptSettingItems = javaScriptSettingItems ?? [];
        JavaScriptSettingsError = javaScriptSettingsError;
        HasSettingsHtml = hasSettingsHtml;
        SettingsPage = settingsPage;
        SettingsPageError = settingsPageError;
        _lease = lease;
    }

    /// <summary>
    /// Release the preview directory lease; the interface should clear the README path before calling.
    /// </summary>
    public void Dispose() => _lease?.Dispose();
}
