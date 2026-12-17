using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Plug-in page: "Installed" and "Store" tabs, as well as the plug-in details page shared by both.
/// The function selection is no longer listed separately, but is placed on the plug-in details page. Only the capabilities provided by the plug-in are listed.
/// See Section 2 of Docs/design/plugin-store.md for the design and Section 13 of Docs/design/plugin-system.md for the plugin host.
/// </summary>
public sealed partial class PluginsPageViewModel : ViewModel
{
    /// <summary>
    /// The serial number of the "Installed" tag.
    /// </summary>
    private const int InstalledTabIndex = 0;

    /// <summary>
    /// The serial number of the "Store" tag.
    /// </summary>
    private const int StoreTabIndex = 1;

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
    /// Plug-in configuration: Whether the permission prompt is turned off.
    /// </summary>
    private readonly PluginConfig _config;

    /// <summary>
    /// Remote picture service.
    /// </summary>
    private readonly IRemoteImageService _images;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger<PluginsPageViewModel> _logger;

    /// <summary>
    /// The plug-in settings pop-up window is available for each plug-in item.
    /// </summary>
    private readonly IPluginSettingsDialogs _settingsDialogs;

    /// <summary>
    /// Installation process.
    /// </summary>
    private readonly PluginInstallFlow _installFlow;

    /// <summary>
    /// Reuse plug-in items by plug-in items to avoid duplicating changes in subscription items.
    /// </summary>
    private readonly Dictionary<PluginEntry, InstalledPluginItemViewModel> _items = [];

    /// <summary>
    /// Whether you have already entered the plug-in page, when entering for the first time, press whether there is a plug-in to select the default label.
    /// </summary>
    private bool _visited;

    /// <summary>
    /// Whether there are no plugins.
    /// </summary>
    [ObservableProperty]
    private bool _hasNoPlugins;

    /// <summary>
    /// Whether it is installing or uninstalling from a file.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Selected tags: 0 for installed, 1 for store.
    /// </summary>
    [ObservableProperty]
    private int _selectedTabIndex;

    /// <summary>
    /// The details page that is opened, or null if there is none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailOpen))]
    private PluginDetailViewModel? _detail;

    /// <summary>
    /// There is an updated number of installed plugins.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdates), nameof(UpdateSummaryText))]
    private int _updateCount;

    /// <summary>
    /// Create a plug-in page ViewModel.
    /// </summary>
    public PluginsPageViewModel(PluginManager manager, PluggableRegistry registry, PluginStoreService store, AllConfig config,
        IPluginSettingsDialogs settingsDialogs, IPluginStoreSourcesDialog sourcesDialog, IRemoteImageService images,
        ILogger<PluginsPageViewModel> logger)
    {
        _manager = manager;
        _registry = registry;
        _store = store;
        _config = config.PluginConfig;
        _settingsDialogs = settingsDialogs;
        _images = images;
        _logger = logger;
        _installFlow = new PluginInstallFlow(manager, registry, store, logger);

        // There is a selection control for each pluggable capability, and you can subscribe to changes in the registry by yourself; the details page can be accessed according to the capabilities provided by the plug-in.
        Pluggables = new ObservableCollection<PluggableItemViewModel>(
            registry.All.Select(descriptor => new PluggableItemViewModel(registry, descriptor)));
        Store = new PluginStoreViewModel(store, manager, _installFlow, images, sourcesDialog);
        Store.ItemsChanged += (_, _) => LinkStoreItems();

        // Refresh "for..." when adding, subtracting or selecting changes; events may come from any thread. The plug-in page is a singleton, and the subscription ends with the process
        _registry.Changed += (_, _) => _ = Application.Current?.Dispatcher.InvokeAsync(RefreshUsage);
        _manager.Plugins.CollectionChanged += (_, _) => RebuildPlugins();
        RebuildPlugins();
    }

