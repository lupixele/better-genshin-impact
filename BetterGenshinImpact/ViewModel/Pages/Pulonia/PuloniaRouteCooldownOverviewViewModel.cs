using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// A filter option in the CD overview.
/// </summary>
/// <param name="Key">Option value; empty means no filtering. </param>
/// <param name="Label">Display text. </param>
public sealed record PuloniaCooldownFilterOption(string? Key, string Label);

/// <summary>
/// Route CD Overview: View completion records by account, plan, status and keywords, group by materials, and clear selected or filtered records.
/// The "Route CD" tab of the account page uses the fixed account mode (<see cref="SetFixedAccount"/>), which only views the selected account and hides the account filter;
/// Completion records are read by the editing session and automatically refreshed after changes.
/// </summary>
public partial class PuloniaRouteCooldownOverviewViewModel : ObservableObject, IDisposable
{
    /// <summary>Only view the records that will be skipped this time (CD in progress and completed). </summary>
    private const string SkippedState = "skipped";

    /// <summary>Edit session: completion record, planned route range and clear entry for each account. </summary>
    private readonly PuloniaPlanEditingSession _session;

    /// <summary>All completed records participating in the screening (only this account is included when the account is fixed), and the screening will not be discarded. </summary>
    private List<PuloniaRouteCooldownEntryViewModel> _all = [];

    /// <summary>Externally specified plan filters, applied after plan options are created. </summary>
    private string? _requestedPlanId;

    /// <summary>The options are being rebuilt, and selection changes during this period will not trigger filtering. </summary>
    private bool _isRebuilding;

    /// <summary>Whether it is in fixed account mode; after fixing, the account filter will no longer be displayed. </summary>
    private bool _isAccountFixed;

    /// <summary>Account ID in fixed account mode; it is empty when the account has not been selected, and the list is empty. </summary>
    private string? _fixedAccountId;

    /// <summary>Currently displayed records; each filter is replaced by a new list, with views grouped by material. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<PuloniaRouteCooldownEntryViewModel> _entries = [];

    /// <summary>Account filtering options: All accounts and each account in the account directory. </summary>
    public ObservableCollection<PuloniaCooldownFilterOption> AccountOptions { get; } = [];

    /// <summary>Plan filter options: All plans and plans in session. </summary>
    public ObservableCollection<PuloniaCooldownFilterOption> PlanOptions { get; } = [];

    /// <summary>Status filtering options. </summary>
    public IReadOnlyList<PuloniaCooldownFilterOption> StateOptions { get; } =
        [new(SkippedState, "CD in progress and completed"), new(null, "All records")];

    /// <summary>Current account filter. </summary>
    [ObservableProperty] private PuloniaCooldownFilterOption? _selectedAccount;

    /// <summary>Current plan filter. </summary>
    [ObservableProperty] private PuloniaCooldownFilterOption? _selectedPlan;

    /// <summary>Current status filter. </summary>
    [ObservableProperty] private PuloniaCooldownFilterOption _selectedState;

    /// <summary>Search by route name, directory or material. </summary>
    [ObservableProperty] private string _searchText = string.Empty;

    /// <summary>Counting instructions. </summary>
    [ObservableProperty] private string _countText = string.Empty;

    /// <summary>The current list is empty. </summary>
    public bool IsEmpty => Entries.Count == 0;

    /// <summary>Whether to display account filtering; hidden in fixed account mode. </summary>
    public bool IsAccountFilterVisible => !_isAccountFixed;

    /// <summary>Description of empty list. </summary>
    public string EmptyText => _isAccountFixed && _fixedAccountId is null
        ? "Please select an account first."
        : _all.Count == 0
            ? "There is no route CD record yet. After the map tracking route is successfully executed, the last successful time and next execution time will be recorded here."
            : "No records match the filter criteria.";

    /// <summary>Create an overview and subscribe to account progress changes. </summary>
    /// <param name="session">Edit session. </param>
    public PuloniaRouteCooldownOverviewViewModel(PuloniaPlanEditingSession session)
    {
        _session = session;
        _selectedState = StateOptions[0];
        _session.EnsureCooldownSubscription();
        _session.CooldownsChanged += OnCooldownsChanged;
        Rebuild();
    }

