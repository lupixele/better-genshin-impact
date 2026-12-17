using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// The interactive process for installing plug-ins is shared between installing from files and installing from the store: Check the installation package → Confirm → Install → Ask whether to enable → Ask whether to use.
/// As well as asking whether to use the implementation it provides after enabling the plugin. See Docs/design/plugin-store.md sections 2.3, 5.3.
/// </summary>
public sealed class PluginInstallFlow
{
    /// <summary>
    /// Plug-in host.
    /// </summary>
    private readonly PluginManager _manager;

    /// <summary>
    /// Pluggable capabilities registry.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// Plugin store.
    /// </summary>
    private readonly PluginStoreService _store;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Create an installation process.
    /// </summary>
    public PluginInstallFlow(PluginManager manager, PluggableRegistry registry, PluginStoreService store, ILogger logger)
    {
        _manager = manager;
        _registry = registry;
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Install plugins from local zip or nupkg: check package, confirm, install, new plugins ask to enable immediately.
    /// </summary>
    /// <returns> Whether the installation is completed. </returns>
    public async Task<bool> InstallFromFileAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = T("Select the plug-in installation package"),
            Filter = T("BetterGI plugin") + " (*.zip;*.nupkg)|*.zip;*.nupkg",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        // 1. Check the installation package
        PluginPackage package;
        try
        {
            package = _manager.InspectPackage(dialog.FileName);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await ThemedMessageBox.ErrorAsync(F("Unable to read installation package: {0}", e.Message), T("Install plugin"));
            return false;
        }

        if (package.CompatibilityError is { } error)
        {
            await ThemedMessageBox.ErrorAsync(F("Plugin '{0}' cannot be used in the current version: {1}", package.Manifest.Name, error), T("Install plugin"));
            return false;
        }

        // 2. Confirm
        if (await ThemedMessageBox.QuestionAsync(BuildConfirmation(package.Manifest.Name, package.Manifest.Id,
                package.Manifest.Version, package.Manifest.Authors.ToArray(), package.TotalBytes, source: null, thirdParty: false),
                T("Install plugin")) != MessageBoxResult.Yes)
        {
            return false;
        }

        // 3. Installation
        return await InstallPackageAsync(package);
    }