    /// <summary>
    /// The selection control for each pluggable capability, the "function" on the details page is taken from it according to the capabilities provided by the plug-in.
    /// </summary>
    public ObservableCollection<PluggableItemViewModel> Pluggables { get; }

    /// <summary>
    /// Installed plugins.
    /// </summary>
    public ObservableCollection<InstalledPluginItemViewModel> Plugins { get; } = [];

    /// <summary>
    /// "Store" tab.
    /// </summary>
    public PluginStoreViewModel Store { get; }

    /// <summary>
    /// Whether it is possible to install, uninstall plugins, and use the store (only the master instance can).
    /// </summary>
    public bool CanManagePackages => _manager.CanManagePackages;

    /// <summary>
    /// Whether the details page is opened.
    /// </summary>
    public bool IsDetailOpen => Detail is not null;

    /// <summary>
    /// Whether to display the permission prompt bar.
    /// </summary>
    public bool ShowPermissionTip
    {
        get => !_config.PermissionTipDismissed;
        set
        {
            _config.PermissionTipDismissed = !value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Are there any installed plug-ins that can be updated?
    /// </summary>
    public bool HasUpdates => UpdateCount > 0;

    /// <summary>
    /// A description of the quantity that can be updated.
    /// </summary>
    public string UpdateSummaryText => F("{0} plugins can be updated", UpdateCount);

    /// <summary>
    /// Rescan the plugin directory when entering the plugin page and check the store in the background (requested more than 1 hour ago). When entering for the first time, the store will be opened without plug-ins.
    /// </summary>
    public override void OnNavigatedTo()
    {
        Refresh();
        if (!_visited)
        {
            _visited = true;
            SelectedTabIndex = HasNoPlugins && CanManagePackages ? StoreTabIndex : InstalledTabIndex;
        }

        if (CanManagePackages)
        {
            _ = _store.RefreshAsync(force: false);
        }
    }

    /// <summary>
    /// Rescan the plugin directory and refresh feature selections.
    /// </summary>
    [RelayCommand]
    private void Refresh()
    {
        _manager.Refresh();
        foreach (var pluggable in Pluggables)
        {
            pluggable.Refresh();
        }

        RefreshUsage();
    }

    /// <summary>
    /// Re-pull the store index to check for updates to installed plugins.
    /// </summary>
    [RelayCommand]
    private Task CheckUpdatesAsync() => _store.RefreshAsync(force: true);

    /// <summary>
    /// Open the plugin directory and create it if it does not exist.
    /// </summary>
    [RelayCommand]
    private void OpenPluginsDirectory()
    {
        try
        {
            Directory.CreateDirectory(_manager.PluginsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_manager.PluginsDirectory}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open plugin directory: {0}", e.Message), T("plug-in"));
        }
    }

    /// <summary>
    /// Install plugins from local zip or nupkg.
    /// </summary>
    [RelayCommand]
    private async Task InstallFromFileAsync()
    {
        IsBusy = true;
        try
        {
            if (await _installFlow.InstallFromFileAsync())
            {
                SelectedTabIndex = InstalledTabIndex;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Open the plug-in details: the parameter is the installed plug-in or the store plug-in, and the information on both sides is combined and displayed.
    /// </summary>
    [RelayCommand]
    private void OpenDetail(object? parameter)
    {
        var id = parameter switch
        {
            InstalledPluginItemViewModel installed => installed.Id,
            StorePluginItemViewModel storeItem => storeItem.Id,
            _ => null,
        };
        if (id is null)
        {
            return;
        }

        Detail?.Detach();
        Detail = new PluginDetailViewModel(FindInstalled(id), Store.Find(id), _store, _images,
            pluggableId => Pluggables.FirstOrDefault(p => p.Descriptor.Id == pluggableId));
        _ = Detail.LoadAsync();
    }

    /// <summary>
    /// Close details and return to the list.
    /// </summary>
    [RelayCommand]
    private void CloseDetail()
    {
        Detail?.Detach();
        Detail = null;
    }

    /// <summary>
    /// Uninstall plug-ins: Deactivate and delete them after confirmation. The loaded plug-ins will delete their files at next startup. Plug-in data is retained.
    /// </summary>
    private async Task UninstallAsync(InstalledPluginItemViewModel item)
    {
        var dataDirectory = Global.Absolute(Path.Combine("User", "PluginData", item.Id));
        if (await ThemedMessageBox.QuestionAsync(
                F("Are you sure you want to uninstall the plug-in '{0}'? The data of the \n\n plug-in is retained in {1} and will be restored after reinstallation.", item.Name, dataDirectory),
                T("Uninstall plugin")) != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (await _manager.UninstallAsync(item.Entry))
            {
                await ThemedMessageBox.InformationAsync(T("The plugin has been deactivated and the file will be deleted the next time BetterGI is launched."), T("Uninstall plugin"));
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Uninstalling plugin {Id} failed", item.Id);
            await ThemedMessageBox.ErrorAsync(F("Failed to uninstall plugin: {0}", e.Message), T("Uninstall plugin"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Synchronize plug-in items according to the plug-in host's list: reuse existing items, and stop tracking of removed items. Then associate the store entries, refresh the store card status and details page.
    /// </summary>
    private void RebuildPlugins()
    {
        foreach (var removed in _items.Keys.Except(_manager.Plugins).ToList())
        {
            _items[removed].PropertyChanged -= OnPluginItemPropertyChanged;
            _items[removed].Detach();
            _items.Remove(removed);
        }

        Plugins.Clear();
        foreach (var entry in _manager.Plugins)
        {
            if (!_items.TryGetValue(entry, out var item))
            {
                item = new InstalledPluginItemViewModel(entry, _manager, _registry, _installFlow, _settingsDialogs, _images,
                    UninstallAsync);
                item.PropertyChanged += OnPluginItemPropertyChanged;
                _items[entry] = item;
            }

            Plugins.Add(item);
        }

        HasNoPlugins = Plugins.Count == 0;
        LinkStoreItems();
    }

    /// <summary>
    /// Associate each installed plugin with the same plugin in the current store feed (for updates and covers), refreshing the store card status, updateable quantity, and details page.
    /// </summary>
    private void LinkStoreItems()
    {
        foreach (var item in Plugins)
        {
            item.StoreItem = Store.Find(item.Id);
        }

        Store.RefreshStates();
        UpdateCount = Plugins.Count(p => p.HasUpdate);
        if (Detail is { } detail)
        {
            detail.Installed = FindInstalled(detail.Id);
            detail.StoreItem = Store.Find(detail.Id);
            // The plug-in has been uninstalled and is not in the current store feed. There is no content to display in the details.
            if (detail.Installed is null && detail.StoreItem is null)
            {
                CloseDetail();
            }
        }
    }

    /// <summary>
    /// When the status, version or update status of an installed plug-in changes, the store card status and updateable quantity are refreshed.
    /// </summary>
    private void OnPluginItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstalledPluginItemViewModel.StatusText) or nameof(InstalledPluginItemViewModel.VersionText))
        {
            Store.Find(((InstalledPluginItemViewModel)sender!).Id)?.Refresh();
        }

        if (e.PropertyName is nameof(InstalledPluginItemViewModel.HasUpdate))
        {
            UpdateCount = Plugins.Count(p => p.HasUpdate);
        }
    }

    /// <summary>
    /// Refreshes whether each installed plugin is in use.
    /// </summary>
    private void RefreshUsage()
    {
        foreach (var item in Plugins)
        {
            item.RefreshUsage();
        }
    }

    /// <summary>
    /// Find installed plug-ins by identification (excluding uninstalled ones).
    /// </summary>
    private InstalledPluginItemViewModel? FindInstalled(string id)
        => Plugins.FirstOrDefault(p => p.Id == id && p.Entry.State != PluginState.Uninstalled);
}
