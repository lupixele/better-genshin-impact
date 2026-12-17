using System;
using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "CD by Account" and "View Route CD" at the top of the mission planning page (Coordinated Design 5.6, 9.4).
/// The account that displays the route CD defaults to the planned running account selection: the plan of the specified account is this account, and the plan that follows the current account is the current account of this instance.
/// When there are multiple accounts in the account directory, you can temporarily change to another account. This will only affect the task tree mark, plan summary and route CD form on this page, and will not modify the plan and instance settings;
/// Return to scheduled settings after switching plans or leaving this page.
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>Account page view model; "View Route CD" Make a note of the accounts and plans you want to view before navigating. Empty when the test is constructed directly. </summary>
    private readonly PuloniaAccountsPageViewModel? _accountsPage;

    /// <summary>Page navigation, used to jump to the account page; it is empty when the test is constructed directly. </summary>
    private readonly INavigationService? _navigation;

    /// <summary>The options of the "CD by account" drop-down box: The order of each account in the account directory is consistent with the account list. </summary>
    public ObservableCollection<PuloniaCooldownFilterOption> CooldownAccountOptions { get; } = [];

    /// <summary>Whether "CD by Account" is displayed: the plan is selected and the account directory has multiple accounts. </summary>
    public bool ShowCooldownAccountSelector => SelectedDocument is not null && CooldownAccountOptions.Count > 1;

    /// <summary>
    /// This page currently displays route CD according to which account. Temporarily view the account when changing to another account; restore the default when selecting the account selected according to the plan settings.
    /// </summary>
    public string? SelectedCooldownAccountId
    {
        get => SelectedDocument is { } document ? Session.GetCooldownAccount(document)?.Id : null;
        set
        {
            // When the drop-down box rebuilds the options, null will be written back first, and the account being viewed cannot be changed accordingly.
            if (value is null || SelectedDocument is not { } document || value == Session.GetCooldownAccount(document)?.Id)
                return;
            // Pass null when selecting back to the default account: if the planned running account or the current account of this instance changes later, the display will be updated accordingly.
            Session.SetCooldownViewAccount(value == Session.GetDefaultCooldownAccount(document)?.Id ? null : value);
        }
    }

    /// <summary>Instructions when temporarily viewing other accounts, such as "Only change the display of this page, still press "A" when running"; null when displaying according to plan settings. </summary>
    public string? CooldownAccountNotice
        => SelectedDocument is { } document && Session.GetCooldownAccount(document) is { } shown
           && Session.GetDefaultCooldownAccount(document) is { } planAccount && shown.Id != planAccount.Id
            ? $"Only change the display of this page, still press '{planAccount.Name}' to run"
            : null;

    /// <summary>Whether to display instructions for temporary viewing. </summary>
    public bool HasCooldownAccountNotice => CooldownAccountNotice is not null;

    /// <summary>
    /// Jump to the account page to view the route CD: Select the account currently displaying CD on this page (including temporary reselection), switch to "Route CD" for details, and filter by the current plan.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanShowRouteCooldowns))]
    private void ShowRouteCooldowns()
    {
        if (SelectedDocument is not { } document || _accountsPage is null || _navigation is null)
            return;
        // Note the request before navigating: Temporary selections are restored when leaving this page, account ID must be obtained before navigating
        _accountsPage.RequestShowRouteCooldowns(Session.GetCooldownAccount(document)?.Id, document.Id);
        _navigation.Navigate(typeof(PuloniaAccountsPage));
    }

    /// <summary>The route CD can be viewed when a plan is selected and you can navigate to the account page. </summary>
    private bool CanShowRouteCooldowns() => SelectedDocument is not null && _accountsPage is not null && _navigation is not null;

    /// <summary>Session re-reads account and completion records, or refreshes options and selected values ​​(on the UI thread) after temporarily viewing account changes. </summary>
    private void OnSessionCooldownsChanged(object? sender, EventArgs e) => RefreshCooldownAccountOptions();

    /// <summary>Rebuild the "CD by account" option based on the account directory recently read in the session; do not rebuild when the account directory has not changed to avoid the drop-down box from flashing. </summary>
    private void RefreshCooldownAccountOptions()
    {
        var accounts = Session.CooldownAccountProfiles;
        if (!CooldownAccountOptions.Select(option => (option.Key, option.Label))
                .SequenceEqual(accounts.Select(account => ((string?)account.Id, account.Name))))
        {
            CooldownAccountOptions.Clear();
            foreach (var account in accounts)
                CooldownAccountOptions.Add(new PuloniaCooldownFilterOption(account.Id, account.Name));
        }
        NotifyCooldownAccountChanged();
    }

    /// <summary>Restore route CD display as planned; do not recalculate markers when no temporary selections are made. </summary>
    private void ResetCooldownViewAccount()
    {
        if (Session.CooldownViewAccountId is not null)
            Session.SetCooldownViewAccount(null);
    }

    /// <summary>Synchronized "CD By Account" display after schedule switch, run account change, or session reread. </summary>
    private void NotifyCooldownAccountChanged()
    {
        OnPropertyChanged(nameof(ShowCooldownAccountSelector));
        OnPropertyChanged(nameof(SelectedCooldownAccountId));
        OnPropertyChanged(nameof(CooldownAccountNotice));
        OnPropertyChanged(nameof(HasCooldownAccountNotice));
    }
}
