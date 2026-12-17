using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Account page: The top is the current account of this instance (modifications are saved immediately), the left is the account list, and the right is the details of the selected account (overview, login information, route CD, leader's reward, and Koga House).
/// The profile and login information are drafts, and "Save" saves the entire directory (with draft credentials, checking revisions) at once; it is saved immediately after deleting the account and confirming it.
/// Route CD and leader reward are the account progress of the selected account and do not belong to the draft, see PuloniaAccountsPageViewModel.Progress.cs;
/// For game operations such as reading UID, collecting pictures and testing switching, see PuloniaAccountsPageViewModel.Game.cs;
/// The "Koheya" tab jumps to the Koheya page, see PuloniaAccountsPageViewModel.AccountRecords.cs.
/// </summary>
public partial class PuloniaAccountsPageViewModel : ViewModel
{
    /// <summary>Header description when there is only one account, the text is designed according to Section 9.3. </summary>
    private const string SingleAccountHeader = "No settings are required when there is only one account. If there are multiple accounts, add the account here and select the account currently running for each instance in the title bar.";

    /// <summary>Header description when you have multiple accounts. </summary>
    private const string MultipleAccountsHeader = "Fill in the UID for each account, and select the account under which each instance is currently running in the title bar or at the top of this page; fill in the login information when you need BetterGI to automatically switch.";

    /// <summary>Account directory, instance current account and deletion check application services. </summary>
    private readonly IPuloniaAccountService _accounts;

    /// <summary>Storage entrance for account pictures (create a new file when importing pictures). </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>The UI thread where the page is located; events of the account service may come from the background thread. </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>The directory revision last read or saved, against which conflicts are checked when saving. </summary>
    private long _revision;

    /// <summary>The last account sequence read or saved, used to determine whether the sequence has been adjusted. </summary>
    private IReadOnlyList<string> _savedOrder = [];

    /// <summary>Whether the account directory has been successfully read. </summary>
    private bool _loaded;

    /// <summary>Whether the page is visible; only respond to account change events when it is visible. </summary>
    private bool _isActive;

    /// <summary>Current account ID of this instance; null if "undetermined". </summary>
    private string? _currentAccountId;

    /// <summary>The credential or associated data warning when the last save was successful; null if there is no warning, and the instructions after deleting the account will be supplemented accordingly. </summary>
    private string? _lastSaveWarning;

    /// <summary>Account directory draft, the order is the interface display order. </summary>
    public ObservableCollection<PuloniaAccountItemViewModel> Accounts { get; } = [];

    /// <summary>The option of "Current Account of this Instance" at the top: saved account. </summary>
    public ObservableCollection<PuloniaAccountChoiceViewModel> CurrentAccountOptions { get; } = [];

    /// <summary>The account currently being viewed and edited. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestSwitchHint))]
    private PuloniaAccountItemViewModel? _selectedAccount;

    /// <summary>Details on the right side of the current page: 0 is the overview, 1 is the login information, 2 is the route CD, 3 is the leader to receive the prize, and 4 is the Komaga House. </summary>
    [ObservableProperty] private int _selectedDetailTabIndex;

    /// <summary>Result description of the latest operation. </summary>
    [ObservableProperty] private string _message = "";

    /// <summary>Reading, writing or game operations are in progress. Editing and other operations are prohibited during this period. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isBusy;

    /// <summary>
    /// Establish the account page view model; the construction process does not read or write files.
    /// </summary>
    /// <param name="accounts">Account Application Service</param>
    /// <param name="store">Pulonia storage, used to create new account pictures</param>
    /// <param name="coordinator">Game input lease, used to read UID, collect pictures and test switching</param>
    /// <param name="switcher">Account switching, UID reading and picture collection</param>
    /// <param name="session">Editing Session: Route CD and Leader Reward Tab Read Plan and Account Progress</param>
    /// <param name="accountRecordsPage">Kogaya page view model, "Open Kogaya" and write down the UID to be selected before navigation; it is empty when testing direct construction</param>
    /// <param name="navigation">Page navigation, used to jump to the Komahe House page, task planning page and new one-stop page; it is empty when the test is constructed directly </param>
    /// <param name="runOverview">Cross-instance running view, the overview page reads the last run of the account; it will not be displayed if it is empty</param>
    public PuloniaAccountsPageViewModel(IPuloniaAccountService accounts, PuloniaTaskStore store,
        PuloniaGameTaskCoordinator coordinator, IPuloniaGenshinAccountSwitcher switcher, PuloniaPlanEditingSession session,
        AccountRecordsPageViewModel? accountRecordsPage = null, INavigationService? navigation = null,
        PuloniaRunOverview? runOverview = null)
    {
        _accounts = accounts;
        _store = store;
        _coordinator = coordinator;
        _switcher = switcher;
        _accountRecordsPage = accountRecordsPage;
        _navigation = navigation;
        _session = session;
        _runOverview = runOverview;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        // The Route CD tab is fixed to the selected account; the list is empty before the account is selected.
        RouteCooldowns = new PuloniaRouteCooldownOverviewViewModel(session);
        RouteCooldowns.SetFixedAccount(null);
        BossRewards = new PuloniaBossRewardOverviewViewModel(session);
        Accounts.CollectionChanged += (_, _) => OnAccountListChanged();
    }

    /// <summary>Whether editing is allowed. </summary>
    public bool CanEdit => !IsBusy;

    /// <summary>When there is only one account, collapse the list and directly display the details of the account. </summary>
    public bool IsSingleAccount => Accounts.Count <= 1;

    /// <summary>Whether to display the account list on the left. </summary>
    public bool ShowAccountList => !IsSingleAccount;

    /// <summary>Top Note: Having only one account is different from having multiple accounts. </summary>
    public string HeaderText => IsSingleAccount ? SingleAccountHeader : MultipleAccountsHeader;

    /// <summary>The name of this instance, such as "Master Instance" and "Yun Yuanshen·Small A". </summary>
    public string CurrentInstanceName => PuloniaInstanceKey.DescribeDirectory(PuloniaInstanceKey.ToDirectoryName(_accounts.CurrentInstanceKey));

    /// <summary>The description text of the current account at the top. </summary>
    public string CurrentInstanceText => CurrentInstanceName + "· The account that the game in this instance is currently logged into; changes are saved immediately and will take effect when the next run starts.";

    /// <summary>Whether this instance is a Yuanshen instance; Yuanshen instances cannot switch accounts. </summary>
    public bool IsCloudInstance => _accounts.CurrentInstanceKey.StartsWith(PuloniaInstanceKey.WebViewPrefix, StringComparison.Ordinal);

    /// <summary>Current account ID of this instance; saved immediately when writing from the interface. The null written back when the drop-down box rebuilds the options is ignored and cannot be changed to "undetermined" accordingly. </summary>
    public string? CurrentAccountId
    {
        get => _currentAccountId;
        set
        {
            if (value is null || value == _currentAccountId)
                return;
            _ = ChangeCurrentAccountAsync(value);
        }
    }

    /// <summary>Prompt when the current account of this instance is "undetermined"; when it is determined, it is null. </summary>
    public string? CurrentAccountHint => _loaded && _currentAccountId is null
        ? "The current account of this instance has not been determined, and the operation following the current account will enter pending processing. Please select the account you are currently logged into in the game."
        : null;

    /// <summary>Whether to display the current account prompt. </summary>
    public bool HasCurrentAccountHint => CurrentAccountHint is not null;

    /// <summary>Whether the draft is different from the saved directory: the order has been adjusted, a new account has been added, or any account has been modified. </summary>
    public bool HasUnsavedChanges => !Accounts.Select(account => account.Id).SequenceEqual(_savedOrder)
                                     || Accounts.Any(account => account.IsDirty);

    /// <summary>Server time zone option, uses the same set of values ​​as the trigger. </summary>
    public IReadOnlyDictionary<PuloniaTaskServerTimeZone, string> ServerTimeZones { get; } = new Dictionary<PuloniaTaskServerTimeZone, string>
    {
        [PuloniaTaskServerTimeZone.UtcPlus8] = "国服 / 亚服 / 港澳台（UTC+8）",
        [PuloniaTaskServerTimeZone.Europe] = "European server (UTC+1)",
        [PuloniaTaskServerTimeZone.America] = "US server (UTC-5)"
    };

    /// <summary>Chinese option for login method. </summary>
    public IReadOnlyDictionary<PuloniaGenshinAccountLoginMode, string> LoginModes { get; } = new Dictionary<PuloniaGenshinAccountLoginMode, string>
    {
        [PuloniaGenshinAccountLoginMode.Automatic] = "Automatic: picture → list text → optional password",
        [PuloniaGenshinAccountLoginMode.Image] = "Account picture",
        [PuloniaGenshinAccountLoginMode.ListText] = "list text",
        [PuloniaGenshinAccountLoginMode.Password] = "Account password"
    };

    /// <summary>Enter the page: Subscribe to account changes and re-read; keep the draft if there are unsaved modifications, and only refresh the current account. </summary>
    public override async Task OnNavigatedToAsync()
    {
        if (!_isActive)
        {
            _isActive = true;
            _accounts.AccountsChanged += OnAccountsChanged;
            _accounts.CurrentAccountChanged += OnCurrentAccountChanged;
        }
        await LoadAsync(force: false);
        // "View Route CD" Requests Note Before Navigation on Other Pages: Once the account list is ready select the account and switch to "Route CD"
        ApplyRouteCooldownRequest();
        // The most recent run of the profile with the specified schedule may have changed on other pages or instances
        await RefreshOverviewAsync();
    }

    /// <summary>Leave the page: Stop responding to account changes; keep the draft until the next time you enter. </summary>
    public override Task OnNavigatedFromAsync()
    {
        if (_isActive)
        {
            _isActive = false;
            _accounts.AccountsChanged -= OnAccountsChanged;
            _accounts.CurrentAccountChanged -= OnCurrentAccountChanged;
        }
        return base.OnNavigatedFromAsync();
    }

    /// <summary>Page Loaded is the only entry point, accessed through Behaviors. </summary>
    [RelayCommand]
    private Task OpenPageAsync() => OnNavigatedToAsync();

    /// <summary>Page Unloaded is the only exit, accessed through Behaviors. </summary>
    [RelayCommand]
    private Task ClosePageAsync() => OnNavigatedFromAsync();

    /// <summary>
    /// Read the account directory, the current account of this instance, and the current account of each instance.
    /// </summary>
    /// If <param name="force"> is true, discard the draft and replace it with disk content; if it is false, keep the draft if there are unsaved modifications </param>
    internal async Task LoadAsync(bool force)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            await LoadCoreAsync(force);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The actual steps to read; the caller is responsible for the busy state. </summary>
    /// <param name="force">Whether to abandon the draft</param>
    private async Task LoadCoreAsync(bool force)
    {
        try
        {
            // 1. Account directory: Keep the existing draft if the revisions remain unchanged; do not replace if there are unsaved revisions to avoid losing user input.
            var settings = await _accounts.LoadAccountsAsync();
            if (force || !_loaded || (!HasUnsavedChanges && settings.Revision != _revision))
                ApplyDirectory(settings);
            else if (HasUnsavedChanges && settings.Revision != _revision)
                Message = "The account directory has been modified elsewhere. There are unsaved modifications on this page, and a conflict will be prompted when saving; you can 'abandon modifications' first and then view the latest content.";
            _loaded = true;
            // 2. The current account of this instance and the current accounts of each instance
            await RefreshCurrentAccountsCoreAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Message = "Account read failed:" + ex.Message;
        }
    }

    /// <summary>Rebuild the draft list using the directory obtained by reading or saving, and try to retain the original selected account. </summary>
    /// <param name="settings">Saved Account Directory</param>
    private void ApplyDirectory(PuloniaGenshinAccountSettings settings)
    {
        var selectedId = SelectedAccount?.Id;
        foreach (var item in Accounts)
        {
            item.PropertyChanged -= OnAccountPropertyChanged;
            item.ClearCredentialDraft();
        }
        Accounts.Clear();
        foreach (var account in settings.Accounts)
            Accounts.Add(Attach(new PuloniaAccountItemViewModel(account)));
        _revision = settings.Revision;
        _savedOrder = settings.Accounts.Select(account => account.Id).ToArray();
        RebuildCurrentAccountOptions(settings.Accounts);
        SelectedAccount = Accounts.FirstOrDefault(item => item.Id == selectedId) ?? Accounts.FirstOrDefault();
        NotifyDirtyChanged();
    }

    /// <summary>Subscribe to draft changes to update unsaved status and commands. </summary>
    /// <param name="item">Account Draft</param>
    private PuloniaAccountItemViewModel Attach(PuloniaAccountItemViewModel item)
    {
        item.PropertyChanged += OnAccountPropertyChanged;
        return item;
    }

    /// <summary> Press the saved account to rebuild the option of the current account at the top and resynchronize the selected value of the drop-down box. </summary>
    /// <param name="saved">Saved Accounts</param>
    private void RebuildCurrentAccountOptions(IEnumerable<PuloniaGenshinAccountProfile> saved)
    {
        CurrentAccountOptions.Clear();
        foreach (var account in saved)
            CurrentAccountOptions.Add(new PuloniaAccountChoiceViewModel(account, account.Id == _currentAccountId));
        // The drop-down box will write back null (ignored) when rebuilding the options, and re-notify here to restore the selected item.
        OnPropertyChanged(nameof(CurrentAccountId));
    }

    /// <summary>Read the current account of this instance and the current accounts of each instance; if it fails, it will be explained in the status bar. </summary>
    private async Task RefreshCurrentAccountsAsync()
    {
        try { await RefreshCurrentAccountsCoreAsync(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Message = "Failed to read current account:" + ex.Message; }
    }

    /// <summary>
    /// Read the current account of this instance, and mark each account as the current account of which instance according to the settings of each instance.
    /// </summary>
    private async Task RefreshCurrentAccountsCoreAsync()
    {
        SetCurrentAccountIdSilently(await _accounts.GetCurrentAccountIdAsync(_accounts.CurrentInstanceKey));
        var instances = await _accounts.ListInstanceSettingsAsync();
        var currentDirectory = PuloniaInstanceKey.ToDirectoryName(_accounts.CurrentInstanceKey);
        // The main instance and desktop clone come first, and Yuanshen instances are arranged by name; this instance is also marked.
        var names = instances.Items.Where(entry => entry.Settings.CurrentAccountId is not null)
            .OrderBy(entry => InstanceOrder(entry.DirectoryName)).ThenBy(entry => entry.DirectoryName, StringComparer.Ordinal)
            .GroupBy(entry => entry.Settings.CurrentAccountId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => string.Join("、", group.Select(entry =>
                PuloniaInstanceKey.DescribeDirectory(entry.DirectoryName) + (entry.DirectoryName == currentDirectory ? "(this example)" : ""))),
                StringComparer.Ordinal);
        foreach (var item in Accounts)
        {
            item.InstancesText = names.GetValueOrDefault(item.Id) ?? "";
            // Account occupation (any instance running with this account): New accounts that have not been saved do not occupy files.
            item.RunningText = item.Saved is not null && _accounts.GetAccountOccupant(item.Id) is { } occupant
                ? "Running ·" + (string.IsNullOrEmpty(occupant.InstanceKey) ? "another instance" : PuloniaInstanceKey.Describe(occupant.InstanceKey))
                : "";
        }
        if (instances.Failures.Count > 0)
            Message = "There are instance settings files that cannot be read, and the 'current account for which instances' may be incomplete:" + string.Join("；", instances.Failures);
    }

    /// <summary>The display order of the instance directory: main instance, desktop clone, Yuanshen instance. </summary>
    /// <param name="directoryName">Instance directory name</param>
    private static int InstanceOrder(string directoryName) => directoryName switch
    {
        PuloniaInstanceKey.Primary => 0,
        PuloniaInstanceKey.ChildSession => 1,
        _ => 2
    };

    /// <summary>Update the display of the current account of this instance without triggering a save. </summary>
    /// <param name="accountId">Current account ID; null if "undetermined"</param>
    private void SetCurrentAccountIdSilently(string? accountId)
    {
        _currentAccountId = accountId;
        foreach (var option in CurrentAccountOptions)
            option.IsCurrent = option.Id == accountId;
        OnPropertyChanged(nameof(CurrentAccountId));
        OnPropertyChanged(nameof(CurrentAccountHint));
        OnPropertyChanged(nameof(HasCurrentAccountHint));
    }

    /// <summary>
    /// Modify the current account of this instance and save it immediately; restore the original display if it fails.
    /// </summary>
    /// <param name="accountId">New current account ID</param>
    private async Task ChangeCurrentAccountAsync(string accountId)
    {
        var previous = _currentAccountId;
        SetCurrentAccountIdSilently(accountId);
        try
        {
            await _accounts.SetCurrentAccountAsync(_accounts.CurrentInstanceKey, accountId);
            var name = CurrentAccountOptions.FirstOrDefault(option => option.Id == accountId)?.Name ?? accountId;
            Message = $"The current account of this instance has been changed to '{name}', which will take effect when the next run starts.";
            // The current account of each instance changes accordingly; when the page is not visible, there is no subscription event, so it is refreshed directly here.
            if (!_isActive)
                await RefreshCurrentAccountsAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetCurrentAccountIdSilently(previous);
            Message = "Failed to modify the current account of this instance:" + ex.Message;
        }
    }

    /// <summary>Add an unsaved account: the name does not duplicate the existing account, and the server time zone adopts the common configuration. </summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddAccount()
    {
        var names = Accounts.Select(item => item.Name.Trim()).ToHashSet(StringComparer.Ordinal);
        var name = "new account";
        for (var index = 2; names.Contains(name); index++)
            name = $"New account {index}";
        var account = new PuloniaGenshinAccountProfile { Name = name, ServerTimeZone = PuloniaServerTime.GetDefaultServerTimeZone() };
        var item = Attach(new PuloniaAccountItemViewModel(account, isSaved: false));
        Accounts.Add(item);
        SelectedAccount = item;
        SelectedDetailTabIndex = 0;
        Message = "A draft account has been added: fill in the name and complete UID (can be read from the current game), select the server and click 'Save'.";
    }

    /// <summary>Can the selected account be moved up? </summary>
    private bool CanMoveUp() => CanEdit && SelectedAccount is { } account && Accounts.IndexOf(account) > 0;

    /// <summary>Move the selected account up one position and it will take effect after saving. </summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelected(-1);

    /// <summary>Can the selected account be moved down? </summary>
    private bool CanMoveDown() => CanEdit && SelectedAccount is { } account && Accounts.IndexOf(account) is var index
                                  && index >= 0 && index < Accounts.Count - 1;

    /// <summary>Move the selected account down one position and it will take effect after saving. </summary>
    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelected(1);

    /// <summary>Move the selected account and keep it selected. </summary>
    /// <param name="offset">The number of digits to move, negative numbers are moved up </param>
    private void MoveSelected(int offset)
    {
        if (SelectedAccount is not { } account)
            return;
        var index = Accounts.IndexOf(account);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Accounts.Count)
            return;
        Accounts.Move(index, target);
        SelectedAccount = account;
        Message = "The account order has been adjusted and will take effect after clicking 'Save'.";
    }

    /// <summary>Whether an editable account is selected. </summary>
    private bool CanEditSelected() => CanEdit && SelectedAccount is not null;

    /// <summary>Rename the selected account and it will take effect after saving. </summary>
    [RelayCommand(CanExecute = nameof(CanEditSelected))]
    private void RenameAccount()
    {
        if (SelectedAccount is not { } account)
            return;
        var name = PromptDialog.Prompt("Please enter a new account name. The name cannot be the same as other accounts.", "Account name change", account.Name).Trim();
        if (string.IsNullOrWhiteSpace(name) || name == account.Name.Trim())
            return;
        account.Name = name;
        Message = $"The account has been renamed '{name}' and it will take effect after clicking 'Save'.";
    }

    /// <summary>Can the selected account be deleted: It cannot be deleted when there is only one account left in the directory. </summary>
    private bool CanDeleteAccount() => CanEditSelected() && Accounts.Count > 1;

    /// <summary>
    /// Delete the selected account: First check whether it is still designated by the plan or the current account of an instance. If there is any obstacle, explain the reason;
    /// Confirm when it's ready to be deleted, and then save the directory immediately (along with deleting credentials and account pictures that are no longer referenced). New accounts that have not been saved are removed directly from the draft.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteAccount))]
    private async Task DeleteAccountAsync()
    {
        if (SelectedAccount is not { } account || Accounts.Count <= 1 || IsBusy)
            return;
        // 1. New accounts that have not been saved will not be referenced by any plans or instances and will be removed directly from the draft.
        if (account.Saved is null)
        {
            RemoveFromDraft(account);
            Message = $"The unsaved account '{account.Name}' has been removed.";
            return;
        }
        IsBusy = true;
        try
        {
            // 2. Check the saved references; if there are any obstacles, explain the reasons and do not delete them.
            if (await _accounts.CheckAccountRemovalAsync(account.Id) is { } blocker)
            {
                Message = "Account cannot be deleted:" + blocker;
                await ThemedMessageBox.WarningAsync(blocker, "Can't delete account");
                return;
            }
            // 3. After confirmation, remove from the draft and save the entire directory immediately; restore the original position if the save fails.
            var othersDirty = Accounts.Where(item => !ReferenceEquals(item, account)).Any(item => item.IsDirty)
                              || !Accounts.Where(item => !ReferenceEquals(item, account)).Select(item => item.Id)
                                  .SequenceEqual(_savedOrder.Where(id => id != account.Id));
            // List the data that will actually be deleted for this account (Overall Design 4.1); return to category description when reading fails
            string dataText;
            try
            {
                var items = (await _accounts.DescribeAccountRemovalAsync(account.Id)).Describe();
                dataText = items.Count == 0
                    ? "This account does not save login credentials, account pictures, route CD completion records, boss claim times, or Koga House records."
                    : "Will be deleted together: \n" + string.Join("\n", items.Select(item => "• " + item));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                dataText = "It will also delete the login credentials and account picture it saves, as well as the account's route CD completion record, number of boss prizes received, and Kogaya record"
                           + $"(Unable to read specific data: {ex.Message}).";
            }
            var confirm = $"Delete account '{account.Name}'? \n\n{dataText}\n\nDeletion cannot be undone."
                          + (othersDirty ? "\nOther unsaved modifications to this page will be saved together." : "");
            if (await ThemedMessageBox.ShowAsync(confirm, "Delete account", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            var index = Accounts.IndexOf(account);
            RemoveFromDraft(account);
            if (await SaveCoreAsync())
            {
                // If related data such as credentials or Kogaya records cannot be processed, the description in the saved result will be retained.
                Message = _lastSaveWarning is { } warning
                    ? $"Account '{account.Name}' has been deleted, but {warning}"
                    : $"Account '{account.Name}' has been deleted.";
                return;
            }
            // Save failed (e.g. reread was abandoned after revision conflict): the account is still in the directory, put it back in its original location
            if (!Accounts.Any(item => item.Id == account.Id))
            {
                Accounts.Insert(Math.Min(index, Accounts.Count), Attach(account));
                SelectedAccount = account;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Message = "Not deleted:" + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Remove the account from the draft and select the adjacent account. </summary>
    /// <param name="account">Draft account to be removed</param>
    private void RemoveFromDraft(PuloniaAccountItemViewModel account)
    {
        var index = Accounts.IndexOf(account);
        account.PropertyChanged -= OnAccountPropertyChanged;
        account.ClearCredentialDraft();
        Accounts.Remove(account);
        SelectedAccount = Accounts.Count == 0 ? null : Accounts[Math.Clamp(index, 0, Accounts.Count - 1)];
    }

    /// <summary> Whether there are any changes that can be saved. </summary>
    private bool CanSave() => CanEdit && HasUnsavedChanges;

    /// <summary>Save the entire account directory and the credentials filled in this time. </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try { await SaveCoreAsync(); }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Save the entire directory after verification; the storage layer saves the directory first, and then writes the credentials filled in this time after success (the target name is fixed according to the account and overwritten with the same name).
    /// And delete old credentials for accounts that have been removed or switched to passwordless logins. Prompt to reread when revision conflict occurs. The caller is responsible for the busy state.
    /// </summary>
    /// <returns>Save successfully</returns>
    private async Task<bool> SaveCoreAsync()
    {
        var settings = new PuloniaGenshinAccountSettings
        {
            Revision = _revision,
            Accounts = Accounts.Select(item => item.ToProfile()).ToList()
        };
        var credentials = Accounts.Where(item => item.HasCredentialDraft)
            .ToDictionary(item => item.Id, item => (item.LoginUsername, item.LoginPassword), StringComparer.Ordinal);
        _lastSaveWarning = null;
        try
        {
            var result = await _accounts.SaveAccountsAsync(settings, credentials);
            _revision = result.Settings.Revision;
            _savedOrder = result.Settings.Accounts.Select(account => account.Id).ToArray();
            // The credential reference is determined by the storage layer based on the draft and login method; when the credentials are not fully written, the password draft is retained, and the user can directly save it again and try again.
            var keepCredentials = result.CredentialError is not null;
            foreach (var item in Accounts)
                item.MarkSaved(result.Settings.Accounts.Single(saved => saved.Id == item.Id), keepCredentials);
            RebuildCurrentAccountOptions(result.Settings.Accounts);
            NotifyDirtyChanged();
            // Credential writing failure and Kogaya record rename and deletion failure do not roll back the directory and are displayed in the message.
            var warnings = new[] { result.CredentialError, result.DataWarning }.OfType<string>().ToArray();
            _lastSaveWarning = warnings.Length > 0 ? string.Join("；", warnings) : null;
            Message = _lastSaveWarning is { } warning ? "The account directory has been saved, but" + warning : "Account directory saved.";
            // The newly added account will only have the latest run and specified plan after saving.
            _ = RefreshOverviewAsync();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!await IsRevisionConflictAsync())
            {
                Message = "Not saved:" + ex.Message;
                return false;
            }
            // Revision conflict: Another instance or page has saved the account directory. The draft of this page is based on the old content and cannot be overwritten.
            Message = "Not saved: The account directory has been modified by other instances or pages.";
            if (await ThemedMessageBox.ShowAsync("The account directory has been modified by other instances or pages, and the modifications on this page cannot be saved directly. \n\nDo you want to re-read the latest account directory? Unsaved changes to this page will be lost.",
                    "Account directory has changed", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                await LoadCoreAsync(force: true);
                Message = "The latest account directory has been re-read, please modify it again and save it.";
            }
            return false;
        }
    }

    /// <summary>After saving fails, determine whether it is due to revision conflict: the revision on disk is different from the baseline of the draft of this page. </summary>
    private async Task<bool> IsRevisionConflictAsync()
    {
        try { return (await _accounts.LoadAccountsAsync()).Revision != _revision; }
        catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }

    /// <summary>Whether it is possible to abandon the modification. </summary>
    private bool CanDiscardChanges() => CanEdit && HasUnsavedChanges;

    /// <summary>After confirmation, abandon the unsaved modifications on this page and re-read the account directory. </summary>
    [RelayCommand(CanExecute = nameof(CanDiscardChanges))]
    private async Task DiscardChangesAsync()
    {
        if (await ThemedMessageBox.QuestionAsync("Discard unsaved changes on this page and reload the account directory?", "Abandon changes") != MessageBoxResult.Yes)
            return;
        await LoadAsync(force: true);
        Message = "Unsaved changes discarded.";
    }

    /// <summary>The account directory is re-read after saving in this process (only when the page is visible and idle); the draft is retained when the revision has not changed. </summary>
    private void OnAccountsChanged(object? sender, EventArgs e)
        => _dispatcher.InvokeAsync(() =>
        {
            if (_isActive && !IsBusy)
                _ = LoadAsync(force: false);
        });

    /// <summary>After the current account of any instance is modified in this process, refresh the current account at the top and in the list. </summary>
    private void OnCurrentAccountChanged(object? sender, PuloniaCurrentAccountChangedEventArgs e)
        => _dispatcher.InvokeAsync(() =>
        {
            if (_isActive)
                _ = RefreshCurrentAccountsAsync();
        });

    /// <summary>Update unsaved status and commands after draft attribute changes. </summary>
    private void OnAccountPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PuloniaAccountItemViewModel.IsDirty) or null)
            NotifyDirtyChanged();
        if (ReferenceEquals(sender, SelectedAccount) && e.PropertyName is nameof(PuloniaAccountItemViewModel.Uid) or null)
            OnPropertyChanged(nameof(TestSwitchHint));
    }

    /// <summary>Update the list display mode, top description and commands after adding, deleting, or adjusting the order of accounts. </summary>
    private void OnAccountListChanged()
    {
        OnPropertyChanged(nameof(IsSingleAccount));
        OnPropertyChanged(nameof(ShowAccountList));
        OnPropertyChanged(nameof(HeaderText));
        NotifyDirtyChanged();
    }

    /// <summary>Notification interface and commands after unsaved status changes. </summary>
    private void NotifyDirtyChanged()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        NotifyCommands();
    }

    /// <summary>Select the update command after the account change, the route CD and leader award tabs will be changed to the account, and the profile will re-read the latest run and the specified plan. </summary>
    partial void OnSelectedAccountChanged(PuloniaAccountItemViewModel? value)
    {
        NotifyCommands();
        SyncProgressAccount(value);
        _ = RefreshOverviewAsync();
    }

    /// <summary>Update command after busy status change. </summary>
    partial void OnIsBusyChanged(bool value) => NotifyCommands();

    /// <summary>Notifies the source generation command to recalculate the executable status. </summary>
    private void NotifyCommands()
    {
        AddAccountCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        RenameAccountCommand.NotifyCanExecuteChanged();
        DeleteAccountCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        DiscardChangesCommand.NotifyCanExecuteChanged();
        NotifyGameCommands();
        NotifyAccountRecordsCommands();
    }
}
