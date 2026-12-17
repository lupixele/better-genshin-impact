using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// One-stop running account settings, always edit <see cref="PuloniaTaskPlan.AccountId"/> of the same plan:
/// Follow current account (default, no switching) or specified account (switch and verify UID before running). When specifying an account, the "Switch Account" preparation item is displayed at the top of the list.
/// Entry rules are shared with copywriting and task planning pages <see cref="PuloniaRunAccountText"/>.
/// </summary>
public partial class PuloniaOneDragonViewModel
{
    /// <summary>The currently saved account directory, used to display the name. </summary>
    public ObservableCollection<PuloniaGenshinAccountProfile> GenshinAccounts { get; } = [];
    /// <summary>The options of the running account drop-down box: "Follow current account" plus the account with UID filled in; the key is the account ID, and the follow current account is an empty string. </summary>
    public ObservableCollection<KeyValuePair<string, string>> RunAccountOptions { get; } = [];
    /// <summary>Whether you are viewing the fixed first system preparation item. </summary>
    [ObservableProperty] private bool _isAccountPreparationSelected;
    /// <summary>Run account save or read feedback. </summary>
    [ObservableProperty] private string _accountMessage = "";
    /// <summary>Account page view model; "View Route CD" Note the account and configuration you want to view before navigating. Empty when the test is constructed directly. </summary>
    private readonly PuloniaAccountsPageViewModel? _accountsPage;

    /// <summary>The currently configured running account settings: an empty string means following the current account, otherwise it is the specified account ID. </summary>
    public string SelectedGenshinAccountId
    {
        get => SelectedConfiguration?.Plan.AccountId ?? PuloniaRunAccountText.FollowCurrentKey;
        set
        {
            // When the drop-down box rebuilds the options, null will be written back first, and the specified account cannot be changed to follow the current account accordingly.
            if (value is null || SelectedConfiguration is not { } document) return;
            var accountId = value.Length == 0 ? null : value;
            if (accountId == document.Plan.AccountId) return;
            // Only accounts with UIDs filled in can be specified, because switching and verification must find the target by UID.
            if (accountId is not null && !PuloniaRunAccountText.CanSpecify(accountId, GenshinAccounts))
                return;
            document.ApplyMutation(() => document.Plan.AccountId = accountId, document.SelectedNode);
            NotifyAccountBindingChanged();
            AccountMessage = accountId is null
                ? "It has been changed to follow the current account and will be automatically saved with the current configuration."
                : "The running account has been changed and will be automatically saved with the current configuration.";
        }
    }

    /// <summary>Whether an account is specified in the current configuration; it will be switched to this account before running, so the "Switch Account" preparation item is displayed at the top of the list. </summary>
    public bool HasRunAccount => SelectedConfiguration?.Plan.AccountId is not null;

    /// <summary>Configure whether "Running Account" is displayed next to the title: When the plan specifies an account, or the account directory has multiple accounts; it is not displayed when there is only one account and it follows the current account. </summary>
    public bool ShowRunAccountEntry => PuloniaRunAccountText.ShouldShow(SelectedConfiguration?.Plan.AccountId, GenshinAccounts.Count);

    /// <summary>The running account shown next to the configuration title; explicitly stated when the specified account has been deleted or has no UID. </summary>
    public string RunAccountText => PuloniaRunAccountText.Describe(SelectedConfiguration?.Plan.AccountId, GenshinAccounts);

    /// <summary>Prompt when the specified running account is unavailable (the account has been deleted or has no UID), displayed in the running account setting area; when available, it is null. </summary>
    public string? RunAccountProblem => PuloniaRunAccountText.GetProblem(SelectedConfiguration?.Plan.AccountId, GenshinAccounts);

    /// <summary>Whether it is necessary to display a prompt that the running account is unavailable. </summary>
    public bool HasRunAccountProblem => RunAccountProblem is not null;

    /// <summary>Synchronize all account related displays after running accounts, configuration switching, cancellation or account directory refresh. </summary>
    private void NotifyAccountBindingChanged()
    {
        OnPropertyChanged(nameof(SelectedGenshinAccountId));
        OnPropertyChanged(nameof(HasRunAccount));
        OnPropertyChanged(nameof(ShowRunAccountEntry));
        OnPropertyChanged(nameof(RunAccountText));
        OnPropertyChanged(nameof(RunAccountProblem));
        OnPropertyChanged(nameof(HasRunAccountProblem));
        // The running account setting determines "Run in" single selection or multiple selection and the default instance; the default selection is restored after changing the configuration or changing the settings.
        RunTargets.SetPlan(SelectedConfiguration?.Id, SelectedConfiguration?.Plan.AccountId);
    }

    /// <summary>Load the successfully saved account directory (create "My Account" when using it for the first time), and rebuild the running account option. </summary>
    private async Task RefreshGenshinAccountsAsync()
    {
        var settings = await _store.LoadAccountSettingsAsync();
        GenshinAccounts.Clear(); foreach (var account in settings.Accounts) GenshinAccounts.Add(account);
        RunAccountOptions.Clear();
        foreach (var option in PuloniaRunAccountText.BuildOptions(settings.Accounts)) RunAccountOptions.Add(option);
        NotifyAccountBindingChanged();
    }

    /// <summary>Select the fixed account preparation item, and the task list still maintains the original default task; the running account entrance is also entered from here. </summary>
    [RelayCommand] private void SelectAccountPreparation()
    { SelectedTask = null; IsAccountPreparationSelected = true; }

    /// <summary>Jump to the account page to manage accounts and login information; re-read the account directory when returning to this page. </summary>
    [RelayCommand] private void ManageGenshinAccounts() => _navigation?.Navigate(typeof(PuloniaAccountsPage));

    /// <summary>
    /// "More → View Route CD": Jump to "Route CD" on the account page, select the account selected according to the overall design 5.6 for this configuration (the specified account or the current account of this instance),
    /// And filter according to this configuration. This page does not display route CD markers, so there is no "CD by Account" selector.
    /// </summary>
    [RelayCommand]
    private async Task ShowRouteCooldownsAsync()
    {
        if (SelectedConfiguration is not { } document || _navigation is null) return;
        // The account directory may not have been read (this page does not count the route CD), please make sure it is read before selecting the account.
        await Session.EnsureCooldownAccountsAsync();
        _accountsPage?.RequestShowRouteCooldowns(Session.GetDefaultCooldownAccount(document)?.Id, document.Id);
        _navigation.Navigate(typeof(PuloniaAccountsPage));
    }
}
