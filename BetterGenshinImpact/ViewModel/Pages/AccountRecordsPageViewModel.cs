using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.ViewModel.Controls;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Manage account record pages, account selection and inventory services; other pages are temporarily reserved.
/// The UID list comes from accounts with UIDs filled in in the Pulonia account directory. Adding, modifying UIDs, and deleting accounts are all done on the Pulonia account page.
/// </summary>
public partial class AccountRecordsPageViewModel : ViewModel
{
    /// <summary>Account persistence service. </summary>
    private readonly InventoryStore _store;
    /// <summary>Pulonia Account Service: Provides an account directory and the current account of this instance. When importing, create a new account for a UID that is not in the directory. </summary>
    private readonly IPuloniaAccountService _accounts;
    /// <summary>Page navigation, used for "Manage Account" to jump to the account page; it is empty when the test is constructed directly. </summary>
    private readonly INavigationService? _navigation;
    /// <summary>The UI thread where the page is located; events of the account service may come from the background thread. </summary>
    private readonly Dispatcher _dispatcher;
    /// <summary>Whether the page is being displayed; it only responds to changes in the account directory during the display period, and will be re-read next time when it is hidden. </summary>
    private bool _isActive;
    /// <summary>Whether the account directory has been successfully read; the "no account" prompt will not be displayed before reading. </summary>
    private bool _accountsLoaded;
    /// <summary>The UID to be selected in "Open Koga House" on the account page or after the import is completed, will be applied the next time it is loaded; it will be null if there is no request. </summary>
    private string? _requestedUid;
    /// <summary>Inventory sub-page. </summary>
    public AccountRecordsInventoryViewModel Inventory { get; }

    /// <summary>The column width recovery signal shared by all paginations does not affect sorting and inventory content. </summary>
    [ObservableProperty] private int _columnWidthResetVersion;

    /// <summary>Notify each page to restore the initial column width defined in XAML. </summary>
    [RelayCommand]
    private void ResetColumnWidths() => ColumnWidthResetVersion++;

