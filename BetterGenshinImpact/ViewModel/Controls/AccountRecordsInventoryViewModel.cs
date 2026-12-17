using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using BetterGenshinImpact.Core.Config;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using System.Diagnostics;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Filtering, editing, exception handling and saving settings for inventory paging. </summary>
public partial class AccountRecordsInventoryViewModel : ObservableObject
{
    /// <summary> Centrally generate display snapshots, and the refresh process is only responsible for applying the results. </summary>
    private readonly AccountRecordsInventoryRowFactory _rowFactory;
    /// <summary>Only the current account snapshot that has been completely loaded can be directly reused when returning to the page. </summary>
    private bool _hasSnapshot;
    /// <summary>The only inventory write entry. </summary>
    private readonly InventoryStore _store;
    /// <summary>Public name dictionary. </summary>
    private readonly InventoryCatalog _catalog;
    /// <summary>Cross-account icon caching. </summary>
    private readonly InventoryIconCache _icons;
    /// <summary>The latest complete read result. </summary>
    private InventoryWorkspace _workspace = new();
    /// <summary>Asynchronously switch the serial number to prevent the old account result from overwriting the new account. </summary>
    private int _loadVersion;
    /// <summary>Current account. </summary>
    public string? Uid { get; private set; }
    /// <summary>Displays a collection of rows. </summary>
    public AccountRecordsInventoryRows Rows { get; } = [];
    /// <summary>The row where the separator line was last displayed; only the old and new boundaries are modified when updating. </summary>
    private AccountRecordsInventoryRow? _priorBoundary;
    /// <summary>Page sorting and filtering views. </summary>
    public ICollectionView Items { get; }
    /// <summary>If there are no matching rows. </summary>
    public bool IsEmpty => !IsLoading && Items.IsEmpty;
    /// <summary> During large table loading, only the table body is hidden, and account, tab, and other page operations are still available. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    private bool _isLoading;
    /// <summary> Show watermark when loading or no matching rows. </summary>
    public bool ShowPlaceholder => IsLoading || IsEmpty;
    /// <summary>Inventory cache display preference for images shared with subsequent subtables. </summary>
    public bool UseImageCache => _workspace.Settings.UseImageCache;

    /// <summary>Rebuild the row model after switching to release old image references without deleting disk files. </summary>
    [RelayCommand]
    private Task ToggleImageCache() => RunDisplayAsync(async () =>
    {
        await UpdateSettingsAsync(settings => settings.UseImageCache = !settings.UseImageCache);
        OnPropertyChanged(nameof(UseImageCache));
    });
    /// <summary> Placeholder display preference for no icon row. </summary>
    public bool ShowMissingIconRowNumbers => _workspace.Settings.ShowMissingIconRowNumbers;
    /// <summary>The expiration time column actively selected by the user displays preferences. </summary>
    public bool ShowExpirationColumn => _workspace.Settings.ShowExpirationColumn;

    /// <summary>Save the header column selection and do not automatically change it based on whether there is expiration data. </summary>
    [RelayCommand]
    private Task ToggleExpirationColumn() => RunDisplayAsync(async () =>
    {
        await UpdateSettingsAsync(settings => settings.ShowExpirationColumn = !settings.ShowExpirationColumn);
        OnPropertyChanged(nameof(ShowExpirationColumn));
    });

