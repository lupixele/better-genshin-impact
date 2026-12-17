using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// The status category of the installed plug-in card determines the color of the status dots and text.
/// </summary>
public enum PluginStatusKind
{
    /// <summary>
    /// Not enabled, or enabled but not used.
    /// </summary>
    Neutral,

    /// <summary>
    /// Enabled and in use.
    /// </summary>
    Active,

    /// <summary>
    /// Incompatibility, loading failure, duplicate identifier.
    /// </summary>
    Warning,
}

/// <summary>
/// One item in "Installed" on the plug-in page: displays the plug-in information and status (including whether it is being used), and enables the switch to directly enable or disable the plug-in;
/// There are updates in the current store feed <see cref="StoreItem"/> updated.
/// </summary>
public sealed partial class InstalledPluginItemViewModel : ObservableObject
{
    /// <summary>
    /// Plug-in host.
    /// </summary>
    private readonly PluginManager _manager;

    /// <summary>
    /// Pluggable capabilities registry, used to display the functions provided by the plug-in and whether it is being used.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// During the installation process, after enabling it, it will ask whether to use the implementation provided by the plug-in.
    /// </summary>
    private readonly PluginInstallFlow _installFlow;

    /// <summary>
    /// Remote picture service, use store cover when local cover is not available.
    /// </summary>
    private readonly IRemoteImageService _images;

    /// <summary>
    /// Uninstall the plug-in, executed by the plug-in page (confirmation, prompt).
    /// </summary>
    private readonly Func<InstalledPluginItemViewModel, Task> _uninstall;

    /// <summary>
    /// The switch is being refreshed according to the plug-in status. Switch changes during the period do not trigger activation or deactivation.
    /// </summary>
    private bool _syncing;

    /// <summary>
    /// Enable switch.
    /// </summary>
    [ObservableProperty]
    private bool _isEnabled;

    /// <summary>
    /// Whether it is being enabled or disabled.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// The same plugin in the current store feed, or null if none exists. Set by the plugin page when the index changes.
    /// </summary>
    [ObservableProperty]
    private StorePluginItemViewModel? _storeItem;

    /// <summary>
    /// The name of the pluggable capability being implemented using this plug-in, connected with ","; if not, it will be empty.
    /// </summary>
    [ObservableProperty]
    private string _usageText = string.Empty;

    /// <summary>
    /// Plug-in settings pop-up window.
    /// </summary>
    private readonly IPluginSettingsDialogs _settingsDialogs;

    /// <summary>
    /// Create a plug-in item.
    /// </summary>
    /// <param name="entry">Plugin entry. </param>
    /// <param name="manager">Plug-in host. </param>
    /// <param name="registry">Pluggable capability registry. </param>
    /// <param name="installFlow">Installation process. </param>
    /// <param name="settingsDialogs">Plug-in settings pop-up window. </param>
    /// <param name="images">Remote picture service. </param>
    /// <param name="uninstall">Uninstall the plugin. </param>
    public InstalledPluginItemViewModel(PluginEntry entry, PluginManager manager, PluggableRegistry registry,
        PluginInstallFlow installFlow, IPluginSettingsDialogs settingsDialogs, IRemoteImageService images,
        Func<InstalledPluginItemViewModel, Task> uninstall)
    {
        Entry = entry;
        _manager = manager;
        _registry = registry;
        _installFlow = installFlow;
        _settingsDialogs = settingsDialogs;
        _images = images;
        _uninstall = uninstall;
        Artwork = new PluginArtwork(entry.Manifest.Id, entry.Manifest.Name);
        Entry.PropertyChanged += OnEntryPropertyChanged;
        SyncFromEntry();
        _ = LoadArtworkAsync();
    }

    /// <summary>
    /// Plugin entry.
    /// </summary>
    public PluginEntry Entry { get; }

    /// <summary>
    /// Cover and icon.
    /// </summary>
    public PluginArtwork Artwork { get; }

    /// <summary>
    /// Plugin name.
    /// </summary>
    public string Name => Entry.Manifest.Name;

