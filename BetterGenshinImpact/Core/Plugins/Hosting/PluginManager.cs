using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Plug-in host: Discover plug-ins in the Plugins directory, load assemblies, enable, disable (no restart required), install, and uninstall.
/// When enabled, the implementation of the plug-in assembly is handed over to <see cref="PluggableRegistry"/>, the interface language is handed over to <see cref="I18nService"/>, and the game language is handed over to <see cref="GameTextService"/>, and removed when deactivated; other business codes are not directly called.
/// </summary>
/// <remarks>
/// Host internal type, no compatibility is promised, plug-ins should not be used. Except for the marked methods, they are only called on the interface thread.
/// See Sections 10, 11, and 14 of Docs/design/plugin-system.md for design, and Docs/design/ui-language-plugin.md for interface language.
/// </remarks>
public sealed class PluginManager
{
    /// <summary>
    /// Manifest file name.
    /// </summary>
    private const string ManifestFileName = "plugin.json";

    /// <summary>
    /// Pluggable capabilities registry.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// Plugin configuration: enable list.
    /// </summary>
    private readonly PluginConfig _config;

    /// <summary>
    /// Postpone deletion until next startup, used to uninstall loaded plugins.
    /// </summary>
    private readonly PendingCleanupStore _cleanup;

    /// <summary>
    /// Interface multi-language service, register the interface language provided by the plug-in.
    /// </summary>
    private readonly I18nService _i18n;

    /// <summary>
    /// Game text service, registers the game language provided by the plug-in.
    /// </summary>
    private readonly GameTextService _gameText;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger<PluginManager> _logger;

    /// <summary>
    /// Determine whether the main program can provide a certain assembly, which is shared by all plug-ins.
    /// </summary>
    private readonly HostAssemblyResolver _hostAssemblies = new();

    /// <summary>
    /// Whether the startup process has been executed.
    /// </summary>
    private bool _initialized;

    /// <summary>
    /// Create a plug-in host.
    /// </summary>
    public PluginManager(PluggableRegistry registry, AllConfig config, PendingCleanupStore cleanup,
        I18nService i18n, GameTextService gameText, ILogger<PluginManager> logger)
    {
        _registry = registry;
        _config = config.PluginConfig;
        _cleanup = cleanup;
        _i18n = i18n;
        _gameText = gameText;
        _logger = logger;
        PluginsDirectory = Global.Absolute("Plugins");
        _registry.Incompatible += OnIncompatible;
    }

    /// <summary>
    /// Plug-in directory, that is, Plugins under the program directory.
    /// </summary>
    public string PluginsDirectory { get; }

    /// <summary>
    /// Discovered plugins, sorted by name. Only modified in the interface thread.
    /// </summary>
    public ObservableCollection<PluginEntry> Plugins { get; } = [];

    /// <summary>
    /// Whether it is possible to install and uninstall plug-ins. Only the master instance can: other instances may be using plugin files.
    /// </summary>
    public bool CanManagePackages => InstanceBootstrap.Current?.Context.IsRoot == true;

    /// <summary>
    /// Startup process: The master instance first applies the upgrade file to be replaced, then scans the plug-in directory and enables the plug-in according to the configuration.
    /// Called on the interface thread before the main window is created. Failure of a single plug-in only affects itself.
    /// </summary>
    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        if (CanManagePackages)
        {
            ApplyPendingChanges();
        }

        Refresh();
        foreach (var id in _config.EnabledPlugins.ToList())
        {
            if (Find(id) is { } entry)
            {
                Enable(entry);
            }
            else
            {
                // The plug-in directory may be temporarily moved, and the activation record will be retained and will be automatically restored after being put back.
                _logger.LogWarning("Enabled plugin {Id} does not exist, skip", id);
            }
        }

        // When the selected interface language comes from an unenabled plug-in, it will only fall back to Simplified Chinese without prompting.
        if (_i18n.IsFallback)
        {
            _logger.LogInformation("Interface language {Language} Not available, use Simplified Chinese", _i18n.CurrentLanguage);
        }