    /// <summary>Save the line number placeholder switch shared across accounts. </summary>
    [RelayCommand]
    private Task ToggleMissingIconRowNumbers() => RunDisplayAsync(async () =>
    {
        await UpdateSettingsAsync(settings => settings.ShowMissingIconRowNumbers = !settings.ShowMissingIconRowNumbers);
        OnPropertyChanged(nameof(ShowMissingIconRowNumbers));
    });
    /// <summary>The total number of items in the current account and the number of items visible after searching and classifying. </summary>
    public string ItemCountText => $"{Rows.Count} items in total, {Items.Cast<AccountRecordsInventoryRow>().Count()} items after filtering";
    /// <summary>Whether an account has been selected. </summary>
    public bool HasUid => Uid != null;
    /// <summary>The source name is displayed by default. </summary>
    public bool PreferReadableSource => _workspace.Settings.PreferReadableSource;
    /// <summary>Snapshot switch status. </summary>
    public bool SnapshotsEnabled => _workspace.Settings.SnapshotsEnabled;
    /// <summary>Bottom event description, import summary or operation error; the prompt area is hidden when the text is empty. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyPropertyChangedFor(nameof(ShowStatusMessage))]
    private string _status = "";
    /// <summary>Whether to display the prompt area and does not control the resident area below. </summary>
    public bool HasStatus => !string.IsNullOrEmpty(Status) || HasNoticeCards;
    /// <summary>The current bottom prompt corresponds to the line. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBatchArchive))]
    [NotifyPropertyChangedFor(nameof(HasCompletedEvents))]
    private AccountRecordsInventoryRow? _noticeRow;
    /// <summary>Fix the account when the prompt is opened. </summary>
    private string? _noticeUid;
    /// <summary>Click on a pinned material; hovering of other status lights will not replace this target. </summary>
    private AccountRecordsInventoryRow? _selectedNoticeRow;

    /// <summary>Only highlight the material rows that actually occupy the bottom prompt. </summary>
    partial void OnNoticeRowChanged(AccountRecordsInventoryRow? oldValue, AccountRecordsInventoryRow? newValue)
    {
        if (oldValue != null) oldValue.IsNoticeActive = false;
        if (newValue != null) newValue.IsNoticeActive = true;
        if (newValue == null) RefreshNoticeCards();
    }
    /// <summary>Open the threshold rule configuration and create a disabled example for the first time; refresh after saving or wait for minutes for the check to take effect. </summary>
    [RelayCommand]
    private async Task EditWarningRules()
    {
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(async () =>
            {
                var path = await _store.GetWarningRulesPathAsync();
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            });
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Open Warning rules", MessageBoxButton.OK); }
    }

    /// <summary>Current search term. </summary>
    [ObservableProperty] private string _searchText = "";
    /// <summary>Categories in the complete dictionary, including categories currently not in stock. </summary>
    public ObservableCollection<AccountRecordsCategoryOption> Categories { get; } = [];
    /// <summary>Only refresh once when batch checking. </summary>
    private bool _updatingCategories;
    /// <summary>Display a blue funnel when not all are selected. </summary>
    public bool HasCategoryFilter => Categories.Any(category => !category.IsSelected);
    /// <summary>All types of switches can be selected or deselected with one click. </summary>
    public bool AllCategoriesSelected
    {
        get => !HasCategoryFilter;
        set
        {
            _updatingCategories = true;
            foreach (var category in Categories) category.IsSelected = value;
            _updatingCategories = false;
            CategoriesChanged();
        }
    }

    /// <summary>Creates a paged view that does not perform disk reads during construction. </summary>
    public AccountRecordsInventoryViewModel(InventoryStore store, InventoryCatalog catalog, InventoryIconCache icons)
    {
        _store = store; _catalog = catalog; _icons = icons;
        _rowFactory = new AccountRecordsInventoryRowFactory(catalog, icons);
        Items = CollectionViewSource.GetDefaultView(Rows);
        if (Items is ListCollectionView list) list.IsLiveSorting = false;
        // Text columns such as name, type, and source share the Chinese sorting rules of the dictionary, and numerical and time columns maintain their original sorting.
        Items.Culture = _catalog.TextSortCulture;
        Items.Filter = value => value is AccountRecordsInventoryRow row &&
            (!HasCategoryFilter || Categories.Any(category => category.Name == row.Category && category.IsSelected)) &&
            (row.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) || row.Category.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        Items.SortDescriptions.Add(new SortDescription("SortValues.Prior", ListSortDirection.Descending));
        Items.SortDescriptions.Add(new SortDescription("SortValues.RecordedAt", ListSortDirection.Descending));
        Items.CollectionChanged += (_, _) => UpdatePriorSeparator();
    }