    /// <summary>
    /// Plugin ID.
    /// </summary>
    public string Id => Entry.Manifest.Id;

    /// <summary>
    /// Edition and author.
    /// </summary>
    public string VersionText => Entry.Manifest.Authors.Count == 0
        ? Entry.Manifest.Version
        : $"{Entry.Manifest.Version} · {string.Join("、", Entry.Manifest.Authors)}";

    /// <summary>
    /// Plugin description.
    /// </summary>
    public string Description => Entry.Manifest.Description;

    /// <summary>
    /// Status text. When enabled, indicates whether it is being used.
    /// </summary>
    public string StatusText
    {
        get
        {
            var text = Entry.State switch
            {
                PluginState.Enabled when UsageText.Length > 0 => F("Enabled · for {0}", UsageText),
                PluginState.Enabled when Entry.Implementations.Count > 0 => T("Enabled · Not used"),
                PluginState.Enabled => T("Enabled"),
                PluginState.Disabling => T("Deactivating, waiting for ongoing calls to end"),
                PluginState.Incompatible => F("Incompatible: {0}", Entry.Error),
                PluginState.LoadFailed => F("Loading failed: {0}", Entry.Error),
                PluginState.Duplicate => F("Duplicate identifier: {0}", Entry.Error),
                PluginState.Uninstalled => T("Uninstalled, files will be deleted on next startup"),
                _ => T("Not enabled"),
            };
            return Entry.PendingVersion is { } pending ? F("{0}·Updated to {1} after restarting", text, pending) : text;
        }
    }

    /// <summary>
    /// Status category, determines color.
    /// </summary>
    public PluginStatusKind StatusKind => IsProblem ? PluginStatusKind.Warning
        : Entry.State == PluginState.Enabled && UsageText.Length > 0 ? PluginStatusKind.Active
        : PluginStatusKind.Neutral;

    /// <summary>
    /// Whether the status indicates a problem is displayed on the interface in eye-catching colors.
    /// </summary>
    public bool IsProblem => Entry.State is PluginState.Incompatible or PluginState.LoadFailed or PluginState.Duplicate;

    /// <summary>
    /// switch is available.
    /// </summary>
    public bool CanToggle => !IsBusy && Entry.State is PluginState.Disabled or PluginState.Enabled or PluginState.LoadFailed;

    /// <summary>
    /// Can it be uninstalled?
    /// </summary>
    public bool CanUninstall => _manager.CanManagePackages && !IsBusy && Entry.State is not (PluginState.Disabling or PluginState.Uninstalled);

    /// <summary>
    /// Plug-ins provide implementations with pluggable capability identifiers, listed in order of first appearance. You won’t know until the plug-in is enabled.
    /// </summary>
    public IReadOnlyList<string> PluggableIds => Entry.Implementations.Select(i => i.PluggableId).Distinct().ToList();

    /// <summary>
    /// Whether the plug-in only provides interface language or game language: The language is selected on the settings page.
    /// </summary>
    public bool IsLanguageOnly => Entry.Implementations.Count == 0 && (Entry.UiLanguages.Count > 0 || Entry.GameLanguages.Count > 0);

    /// <summary>
    /// The functions provided by the plug-in are listed according to their pluggable capabilities, and the interface language and game language are listed as separate items.
    /// </summary>
    public string ImplementationsText
    {
        get
        {
            var parts = Entry.Implementations
                .GroupBy(i => i.PluggableId)
                .Select(g => $"{GetPluggableName(g.Key)}（{string.Join("、", g.Select(i => i.DisplayName))}）")
                .ToList();
            if (Entry.UiLanguages.Count > 0)
            {
                parts.Add(F("Interface language ({0})", string.Join("、", Entry.UiLanguages.Select(l => l.DisplayName))));
            }

            if (Entry.GameLanguages.Count > 0)
            {
                parts.Add(F("Game language ({0})", string.Join("、", Entry.GameLanguages.Select(l => l.DisplayName))));
            }

            return parts.Count == 0 ? T("Show when enabled") : string.Join("；", parts);
        }
    }

