using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Service.Interface;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// "Store" tab on the plug-in page: store source selection, search, category filtering, loading and offline status, and store card list. See Docs/design/plugin-store.md section 2.1.
/// </summary>
public sealed partial class PluginStoreViewModel : ObservableObject
{
    /// <summary>
    /// Plugin store.
    /// </summary>
    private readonly PluginStoreService _store;

    /// <summary>
    /// Plug-in host.
    /// </summary>
    private readonly PluginManager _manager;

    /// <summary>
    /// Installation process.
    /// </summary>
    private readonly PluginInstallFlow _installFlow;

    /// <summary>
    /// Remote picture service.
    /// </summary>
    private readonly IRemoteImageService _images;

    /// <summary>
    /// Store source management dialog.
    /// </summary>
    private readonly IPluginStoreSourcesDialog _sourcesDialog;

    /// <summary>
    /// All plug-in cards in the current index are indexed by identification; they are reused when refreshing the same source, and ongoing downloads are retained.
    /// </summary>
    private Dictionary<string, StorePluginItemViewModel> _items = new(StringComparer.Ordinal);

    /// <summary>
    /// Search text.
    /// </summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>
    /// Selected category.
    /// </summary>
    [ObservableProperty]
    private StoreCategoryFilter? _selectedCategory;

    /// <summary>
    /// Whether a card is being downloaded or installed; the store source cannot be switched during this period.
    /// </summary>
    [ObservableProperty]
    private bool _isAnyBusy;

    /// <summary>
    /// Create store labels.
    /// </summary>
    internal PluginStoreViewModel(PluginStoreService store, PluginManager manager, PluginInstallFlow installFlow,
        IRemoteImageService images, IPluginStoreSourcesDialog sourcesDialog)
    {
        _store = store;
        _manager = manager;
        _installFlow = installFlow;
        _images = images;
        _sourcesDialog = sourcesDialog;
        _store.PropertyChanged += OnStorePropertyChanged;
        _store.IndexChanged += (_, _) => Rebuild();
        Rebuild();
    }

    /// <summary>
    /// Card collection changes (switching source, refreshing completed). The plug-in page reassociates the installed plug-in accordingly.
    /// </summary>
    public event EventHandler? ItemsChanged;

    /// <summary>
    /// All store sources.
    /// </summary>
    public ObservableCollection<PluginStoreSource> Sources => _store.Sources;