        // When the selected game language comes from an unenabled plug-in, it will also only fall back and the configuration will not change. It will automatically take effect after the plug-in is enabled.
        var gameLanguage = GameTextService.CurrentLanguage;
        if (!_gameText.IsAvailable(gameLanguage))
        {
            _logger.LogWarning("Game language {Language} is not available. To identify the game text using {Effective}, please confirm the game language in the settings or enable the corresponding language plug-in.",
                gameLanguage, _gameText.GetEffectiveLanguage(gameLanguage));
        }
    }

    /// <summary>
    /// Rescan the plug-in directory: discover new plug-ins, refresh the list and compatibility of unloaded plug-ins. Read only the manifest, do not load the assembly.
    /// Loaded plug-ins retain their original entries and assemblies are not replaced.
    /// </summary>
    public void Refresh()
    {
        var existing = Plugins.ToDictionary(p => p.Directory, StringComparer.OrdinalIgnoreCase);
        var result = new List<PluginEntry>();
        // Loaded plug-ins occupy the identity first: their assemblies are already in the process, and plug-ins with the same identity found later are considered duplicates.
        var claimed = new HashSet<string>(Plugins.Where(p => p.IsLoaded).Select(p => p.Manifest.Id), StringComparer.Ordinal);

        foreach (var directory in EnumeratePluginDirectories())
        {
            var (manifest, error) = ReadManifest(directory);
            if (existing.TryGetValue(directory, out var entry))
            {
                if (!entry.IsLoaded)
                {
                    entry.Manifest = manifest;
                    UpdateStaticState(entry, error, claimed);
                }
            }
            else
            {
                entry = new PluginEntry(directory, manifest);
                UpdateStaticState(entry, error, claimed);
            }

            result.Add(entry);
        }

        // Plugins that are loaded but whose directory no longer exists (e.g. were manually deleted) remain until the process exits
        result.AddRange(Plugins.Where(p => p.IsLoaded && !result.Contains(p)));

        Plugins.Clear();
        foreach (var entry in result.OrderBy(p => p.Manifest.Name, StringComparer.CurrentCulture))
        {
            Plugins.Add(entry);
        }
    }

    /// <summary>
    /// Enabling the plug-in: Load the assembly when it is enabled for the first time, and then hand over the implementation to the registry and the interface language to the multi-language service, and write it into the enablement list.
    /// When the saved selection points to this plug-in, the next call will switch to it.
    /// </summary>
    /// <returns> Whether the activation is successful; if it fails, <see cref="PluginEntry.Error"/> record the reason. </returns>
    public bool Enable(PluginEntry entry)
    {
        if (entry.State == PluginState.Enabled)
        {
            return true;
        }

        if (entry.State is not (PluginState.Disabled or PluginState.LoadFailed))
        {
            return false;
        }

        var id = entry.Manifest.Id;
        try
        {
            if (entry.Runtime is null)
            {
                entry.SetRuntime(Load(entry));
            }

            var runtime = entry.Runtime!;
            entry.Implementations = _registry.AddPluginAssembly(id, entry.Manifest.Name, runtime.Assembly, runtime.Services);
            // The interface language and game language are registered after successful registration; when the current interface language is provided by the plug-in, the interface is refreshed immediately, and the game language takes effect the next time the task is started.
            _i18n.AddPluginLanguages(id, runtime.UiLanguages);
            entry.UiLanguages = runtime.UiLanguages;
            _gameText.AddPluginLanguages(id, runtime.GameLanguages);
            entry.GameLanguages = runtime.GameLanguages;
            entry.State = PluginState.Enabled;
            entry.Error = null;
            if (!_config.EnabledPlugins.Contains(id))
            {
                _config.EnabledPlugins.Add(id);
            }

            _logger.LogInformation("Plugins {Id} {Version} enabled, providing {Count} implementations, {UiLanguageCount} interface languages, {GameLanguageCount} game languages",
                id, entry.Manifest.Version, entry.Implementations.Count, entry.UiLanguages.Count, entry.GameLanguages.Count);
            return true;
        }
        catch (Exception e)
        {
            entry.State = PluginState.LoadFailed;
            entry.Error = e.GetBaseException().Message;
            _logger.LogError(e, "Enabling plugin {Id} failed", id);
            return false;
        }
    }

    /// <summary>
    /// Deactivate the plug-in: remove its interface language and game language; remove its implementation from the registry, and roll back the affected pluggability capabilities; wait for the call on its instance to end and be released, and then remove it from the enabled list.
    /// The assembly remains in the process and can be reused when it is enabled again.
    /// </summary>
    public async Task DisableAsync(PluginEntry entry)
    {
        var id = entry.Manifest.Id;
        if (entry.State == PluginState.Enabled)
        {
            entry.State = PluginState.Disabling;
            // If the language has no ongoing calls, it will be removed first, and the current language will be rolled back; tasks that have already been started will have the game text taken during construction and will not be affected.
            _i18n.RemovePluginLanguages(id);
            entry.UiLanguages = [];
            _gameText.RemovePluginLanguages(id);
            entry.GameLanguages = [];
            try
            {
                await _registry.RemovePluginAsync(id);
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Failed to release instance when deactivating plugin {Id}", id);
            }

            entry.Implementations = [];
            entry.State = PluginState.Disabled;
            _logger.LogInformation("Plugin disabled {Id}", id);
        }

        _config.EnabledPlugins.Remove(id);
    }

    /// <summary>
    /// Check the installation package and read the manifest without modifying any files.
    /// </summary>
    /// <exception cref="InvalidDataException"> is not a plug-in installation package, or the path in the package is unsafe. </exception>
    public PluginPackage InspectPackage(string filePath) => PluginPackageReader.Read(filePath);

    /// <summary>
    /// Install the checked installation package. When the plug-in with the same identification is loaded, the new file is placed in Plugins/.pending and replaced at the next startup;
    /// Otherwise, directly replace the plug-in directory and rescan. Newly installed plug-ins are not enabled by default.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is not currently the master instance, or the installation package is incompatible. </exception>
    public async Task<PluginInstallResult> InstallAsync(PluginPackage package)
    {
        EnsureCanManagePackages();
        if (package.CompatibilityError is { } error)
        {
            throw new InvalidOperationException(error);
        }

        var id = package.Manifest.Id;
        var staging = Path.Combine(PluginsDirectory, ".staging", Guid.NewGuid().ToString("N"));
        try
        {
            await Task.Run(() => PluginPackageReader.Extract(package, staging));
            if (Plugins.FirstOrDefault(p => p.Manifest.Id == id && p.IsLoaded) is { } loaded)
            {
                var pending = Path.Combine(PluginsDirectory, ".pending", id);
                DeleteDirectory(pending);
                Directory.CreateDirectory(Path.GetDirectoryName(pending)!);
                Directory.Move(staging, pending);
                loaded.PendingVersion = package.Manifest.Version;
                _logger.LogInformation("The new version {Version} of plugin {Id} will be replaced on next launch", id, package.Manifest.Version);
                return new PluginInstallResult(loaded, RequiresRestart: true);
            }

            // Unloaded plug-ins with the same logo are directly replaced; old directories with different directory names and logos are also deleted to avoid duplication of logos.
            var target = Path.Combine(PluginsDirectory, id);
            foreach (var old in Plugins.Where(p => p.Manifest.Id == id).ToList())
            {
                DeleteDirectory(old.Directory);
            }

            DeleteDirectory(target);
            Directory.Move(staging, target);
            _logger.LogInformation("Installed plugin {Id} {Version}", id, package.Manifest.Version);
            Refresh();
            var entry = Plugins.First(p => string.Equals(p.Directory, target, StringComparison.OrdinalIgnoreCase));
            return new PluginInstallResult(entry, RequiresRestart: false);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                StorageFileOperations.DeletePath(staging);
            }
        }
    }

    /// <summary>
    /// Uninstall the plug-in: Disable it first. Plug-ins that have not been loaded will be deleted directly from the directory; plug-ins that have been loaded will be deleted at the next startup.
    /// The plug-in data directory User/PluginData is reserved.
    /// </summary>
    /// <returns>Whether a reboot is required to delete files. </returns>
    /// <exception cref="InvalidOperationException"> is not currently the master instance. </exception>
    public async Task<bool> UninstallAsync(PluginEntry entry)
    {
        EnsureCanManagePackages();
        await DisableAsync(entry);
        var id = entry.Manifest.Id;
        DeleteDirectory(Path.Combine(PluginsDirectory, ".pending", id));
        entry.PendingVersion = null;

        if (!entry.IsLoaded)
        {
            DeleteDirectory(entry.Directory);
            Plugins.Remove(entry);
            _logger.LogInformation("Plugin uninstalled {Id}", id);
            return false;
        }

        _cleanup.Add([entry.Directory]);
        entry.State = PluginState.Uninstalled;
        _logger.LogInformation("Plugin {Id} has been uninstalled, the file will be deleted on next startup", id);
        return true;
    }

    /// <summary>
    /// Find plugins by ID (excluding entries with duplicate IDs).
    /// </summary>
    public PluginEntry? Find(string pluginId)
        => Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId && p.State != PluginState.Duplicate);

    /// <summary>
    /// Load the plug-in assembly and create the plug-in context and service container.
    /// </summary>
    private PluginRuntime Load(PluginEntry entry)
    {
        var manifest = entry.Manifest;
        var entryPath = Path.GetFullPath(Path.Combine(entry.Directory, manifest.Entry));
        var loadContext = new PluginLoadContext(manifest.Id, entryPath, _hostAssemblies);
        var assembly = loadContext.LoadFromAssemblyPath(entryPath);
        var logger = App.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger($"Plugin.{manifest.Id}");
        var context = new PluginContext(manifest, entry.Directory, logger);
        var services = new PluginServiceProvider(context, App.ServiceProvider);
        // Read the language first and then register the setting interface: when the language declaration is illegal, the plug-in fails to load and the registered template is not left.
        var uiLanguages = PluginLanguageReader.ReadUiLanguages(assembly, entry.Directory);
        var gameLanguages = PluginLanguageReader.ReadGameLanguages(assembly, entry.Directory);
        var settingsViewModelType = RegisterSettingsView(assembly);
        _logger.LogInformation("Loaded plugin {Id} {Version}: {Path}, SHA256 {Hash}",
            manifest.Id, manifest.Version, entryPath, ComputeSha256(entryPath));
        return new PluginRuntime(loadContext, assembly, context, services, settingsViewModelType, uiLanguages, gameLanguages);
    }

    /// <summary>
    /// Find the provisioning VM with <see cref="PluginSettingsViewAttribute"/> in the plug-in assembly,
    /// Register an implicit DataTemplate with the VM type as key in the application resource for it (in the same way as the standalone task settings interface).
    /// The template is retained after the plug-in is deactivated and is reused when it is enabled again.
    /// </summary>
    /// <returns> Set the VM type. If there is no setting interface, it will be null. </returns>
    /// <exception cref="InvalidOperationException"> Multiple setting interfaces are declared, or the type does not meet the requirements. </exception>
    private static Type? RegisterSettingsView(Assembly assembly)
    {
        var declared = assembly.GetTypes()
            .Select(type => (Type: type, Info: type.GetCustomAttribute<PluginSettingsViewAttribute>(inherit: false)))
            .Where(x => x.Info is not null)
            .ToList();
        if (declared.Count == 0)
        {
            return null;
        }

        if (declared.Count > 1)
        {
            throw new InvalidOperationException($"The plug-in can only declare one setting interface, currently {declared.Count}.");
        }

        var (vmType, info) = declared[0];
        var viewType = info!.ViewType;
        if (!vmType.IsClass || vmType.IsAbstract)
        {
            throw new InvalidOperationException($"The plugin settings VM must be a non-abstract class: {vmType.FullName}.");
        }

        if (!typeof(FrameworkElement).IsAssignableFrom(viewType) || viewType.IsAbstract || viewType.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new InvalidOperationException($"The plug-in settings view must be a FrameworkElement with a parameterless constructor: {viewType.FullName}.");
        }

        // The template only describes "VM type → view type", and the view's DataContext is set to VM by ContentControl
        if (Application.Current is { } application)
        {
            var template = new DataTemplate(vmType) { VisualTree = new FrameworkElementFactory(viewType) };
            template.Seal();
            application.Resources[new DataTemplateKey(vmType)] = template;
        }

        return vmType;
    }

    /// <summary>
    /// Update the incompatible and duplicate identity status of unloaded plugins.
    /// </summary>
    /// <param name="entry">Plugin entry. </param>
    /// <param name="error">Results of checklist check. </param>
    /// <param name="claimed">The flag is occupied. </param>
    private static void UpdateStaticState(PluginEntry entry, string? error, HashSet<string> claimed)
    {
        if (entry.State == PluginState.Uninstalled)
        {
            return;
        }

        if (error is not null)
        {
            entry.State = PluginState.Incompatible;
            entry.Error = error;
            return;
        }

        if (!claimed.Add(entry.Manifest.Id))
        {
            entry.State = PluginState.Duplicate;
            entry.Error = $"Same as another plugin's ID {entry.Manifest.Id}";
            return;
        }

        if (entry.State is PluginState.Incompatible or PluginState.Duplicate)
        {
            entry.State = PluginState.Disabled;
            entry.Error = null;
        }
    }

    /// <summary>
    /// List plugin directories: skip directories starting with . and directories without manifests (like OnnxRuntime).
    /// </summary>
    private IEnumerable<string> EnumeratePluginDirectories()
    {
        if (!Directory.Exists(PluginsDirectory))
        {
            return [];
        }

        return Directory.GetDirectories(PluginsDirectory)
            .Where(d => !Path.GetFileName(d).StartsWith('.'))
            .Where(d => File.Exists(Path.Combine(d, ManifestFileName)))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Read and check the list; if the read fails, a placeholder list identified by the directory name and the failure reason are returned.
    /// </summary>
    private static (PluginManifest Manifest, string? Error) ReadManifest(string directory)
    {
        try
        {
            var json = File.ReadAllText(Path.Combine(directory, ManifestFileName));
            var manifest = JsonSerializer.Deserialize<PluginManifest>(json, Global.ManifestJsonOptions)
                           ?? throw new InvalidDataException("List is empty");
            return (manifest, PluginCompatibility.Check(manifest, relative => File.Exists(Path.Combine(directory, relative))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            var name = Path.GetFileName(directory);
            return (new PluginManifest { Id = name, Name = name }, $"Unable to read manifest: {e.Message}");
        }
    }

    /// <summary>
    /// The upgrade file in Plugins/.pending is applied when the main instance starts; when the target directory is occupied, it is retained until the next time. And clean up the remaining decompression directory.
    /// </summary>
    private void ApplyPendingChanges()
    {
        var pendingRoot = Path.Combine(PluginsDirectory, ".pending");
        if (Directory.Exists(pendingRoot))
        {
            foreach (var pending in Directory.GetDirectories(pendingRoot))
            {
                var target = Path.Combine(PluginsDirectory, Path.GetFileName(pending));
                try
                {
                    if (StorageFileOperations.DeletePath(target).SkippedFiles > 0)
                    {
                        _logger.LogWarning("The plug-in directory {Path} is occupied, and the upgrade is postponed until the next startup.", target);
                        continue;
                    }

                    Directory.Move(pending, target);
                    _logger.LogInformation("Plugin upgrade applied {Path}", target);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(e, "Application plug-in upgrade {Path} failed, postponed until next startup", target);
                }
            }
        }

        StorageFileOperations.DeletePath(Path.Combine(PluginsDirectory, ".staging"));
    }

    /// <summary>
    /// There is a binary incompatibility in the plug-in implementation: Disable the plug-in and prompt. The event may come from any thread, switch back to the interface thread for processing.
    /// </summary>
    private void OnIncompatible(object? sender, PluggableIncompatibleEventArgs e)
        => _ = Application.Current?.Dispatcher.InvokeAsync(() => HandleIncompatibleAsync(e));

    /// <summary>
    /// Incompatible plug-ins are deactivated, the status is changed to failed to load, and the user is prompted to update the plug-in.
    /// </summary>
    private async Task HandleIncompatibleAsync(PluggableIncompatibleEventArgs e)
    {
        try
        {
            if (Find(e.PluginId) is not { State: PluginState.Enabled } entry)
            {
                return;
            }

            await DisableAsync(entry);
            entry.State = PluginState.LoadFailed;
            entry.Error = $"Incompatible with current version of BetterGI: {e.Exception.GetBaseException().Message}";
            await ThemedMessageBox.WarningAsync(
                $"The plug-in '{entry.Manifest.Name}' is incompatible with the current version of BetterGI and has been automatically deactivated. Related functions are implemented using built-in implementations instead. Please update the plugin. \n\n{entry.Error}",
                "Plugin disabled");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Deactivating incompatible plugins {Id} failed", e.PluginId);
        }
    }

    /// <summary>
    /// Delete the directory; throw an exception when a file is occupied.
    /// </summary>
    private static void DeleteDirectory(string directory)
    {
        if (StorageFileOperations.DeletePath(directory).SkippedFiles > 0)
        {
            throw new IOException($"Unable to delete {directory}, some files are occupied.");
        }
    }

    /// <summary>
    /// Only the master instance can install and uninstall plug-ins.
    /// </summary>
    private void EnsureCanManagePackages()
    {
        if (!CanManagePackages)
        {
            throw new InvalidOperationException("Only the master instance can install or uninstall plugins.");
        }
    }

    /// <summary>
    /// Calculate the SHA256 of the entry assembly and write it into the log for easy troubleshooting.
    /// </summary>
    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