    /// <summary>
    /// Is there a home page that can be opened?
    /// </summary>
    public bool HasHomepage => TryGetHomepage(out _);

    /// <summary>
    /// Whether to display the "Settings" button: The plug-in declares the settings interface and has not been uninstalled. You will not know whether there is a setting interface until the plug-in assembly is loaded (first enabled).
    /// </summary>
    public bool HasSettings => Entry.Runtime?.SettingsViewModelType is not null && Entry.State != PluginState.Uninstalled;

    /// <summary>
    /// Whether there are updates in the current store feed.
    /// </summary>
    public bool HasUpdate => StoreItem is { State: StorePluginState.Update };

    /// <summary>
    /// The corner mark in the upper right corner of the cover, such as "Updatable 1.2.0"; it will be empty if there is no update.
    /// </summary>
    public string UpdateBadgeText => HasUpdate ? F("Updatable {0}", StoreItem!.InstallableVersion?.Version) : string.Empty;

    /// <summary>
    /// Is it possible to update from here: updated, master instance, not updating.
    /// </summary>
    public bool CanUpdate => HasUpdate && StoreItem!.CanInstall;

    /// <summary>
    /// Whether the update is in progress (download or installation).
    /// </summary>
    public bool IsUpdating => StoreItem is { IsBusy: true };

    /// <summary>
    /// Stop tracking changes to plugin entries. Called when the plugin item is removed.
    /// </summary>
    public void Detach()
    {
        Entry.PropertyChanged -= OnEntryPropertyChanged;
        StoreItem = null;
    }

    /// <summary>
    /// Recalculate by registry whether the plugin is being used. When the registry changes, it is called by the plug-in page in the interface thread.
    /// </summary>
    public void RefreshUsage()
    {
        UsageText = Entry.State != PluginState.Enabled
            ? string.Empty
            : string.Join("、", PluggableIds
                .Where(id => _registry.GetSelection(id).Effective.PluginId == Id)
                .Select(GetPluggableName));
    }

    /// <summary>
    /// Loading covers and icons: files in the plug-in directory take precedence, followed by images in the current store source.
    /// </summary>
    public Task LoadArtworkAsync()
        => Artwork.LoadAsync(_images, Entry.Directory, Entry.Manifest.Cover, Entry.Manifest.Icon,
            StoreItem?.Plugin.Cover, StoreItem?.Plugin.Icon);

