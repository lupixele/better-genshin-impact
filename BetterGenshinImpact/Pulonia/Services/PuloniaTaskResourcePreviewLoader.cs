using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Read resource details on demand; this service is not called during the indexing phase to avoid parsing invisible resource content.
/// </summary>
public static class PuloniaTaskResourcePreviewLoader
{
    /// <summary>
    /// Load lightweight details of a resource; JS only parses the manifest and setting definitions, leaving the README to native controls for reading.
    /// Repository JS Preview holds a one-time preview directory, and the caller releases the returned preview when it is no longer displayed.
    /// </summary>
    /// <param name="includeSettingsPage">Whether to prepare the HTML settings page at the same time; the warehouse resources will extract the settings page directory to the preview directory. </param>
    public static async Task<PuloniaTaskResourcePreview> LoadAsync(PuloniaTaskResourceDescriptor resource,
        string? taskType, CancellationToken ct = default, ScriptRepositoryStore? repositories = null,
        bool includeSettingsPage = false)
    {
        ScriptPreviewLease? lease = null;
        if (resource.Resource is { } reference && taskType == "javascript")
        {
            lease = await (repositories ?? ScriptRepositoryStore.Shared)
                .PreparePreviewAsync(reference, ct, includeSettingsPage).ConfigureAwait(false);
            resource = resource.WithFullPath(lease.Path);
        }
        try
        {
            return await LoadCoreAsync(resource, taskType, lease, includeSettingsPage, ct).ConfigureAwait(false);
        }
        catch
        {
            lease?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Read the list and setting definition of the fixed project of the existing JS task: the warehouse resource reads the precise version saved by the node, and the local resource resolves the path according to the capability resource root directory.
    /// Editing the configuration only requires setting definitions. The caller should release the returned preview immediately after reading it; when opening the HTML settings page, release it after the window is closed.
    /// </summary>
    /// <param name="task">JS task model. </param>
    /// <param name="resourceBaseDirectory">The local relative path to the capability resource root directory. </param>
    /// <param name="ct">Cancel token. </param>
    /// <param name="repositories">Warehouse storage; when empty, a shared instance is used. </param>
    /// <param name="includeSettingsPage">Whether to prepare the HTML settings page at the same time. </param>
    /// <exception cref="InvalidOperationException">The local path is empty or contains an unresolved variable. </exception>
    public static Task<PuloniaTaskResourcePreview> LoadJavaScriptTaskAsync(PuloniaTask task, string? resourceBaseDirectory,
        CancellationToken ct = default, ScriptRepositoryStore? repositories = null, bool includeSettingsPage = false)
    {
        var fullPath = string.Empty;
        if (task.Resource is null)
        {
            // The path variable is only resolved during run preparation, and the actual project cannot be determined when editing.
            if (string.IsNullOrWhiteSpace(task.Path) || task.Path.Contains('{') || task.Path.Contains('}'))
                throw new InvalidOperationException("The project path is empty or contains unresolved variables, and the script settings cannot be read.");
            fullPath = Path.GetFullPath(task.Path, Path.GetFullPath(resourceBaseDirectory ?? AppContext.BaseDirectory));
        }
        // The local directory of the warehouse resource is provided by the preview lease, where only the resource identity needs to be preserved
        var resource = new PuloniaTaskResourceDescriptor(task.Name, task.Resource?.RelativePath ?? task.Path!, fullPath,
            string.Empty, isDirectory: true, isRootDirectory: false, size: 0, lastWriteTime: DateTime.MinValue,
            childResourceCount: 0, task.Resource);
        return LoadAsync(resource, "javascript", ct, repositories, includeSettingsPage);
    }

    /// <summary>
    /// Read details from a local path or prepared preview directory; the preview lease is returned with the results.
    /// </summary>
    private static async Task<PuloniaTaskResourcePreview> LoadCoreAsync(PuloniaTaskResourceDescriptor resource,
        string? taskType, ScriptPreviewLease? lease, bool includeSettingsPage, CancellationToken ct)
    {
        var header = $"Relative path:{resource.Resource?.RelativePath ?? resource.RelativePath}\nLast modification:{resource.LastWriteTime:yyyy-MM-dd HH:mm:ss}";
        if (resource.IsDirectory && taskType is "pathing" or "keymouse")
            header += $"\nContains resources: {resource.ChildResourceCount} items";
        else if (!resource.IsDirectory && (resource.Resource is null || resource.Size > 0))
            header += $"\nFile size: {FormatFileSize(resource.Size)}";
        if (taskType != "javascript")
            return new PuloniaTaskResourcePreview(header, null);

        var manifestPath = Path.Combine(resource.FullPath, "manifest.json");
        var manifest = Manifest.FromJson(await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false));
        IReadOnlyList<SettingItem> settingItems = [];
        string? settingsError = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            settingItems = manifest.LoadSettingItems(resource.FullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                   or NotSupportedException)
        {
            settingsError = "Unable to parse script settings:" + ex.Message;
        }

        // The HTML settings page is only parsed when the settings are opened; the warehouse resource determines the host name according to the warehouse and path, and the web page storage can be retained every time the preview directory is different.
        var hasSettingsHtml = !string.IsNullOrWhiteSpace(manifest.SettingsHtml);
        ScriptSettingsHtmlPage? settingsPage = null;
        string? settingsPageError = null;
        if (includeSettingsPage && hasSettingsHtml)
        {
            try
            {
                settingsPage = ScriptSettingsHtmlPage.Resolve(resource.FullPath, manifest,
                    resource.Resource is { } reference ? $"repo:{reference.RepositoryId}:{reference.RelativePath}" : null);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                settingsPageError = ex.Message;
            }
        }

        var readmePath = Path.Combine(resource.FullPath, "README.md");
        var markdownFilePath = File.Exists(readmePath) ? readmePath : null;
        var text = markdownFilePath is null ? "The script does not provide a README.md." : string.Empty;
        return new PuloniaTaskResourcePreview(text, manifest.Name, markdownFilePath, settingItems, settingsError, lease,
            hasSettingsHtml, settingsPage, settingsPageError);
    }

    /// <summary>
    /// Format file size for display of resource details.
    /// </summary>
    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return bytes + " B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024d:0.##} KB";
        return $"{bytes / 1024d / 1024d:0.##} MB";
    }
}
