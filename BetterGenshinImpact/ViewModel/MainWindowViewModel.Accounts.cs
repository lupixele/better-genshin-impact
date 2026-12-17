using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// Pulonia account section of the title bar of the main window: the account logo of this instance ("Account: B", click to change to other accounts or management accounts;
/// The prompt color is used when the current account is not determined or the latest UID comparison is inconsistent), and a prompt is used when the UID is inconsistent.
/// and the current account of each sub-instance in the main instance's online sub-instance list. These are not displayed when there is only one account in the account directory.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Account directory, instance current account and UID comparison results. </summary>
    private readonly IPuloniaAccountService _puloniaAccounts;

    /// <summary>The most recently read account directory. </summary>
    private IReadOnlyList<PuloniaGenshinAccountProfile> _accountDirectory = [];

    /// <summary>The most recently read current account ID of this instance; null if "undetermined". </summary>
    private string? _currentAccountId;

    /// <summary>The version number read by the account; the read results initiated earlier and completed later are discarded. </summary>
    private int _accountRefreshVersion;

    /// <summary>The UID inconsistent result has been prompted, and the same result is only prompted once. </summary>
    private PuloniaUidCheckReport? _notifiedUidMismatch;

    /// <summary> After receiving the new comparison result, it has not yet been checked whether a prompt is needed; check after the next reading is completed, and the prompt will not be missed because the read version is replaced. </summary>
    private bool _uidMismatchNotificationPending;

    /// <summary>UID The account ID that is recommended to be changed when the UID is inconsistent; it is null when there is no suggestion. </summary>
    private string? _suggestedAccountId;

    /// <summary>The account in the account logo drop-down list will be set as the current account of this instance. </summary>
    public ObservableCollection<PuloniaAccountChoiceViewModel> BadgeAccounts { get; } = [];

    /// <summary>Whether to display the account logo: Displayed when the account directory has multiple accounts. </summary>
    [ObservableProperty] private bool _isAccountBadgeVisible;

    /// <summary>Account logo text, such as "Account: B". </summary>
    [ObservableProperty] private string _accountBadgeText = "";

    /// <summary>Whether the account logo displays a prompt color: the current account is not determined, or the latest UID comparison is inconsistent. </summary>
    [ObservableProperty] private bool _isAccountBadgeWarning;

    /// <summary>Hover description for account logo. </summary>
    [ObservableProperty] private string _accountBadgeToolTip = "";

    /// <summary>Whether the account logo drop-down is expanded. </summary>
    [ObservableProperty] private bool _isAccountMenuOpen;

    /// When the <summary>UID is inconsistent and there is an account corresponding to the UID read in the directory, pull down the suggestion at the top, such as "The last number read in the game is 2222, change it to B". </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountSuggestion))]
    private string? _accountSuggestionText;

    /// <summary>Whether to display suggestions for the account corresponding to the read UID. </summary>
    public bool HasAccountSuggestion => AccountSuggestionText is not null;

    /// <summary>UID The text of the "Change this account" button in the inconsistency prompt, such as "Change the current account to B"; it is empty when there is no suggestion. </summary>
    [ObservableProperty] private string _accountSuggestionButtonText = "";

    /// <summary>Whether to display the UID inconsistency prompt (Overall Design 4.4); close or modify the current account or hide it after the next comparison. </summary>
    [ObservableProperty] private bool _isUidMismatchNoticeOpen;

    /// <summary>Explanation of the UID inconsistency prompt, such as "The current account in this instance is A (UID tail number 1111), and the tail number is 2222 in the game. This time, the progress is still recorded according to A." </summary>
    [ObservableProperty] private string _uidMismatchNoticeText = "";

    /// <summary>Close the UID inconsistency prompt; the prompt color of the title bar logo is retained until the current account is modified or the comparison is consistent. </summary>
    [RelayCommand]
    private void DismissUidMismatchNotice() => IsUidMismatchNoticeOpen = false;

    /// <summary> Subscribe to account changes and read once; called at the end of the constructor. </summary>
    private void InitializeAccountBadge()
    {
        _puloniaAccounts.AccountsChanged += OnPuloniaAccountsChanged;
        _puloniaAccounts.CurrentAccountChanged += OnPuloniaCurrentAccountChanged;
        _puloniaAccounts.UidCheckChanged += OnPuloniaUidCheckChanged;
        _ = RefreshAccountBadgeAsync();
    }

    /// <summary>Unsubscribe from account events; called when released. </summary>
    private void DisposeAccountBadge()
    {
        _puloniaAccounts.AccountsChanged -= OnPuloniaAccountsChanged;
        _puloniaAccounts.CurrentAccountChanged -= OnPuloniaCurrentAccountChanged;
        _puloniaAccounts.UidCheckChanged -= OnPuloniaUidCheckChanged;
    }

    /// <summary>The account directory refreshes the logo and sub-instance account after saving this process. </summary>
    private void OnPuloniaAccountsChanged(object? sender, EventArgs e) => RunOnUi(() => _ = RefreshAccountBadgeAsync());

    /// <summary>The current account of any instance will refresh the logo and sub-instance account after this process is modified. </summary>
    private void OnPuloniaCurrentAccountChanged(object? sender, PuloniaCurrentAccountChangedEventArgs e)
        => RunOnUi(() => _ = RefreshAccountBadgeAsync());

    /// <summary>UID The logo is refreshed after the comparison result changes (from the running thread), and a prompt pops up for new inconsistent results. </summary>
    private void OnPuloniaUidCheckChanged(object? sender, EventArgs e)
        => RunOnUi(() =>
        {
            _uidMismatchNotificationPending = true;
            _ = RefreshAccountBadgeAsync();
        });

    /// <summary>Read the current account and running plan of each sub-instance after the online sub-instance changes. </summary>
    partial void OnConnectedChildInstancesChanged(IReadOnlyList<ConnectedInstanceItem> value)
    {
        _ = RefreshChildInstanceAccountsAsync(value);
        // Running plan and scheduled reading, see MainWindowViewModel.Runs.cs
        UpdateChildInstanceRunWatch(value);
    }

    /// <summary>Switch account events back to the UI thread; the exit phase will no longer be processed. </summary>
    /// <param name="action">Operations performed on the UI thread</param>
    private void RunOnUi(Action action)
    {
        if (_disposed)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
            return;
        }

        _ = dispatcher.BeginInvoke(action);
    }

    /// <summary>
    /// Read the account directory and the current account of this instance, rebuild the logo and sub-instance account, and pop up a prompt if the new UID is inconsistent;
    /// Hide the logo and only log when a read fails.
    /// </summary>
    private async Task RefreshAccountBadgeAsync()
    {
        var version = ++_accountRefreshVersion;
        try
        {
            var settings = await _puloniaAccounts.LoadAccountsAsync();
            var currentId = await _puloniaAccounts.GetCurrentAccountIdAsync(_puloniaAccounts.CurrentInstanceKey);
            if (_disposed || version != _accountRefreshVersion)
            {
                return;
            }

            _accountDirectory = settings.Accounts;
            _currentAccountId = currentId;
            RebuildAccountBadge();
            if (_uidMismatchNotificationPending)
            {
                _uidMismatchNotificationPending = false;
                NotifyUidMismatchOnce();
            }

            await RefreshChildInstanceAccountsAsync(ConnectedChildInstances);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Failed to read Pulonia account, the account is not displayed in the title bar.");
            if (version == _accountRefreshVersion)
            {
                IsAccountBadgeVisible = false;
            }
        }
    }

    /// <summary>
    /// Rebuild the logo text, prompt color, description and drop-down content based on the last read account directory, the current account of this instance and the UID comparison result.
    /// </summary>
    private void RebuildAccountBadge()
    {
        // 1. The logo will not be displayed when there is only one account (this is no exception when the current account is "undetermined", you can reselect it at the top of the account page)
        var current = _accountDirectory.FirstOrDefault(account => account.Id == _currentAccountId);
        IsAccountBadgeVisible = _accountDirectory.Count > 1;
        BadgeAccounts.Clear();
        foreach (var account in _accountDirectory)
        {
            var accountId = account.Id;
            BadgeAccounts.Add(new PuloniaAccountChoiceViewModel(account, accountId == _currentAccountId,
                new AsyncRelayCommand(() => SelectCurrentAccountAsync(accountId))));
        }

        // 2. Only inconsistencies for the current account are considered; old results after the current account is modified are no longer applicable.
        var mismatch = _puloniaAccounts.UidMismatch is { } report && report.AccountId == _currentAccountId ? report : null;
        if (current is null)
        {
            AccountBadgeText = "Account: Undetermined";
            IsAccountBadgeWarning = true;
            AccountBadgeToolTip = "The current account of this instance has not been determined, and the operation following the current account will enter pending processing. Click to select the account you are currently logged into in the game.";
        }
        else if (mismatch?.ObservedUid is { } observed)
        {
            AccountBadgeText = "Account:" + current.Name;
            IsAccountBadgeWarning = true;
            AccountBadgeToolTip = $"When the latest run of this instance started, the UID tail number {PuloniaAccountChoiceViewModel.UidTail(observed)} was read in the game."
                + $" which does not match the current account '{current.Name}' (UID tail number {PuloniaAccountChoiceViewModel.UidTail(current.Uid ?? "")})."
                                  + "Please confirm the account logged in to the game and modify the current account of this instance if necessary.";
        }
        else
        {
            AccountBadgeText = "Account:" + current.Name;
            IsAccountBadgeWarning = false;
            AccountBadgeToolTip = $"Current account in this instance: {PuloniaAccountChoiceViewModel.Describe(current)}. Click Change to another account or Manage account.";
        }

        // 3. When there is an account corresponding to the UID read in the directory, it is recommended to change to the account with one click.
        var suggested = mismatch?.ObservedUid is { } uid
            ? _accountDirectory.FirstOrDefault(account => account.Uid == uid && account.Id != _currentAccountId)
            : null;
        _suggestedAccountId = suggested?.Id;
        AccountSuggestionText = suggested is null || mismatch?.ObservedUid is not { } suggestedUid
            ? null
            : $"When reading the last number in the game {PuloniaAccountChoiceViewModel.UidTail(suggestedUid)}, change it to {suggested.Name}";
        AccountSuggestionButtonText = suggested is null ? "" : $"Change the current account to {suggested.Name}";
        // When the inconsistency is resolved (the current account is modified or the comparison is consistent), the prompt will be closed.
        if (mismatch is null)
            IsUidMismatchNoticeOpen = false;
    }

    /// <summary>
    /// The latest comparison in this example is inconsistent and has not yet been prompted to be outdated. Use a notification to prompt once (the text is as per Section 4.4 of the overall design).
    /// </summary>
    private void NotifyUidMismatchOnce()
    {
        if (_puloniaAccounts.LastUidCheck is not { Result: PuloniaTaskUidCheck.Mismatched, ObservedUid: { } observed } report
            || ReferenceEquals(report, _notifiedUidMismatch))
        {
            return;
        }

        _notifiedUidMismatch = report;
        var account = _accountDirectory.FirstOrDefault(item => item.Id == report.AccountId);
        var name = account?.Name ?? "unknown account";
        var expected = account?.Uid is { } uid ? PuloniaAccountChoiceViewModel.UidTail(uid) : "unknown";
        // The prompt card will be displayed until it is closed; when there is an account corresponding to the read UID in the directory, the card will have a "Change current account to B" button (Overall Design 4.4)
        UidMismatchNoticeText = $"The current account in this instance is {name} (UID ending number {expected}), and the ending number is {PuloniaAccountChoiceViewModel.UidTail(observed)} as read in the game. This time we still press {name} to record the progress.";
        IsUidMismatchNoticeOpen = true;
    }

    /// <summary>
    /// Read the current account of each online sub-instance (press the instance key to read the sharing settings); the account part is not displayed when the account directory has only one account.
    /// </summary>
    /// <param name="items">Online sub-instance display item</param>
    private async Task RefreshChildInstanceAccountsAsync(IReadOnlyList<ConnectedInstanceItem> items)
    {
        var showAccounts = _accountDirectory.Count > 1;
        foreach (var item in items)
        {
            if (!showAccounts || item.InstanceKey is not { } instanceKey)
            {
                item.ClearAccount();
                continue;
            }

            try
            {
                // When the sub-instance is used for the first time, the read will initialize its settings according to "the first account in the account list", which is the same as the result read by the sub-instance itself.
                var accountId = await _puloniaAccounts.GetCurrentAccountIdAsync(instanceKey);
                var current = _accountDirectory.FirstOrDefault(account => account.Id == accountId);
                item.SetAccount(current?.Name ?? "Undetermined", _accountDirectory.Select(account =>
                {
                    var targetId = account.Id;
                    return new PuloniaAccountChoiceViewModel(account, targetId == accountId,
                        new AsyncRelayCommand(() => SetChildInstanceAccountAsync(item, targetId)));
                }));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogWarning(ex, "Failed to read the current account of subinstance {Instance}", item.DisplayName);
                item.ClearAccount();
            }
        }
    }

    /// <summary>Open the Account Logo drop-down. </summary>
    [RelayCommand]
    private void OpenAccountMenu() => IsAccountMenuOpen = true;

    /// <summary>Changed to the account corresponding to the UID read when the UID is inconsistent (the title bar logo drop-down is shared with the UID inconsistent prompt). </summary>
    [RelayCommand]
    private Task ApplyAccountSuggestionAsync()
    {
        IsUidMismatchNoticeOpen = false;
        return _suggestedAccountId is { } accountId ? SelectCurrentAccountAsync(accountId) : Task.CompletedTask;
    }

    /// <summary>Jump to the account page. </summary>
    [RelayCommand]
    private void ManageAccounts()
    {
        IsAccountMenuOpen = false;
        _navigationService.Navigate(typeof(PuloniaAccountsPage));
    }

    /// <summary>
    /// Change the current account of this instance to the specified account and save it immediately; running tasks will not be affected and will take effect when the next run starts.
    /// </summary>
    /// <param name="accountId">New current account ID</param>
    private async Task SelectCurrentAccountAsync(string accountId)
    {
        IsAccountMenuOpen = false;
        try
        {
            await _puloniaAccounts.SetCurrentAccountAsync(_puloniaAccounts.CurrentInstanceKey, accountId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Failed to modify the current account of this instance");
            await ThemedMessageBox.WarningAsync("Failed to modify the current account of this instance:" + ex.Message, "Modify current account");
        }
    }

    /// <summary>
    /// The main instance modifies the current account of the sub-instance: directly writes to the shared instance setting file without going through IPC; it takes effect when the sub-instance starts running next time.
    /// </summary>
    /// <param name="item">Sub-instance display item</param>
    /// <param name="accountId">New current account ID</param>
    private async Task SetChildInstanceAccountAsync(ConnectedInstanceItem item, string accountId)
    {
        if (item.InstanceKey is not { } instanceKey)
        {
            return;
        }

        try
        {
            await _puloniaAccounts.SetCurrentAccountAsync(instanceKey, accountId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Failed to modify the current account of sub-instance {Instance}", item.DisplayName);
            await ThemedMessageBox.WarningAsync($"Failed to modify current account of '{item.DisplayName}': {ex.Message}", "Modify current account");
        }
    }
}