    /// <summary>After filtering, sorting or reloading, number the two visible partitions respectively and update the top divider. </summary>
    private void UpdatePriorSeparator()
    {
        if (IsLoading) return;
        var visible = Items.Cast<AccountRecordsInventoryRow>().ToArray();
        // Rows with icons are also counted, and the number of ordinary areas is not affected by the number of top areas.
        var pinnedNumber = 0;
        var regularNumber = 0;
        foreach (var row in visible)
            row.DisplayRowNumber = row.Prior ? $"{++pinnedNumber}" : $"{++regularNumber}.";
        var boundary = visible.Any(row => !row.Prior) ? visible.LastOrDefault(row => row.Prior) : null;
        if (ReferenceEquals(_priorBoundary, boundary)) return;
        if (_priorBoundary != null) _priorBoundary.ShowPriorSeparator = false;
        if (boundary != null) boundary.ShowPriorSeparator = true;
        _priorBoundary = boundary;
    }

    /// <summary>Switch the top status of the current UID, and keep the existing sorting and filtering after reloading. </summary>
    [RelayCommand]
    private async Task TogglePrior(AccountRecordsInventoryRow? row)
    {
        if (Uid is not { } uid || row == null) return;
        await RunDisplayAsync(() => _store.SetPriorAsync(uid, row.Name, !row.Prior), AccountRecordsRefreshKind.Prior);
    }

    /// <summary>Update keyword filter immediately. </summary>
    partial void OnSearchTextChanged(string value) => Filter();