    /// <summary>
    /// Open the plugin directory.
    /// </summary>
    [RelayCommand]
    private void OpenDirectory()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Entry.Directory}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open directory: {0}", e.Message), T("plug-in"));
        }
    }

    /// <summary>
    /// Open the plugin settings in the pop-up window. Every time you open a new settings VM using the plug-in service container (the constructor can inject the plug-in context), you will read the saved settings;
    /// Release the VM that implements IDisposable after the window is closed.
    /// </summary>
    [RelayCommand]
    private void OpenSettings()
    {
        if (!HasSettings || Entry.Runtime is not { SettingsViewModelType: { } vmType } runtime)
        {
            return;
        }

        object settingsViewModel;
        try
        {
            settingsViewModel = ActivatorUtilities.CreateInstance(runtime.Services, vmType);
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open settings for plugin '{0}': {1}", Name, e.GetBaseException().Message), T("Plugin settings"));
            return;
        }

        try
        {
            _settingsDialogs.Show(Name, settingsViewModel);
        }
        finally
        {
            (settingsViewModel as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Open the plug-in home page in your browser.
    /// </summary>
    [RelayCommand]
    private void OpenHomepage()
    {
        if (!TryGetHomepage(out var uri))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open home page: {0}", e.Message), T("plug-in"));
        }
    }

    /// <summary>
    /// To uninstall a plug-in, confirmation and prompts are handled by the plug-in page.
    /// </summary>
    [RelayCommand]
    private Task UninstallAsync() => CanUninstall ? _uninstall(this) : Task.CompletedTask;

    /// <summary>
    /// Updates to the installable version currently in the store feed, progress shown on the store card and here.
    /// </summary>
    [RelayCommand]
    private Task UpdateAsync() => CanUpdate ? StoreItem!.InstallCommand.ExecuteAsync(null) : Task.CompletedTask;

    /// <summary>
    /// Enables or disables the plugin when the switch is toggled by the user.
    /// </summary>
    partial void OnIsEnabledChanged(bool value)
    {
        if (!_syncing)
        {
            _ = ApplyEnabledAsync(value);
        }
    }

    /// <summary>
    /// Whether the button state that depends on it is refreshed when enabling or disabling changes.
    /// </summary>
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(CanUninstall));
    }

    /// <summary>
    /// Refresh status text when usage changes.
    /// </summary>
    partial void OnUsageTextChanged(string value)
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusKind));
    }

    /// <summary>
    /// When a store entry is changed, the status of the new entry is tracked and the image is reloaded (the store cover is used when there is no local cover).
    /// </summary>
    partial void OnStoreItemChanged(StorePluginItemViewModel? oldValue, StorePluginItemViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnStoreItemPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnStoreItemPropertyChanged;
        }

        NotifyUpdateState();
        _ = LoadArtworkAsync();
    }

    /// <summary>
    /// Refresh updates the display when a store item's status or status changes.
    /// </summary>
    private void OnStoreItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StorePluginItemViewModel.State) or nameof(StorePluginItemViewModel.IsBusy)
            or nameof(StorePluginItemViewModel.CanInstall) or "")
        {
            NotifyUpdateState();
        }
    }

    /// <summary>
    /// Notification updates related properties.
    /// </summary>
    private void NotifyUpdateState()
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateBadgeText));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(IsUpdating));
    }

    /// <summary>
    /// Enable or disable the plug-in; when failure occurs, the reason is prompted and the switch returns to the actual status of the plug-in. After successful activation, ask whether to use the implementation provided by the plug-in.
    /// </summary>
    private async Task ApplyEnabledAsync(bool enable)
    {
        IsBusy = true;
        var enabled = false;
        try
        {
            if (enable)
            {
                enabled = _manager.Enable(Entry);
                if (!enabled)
                {
                    await ThemedMessageBox.ErrorAsync(F("Failed to enable plugin '{0}': {1}", Name, Entry.Error), T("Enable plugin"));
                }
            }
            else
            {
                await _manager.DisableAsync(Entry);
            }
        }
        finally
        {
            IsBusy = false;
            SyncFromEntry();
        }

        if (enabled)
        {
            await _installFlow.OfferToUseAsync(Entry);
        }
    }

    /// <summary>
    /// Refresh the display when plug-in entries change.
    /// </summary>
    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SyncFromEntry();
        // Plug-ins that are not loaded during refresh may have their lists changed (for example, files are manually replaced), and the images will be reloaded accordingly.
        if (e.PropertyName == nameof(PluginEntry.Manifest))
        {
            _ = LoadArtworkAsync();
        }
    }

    /// <summary>
    /// Refresh switch and all display properties by plugin status.
    /// </summary>
    private void SyncFromEntry()
    {
        _syncing = true;
        try
        {
            IsEnabled = Entry.State is PluginState.Enabled or PluginState.Disabling;
        }
        finally
        {
            _syncing = false;
        }

        RefreshUsage();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(IsProblem));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(PluggableIds));
        OnPropertyChanged(nameof(IsLanguageOnly));
        OnPropertyChanged(nameof(ImplementationsText));
        OnPropertyChanged(nameof(HasHomepage));
        OnPropertyChanged(nameof(HasSettings));
    }

    /// <summary>
    /// Take the display name according to the pluggability identification.
    /// </summary>
    private string GetPluggableName(string pluggableId)
        => _registry.All.FirstOrDefault(d => d.Id == pluggableId)?.DisplayName ?? pluggableId;

    /// <summary>
    /// Only http, https homepages are accepted.
    /// </summary>
    private bool TryGetHomepage(out Uri uri)
    {
        if (Uri.TryCreate(Entry.Manifest.Homepage, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }
}