    /// <summary>
    /// After confirming twice, the Kogaya data and settings of all accounts will be reset, and the filtering and display preferences of the page will be synchronized.
    /// The UID list comes from the account directory and is not affected by resets; the selected accounts remain unchanged and show an empty inventory when reread.
    /// </summary>
    [RelayCommand]
    private async Task ResetToDefaults()
    {
        if (await ThemedMessageBox.ShowAsync("All accounts will be cleared of Kogaya inventory, exceptions, events, and snapshots, and the supplementary dictionary, source dictionary, Warning rules, and Kogaya settings will be restored to default values. Account directories are not affected. Continue?",
                "重置为预设值（1/2）", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning) != MessageBoxResult.Yes) return;
        if (await ThemedMessageBox.ShowAsync("Confirm again: This operation affects all accounts, covering all custom dictionaries and Koga House configurations. The original data will be retained in the backup directory at the same level as AccountRecords, but the interface does not provide undo. Are you sure you want to perform the reset?",
                "最终确认（2/2）", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning) != MessageBoxResult.Yes) return;
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _store.ResetToDefaultsAsync());
            IsUidDropDownOpen = false;
            Array.Fill(_searchTexts, "");
            SelectedTabIndex = 0;
            OnPropertyChanged(nameof(SearchText));
            Inventory.SearchText = "";
            Inventory.AllCategoriesSelected = true;
            ResetColumnWidths();
            // First clear the inventory display, Load then re-reads the preferences and completely reads the selected account
            await Inventory.SelectUidAsync(null);
            await Load();
            await ThemedMessageBox.ShowAsync("It has been reset to default values ​​and all accounts' records of Komaga House have been cleared.", "Reset completed", MessageBoxButton.OK);
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Reset failed", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error); }
    }

    /// <summary>Inject public storage, independent inventory paging model and Pulonia account service, and subscribe to account directory changes. </summary>
    /// <param name="store">Komakariya Inventory Storage</param>
    /// <param name="inventory">Inventory sub-page</param>
    /// <param name="accounts">Pulonia Account Services</param>
    /// <param name="navigation">Page navigation; empty when tested directly constructed </param>
    public AccountRecordsPageViewModel(InventoryStore store, AccountRecordsInventoryViewModel inventory, IPuloniaAccountService accounts,
        INavigationService? navigation = null)
    {
        _store = store; Inventory = inventory;
        _accounts = accounts;
        _navigation = navigation;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        // The page view model is a singleton, the subscription has the same lifespan as the application, and there is no need to unsubscribe.
        _accounts.AccountsChanged += OnAccountsChanged;
    }
    /// <summary>Each page retains search terms independently; the inventory has been filtered, and the remaining pages are waiting to be implemented. </summary>
    private readonly string[] _searchTexts = ["", "", ""];

    /// <summary>Accounts with UIDs filled in in the account directory, in the same order as the account list; the selected value is UID. </summary>
    public ObservableCollection<AccountRecordsAccountOption> UidOptions { get; } = [];

    /// <summary>The account directory has been read, but there is no account with UID filled in; at this time, you are prompted to fill in the UID on the account page. </summary>
    public bool HasNoAccounts => _accountsLoaded && UidOptions.Count == 0;

    /// <summary>Current paging index. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentTabTitle))]
    [NotifyPropertyChangedFor(nameof(SearchPlaceholder))]
    [NotifyPropertyChangedFor(nameof(SearchText))]
    private int _selectedTabIndex;

    /// <summary>The currently selected UID; leave blank if there is no account yet. </summary>
    [ObservableProperty]
    private string? _selectedUid;

    /// <summary>UID The expanded state of the drop-down list, maintained by the standard selection control. </summary>
    [ObservableProperty]
    private bool _isUidDropDownOpen;

    /// <summary>Current page name, used for search box prompts. </summary>
    public string CurrentTabTitle => SelectedTabIndex switch
    {
        1 => "Material requirements",
        2 => "events calendar",
        _ => "Inventory records"
    };

    /// <summary>The search box prompts the current search page. </summary>
    public string SearchPlaceholder => $"Search{CurrentTabTitle}";

    /// <summary>The search term of the current page does not change the input of other pages. </summary>
    public string SearchText
    {
        get => _searchTexts[Math.Clamp(SelectedTabIndex, 0, _searchTexts.Length - 1)];
        set
        {
            if (SetProperty(ref _searchTexts[Math.Clamp(SelectedTabIndex, 0, _searchTexts.Length - 1)], value) && SelectedTabIndex == 0)
                Inventory.SearchText = value;
        }
    }

    /// <summary>The sub-model of account switching ensures that asynchronous results will not be aliased. </summary>
    partial void OnSelectedUidChanged(string? value) => _ = Inventory.SelectUidAsync(value);

    /// <summary>
    /// Note down the UID to be selected so that it can be called by "Open Koga House" on the account page before navigation; it will be applied when the page is loaded. If the UID is not in the account directory, it will be selected by default.
    /// </summary>
    /// <param name="uid">Full UID</param> to be selected
    public void RequestSelectUid(string uid) => _requestedUid = uid;

    /// <summary>When entering the page, synchronize the UID list according to the account directory and select the account, and reuse the current inventory snapshot when the data does not change. </summary>
    [RelayCommand]
    private async Task Load()
    {
        _isActive = true;
        try
        {
            if (Inventory.Uid == null) await Inventory.LoadPreferencesAsync();
            // 1. Read the account directory: only the accounts that have filled in the available UID of Koga House are listed (the UID with the first 0 cannot be used as the data directory), the order is consistent with the account list
            var settings = await _accounts.LoadAccountsAsync();
            var options = settings.Accounts.Where(account => account.Uid is { } uid && InventoryStore.IsValidUid(uid))
                .Select(account => new AccountRecordsAccountOption(account.Id, account.Name, account.Uid!)).ToArray();
            // 2. Note down the selected account before synchronization: the drop-down box may clear the selected value during synchronization, and the same account must still be selected after the account UID is modified.
            var selectedAccountId = UidOptions.FirstOrDefault(option => option.Uid == SelectedUid)?.AccountId;
            var selectedUid = SelectedUid;
            SyncOptions(options);
            _accountsLoaded = true;
            OnPropertyChanged(nameof(HasNoAccounts));
            // 3. Select the requested UID, original account or default account; if there is no change, only check whether the inventory file has been updated.
            var target = await ChooseUidAsync(options, selectedAccountId, selectedUid);
            _requestedUid = null;
            if (SelectedUid != target) SelectedUid = target;
            else await Inventory.ResumeAsync(SelectedUid);
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Read the records of Komakariya", MessageBoxButton.OK); }
    }

    /// <summary>
    /// Update the drop-down box options in place according to the account directory: delete items that are no longer in the directory, insert new items or move existing items in directory order, and rename in place when the name changes.
    /// Do not touch the collection when it has not changed, to avoid inventory reloading caused by clearing the selected value in the drop-down box.
    /// </summary>
    /// <param name="options">Accounts that can be used for Komaharaya in the account directory, the order is consistent with the account list</param>
    private void SyncOptions(IReadOnlyList<AccountRecordsAccountOption> options)
    {
        // 1. Delete old entries for accounts that are no longer in the directory, or whose UID has been changed to another account
        for (var index = UidOptions.Count - 1; index >= 0; index--)
            if (!options.Any(option => option.Uid == UidOptions[index].Uid && option.AccountId == UidOptions[index].AccountId))
                UidOptions.RemoveAt(index);
        // 2. Insert new accounts in directory order, move existing accounts, and synchronize names
        for (var index = 0; index < options.Count; index++)
        {
            var option = options[index];
            var current = UidOptions.Select((item, position) => (item, position))
                .FirstOrDefault(pair => pair.item.Uid == option.Uid && pair.item.AccountId == option.AccountId);
            if (current.item == null)
            {
                UidOptions.Insert(index, option);
                continue;
            }
            if (current.position != index) UidOptions.Move(current.position, index);
            current.item.Name = option.Name;
        }
    }

    /// <summary>
    /// Determine the UID to be selected: the UID requested by the account page → the originally selected account (the new UID will be obtained after the UID is modified) → the original UID → the current account of this instance → the first account.
    /// </summary>
    /// <param name="options">Accounts available for Komaharaya in the account directory</param>
    /// <param name="selectedAccountId">Account ID selected before synchronization</param>
    /// <param name="selectedUid">The UID</param> selected before synchronization
    /// <returns>The UID to be selected; null if no account is available</returns>
    private async Task<string?> ChooseUidAsync(IReadOnlyList<AccountRecordsAccountOption> options, string? selectedAccountId, string? selectedUid)
    {
        if (options.Count == 0) return null;
        if (_requestedUid is { } requested && options.Any(option => option.Uid == requested)) return requested;
        if (options.FirstOrDefault(option => option.AccountId == selectedAccountId) is { } sameAccount) return sameAccount.Uid;
        if (selectedUid != null && options.Any(option => option.Uid == selectedUid)) return selectedUid;
        // When opening for the first time or the selected account is no longer in the directory: the current account of this instance is selected by default. If it does not have a UID, the first account with a UID is selected.
        var currentAccountId = await _accounts.GetCurrentAccountIdAsync(_accounts.CurrentInstanceKey);
        return (options.FirstOrDefault(option => option.AccountId == currentAccountId) ?? options[0]).Uid;
    }

    /// <summary>After the account directory is saved in this process, the UID list will be read again when the page is displayed; when it is hidden, it will be read next time. </summary>
    private void OnAccountsChanged(object? sender, EventArgs e)
        => _dispatcher.InvokeAsync(() =>
        {
            if (_isActive) _ = Load();
        });

    /// <summary>Close the UID drop-down box and jump to the Pulonia account page; adding accounts, modifying UIDs and deleting accounts are all done on the account page. </summary>
    [RelayCommand]
    private void ManageAccounts()
    {
        IsUidDropDownOpen = false;
        _navigation?.Navigate(typeof(PuloniaAccountsPage));
    }

    /// <summary>Retain the development placeholder entrance of the blue button, separate from file import and export. </summary>
    [RelayCommand]
    private void OpenPlaceholder() => new AccountRecordsPlaceholderDialog
    {
        Owner = Application.Current.MainWindow
    }.ShowDialog();

    /// <summary>Import account inventory from the menu; if the target UID is not in the account directory, confirm and create the account first, and then synchronize the UID list and inventory results after closing. </summary>
    [RelayCommand]
    private async Task OpenImport()
    {
        var import = new AccountRecordsImportViewModel(_store, EnsureImportAccountAsync);
        var dialog = new AccountRecordsImportDialog(import)
        {
            Owner = Application.Current.MainWindow
        };
        dialog.ShowDialog();
        await RefreshAfterImportAsync(import.ImportedUid);
        if (import.CompletionSummary != null && !import.HasImportErrors)
        {
            _ = Inventory.ShowImportSummaryAsync(import.CompletionSummary);
        }
    }

    /// <summary>
    /// Before importing, confirm that the target UID is in the account directory: if it is not there, it will ask "Create an account "account tail number xxxx" and import it?", and create a new account after confirmation.
    /// (Add a serial number when the name is repeated, and the server time zone is consistent with the default value for new accounts on the account page). Call outside the manual access control to avoid waiting for the data to be renamed after the account is saved.
    /// </summary>
    /// <param name="uid"> Import target’s full UID </param>
    /// <returns> true when the account already exists or has been created; false when the user cancels </returns>
    internal async Task<bool> EnsureImportAccountAsync(string uid)
    {
        // 1. Directly import the UID if it already exists in the account directory
        var settings = await _accounts.LoadAccountsAsync();
        if (settings.Accounts.Any(account => account.Uid == uid)) return true;
        // 2. Name according to "account tail number xxxx", and then create and save the account directory after confirmation.
        var name = UniqueAccountName("Account last number" + uid[^4..], settings.Accounts.Select(account => account.Name.Trim()));
        if (await ThemedMessageBox.ShowAsync($"UID {uid} is not in the account directory. \n\nCreate account “{name}” and import it?", "Import inventory",
                MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return false;
        settings.Accounts.Add(new PuloniaGenshinAccountProfile
        {
            Name = name, Uid = uid, ServerTimeZone = PuloniaServerTime.GetDefaultServerTimeZone()
        });
        await _accounts.SaveAccountsAsync(settings, new Dictionary<string, (string UserName, string Password)>());
        return true;
    }

    /// <summary>If the name is the same as an existing account, add a serial number at the end, for example, "account tail number 5678 (2)". </summary>
    /// <param name="name">Preferred Name</param>
    /// <param name="existing">Already has an account name</param>
    private static string UniqueAccountName(string name, IEnumerable<string> existing)
    {
        var names = existing.ToHashSet(StringComparer.Ordinal);
        if (!names.Contains(name)) return name;
        for (var index = 2; ; index++)
        {
            var candidate = $"{name}（{index}）";
            if (!names.Contains(candidate)) return candidate;
        }
    }

    /// <summary>The import may be partially successful; regardless of whether there are exceptions, the target account will be read completely, and the snapshots that are still loading before the import will be eliminated. </summary>
    internal async Task RefreshAfterImportAsync(string? importedUid)
    {
        // You may have just created a new account for the target UID when importing, re-read the account directory and select it
        if (importedUid != null) _requestedUid = importedUid;
        await Load();
        if (importedUid == null) return;
        // Assignment of the same UID will not trigger property callbacks, ResumeAsync may also be skipped due to loading, and must be refreshed explicitly.
        await Inventory.SelectUidAsync(SelectedUid);
    }

    /// <summary>Export the current inventory of the selected UID from the title menu; replace the target after completely writing to the temporary file. </summary>
    [RelayCommand]
    private async Task ExportInventory()
    {
        var uid = SelectedUid;
        if (uid == null)
        {
            await ThemedMessageBox.ShowAsync("No account has been selected yet.", "Export inventory", MessageBoxButton.OK);
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export current inventory", Filter = "Kogaya Inventory JSON|*.json", DefaultExt = ".json", AddExtension = true,
            FileName = $"AccountRecords-{uid}-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog() != true) return;
        string? temporary = null;
        try
        {
            var package = await _store.ExportInventoryAsync(uid);
            temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(temporary, package.ToString(Newtonsoft.Json.Formatting.Indented), new UTF8Encoding(false));
            File.Move(temporary, dialog.FileName, true);
            await ThemedMessageBox.ShowAsync("Current inventory has been exported. The file retains the original recording time and source, and does not contain exceptions, snapshots or icons.", "Export completed", MessageBoxButton.OK);
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Export failed", MessageBoxButton.OK); }
        finally { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Clear the inventory records of the selected account; deleting the account and all its records is done on the Pulonia account page. </summary>
    /// <param name="scope">Clear scope; only supports inventory (clear inventory, exceptions, events and inventory snapshots, retain data directory) </param>
    [RelayCommand]
    private async Task ClearAccount(string scope)
    {
        if (scope != "inventory") return;
        var uid = SelectedUid;
        if (uid == null) return;
        var name = UidOptions.FirstOrDefault(option => option.Uid == uid)?.DisplayText ?? uid;
        if (await ThemedMessageBox.ShowAsync($"Are you sure you want to clear the inventory, exceptions, events and inventory snapshots of account '{name}'? This action cannot be undone.", "Clear inventory records",
                MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning) != MessageBoxResult.Yes) return;
        try
        {
            await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _store.ClearAsync(uid, false, false));
            await Load();
        }
        catch (Exception ex) { await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "Failed to clear inventory records", MessageBoxButton.OK); }
    }

    /// <summary>Close the drop-down list when leaving the page and stop responding to account directory changes. </summary>
    [RelayCommand]
    private void CloseUidPopups()
    {
        IsUidDropDownOpen = false;
        _isActive = false;
    }
}