    /// <summary>
    /// Current store source; switches and pulls index after selection.
    /// </summary>
    public PluginStoreSource SelectedSource
    {
        get => _store.CurrentSource;
        set
        {
            if (value is not null && !IsAnyBusy)
            {
                _store.SelectSource(value);
            }

            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Classification filter items, the first item is "All".
    /// </summary>
    public ObservableCollection<StoreCategoryFilter> Categories { get; } = [];

    /// <summary>
    /// Cards displayed after filtering.
    /// </summary>
    public ObservableCollection<StorePluginItemViewModel> Items { get; } = [];

    /// <summary>
    /// Whether the index is being pulled.
    /// </summary>
    public bool IsLoading => _store.IsLoading;

    /// <summary>
    /// Whether to display the progress ring of the first load: it is pulling and there is no content yet.
    /// </summary>
    public bool ShowInitialLoading => _store.IsLoading && _store.Index is null;

    /// <summary>
    /// Whether to display error: pull failed.
    /// </summary>
    public bool HasError => !string.IsNullOrEmpty(_store.Error) && !_store.IsLoading;

    /// <summary>
    /// Error description; if there is offline data, it means offline data is being displayed.
    /// </summary>
    public string ErrorText => _store.Index is null
        ? _store.Error ?? string.Empty
        : F("{0}\nThe data currently displayed is the data obtained last time.", _store.Error);

    /// <summary>
    /// If the current source is a third-party source, an audit prompt will be displayed.
    /// </summary>
    public bool IsThirdParty => _store.IsThirdParty;

    /// <summary>
    /// The update time in the upper right corner, such as "Updated on 12-04 10:20" and "Offline data, updated on...".
    /// </summary>
    public string StatusText => _store.LastUpdated is not { } time
        ? string.Empty
        : _store.IsOffline
            ? F("Offline data, updated on {0:MM-dd HH:mm}", time.LocalDateTime)
            : F("Updated on {0:MM-dd HH:mm}", time.LocalDateTime);

    /// <summary>
    /// Whether to display "No matching plug-in": There is an index but it is empty after filtering.
    /// </summary>
    public bool IsEmpty => _store.Index is not null && Items.Count == 0;

    /// <summary>
    /// Is it possible to switch store sources: There are no downloads in progress.
    /// </summary>
    public bool CanSwitchSource => !IsAnyBusy;

    /// <summary>
    /// Finds cards in the current index by ID.
    /// </summary>
    public StorePluginItemViewModel? Find(string pluginId) => _items.GetValueOrDefault(pluginId);

    /// <summary>
    /// Refresh the status of all cards by installed plugin.
    /// </summary>
    public void RefreshStates()
    {
        foreach (var item in _items.Values)
        {
            item.Refresh();
        }
    }

    /// <summary>
    /// Re-fetch the index of the current source.
    /// </summary>
    [RelayCommand]
    private Task RefreshAsync() => _store.RefreshAsync(force: true);

    /// <summary>
    /// Opens the Store Source Management dialog box.
    /// </summary>
    [RelayCommand]
    private void ManageSources()
    {
        _sourcesDialog.Show(new PluginStoreSourcesViewModel(_store, () => IsAnyBusy));
        OnPropertyChanged(nameof(SelectedSource));
    }

    /// <summary>
    /// Re-filter when search text changes.
    /// </summary>
    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// Re-filter when classification changes.
    /// </summary>
    partial void OnSelectedCategoryChanged(StoreCategoryFilter? value) => ApplyFilter();

    /// <summary>
    /// Whether notification source selection is available when there is a download in progress changes.
    /// </summary>
    partial void OnIsAnyBusyChanged(bool value) => OnPropertyChanged(nameof(CanSwitchSource));

    /// <summary>
    /// Rebuild cards and categories according to the current index; cards with the same identification are reused.
    /// </summary>
    private void Rebuild()
    {
        // 1. Card
        var index = _store.Index;
        var items = new Dictionary<string, StorePluginItemViewModel>(StringComparer.Ordinal);
        foreach (var plugin in index?.Plugins ?? [])
        {
            if (_items.TryGetValue(plugin.Id, out var item))
            {
                item.Update(plugin, _store.CurrentSource);
            }
            else
            {
                item = new StorePluginItemViewModel(plugin, _store.CurrentSource, _manager, _installFlow, _images);
                item.PropertyChanged += OnItemPropertyChanged;
            }

            items[plugin.Id] = item;
        }

        // Keep tracking for cards in download that are not in the new index until complete; stop tracking for the rest
        foreach (var (id, old) in _items)
        {
            if (!items.ContainsKey(id) && !old.IsBusy)
            {
                old.PropertyChanged -= OnItemPropertyChanged;
            }
        }

        _items = items;

        // 2. Category: Keep the originally selected category
        var selectedId = SelectedCategory?.Id;
        Categories.Clear();
        Categories.Add(new StoreCategoryFilter(string.Empty, T("all")));
        foreach (var category in index?.Categories ?? [])
        {
            if ((index?.Plugins ?? []).Any(p => p.Categories.Contains(category.Id)))
            {
                Categories.Add(new StoreCategoryFilter(category.Id, category.Name));
            }
        }

        SelectedCategory = Categories.FirstOrDefault(c => c.Id == selectedId) ?? Categories[0];
        ApplyFilter();
        UpdateBusy();
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Filter cards by search text and category, maintaining order in the index.
    /// </summary>
    private void ApplyFilter()
    {
        var keyword = SearchText.Trim();
        var category = SelectedCategory?.Id;
        Items.Clear();
        foreach (var item in _items.Values)
        {
            var plugin = item.Plugin;
            if (!string.IsNullOrEmpty(category) && !plugin.Categories.Contains(category))
            {
                continue;
            }

            if (keyword.Length > 0
                && !plugin.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase)
                && !plugin.Summary.Contains(keyword, StringComparison.CurrentCultureIgnoreCase)
                && !plugin.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                && !plugin.Authors.Any(a => a.Contains(keyword, StringComparison.CurrentCultureIgnoreCase)))
            {
                continue;
            }

            Items.Add(item);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// Updated <see cref="IsAnyBusy"/> when the card’s progress status changes.
    /// </summary>
    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StorePluginItemViewModel.IsBusy))
        {
            UpdateBusy();
            // Stop tracking after completion of cards not in current index
            if (sender is StorePluginItemViewModel { IsBusy: false } item && !_items.ContainsValue(item))
            {
                item.PropertyChanged -= OnItemPropertyChanged;
            }
        }
    }

    /// <summary>
    /// Recalculate if there are downloads in progress.
    /// </summary>
    private void UpdateBusy() => IsAnyBusy = _items.Values.Any(i => i.IsBusy);

    /// <summary>
    /// Notifies the properties that depend on it when the store state changes.
    /// </summary>
    private void OnStorePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(ShowInitialLoading));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(IsThirdParty));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsEmpty));
    }
}

/// <summary>
/// Store category filters.
/// </summary>
/// <param name="Id">Category identifier, "all" is an empty string. </param>
/// <param name="Name">Display name. </param>
public sealed record StoreCategoryFilter(string Id, string Name);
