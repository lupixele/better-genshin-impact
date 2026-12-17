using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// Read-only information in the "Overview" of the account page (General Design 9.3): the last run of the selected account, and the plan specified for the account (click to jump to the corresponding page).
/// Only for saved accounts; enter the page, switch accounts, or reload after saving.
/// </summary>
public partial class PuloniaAccountsPageViewModel
{
    /// <summary>Edit Session: Make a note of the plan you want to open before jumping to it. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>Cross-instance run view, reads the latest run of the selected account; it will not be displayed if it is empty. </summary>
    private readonly PuloniaRunOverview? _runOverview;

    /// <summary>Overview read version; after switching accounts, the results read earlier will no longer be written. </summary>
    private int _overviewVersion;

    /// <summary>The description of the latest run, such as "Daily Commission · Completed · 2026-11-01 04:31 · Yunyuan Shen · a". </summary>
    [ObservableProperty] private string _lastRunText = "";

    /// <summary>Specifies the plan for the selected account; empty if none. </summary>
    public ObservableCollection<PuloniaAccountPlanUsage> PlanUsages { get; } = [];

    /// <summary>Whether there is a plan specifying the selected account. </summary>
    public bool HasPlanUsages => PlanUsages.Count > 0;

    /// <summary>
    /// Rereads the most recent run for the selected account and the schedule specified for it; adding unsaved accounts does not have this information. When reading fails, it will only be explained and editing will not be affected.
    /// </summary>
    internal async Task RefreshOverviewAsync()
    {
        var version = ++_overviewVersion;
        var account = SelectedAccount;
        if (account?.Saved is null)
        {
            PlanUsages.Clear();
            OnPropertyChanged(nameof(HasPlanUsages));
            LastRunText = account is null ? "" : "Displayed after saving.";
            return;
        }
        // 1. Specify the plan for the account
        string lastRun;
        PuloniaAccountPlanUsage[] usages;
        try
        {
            usages = (await _accounts.ListPlansSpecifyingAccountAsync(account.Id)).ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            usages = [];
        }
        // 2. The most recent run: the latest submission of this instance, other instances, and the shared history with this account as the running account.
        try
        {
            lastRun = _runOverview is null
                ? ""
                : (await _runOverview.ListAsync()).Runs.Where(run => run.AccountId == account.Id)
                    .OrderByDescending(run => run.SubmittedAt).FirstOrDefault() is { } run
                    ? DescribeRun(run)
                    : "There are no running records yet.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lastRun = "Failed to read execution record:" + ex.Message;
        }
        if (version != _overviewVersion)
            return;
        PlanUsages.Clear();
        foreach (var usage in usages)
            PlanUsages.Add(usage);
        OnPropertyChanged(nameof(HasPlanUsages));
        LastRunText = lastRun;
    }

    /// One-line description of <summary>Run: Plan name · Status · Time · Execution instance. </summary>
    /// <param name="run">Running</param>
    private static string DescribeRun(PuloniaTaskRunView run)
        => string.Join(" · ", run.PlanName, PuloniaTaskHistoryText.Status(run.Status),
            PuloniaTaskHistoryText.Time(run.FinishedAt ?? run.StartedAt ?? run.SubmittedAt), PuloniaInstanceKey.Describe(run.Instance));

    /// <summary>
    /// Jump to the plan that specifies the account: the normal plan opens the task planning page, and the one-stop configuration opens a new one-stop page; first write down the request and then navigate, and select the target page after loading.
    /// </summary>
    /// <param name="usage">Plan to open</param>
    [RelayCommand]
    private void OpenPlan(PuloniaAccountPlanUsage? usage)
    {
        if (usage is null || _navigation is null)
            return;
        _session.RequestOpenPlan(usage.PlanId);
        _navigation.Navigate(usage.Purpose == PuloniaTaskPlanPurpose.OneDragon ? typeof(PuloniaOneDragonPage) : typeof(PuloniaTaskPlanPage));
    }
}