    /// Refresh the remaining days and threshold events at <summary> minutes without rebuilding inventory lines or clearing user-fixed prompts. </summary>
    [RelayCommand]
    private async Task RefreshTimeWarnings()
    {
        if (IsLoading) return;
        try
        {
            if (Uid is not { } uid) return;
            await _store.MaintainAsync(uid);
            if (Uid != uid) return;
            await ResumeAsync(uid);
            foreach (var row in Rows) row.RefreshTimeAndStatus();
        }
        catch (Exception ex) { Status = AccountRecordsErrorMessages.Describe(ex); }
    }
    /// <summary>Uniformly update all selection status, funnel color and filter results. </summary>
    private void CategoriesChanged()
    {
        if (_updatingCategories) return;
        OnPropertyChanged(nameof(HasCategoryFilter)); OnPropertyChanged(nameof(AllCategoriesSelected));
        Filter();
    }
    /// <summary>Synchronize the complete dictionary categories; restore all selections when all originally selected categories disappear, and keep all selections if you actively cancel them. </summary>
    private void UpdateCategories(System.Collections.Generic.IEnumerable<string> categories)
    {
        var names = categories.Select(value => string.IsNullOrEmpty(value) ? "Uncategorized" : value).Append("Uncategorized").Distinct().OrderBy(value => value, _catalog.TextComparer).ToArray();
        if (names.SequenceEqual(Categories.Select(item => item.Name))) return;
        var previous = Categories.ToDictionary(item => item.Name, item => item.IsSelected);
        var allSelected = AllCategoriesSelected;
        var lostSelection = previous.Any(item => item.Value) && !names.Any(name => previous.TryGetValue(name, out var selected) && selected);
        _updatingCategories = true;
        try
        {
            Categories.Clear();
            foreach (var name in names)
                Categories.Add(new AccountRecordsCategoryOption(name, CategoriesChanged)
                { IsSelected = allSelected || lostSelection || previous.TryGetValue(name, out var selected) && selected });
        }
        finally { _updatingCategories = false; }
        CategoriesChanged();
    }
    /// <summary>Reset to all types without clearing search terms. </summary>
    [RelayCommand] private void ResetCategories() => AllCategoriesSelected = true;
    /// <summary>Refresh search and category filtering, and notify the empty status and number of visible items. </summary>
    private void Filter() { Items.Refresh(); OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(ShowPlaceholder)); OnPropertyChanged(nameof(ItemCountText)); }

    /// <summary>Restore preferences when entering for the first time, no existing UID is required. </summary>
    public async Task LoadPreferencesAsync()
    {
        _workspace.Settings = await _store.GetSettingsAsync();
        OnPropertyChanged(nameof(ShowExpirationColumn));
        OnPropertyChanged(nameof(UseImageCache));
        OnPropertyChanged(nameof(ShowMissingIconRowNumbers));
        var categories = await Task.Run(() => _catalog.Items.Values.ToArray());
        UpdateCategories(categories);
        OnPropertyChanged(nameof(PreferReadableSource)); OnPropertyChanged(nameof(SnapshotsEnabled));
    }

    /// <summary>Distinguish between concurrent partial refreshes and discard earlier returned snapshots. </summary>
    private int _refreshVersion;

    /// <summary>Unified notification of display attributes and commands affected by snapshot changes. </summary>
    private void NotifyWorkspaceChanged()
    {
        foreach (var property in new[] { nameof(UseImageCache), nameof(ShowExpirationColumn), nameof(ShowMissingIconRowNumbers),
            nameof(PreferReadableSource), nameof(SnapshotsEnabled), nameof(HasCompletedEvents), nameof(ShowBatchArchive),
            nameof(IsEmpty), nameof(ShowPlaceholder), nameof(ItemCountText) })
            OnPropertyChanged(property);
        DeleteIconCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Update existing rows in place; sort keys are updated only when reordering is explicitly requested. </summary>
    private async Task RefreshRowsAsync(AccountRecordsRefreshKind refresh = AccountRecordsRefreshKind.Content)
    {
        var uid = Uid;
        if (uid == null || IsLoading) return;
        var version = _loadVersion;
        var refreshVersion = ++_refreshVersion;
        var workspace = await _store.ReadAsync(uid, includeHistory: false);
        if (Uid != uid || version != _loadVersion || refreshVersion != _refreshVersion || IsLoading) return;
        var next = await _rowFactory.BuildAsync(workspace);
        if (Uid != uid || version != _loadVersion || refreshVersion != _refreshVersion || IsLoading) return;
        var existing = Rows.ToDictionary(row => row.Name, StringComparer.Ordinal);
        var names = next.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        var filterChanged = false;
        _workspace = workspace;
        foreach (var row in next)
        {
            if (existing.TryGetValue(row.Name, out var current))
            {
                filterChanged |= current.Category != row.Category;
                current.ApplySnapshot(row, refresh == AccountRecordsRefreshKind.Icons);
            }
            else Rows.Add(row);
        }
        foreach (var row in existing.Values.Where(row => !names.Contains(row.Name))) Rows.Remove(row);
        if (refresh == AccountRecordsRefreshKind.Prior)
            foreach (var row in Rows) row.SortValues.UpdatePrior(row.Prior);
        UpdateCategories(workspace.Definitions.Values);
        if (filterChanged || refresh == AccountRecordsRefreshKind.Prior) Items.Refresh();
        if (_selectedNoticeRow != null && (!Rows.Contains(_selectedNoticeRow) || !_selectedNoticeRow.HasStatusLight))
            _selectedNoticeRow = null;
        if (NoticeRow != null)
        {
            if (!Rows.Contains(NoticeRow) || !NoticeRow.HasStatusLight) CloseNotice();
            else DisplayNotice(NoticeRow);
        }
        NotifyWorkspaceChanged();
        UpdatePriorSeparator();
    }

    /// <summary>The return page only checks the modification time of the total table; if there is no change, it will be reused directly without maintenance, reading the entire table, or notifying rows to refresh. </summary>
    public async Task ResumeAsync(string? uid)
    {
        if (IsLoading && uid == Uid) return;
        if (uid != Uid || !_hasSnapshot)
        {
            await SelectUidAsync(uid);
            return;
        }
        if (uid == null) return;
        var version = _loadVersion;
        try
        {
            var updatedAt = await _store.GetInventoryUpdatedAtAsync(uid);
            if (Uid == uid && version == _loadVersion && updatedAt != _workspace.UpdatedAt) await RefreshRowsAsync();
        }
        catch (Exception ex)
        {
            if (Uid == uid && version == _loadVersion) Status = $"Inventory check failed: {AccountRecordsErrorMessages.Describe(ex)} Currently holding the last read.";
        }
    }

    /// <summary> Full load when switching UID or active refresh, and discard expired asynchronous read results. </summary>
    public async Task SelectUidAsync(string? uid)
    {
        var changedUid = Uid != uid;
        if (changedUid) { Rows.Clear(); _workspace = new InventoryWorkspace { Settings = _workspace.Settings }; }
        Uid = uid; OnPropertyChanged(nameof(HasUid));
        OnPropertyChanged(nameof(HasCompletedEvents));
        OnPropertyChanged(nameof(ShowBatchArchive));
        var version = ++_loadVersion;
        _hasSnapshot = false;
        IsLoading = uid != null;
        Status = "";
        NoticeRow = null; _noticeUid = null; _selectedNoticeRow = null;
        if (uid == null) { Rows.Clear(); OnPropertyChanged(nameof(ShowPlaceholder)); return; }
        try
        {
            // Let binding, layout and input be completed first, and watermarks appear before disk reading and table creation.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (version != _loadVersion) return;
            await _store.MaintainAsync(uid);
            if (version != _loadVersion) return;
            var workspace = await _store.ReadAsync(uid, includeHistory: false);
            var rows = await _rowFactory.BuildAsync(workspace);
            if (version != _loadVersion) return;
            _workspace = workspace;
            UpdateCategories(workspace.Definitions.Values);
            // The table body is temporarily hidden; time-sharing addition allows input to be processed continuously to avoid occupying the UI thread for a long time.
            Rows.Clear();
            var slice = Stopwatch.StartNew();
            foreach (var row in rows)
            {
                Rows.Add(row);
                if (slice.ElapsedMilliseconds < 4) continue;
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (version != _loadVersion) return;
                slice.Restart();
            }
            _hasSnapshot = true;
            NotifyWorkspaceChanged();
            var errors = Rows.Count(row => row.StateRank == 0);
            Status = errors > 0 ? $"{errors} inventory exceptions are pending, please click on the status light to view." : "";
            if (workspace.WarningRuleError != null) Status = $"Invalid reminder rule: {workspace.WarningRuleError}";
            OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(PreferReadableSource)); OnPropertyChanged(nameof(SnapshotsEnabled));
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
                Status = $"Inventory read failed: {AccountRecordsErrorMessages.Describe(ex)}" + (Rows.Count > 0 ? "Currently retains the last read content." : "");
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
                UpdatePriorSeparator();
                OnPropertyChanged(nameof(ItemCountText));
            }
        }
    }

    /// <summary>The current prompt type has at least two unblocked completion events in the account. </summary>
    public bool HasCompletedEvents => Uid != null && NoticeRow?.CanBatchArchive == true;
    /// <summary>Batch archiving is only displayed in the green prompt and there are at least two archiveable events. </summary>
    public bool ShowBatchArchive => NoticeRow?.StateRank == 3 && HasCompletedEvents;

    /// <summary>Using the right-click item or the bottom prompt as the type, archive the unblocked similar completion events in the current account. </summary>
    [RelayCommand]
    private async Task ArchiveCompletedEvents(AccountRecordsInventoryRow? row)
    {
        row ??= NoticeRow;
        if (Uid is not { } uid || row?.CanBatchArchive != true || row.Event == null || !Rows.Contains(row)) return;
        var kind = row.Event.Kind;
        var ids = InventoryEventPolicy.GetCompletedArchiveCandidates(_workspace.Inventory, kind).Select(item => item.Id).ToArray();
        if (ids.Length < 2) return;
        await RunManualAsync(() => _store.ArchiveCompletedEventsAsync(uid, kind, ids));
    }
    /// <summary>View the dictionary in a read-only window, supplementary dictionaries and source dictionaries can explicitly enable external editing. </summary>
    [RelayCommand]
    private async Task ViewDictionary(string kind)
    {
        var relativePath = kind switch
        {
            "items" => @"Assets\Model\ItemV2\item.csv",
            "user" => @"User\AccountRecords\item-overrides.json",
            "sources" => @"User\AccountRecords\sources.json",
            _ => null
        };
        if (relativePath == null) return;
        var path = Global.Absolute(relativePath);
        var title = kind switch { "items" => "Item Dictionary", "user" => "supplementary dictionary", _ => "source dictionary" };
        new AccountRecordsDictionaryDialog(new AccountRecordsDictionaryViewModel(title, path, kind != "items", _catalog,
            kind == "user", kind == "user" ? _store.RestorePresetCategoriesAsync : null))
        { Owner = Application.Current.MainWindow }.ShowDialog();
        await SelectUidAsync(Uid);
    }
    /// <summary>Manually refresh the current account. </summary>
    [RelayCommand] private Task Refresh() => SelectUidAsync(Uid);

    /// <summary>Show import summary; the current prompt will no longer be overwritten after switching accounts, refreshing or viewing events. </summary>
    public async Task ShowImportSummaryAsync(string summary)
    {
        var version = _loadVersion;
        var previous = Status;
        Status = summary;
        await Task.Delay(TimeSpan.FromSeconds(8));
        if (version == _loadVersion && NoticeRow == null && Status == summary) Status = previous;
    }

    /// <summary>Click the fixed prompt target, and other materials will only be temporarily covered and displayed. </summary>
    [RelayCommand]
    private void ShowStatus(AccountRecordsInventoryRow? row)
    {
        if (row == null || IsLoading || !Rows.Contains(row)) return;
        _selectedNoticeRow = row;
        DisplayNotice(row);
    }

    /// <summary>Hover to display the current material and retain the selected prompt target. </summary>
    [RelayCommand]
    private void PreviewStatus(AccountRecordsInventoryRow? row)
    {
        if (row != null) DisplayNotice(row);
    }

    /// <summary>Restore the clicked material when moving away; retain the last hover prompt if it has not been clicked yet. </summary>
    [RelayCommand]
    private void EndStatusPreview()
    {
        if (_selectedNoticeRow != null) DisplayNotice(_selectedNoticeRow);
    }

    /// <summary>Synchronize bottom text, operation target and line highlighting. </summary>
    private void DisplayNotice(AccountRecordsInventoryRow row)
    {
        if (IsLoading || !Rows.Contains(row)) return;
        NoticeRow = row; _noticeUid = Uid;
        Status = AccountRecordsErrorMessages.ForDisplay(row.Event?.Message ?? row.Error?.Message ?? "");
        RefreshNoticeCards();
    }

    /// <summary>Open the event collection, and the jump itself will not be archived; batch archiving of completed events can be executed in the window. </summary>
    [RelayCommand]
    private async Task OpenEvents(string? scope)
    {
        var uid = scope == "all" ? Uid : _noticeUid ?? Uid;
        if (uid == null) return;
        // The prompt target is fixed before reading to avoid hover changes during asynchronous periods causing other items to be positioned.
        var notice = scope == "all" ? null : NoticeRow;
        await OpenEventRecordsAsync(uid, notice?.Name, notice?.Event?.Id);
    }

    /// <summary>Fix account, item and positioning events before reading to avoid hover changes being skewed to another card. </summary>
    private async Task OpenEventRecordsAsync(string uid, string? name, string? eventId)
    {
        try
        {
            var workspace = await _store.ReadAsync(uid);
            new AccountRecordsEventsDialog(new AccountRecordsEventsViewModel(workspace.Inventory, eventId, async (kind, ids) =>
            {
                await _store.ArchiveCompletedEventsAsync(uid, kind, ids);
                if (Uid == uid) await RefreshRowsAsync();
                return (await _store.ReadAsync(uid)).Inventory;
            }, name))
            { Owner = Application.Current.MainWindow }.ShowDialog();
        }
        catch (Exception ex) { Status = AccountRecordsErrorMessages.Describe(ex); }
    }

    /// <summary>Close only the prompts and highlights; archiving is performed by an independent operation and does not change the event status. </summary>
    [RelayCommand]
    private void CloseNotice()
    {
        Status = ""; NoticeRow = null; _noticeUid = null; _selectedNoticeRow = null;
    }

    /// <summary>Manual writing is subject to unified execution entrance check; display refresh does not continue to hold the manual operation lock. </summary>
    private Task RunManualAsync(Func<Task> action, AccountRecordsRefreshKind refresh = AccountRecordsRefreshKind.Content) =>
        RunDisplayAsync(() => AccountRecordsInteractionGate.Instance.ExecuteManualAsync(action), refresh);

    /// <summary>Performs a display operation and refreshes rows, without implying manual write permission or reordering. </summary>
    private async Task RunDisplayAsync(Func<Task> action, AccountRecordsRefreshKind refresh = AccountRecordsRefreshKind.Content)
    {
        var uid = Uid;
        var version = _loadVersion;
        try
        {
            await action();
            // Public preferences can still be saved when the account has not been loaded successfully, but accounts that failed to be read will not be repeated.
            if (Uid == uid && version == _loadVersion && _hasSnapshot) await RefreshRowsAsync(refresh);
            OnPropertyChanged(nameof(PreferReadableSource)); OnPropertyChanged(nameof(SnapshotsEnabled));
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Komagaya Records", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error); }
    }

    /// <summary>Open quantity editing; included names and built-in non-empty categories are read-only, and user-supplied categories are allowed to be revised. </summary>
    [RelayCommand] private async Task Edit(AccountRecordsInventoryRow? row)
    {
        if (Uid == null || row == null) return;
        var uid = Uid;
        var editor = new AccountRecordsInventoryEditViewModel(_store, _catalog, uid, row, _workspace.Definitions);
        var dialog = new AccountRecordsInventoryEditDialog(editor) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true && Uid == uid) await RefreshRowsAsync();
    }

    /// <summary>When there is no reported data, it can also be added explicitly by the user and no demonstration data will be created. </summary>
    [RelayCommand] private async Task Add()
    {
        if (Uid == null) return;
        var uid = Uid;
        var editor = new AccountRecordsInventoryEditViewModel(_store, _catalog, uid, null, _workspace.Definitions);
        var dialog = new AccountRecordsInventoryEditDialog(editor) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true && Uid == uid) await RefreshRowsAsync();
    }

    /// <summary> Displays the last report from each source and is not interpreted as the acquisition history. </summary>
    [RelayCommand]
    private void ShowRecent(AccountRecordsInventoryRow? row)
    {
        if (row == null) return;
        new AccountRecordsItemDetailsDialog(new AccountRecordsItemDetailsViewModel(row, _workspace.Sources, PreferReadableSource))
        { Owner = Application.Current.MainWindow }.ShowDialog();
    }
    /// <summary>Delete a single item and its snapshot copy to prevent it from reappearing during future recovery. </summary>
    [RelayCommand] private async Task Delete(AccountRecordsInventoryRow? row)
    {
        if (Uid == null || row == null) return;
        var uid = Uid;
        if (await ThemedMessageBox.ShowAsync($"Delete records in inventory, exceptions and snapshots for '{row.Name}'?", "Delete inventory record", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunManualAsync(() => _store.DeleteItemAsync(uid, row.Name));
    }

    /// <summary>Read the latest public settings before modification to avoid loading failure or old page snapshots overwriting other settings and retention limits. </summary>
    private async Task UpdateSettingsAsync(Action<AccountRecordsSettings> update)
    {
        _workspace.Settings = await _store.UpdateSettingsAsync(update);
    }

    /// <summary>Save the source display preference shared by all modules. Currently, only the inventory page consumes this setting. </summary>
    [RelayCommand] private Task ToggleSourceNames() => RunDisplayAsync(async () =>
    {
        await UpdateSettingsAsync(settings => settings.PreferReadableSource = !settings.PreferReadableSource);
    });

    /// <summary>Switch date snapshot and do not delete existing snapshots. </summary>
    [RelayCommand] private Task ToggleSnapshots() => RunManualAsync(async () =>
    {
        await UpdateSettingsAsync(settings => settings.SnapshotsEnabled = !settings.SnapshotsEnabled);
    });

    /// <summary> Edit the number of saves with a clear upper limit. </summary>
    [RelayCommand] private async Task SetRetention(string kind)
    {
        var snapshots = kind == "snapshots";
        var events = kind == "events";
        int previous;
        try { previous = InventoryStore.GetRetentionLimit(await _store.GetSettingsAsync(), kind); }
        catch (Exception ex)
        {
            await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Read saved settings", MessageBoxButton.OK);
            return;
        }
        var prompt = events ? "How many events are retained per UID? (1000~50000, default 5000) If the limit is exceeded, the oldest ended records will be cleared; unresolved events will be retained, and the actual number may exceed the upper limit."
            : snapshots ? "Keep the most recent recorded dates? (1～30)" : "How many recent sources are retained for each item? (1~10, including current record)";
        var value = PromptDialog.Prompt(prompt, "Save settings", previous.ToString(CultureInfo.InvariantCulture));
        if (string.IsNullOrEmpty(value)) return;
        if (!int.TryParse(value, out var count) || count < (events ? 1000 : 1) || count > (events ? 50000 : snapshots ? 30 : 10))
        { await ThemedMessageBox.ShowAsync($"The reserved quantity must be{(events ? "1000～50000" : snapshots ? "1～30" : "1～10")}Integer in range, setting has not been saved.", "Save settings", MessageBoxButton.OK); return; }
        if (count < previous)
        {
            var records = events ? "Event ended" : snapshots ? "date snapshot" : "Provenance record for each item";
            if (await ThemedMessageBox.ShowAsync(
                    $"Will{records}Keep quantity from{previous}Turn down to{count}，会立即清理所有 UID 中超出上限的旧记录。\n调大数量不会恢复已清理的记录。请先备份运行目录下的 User/AccountRecords 文件夹，再继续操作。\n\n是否继续？",
                    "Reduce the number of reservations", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning) != MessageBoxResult.Yes)
                return;
        }
        await RunManualAsync(async () =>
        {
            _workspace.Settings = await _store.SetRetentionAsync(kind, count, previous);
        });
    }

    /// <summary>Clean up public derived images without affecting the inventory of any UIDs. </summary>
    [RelayCommand] private async Task ClearIconCache()
    {
        if (await ThemedMessageBox.ShowAsync("Clean up item icons shared by all UIDs? After deletion, you need to collect it again or upload it manually. The automatic reconstruction of the icon is not currently enabled. Inventory and event logging are unaffected.",
            "Clean all image caches", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunManualAsync(() => Task.Run(_icons.Clear), AccountRecordsRefreshKind.Icons);
    }

    /// <summary>Delete the entry based on the actual cache file; turning off the image display or the cache is damaged does not affect the cleanup. </summary>
    private bool CanDeleteIcon(AccountRecordsInventoryRow? row) => row != null && _icons.Exists(row.Name);

    /// <summary>Delete individual item icons; cache is shared across UIDs and inventory records are not deleted. </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteIcon))]
    private async Task DeleteIcon(AccountRecordsInventoryRow? row)
    {
        if (row == null || !CanDeleteIcon(row)) return;
        if (await ThemedMessageBox.ShowAsync($"Clear the icon cache of “{row.Name}”? This icon is shared by all UIDs. After deletion, it needs to be collected again or uploaded manually. Automatic reconstruction of the icon is not currently enabled. Inventory records are not affected.",
            "Clear item icon cache", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunManualAsync(() => Task.Run(() => _icons.Delete(row.Name)), AccountRecordsRefreshKind.Icons);
    }

    /// <summary>Select local images to replace the shared cache; subsequent collections can be regenerated. </summary>
    [RelayCommand]
    private async Task UploadIcon(AccountRecordsInventoryRow? row)
    {
        if (row == null) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select item icon (up to 4 MiB)", Filter = "Picture|*.png;*.jpg;*.jpeg;*.webp;*.bmp", CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;
        await RunManualAsync(() => Task.Run(() =>
        {
            using var stream = File.OpenRead(dialog.FileName);
            if (stream.Length is <= 0 or > 4 * 1024 * 1024) throw new InvalidDataException("The selected image is empty or larger than 4 MiB and was not saved.");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            _icons.Store(row.Name, bytes);
        }), AccountRecordsRefreshKind.Icons);
    }
}