    /// <summary>Unsubscribe; the instance of the account page exists with the program, and is called after the separately created temporary instance is used up. </summary>
    public void Dispose() => _session.CooldownsChanged -= OnCooldownsChanged;

    /// <summary>
    /// The completion record is re-read when the page or tab is displayed (compared by modification time); the account page may be opened before the task schedule page, and the first load of the session is completed first to list the schedule options.
    /// </summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        await _session.InitializeAsync();
        await _session.ReloadCooldownsAsync();
    }

    /// <summary>
    /// Fixed to one account: Only the completion records of this account are listed, account filtering is hidden, and plan, status, and keyword filtering are as usual; empty means that the account has not been selected, and the list is empty.
    /// Called when switching the selected account on the account page.
    /// </summary>
    /// <param name="accountId">Account ID to be fixed. </param>
    public void SetFixedAccount(string? accountId)
    {
        if (_isAccountFixed && _fixedAccountId == accountId) return;
        var wasFixed = _isAccountFixed;
        _isAccountFixed = true;
        _fixedAccountId = accountId;
        if (!wasFixed) OnPropertyChanged(nameof(IsAccountFilterVisible));
        Rebuild();
    }

    /// <summary>Filter by plan; empty means all plans. If the planning option has not been established yet, it will be applied at the next rebuild. </summary>
    /// <param name="planId">Plan ID. </param>
    public void SetPlanFilter(string? planId)
    {
        _requestedPlanId = planId;
        if (PlanOptions.FirstOrDefault(option => option.Key == planId) is not { } option)
            return;
        _requestedPlanId = null;
        SelectedPlan = option;
    }

    /// <summary>Clear the selected records in the list. </summary>
    /// <param name="selected">The selected item in the list. </param>
    [RelayCommand]
    private async Task ClearSelectedAsync(IList? selected)
    {
        var keys = selected?.OfType<PuloniaRouteCooldownEntryViewModel>().Select(entry => entry.Key).Distinct().ToArray() ?? [];
        if (keys.Length == 0)
        {
            _session.ReportStatus("Please first select the records you want to clear in the Route CD list.");
            return;
        }
        await _session.ClearCooldownRecordsAsync(keys, "Select route");
    }

    /// <summary>Clear all currently filtered records; you can first filter by plan, account or material to achieve clearing by plan, account or material. </summary>
    [RelayCommand]
    private async Task ClearFilteredAsync()
    {
        var keys = Entries.Select(entry => entry.Key).Distinct().ToArray();
        if (keys.Length == 0) return;
        await _session.ClearCooldownRecordsAsync(keys, "All routes in the current list");
    }

    /// <summary>Rebuild the list after completing record re-reading. </summary>
    private void OnCooldownsChanged(object? sender, EventArgs e) => Rebuild();

    /// <summary>Create all records and filtering options from the completion records of each account read in the session, retaining the original selections. </summary>
    private void Rebuild()
    {
        var now = DateTimeOffset.UtcNow;
        var accounts = _session.CooldownAccounts;
        // The fixed account mode only takes the records of this account, and the count and empty list description are calculated based on this account.
        var sources = _isAccountFixed ? accounts.Where(item => item.Account.Id == _fixedAccountId) : accounts;
        // Each account calculates the status under the recording time rules according to its own server time zone.
        _all = sources.SelectMany(item => item.Completions.Completions.Select(completion =>
                new PuloniaRouteCooldownEntryViewModel(completion, item.Account.Id, item.Account.Name,
                    PuloniaServerTime.GetUtcOffsetMinutes(item.Account.ServerTimeZone), now)))
            .ToList();
        _isRebuilding = true;
        try
        {
            // 1. Account: all accounts + each account in the account directory (the order is consistent with the account list)
            var accountKey = SelectedAccount?.Key;
            AccountOptions.Clear();
            AccountOptions.Add(new PuloniaCooldownFilterOption(null, "All accounts"));
            foreach (var (account, _) in accounts)
                AccountOptions.Add(new PuloniaCooldownFilterOption(account.Id, account.Name));
            SelectedAccount = AccountOptions.FirstOrDefault(option => option.Key == accountKey) ?? AccountOptions[0];

            // 2. Plans: All plans + Normal plans + One-stop configuration
            var planKey = _requestedPlanId ?? SelectedPlan?.Key;
            PlanOptions.Clear();
            PlanOptions.Add(new PuloniaCooldownFilterOption(null, "All plans"));
            foreach (var document in _session.Documents)
                PlanOptions.Add(new PuloniaCooldownFilterOption(document.Id, document.Name));
            foreach (var document in _session.OneDragonDocuments)
                PlanOptions.Add(new PuloniaCooldownFilterOption(document.Id, "One-stop service:" + document.Name));
            var plan = PlanOptions.FirstOrDefault(option => option.Key == planKey);
            if (plan is not null) _requestedPlanId = null;
            SelectedPlan = plan ?? PlanOptions[0];
        }
        finally
        {
            _isRebuilding = false;
        }
        ApplyFilter();
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>Generate a list based on the current filter: group by material, CD in the group first and sort by next executable time. </summary>
    private void ApplyFilter()
    {
        var planFiles = SelectedPlan?.Key is { } planId
            && _session.AllDocuments.FirstOrDefault(document => document.Id == planId) is { } plan
            ? _session.GetCooldownFileSet(plan) : null;
        var keyword = SearchText.Trim();
        // When an account is fixed, _all already contains only this account, and account filtering is no longer used.
        var filtered = _all.Where(entry =>
                (_isAccountFixed || SelectedAccount?.Key is not { } accountId || entry.Key.AccountId == accountId)
                && (planFiles is null || planFiles.Contains(entry.Completion.Route))
                && (SelectedState.Key != SkippedState || entry.IsSkipped)
                && (keyword.Length == 0 || entry.SearchText.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        // The group header is counted according to the currently displayed records, and the number after filtering is consistent with the list.
        foreach (var group in filtered.GroupBy(entry => entry.Material, StringComparer.Ordinal))
        {
            var items = group.ToArray();
            var header = new PuloniaRouteCooldownGroupViewModel(group.Key, items);
            foreach (var entry in items) entry.Group = header;
        }
        Entries = filtered
            .OrderBy(entry => entry.Material == "Not recognized" ? 1 : 0).ThenBy(entry => entry.Material, StringComparer.Ordinal)
            .ThenBy(entry => entry.State switch
            {
                PuloniaRouteCooldownState.CoolingDown => 0,
                PuloniaRouteCooldownState.Completed => 1,
                _ => 2
            })
            .ThenBy(entry => entry.NextEligibleAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(entry => entry.Completion.CompletedAt)
            .ToArray();
        var skipped = filtered.Count(entry => entry.IsSkipped);
        CountText = $"show{Entries.Count} / {_all.Count}records, including{skipped}The item will be skipped this time. The remaining time is calculated based on the last successful rule and the account's server time zone;"
                    + "The nodes in the plan are determined according to the current rules and are subject to the task tree mark.";
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>Account screening changes. </summary>
    partial void OnSelectedAccountChanged(PuloniaCooldownFilterOption? value)
    {
        if (!_isRebuilding) ApplyFilter();
    }

    /// <summary>Plan filter changes. </summary>
    partial void OnSelectedPlanChanged(PuloniaCooldownFilterOption? value)
    {
        if (!_isRebuilding) ApplyFilter();
    }

    /// <summary>Status filter changes. </summary>
    partial void OnSelectedStateChanged(PuloniaCooldownFilterOption value)
    {
        if (!_isRebuilding) ApplyFilter();
    }

    /// <summary> Search text changes. </summary>
    partial void OnSearchTextChanged(string value)
    {
        if (!_isRebuilding) ApplyFilter();
    }
}
