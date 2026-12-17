using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "Running Account" next to the plan title on the task planning page: edit <see cref="PuloniaTaskPlan.AccountId"/> of the current plan,
/// Follow the current account (default, do not switch) or specify the account with UID filled in. Automatic saving and undoing of modified documents;
/// The rules and copy are shared with the new one-stop page <see cref="PuloniaRunAccountText"/>.
/// </summary>
public partial class PuloniaTaskPlanViewModel
{
    /// <summary>The most recently read account directory, used for options, display rules and prompts. </summary>
    private IReadOnlyList<PuloniaGenshinAccountProfile> _runAccounts = [];

    /// <summary>The options of the running account drop-down box: "Follow current account" plus the account with UID filled in; the key is the account ID, and the follow current account is an empty string. </summary>
    public ObservableCollection<KeyValuePair<string, string>> RunAccountOptions { get; } = [];

    /// <summary>The running account setting of the current plan: an empty string means following the current account, otherwise it is the specified account ID. </summary>
    public string SelectedRunAccountId
    {
        get => SelectedDocument?.Plan.AccountId ?? PuloniaRunAccountText.FollowCurrentKey;
        set
        {
            // When the drop-down box rebuilds the options, null will be written back first, and the specified account cannot be changed to follow the current account accordingly.
            if (value is null || SelectedDocument is not { } document)
                return;
            var accountId = value.Length == 0 ? null : value;
            if (accountId == document.Plan.AccountId)
                return;
            // Only accounts with UIDs filled in can be specified, because switching and verification must find the target by UID.
            if (accountId is not null && !PuloniaRunAccountText.CanSpecify(accountId, _runAccounts))
                return;
            document.ApplyMutation(() => document.Plan.AccountId = accountId, document.SelectedNode);
            NotifyRunAccountChanged();
            StatusMessage = accountId is null
                ? "Has been changed to follow the current account and will be automatically saved."
                : "The running account has been changed. It will be switched to this account and the UID will be verified before running; it will be saved automatically.";
        }
    }

    /// <summary>Whether "Running Account" is displayed next to the plan title: When the plan specifies an account, or the account directory has multiple accounts; it is not displayed when there is only one account and it follows the current account. </summary>
    public bool ShowRunAccountEntry => SelectedDocument is { } document
                                       && PuloniaRunAccountText.ShouldShow(document.Plan.AccountId, _runAccounts.Count);

    /// <summary>Prompt when the specified running account is unavailable (the account has been deleted or has no UID); null when available. </summary>
    public string? RunAccountProblem => PuloniaRunAccountText.GetProblem(SelectedDocument?.Plan.AccountId, _runAccounts);

    /// <summary>Whether it is necessary to display a prompt that the running account is unavailable. </summary>
    public bool HasRunAccountProblem => RunAccountProblem is not null;

    /// <summary>Synchronize the display related to running accounts after running accounts, plan switching, cancellation or account directory refresh. </summary>
    private void NotifyRunAccountChanged()
    {
        OnPropertyChanged(nameof(SelectedRunAccountId));
        OnPropertyChanged(nameof(ShowRunAccountEntry));
        OnPropertyChanged(nameof(RunAccountProblem));
        OnPropertyChanged(nameof(HasRunAccountProblem));
        // The running account determines the default account for "CD By Account"
        NotifyCooldownAccountChanged();
        // The running account also determines "Run on" single selection or multiple selection and the default instance; the default selection will be restored after changing the plan or changing the settings.
        RunTargets.SetPlan(SelectedDocument?.Id, SelectedDocument?.Plan.AccountId);
    }

    /// <summary>Read the account directory and rebuild the running account options; if the reading fails, keep the last option and explain it in the status bar. </summary>
    private async Task RefreshRunAccountsAsync()
    {
        try
        {
            var settings = await Session.LoadAccountDirectoryAsync();
            _runAccounts = settings.Accounts;
            RunAccountOptions.Clear();
            foreach (var option in PuloniaRunAccountText.BuildOptions(settings.Accounts))
                RunAccountOptions.Add(option);
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to read the account directory and the running account cannot be displayed:" + ex.Message;
        }
        NotifyRunAccountChanged();
    }
}