    /// <summary>
    /// Install or update the plug-in from the store: Confirm → Download (if failed, switch to the next source) → Check the installation package and verify that it is consistent with the index → ​​Install.
    /// </summary>
    /// <param name="plugin">Store plugin. </param>
    /// <param name="version">The version to install. </param>
    /// <param name="source">The store source where the plug-in is located. </param>
    /// <param name="progress">Download progress, reported in the background thread. </param>
    /// <param name="ct">Cancel download. </param>
    /// <returns> Whether the installation is completed; false when canceled or failed. </returns>
    public async Task<bool> InstallFromStoreAsync(StorePlugin plugin, StorePluginVersion version, PluginStoreSource source,
        IProgress<DownloadProgress> progress, CancellationToken ct)
    {
        // 1. Confirm: Display the information in the index, the size is the size of the first source
        var size = version.Packages.FirstOrDefault()?.Size ?? 0;
        if (await ThemedMessageBox.QuestionAsync(BuildConfirmation(plugin.Name, plugin.Id, version.Version,
                plugin.Authors.ToArray(), size, source.Name, !source.IsBuiltin), T("Install plugin")) != MessageBoxResult.Yes)
        {
            return false;
        }

        // 2. Download
        PluginDownloadResult downloaded;
        try
        {
            downloaded = await _store.DownloadAsync(plugin, version, progress, ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (PluginStoreException e)
        {
            await ThemedMessageBox.ErrorAsync(F("Failed to download plug-in '{0}'. \n\n{1}", plugin.Name, e.Message), T("Install plugin"));
            return false;
        }

        try
        {
            // 3. Check the installation package and verify that it is consistent with the index to prevent the index from not matching the installation package.
            PluginPackage package;
            try
            {
                package = _manager.InspectPackage(downloaded.FilePath);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                await ThemedMessageBox.ErrorAsync(F("Unable to read installation package: {0}", e.Message), T("Install plugin"));
                return false;
            }

            var manifest = package.Manifest;
            var mismatch = manifest.Id != plugin.Id || !string.Equals(manifest.Version, version.Version, StringComparison.OrdinalIgnoreCase)
                ? F("The plug-ins in the installation package ({0} {1}) are inconsistent with the information in the store ({2} {3}).", manifest.Id, manifest.Version, plugin.Id, version.Version)
                : downloaded.Source.Nuget is { } nuget && !string.Equals(manifest.PackageId, nuget.Id, StringComparison.OrdinalIgnoreCase)
                    ? F("The NuGet package ID of the installation package ({0}) does not match the information in the store ({1}).", manifest.PackageId, nuget.Id)
                    : null;
            if (mismatch is not null)
            {
                _logger.LogWarning("The store installation package is inconsistent with the index: {Message}", mismatch);
                await ThemedMessageBox.ErrorAsync(mismatch + "\n\n" + T("Installation canceled, please contact the maintainer of the store source."), T("Install plugin"));
                return false;
            }

            if (package.CompatibilityError is { } error)
            {
                await ThemedMessageBox.ErrorAsync(F("Plugin '{0}' cannot be used in the current version: {1}", manifest.Name, error), T("Install plugin"));
                return false;
            }

            // 4. Installation
            return await InstallPackageAsync(package);
        }
        finally
        {
            _store.DeleteDownloadedPackage(downloaded.FilePath);
        }
    }

    /// <summary>
    /// After successful activation, ask whether to use the implementation provided by the plug-in: only ask if the plug-in provides exactly one implementation and it is not currently selected.
    /// When multiple implementations are provided, the user can select one on the plug-in details page.
    /// </summary>
    public async Task OfferToUseAsync(PluginEntry entry)
    {
        if (entry.Implementations is not [var implementation])
        {
            return;
        }

        if (_registry.GetSelection(implementation.PluggableId).SavedImplementationId == implementation.Id)
        {
            return;
        }

        var pluggable = _registry.All.FirstOrDefault(d => d.Id == implementation.PluggableId);
        if (pluggable is null)
        {
            return;
        }

        if (await ThemedMessageBox.QuestionAsync(
                F("Plug-in '{0}' provides {1} '{2}'. Do you want to use it immediately?", entry.Manifest.Name, pluggable.DisplayName, implementation.DisplayName),
                T("Enable plugin")) == MessageBoxResult.Yes)
        {
            _registry.Select(implementation.PluggableId, implementation.Id);
        }
    }

    /// <summary>
    /// Install the checked installation package; when it is loaded, it prompts that it will take effect after restarting. The new plug-in asks whether to enable it immediately, and after it is enabled, it asks whether to use it.
    /// </summary>
    private async Task<bool> InstallPackageAsync(PluginPackage package)
    {
        var manifest = package.Manifest;
        try
        {
            var result = await _manager.InstallAsync(package);
            if (result.RequiresRestart)
            {
                await ThemedMessageBox.InformationAsync(T("The plugin has been loaded and the new version will take effect after restarting BetterGI."), T("Install plugin"));
            }
            else if (result.Entry.State == PluginState.Disabled
                     && await ThemedMessageBox.QuestionAsync(F("The plug-in '{0}' has been installed. Do you want to enable it now?", manifest.Name), T("Install plugin")) == MessageBoxResult.Yes)
            {
                if (_manager.Enable(result.Entry))
                {
                    await OfferToUseAsync(result.Entry);
                }
                else
                {
                    await ThemedMessageBox.ErrorAsync(F("Failed to enable plugin '{0}': {1}", manifest.Name, result.Entry.Error), T("Enable plugin"));
                }
            }

            return true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Installation of plugin {Id} failed", manifest.Id);
            await ThemedMessageBox.ErrorAsync(F("Failed to install plugin: {0}", e.Message), T("Install plugin"));
            return false;
        }
    }

    /// <summary>
    /// Contents of installation confirmation: plug-in information, version changes, source and permission prompts.
    /// </summary>
    /// <param name="name">Plug-in name. </param>
    /// <param name="id">Plug-in ID. </param>
    /// <param name="version">The version to install. </param>
    /// <param name="authors">Author. </param>
    /// <param name="bytes">Size: The local installation package is the decompressed size, and the store is the download size. </param>
    /// <param name="source">Store source name, null when installing from file. </param>
    /// <param name="thirdParty"> Whether it comes from a third-party source. </param>
    private string BuildConfirmation(string name, string id, string version, string[] authors, long bytes, string? source,
        bool thirdParty)
    {
        var installed = _manager.Find(id);
        var text = new StringBuilder();
        text.AppendLine(F("Name:{0}", name));
        text.AppendLine(F("Identification:{0}", id));
        text.AppendLine(installed is null
            ? F("Version:{0}", version)
            : F("Version: {0} → {1}", installed.Manifest.Version, version));
        if (authors.Length > 0)
        {
            text.AppendLine(F("Author:{0}", string.Join("、", authors)));
        }

        if (bytes > 0)
        {
            text.AppendLine(F("Size: {0:F1} MB", bytes / 1024d / 1024d));
        }

        if (source is not null)
        {
            text.AppendLine(F("Source:{0}", source));
        }

        if (installed is not null && Global.IsNewVersion(version, installed.Manifest.Version))
        {
            text.AppendLine(T("NOTE: The version to be installed is lower than the version already installed."));
        }

        text.AppendLine();
        if (thirdParty)
        {
            text.AppendLine(T("This plugin comes from a third-party source and has not been reviewed by BetterGI."));
        }

        text.Append(T("Plugins have the same system permissions (administrator) as BetterGI, please only install plugins from trusted sources. Install?"));
        return text.ToString();
    }
}
