using System.Linq;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Account progress of the selected account on the account page: "Route CD" tab (fixed to CD overview of the selected account) and "Leader Rewards" tab (read-only).
/// Both are not drafts: clearing the route CD record takes effect immediately, and "Save" and "Discard changes" are not affected.
/// On the mission planning page and the "View Route CD" of the new one-stop page, first use <see cref="RequestShowRouteCooldowns"/> to note down the account and plan you want to view, and then navigate to this page.
/// </summary>
public partial class PuloniaAccountsPageViewModel
{
    /// <summary>The serial number of "Route CD" on the details page. </summary>
    internal const int RouteCooldownTabIndex = 2;

    /// <summary>The serial number of "Leader Receives Prize" on the details page. </summary>
    internal const int BossRewardTabIndex = 3;

    /// <summary>View Route CD requests not yet applied: Account and plan filters to select; null if there is no request. </summary>
    private (string? AccountId, string? PlanId)? _routeCooldownRequest;

    /// <summary>"Route CD" tab: Fixed to the selected account, you can filter and clear records by plan, status and keywords. </summary>
    public PuloniaRouteCooldownOverviewViewModel RouteCooldowns { get; }

    /// <summary>"Leader Receives Rewards" tab: The cumulative number of times the selected account has received rewards in the current batch of planned leader crusade nodes. </summary>
    public PuloniaBossRewardOverviewViewModel BossRewards { get; }

    /// <summary>
    /// Make a note of the "View Route CD" request: Once you're on this page and the account list is ready, select the account, go to "Route CD" for details, and filter by that plan.
    /// The caller then navigates to the account page; this page is already displayed and is applied as soon as it is read.
    /// </summary>
    /// <param name="accountId">The account ID to be viewed; when empty, the currently selected account is retained. </param>
    /// <param name="planId">Plan filtering; empty means all plans. </param>
    public void RequestShowRouteCooldowns(string? accountId, string? planId)
    {
        _routeCooldownRequest = (accountId, planId);
        if (_isActive && _loaded)
            ApplyRouteCooldownRequest();
    }

    /// <summary>Apply the unprocessed "View Route CD" request; keep the request when the account directory has not been successfully read, and apply it next time you enter. </summary>
    private void ApplyRouteCooldownRequest()
    {
        if (_routeCooldownRequest is not { } request || !_loaded)
            return;
        _routeCooldownRequest = null;
        // 1. Select the account first, and the overview will be fixed to that account; if the account has been deleted, keep the original selection and explain
        if (request.AccountId is { } accountId)
        {
            if (Accounts.FirstOrDefault(item => item.Id == accountId) is { } account)
                SelectedAccount = account;
            else
                Message = "The account to be viewed is no longer in the account directory, and the route CD of the currently selected account is displayed.";
        }
        // 2. Then set the plan filter (if the plan option has not been created yet, it will be applied by the overview after it is created), and finally switch the tab. When the tab is displayed, the completed records are read.
        RouteCooldowns.SetPlanFilter(request.PlanId);
        SelectedDetailTabIndex = RouteCooldownTabIndex;
    }

    /// <summary>After the selected account changes, the route CD and leader reward will be changed to this account; both will be displayed as empty when the list is temporarily empty during the rebuilding period. </summary>
    /// <param name="account">New Selected Account</param>
    private void SyncProgressAccount(PuloniaAccountItemViewModel? account)
    {
        RouteCooldowns.SetFixedAccount(account?.Id);
        BossRewards.SetAccount(account?.Id);
    }
}
