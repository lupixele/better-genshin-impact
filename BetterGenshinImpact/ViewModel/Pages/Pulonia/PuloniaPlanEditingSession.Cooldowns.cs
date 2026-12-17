using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The route range used by a plan: the route identity added directly, and the location referenced by the directory; including routes in the reference plan.
/// </summary>
/// <param name="Routes">Route Identity. </param>
/// <param name="Directories">The directory reference corresponds to the route identity prefix. </param>
internal sealed record PuloniaCooldownFileSet(IReadOnlySet<string> Routes, IReadOnlyList<PuloniaCooldownDirectory> Directories)
{
    /// <summary>Whether the route belongs to this plan. </summary>
    public bool Contains(string route)
        => Routes.Contains(route) || Directories.Any(directory =>
            route.StartsWith(directory.RoutePrefix, StringComparison.Ordinal)
            && (directory.Recursive || route.IndexOf('/', directory.RoutePrefix.Length) < 0));
}

/// <summary>
/// The identity of a purgeable completion record: account and route. There is only one completion record per route per account.
/// </summary>
/// <param name="AccountId">Account ID. </param>
/// <param name="Route">Route Identity. </param>
public sealed record PuloniaCooldownRecordKey(string AccountId, string Route);

/// <summary>
/// The interface displays the account selected when routing the CD: name, server offset used by Rikiri, and the completion record for that account.
/// </summary>
/// <param name="Id">Account ID. </param>
/// <param name="Name">Account name. </param>
/// <param name="ServerUtcOffsetMinutes">The minute offset in the account server time zone. </param>
/// <param name="Completions">Completion record for this account. </param>
internal sealed record PuloniaCooldownAccount(string Id, string Name, int ServerUtcOffsetMinutes, PuloniaRouteCompletionIndex Completions);

/// <summary>
/// Route CD mark on the task planning page: Calculate the task tree mark and plan summary based on the completion record of the selected account in the plan and the current rules of the node, and provide an entry to clear the record.
/// Account selection (Overall Design 5.6): When planning to specify an account, this account will be used; when following the current account, it will be the current account of this instance; the Riqie time zone will be the server time zone of the account.
/// The judgment is uniformly called <see cref="PuloniaRouteCooldown.GetStatus"/>; when running, it is still re-judged according to the running account on each node.
/// </summary>
public partial class PuloniaPlanEditingSession
{
    /// <summary>Recalculate the anti-shake time before marking after the rule changes. </summary>
    private const int CooldownRefreshDelayMilliseconds = 500;

    /// <summary>The most recently read account directory, in the same order as the account list. </summary>
    private IReadOnlyList<PuloniaGenshinAccountProfile> _cooldownAccounts = [];

    /// <summary>The most recently read current account ID of this instance; empty when "Undetermined". </summary>
    private string? _currentAccountId;

    /// <summary>Account ID → The latest read completion record. </summary>
    private IReadOnlyDictionary<string, PuloniaRouteCompletionIndex> _completions =
        new Dictionary<string, PuloniaRouteCompletionIndex>(StringComparer.Ordinal);

    /// <summary>The interface temporarily selects the account to be viewed; when it is empty, select according to the running account settings of each plan. </summary>
    private string? _cooldownViewAccountId;

    /// <summary>Whether the account and account progress changes have been subscribed; the session is a singleton, and you can subscribe once. </summary>
    private bool _isCooldownSubscribed;

    /// <summary>The page that is currently visible and requires route CD marking; stop regular refresh after all leave. </summary>
    private readonly HashSet<object> _cooldownMonitorOwners = [];

    /// <summary>Canceling source of scheduled refresh. </summary>
    private CancellationTokenSource? _cooldownMonitorCancellation;

    /// <summary> Anti-shake refresh cancellation source after rule change. </summary>
    private CancellationTokenSource? _cooldownRefreshDelay;

    /// <summary>The most recently read account directory and the completion record of each account for CD overview reuse. </summary>
    internal IReadOnlyList<(PuloniaGenshinAccountProfile Account, PuloniaRouteCompletionIndex Completions)> CooldownAccounts
        => _cooldownAccounts.Select(account => (account, _completions.GetValueOrDefault(account.Id) ?? PuloniaRouteCompletionIndex.Empty))
            .ToArray();

    /// <summary>The most recently read account directory (excluding completion records), for the "CD by Account" selector to list options; empty if it has not been read yet. </summary>
    internal IReadOnlyList<PuloniaGenshinAccountProfile> CooldownAccountProfiles => _cooldownAccounts;

    /// <summary>The interface temporarily selects the account ID to view; if it is empty, it means that it is set according to the running account of each plan. </summary>
    internal string? CooldownViewAccountId => _cooldownViewAccountId;

    /// <summary>Fired (on the UI thread) after logging is completed or the account is reread. </summary>
    internal event EventHandler? CooldownsChanged;

    /// <summary>
    /// Register when the page is visible: subscribe to account progress changes, anti-shake recalculation marks after editing, and compare the modification time of the completed record every minute (writing of other instances)
    /// and refresh the remaining time; the first read is called by the page after it is scheduled to load <see cref="ReloadCooldownsAsync"/>.
    /// </summary>
    /// <param name="owner">Registered page view model. </param>
    internal void StartCooldownMonitor(object owner)
    {
        _cooldownMonitorOwners.Add(owner);
        EnsureCooldownSubscription();
        if (_cooldownMonitorCancellation is not null || Application.Current?.Dispatcher is not { } dispatcher)
            return;
        _cooldownMonitorCancellation = new CancellationTokenSource();
        _ = MonitorCooldownsAsync(dispatcher, _cooldownMonitorCancellation.Token);
    }

    /// <summary>Log out when the page leaves; stop regular refresh after the last page leaves. </summary>
    /// <param name="owner">The page view model registered before. </param>
    internal void StopCooldownMonitor(object owner)
    {
        if (!_cooldownMonitorOwners.Remove(owner) || _cooldownMonitorOwners.Count > 0
            || _cooldownMonitorCancellation is not { } cancellation)
            return;
        cancellation.Cancel();
        cancellation.Dispose();
        _cooldownMonitorCancellation = null;
    }

    /// <summary>Subscribe to changes in account progress, account directory, and current account; this process writes or clears records, modifies accounts, and then reads again. </summary>
    internal void EnsureCooldownSubscription()
    {
        if (_isCooldownSubscribed) return;
        AccountService.AccountProgressChanged += OnAccountProgressChanged;
        AccountService.AccountsChanged += OnAccountsChanged;
        AccountService.CurrentAccountChanged += OnCurrentAccountChanged;
        _isCooldownSubscribed = true;
    }

    /// <summary>
    /// The interface temporarily selects the account to view the route CD (if it is empty, it is set according to the running account of each plan), and recalculates the mark; the plan and instance settings are not modified.
    /// </summary>
    /// <param name="accountId">The account ID to view; empty to restore the scheduled settings. </param>
    internal void SetCooldownViewAccount(string? accountId)
    {
        if (_cooldownViewAccountId == accountId) return;
        _cooldownViewAccountId = accountId;
        RefreshCooldownBadges();
        CooldownsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Reread the account directory, the current account of this instance, and the completion records of each account (cached according to the file modification time, and do not reread if it has not changed), then refresh the mark and notify the CD overview;
    /// The last result is retained when the read fails.
    /// </summary>
    internal async Task ReloadCooldownsAsync()
    {
        try
        {
            var settings = await AccountService.LoadAccountsAsync();
            var currentAccountId = await AccountService.GetCurrentAccountIdAsync(AccountService.CurrentInstanceKey);
            var completions = new Dictionary<string, PuloniaRouteCompletionIndex>(StringComparer.Ordinal);
            foreach (var account in settings.Accounts)
            {
                try
                {
                    completions[account.Id] = await AccountService.GetRouteCompletionIndexAsync(account.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // When the completion record of one account cannot be read, it will not affect other accounts, and the last read result will be retained.
                    System.Diagnostics.Debug.WriteLine(ex);
                    completions[account.Id] = _completions.GetValueOrDefault(account.Id) ?? PuloniaRouteCompletionIndex.Empty;
                }
            }
            _cooldownAccounts = settings.Accounts;
            _currentAccountId = currentAccountId;
            _completions = completions;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
        RefreshCooldownBadges();
        CooldownsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A plan displays the account of the route CD: the account temporarily selected on the interface; otherwise, it is the account when the plan specifies the account, and it is the current account of this instance when following the current account;
    /// When neither is available (undetermined or deleted), the account is the first in the list. It is empty when the account directory has not been read.
    /// </summary>
    /// <param name="document">Plan. </param>
    internal PuloniaCooldownAccount? GetCooldownAccount(PuloniaTaskPlanDocumentViewModel document)
        => ResolveCooldownAccount(document, _cooldownViewAccountId);

    /// <summary>
    /// A plan displays the account of the route CD by default according to overall design 5.6, regardless of the temporary selection on the interface: it is the account when the plan specifies the account, and it is the current account of this instance when following the current account;
    /// When neither is available, the account is the first in the list. Pages that don't have a "CD by Account" selector (new one-stop) use it with the "select back to default" judgment. It is empty when the account directory has not been read.
    /// </summary>
    /// <param name="document">Plan. </param>
    internal PuloniaCooldownAccount? GetDefaultCooldownAccount(PuloniaTaskPlanDocumentViewModel document)
        => ResolveCooldownAccount(document, null);

    /// <summary>
    /// Make sure that the account directory and the current account of this instance have been read and subscribed to their changes; if they have been read, they will not be re-read (subsequent changes will trigger re-reading by the subscription).
    /// For pages that do not display route CD markers to be called when positioning by account is required.
    /// </summary>
    internal async Task EnsureCooldownAccountsAsync()
    {
        EnsureCooldownSubscription();
        if (_cooldownAccounts.Count == 0)
            await ReloadCooldownsAsync();
    }

    /// <summary>Select accounts in the order of 5.6: Specify the account to be viewed → Plan to specify the account → Current account of this instance → The first one in the account list. </summary>
    /// <param name="document">Plan. </param>
    /// <param name="viewAccountId">Account temporarily selected on the interface; set according to plan when empty. </param>
    private PuloniaCooldownAccount? ResolveCooldownAccount(PuloniaTaskPlanDocumentViewModel document, string? viewAccountId)
    {
        var accounts = _cooldownAccounts;
        if (accounts.Count == 0) return null;
        var account = Find(viewAccountId) ?? Find(document.Plan.AccountId) ?? Find(_currentAccountId) ?? accounts[0];
        return new PuloniaCooldownAccount(account.Id, account.Name, PuloniaServerTime.GetUtcOffsetMinutes(account.ServerTimeZone),
            _completions.GetValueOrDefault(account.Id) ?? PuloniaRouteCompletionIndex.Empty);

        PuloniaGenshinAccountProfile? Find(string? id) => id is null ? null : accounts.FirstOrDefault(item => item.Id == id);
    }

    /// <summary>Arrange an anti-shake refresh after the planned content changes; it is not calculated when there is no page display mark. </summary>
    private void ScheduleCooldownRefresh()
    {
        if (_cooldownMonitorOwners.Count == 0) return;
        _cooldownRefreshDelay?.Cancel();
        var cancellation = _cooldownRefreshDelay = new CancellationTokenSource();
        _ = RefreshAfterDelayAsync(cancellation);

        async Task RefreshAfterDelayAsync(CancellationTokenSource source)
        {
            try
            {
                await Task.Delay(CooldownRefreshDelayMilliseconds, source.Token);
                RefreshCooldownBadges();
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested)
            {
                // New edits have been rescheduled for refresh.
            }
            finally
            {
                if (ReferenceEquals(_cooldownRefreshDelay, source)) _cooldownRefreshDelay = null;
                source.Dispose();
            }
        }
    }

    /// <summary>
    /// Calculate the route CD mark and plan summary of the common planned task tree: the leaves are determined according to the current rules, grouping and plan reference summary enabled subordinate routes,
    /// Directory references only count for routes that are still on CD in the completed record. Each plan is determined based on the account and server time zone selected by the user.
    /// </summary>
    internal void RefreshCooldownBadges()
    {
        var now = DateTimeOffset.UtcNow;
        var documents = Documents.ToArray();
        var summaries = new Dictionary<string, PuloniaCooldownSummary>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in documents)
            SummarizeDocument(document);

        // Plan summary with caching and cycle protection: when the same plan is referenced in multiple places, it is only calculated once, and circular references in drafts are treated as empty summaries.
        PuloniaCooldownSummary SummarizeDocument(PuloniaTaskPlanDocumentViewModel document)
        {
            if (summaries.TryGetValue(document.Id, out var cached)) return cached;
            if (!visiting.Add(document.Id)) return PuloniaCooldownSummary.Empty;
            // The account directory has not been read yet: the mark is not calculated and will be refreshed after the first read is completed.
            if (GetCooldownAccount(document) is not { } account)
            {
                visiting.Remove(document.Id);
                return PuloniaCooldownSummary.Empty;
            }
            var summary = document.RootNode.Children.Aggregate(PuloniaCooldownSummary.Empty,
                (total, child) => total + SummarizeNode(document, child, account));
            visiting.Remove(document.Id);
            summaries[document.Id] = summary;
            var (text, toolTip) = DescribeDocumentSummary(summary, account);
            document.SetCooldownSummary(text, toolTip);
            return summary;
        }

        PuloniaCooldownSummary SummarizeNode(PuloniaTaskPlanDocumentViewModel document, PuloniaTaskNodeViewModel node,
            PuloniaCooldownAccount account)
        {
            // 1. Map tracking leaves: determined according to the current rules of the node; deactivated leaves still display facts, but are not included in the upper-level summary
            if (node.IsLeaf)
            {
                if (document.ResolveCooldownRule(node) is not { } rule)
                {
                    node.SetCooldownBadge(null, false, null);
                    return PuloniaCooldownSummary.Empty;
                }
                var status = PuloniaRouteCooldown.GetStatus(rule, account.Completions.Find(rule.FileIdentity), now,
                    account.ServerUtcOffsetMinutes);
                var (text, caution, toolTip) = DescribeLeaf(rule, status, account, now);
                node.SetCooldownBadge(text, caution, toolTip);
                return node.IsEffectivelyEnabled
                    ? new PuloniaCooldownSummary(1, status.IsSkipped ? 1 : 0,
                        status.State == PuloniaRouteCooldownState.Unmatched ? 1 : 0,
                        status.IsSkipped ? status.NextEligibleAt : null, false)
                    : PuloniaCooldownSummary.Empty;
            }
            // 2. Plan reference: inherit the summary of the referenced plan itself (excluding the setting override of the outer layer of the reference node, see the run preview for the item-by-item results)
            PuloniaCooldownSummary summary;
            if (node.Model.Source is { Kind: "plan", PlanId: { } planId })
                summary = documents.FirstOrDefault(item => item.Id == planId) is { } target
                    ? SummarizeDocument(target) : PuloniaCooldownSummary.Empty;
            // 3. Directory reference: Do not expand the directory, only determine the route under the directory in the completion record according to this set of rules.
            else if (document.GetCooldownDirectory(node) is { } directory)
                summary = SummarizeDirectory(directory, account, now);
            // 4. Ordinary grouping: summarizing child nodes
            else
                summary = node.Children.Aggregate(PuloniaCooldownSummary.Empty,
                    (total, child) => total + SummarizeNode(document, child, account));
            var group = DescribeGroup(summary);
            node.SetCooldownBadge(group.Text, group.Caution, group.ToolTip);
            return node.IsEffectivelyEnabled ? summary : PuloniaCooldownSummary.Empty;
        }
    }

    /// <summary>
    /// The route identity and directory reference location used by a plan, including the reference plan; used for filtering by plan in the CD overview.
    /// </summary>
    internal PuloniaCooldownFileSet GetCooldownFileSet(PuloniaTaskPlanDocumentViewModel document)
    {
        var routes = new HashSet<string>(StringComparer.Ordinal);
        var directories = new List<PuloniaCooldownDirectory>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        Collect(document);
        return new PuloniaCooldownFileSet(routes, directories);

        void Collect(PuloniaTaskPlanDocumentViewModel current)
        {
            if (!visited.Add(current.Id)) return;
            foreach (var node in current.EnumerateNodes())
            {
                if (current.ResolveCooldownRule(node) is { } rule)
                    routes.Add(rule.FileIdentity);
                else if (current.GetCooldownDirectory(node) is { } directory)
                    directories.Add(directory);
                else if (node.Model.Source is { Kind: "plan", PlanId: { } planId }
                         && AllDocuments.FirstOrDefault(item => item.Id == planId) is { } target)
                    Collect(target);
            }
        }
    }

    /// <summary>
    /// Attach status of plan selected accounts to route CD form, clear entry and cross plan rule differences; only process map tracking leaves.
    /// </summary>
    /// <param name="draft">Draft form. </param>
    /// <param name="node">The edited leaf. </param>
    internal void AttachCooldownStatus(PuloniaRouteCooldownViewModel draft, PuloniaTaskNodeViewModel node)
    {
        if (!node.IsLeaf || node.Document.ResolveCooldownRule(node) is not { } rule
            || GetCooldownAccount(node.Document) is not { } initial)
            return;
        var key = new PuloniaCooldownRecordKey(initial.Id, rule.FileIdentity);
        draft.SetStatus(DescribeStatus(), Current().Completions.Find(key.Route) is null ? null : ClearAsync);
        draft.SetConflict(FindRuleConflict(node, rule));

        // After clearing, the completed records will be read again, and the status will be described according to the latest reading results.
        PuloniaCooldownAccount Current() => GetCooldownAccount(node.Document) is { Id: var id } account && id == key.AccountId
            ? account : initial;

        string DescribeStatus()
        {
            var account = Current();
            var status = PuloniaRouteCooldown.GetStatus(rule, account.Completions.Find(key.Route), DateTimeOffset.UtcNow,
                account.ServerUtcOffsetMinutes);
            var lines = new List<string>
            {
                $"{PuloniaCooldownText.Account(account.Name)}：{PuloniaCooldownText.State(status.State)}",
                status.Completion is null ? "Last success: no record" : "Last success:" + PuloniaCooldownText.Time(status.LastSuccessAt)
            };
            if (status.NextEligibleAt is { } next)
                lines.Add("Can be executed next time:" + PuloniaCooldownText.Time(next));
            return string.Join("\n", lines);
        }

        async Task<(string Status, bool HasRecord)> ClearAsync()
        {
            await ClearCooldownRecordsAsync([key], $"“{node.Name}”");
            return (DescribeStatus(), Current().Completions.Find(key.Route) is not null);
        }
    }

    /// <summary>After confirmation, clear the specified completion record (can cross accounts) and re-read; return the number of deleted entries. </summary>
    /// <param name="keys">The record to be cleared. </param>
    /// <param name="description">Confirm the description of the object to be cleared in the box. </param>
    internal async Task<int> ClearCooldownRecordsAsync(IReadOnlyCollection<PuloniaCooldownRecordKey> keys, string description)
    {
        if (keys.Count == 0) return 0;
        var answer = await ThemedMessageBox.ShowAsync(
            $"Clear {description} route CD records (out of {keys.Count})? \n\nAfter clearing, these routes will be executed in the next run; the success records in the run history will not be affected; this operation cannot be undone.",
            "Clear route CD record", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return 0;
        try
        {
            var removed = 0;
            // Completed records are stored by account: each account is read and modified in the write lock.
            foreach (var group in keys.GroupBy(key => key.AccountId, StringComparer.Ordinal))
                removed += await AccountService.ClearRouteCompletionsAsync(group.Key,
                    group.Select(key => key.Route).Distinct(StringComparer.Ordinal).ToArray());
            await ReloadCooldownsAsync();
            ReportStatus($"CD records for {removed} routes have been cleared and will run as normal next time these routes are run.");
            return removed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException
                                       or PuloniaTaskValidationException or Newtonsoft.Json.JsonException)
        {
            var message = "Clearing route CD records failed:" + ex.Message;
            ReportStatus(message);
            await ThemedMessageBox.ErrorAsync(message, "Unable to clear route CD record");
            return 0;
        }
    }

    /// <summary>Account progress changes come from the writing thread, and are read again after switching to the UI thread. </summary>
    private void OnAccountProgressChanged(object? sender, PuloniaAccountProgressChangedEventArgs e) => ReloadOnDispatcher();

    /// <summary>Read again after the account directory changes (add, delete, rename, modify server). </summary>
    private void OnAccountsChanged(object? sender, EventArgs e) => ReloadOnDispatcher();

    /// <summary>After the current account in this example changes, the plan of the current account will be changed to the new account display. </summary>
    private void OnCurrentAccountChanged(object? sender, PuloniaCurrentAccountChangedEventArgs e)
    {
        if (e.InstanceKey == AccountService.CurrentInstanceKey)
            ReloadOnDispatcher();
    }

    /// <summary>Reread the completion record on the UI thread; the UI is no longer accessed during program shutdown. </summary>
    private void ReloadOnDispatcher()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        _ = dispatcher.InvokeAsync(ReloadCooldownsAsync);
    }

    /// <summary>
    /// The page is re-read every minute while the page is visible (compared by modification time to find writes from other instances), and the remaining time and expiration status are refreshed; the UI is no longer accessed after exiting.
    /// </summary>
    private async Task MonitorCooldownsAsync(Dispatcher dispatcher, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                await dispatcher.InvokeAsync(ReloadCooldownsAsync, DispatcherPriority.Background, ct).Task.Unwrap()
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || dispatcher.HasShutdownStarted) { }
        catch (Exception ex)
        {
            // Refresh failure must not become an unhandled exception; it will be recalculated next time you enter the page.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    /// <summary>Directory reference: Determine the route under the directory in the account completion record according to this set of rules, and only count the items that will be skipped. </summary>
    private static PuloniaCooldownSummary SummarizeDirectory(PuloniaCooldownDirectory directory, PuloniaCooldownAccount account,
        DateTimeOffset now)
    {
        var skipped = 0;
        DateTimeOffset? earliest = null;
        foreach (var completion in account.Completions.EnumerateUnder(directory.RoutePrefix, directory.Recursive))
        {
            PuloniaRouteCooldownStatus status;
            try
            {
                status = PuloniaRouteCooldown.GetStatus(
                    PuloniaRouteCooldown.ResolveFromFileIdentity(completion.Route, directory.Setting), completion, now,
                    account.ServerUtcOffsetMinutes);
            }
            catch (PuloniaTaskValidationException)
            {
                // If the setting is invalid, an error will be reported when running the preparation, which will not be counted here.
                continue;
            }
            if (!status.IsSkipped) continue;
            skipped++;
            if (status.NextEligibleAt is { } next && (earliest is null || next < earliest)) earliest = next;
        }
        return new PuloniaCooldownSummary(0, skipped, 0, earliest, true);
    }

    /// <summary>Leaf mark: The remaining time is displayed in the CD, the one-time display is completed, and the prompt color is used if it is not recognized; executable and unchecked are not displayed. </summary>
    private static (string? Text, bool Caution, string? ToolTip) DescribeLeaf(PuloniaRouteRefreshRule rule,
        PuloniaRouteCooldownStatus status, PuloniaCooldownAccount account, DateTimeOffset now)
    {
        var text = status.State switch
        {
            PuloniaRouteCooldownState.CoolingDown when status.NextEligibleAt is { } next => "CD Medium ·" + PuloniaCooldownText.Remaining(next, now),
            PuloniaRouteCooldownState.Completed => "Completed",
            PuloniaRouteCooldownState.Unmatched => "CD not recognized",
            _ => null
        };
        if (text is null) return (null, false, null);
        var lines = new List<string>
        {
            $"Route CD ({PuloniaCooldownText.Account(account.Name)}): {PuloniaCooldownText.State(status.State)}",
            $"rule:{rule.MaterialName ?? "Not recognized"} · {rule.Description}"
        };
        if (status.LastSuccessAt is { } last) lines.Add("Last success:" + PuloniaCooldownText.Time(last));
        if (status.NextEligibleAt is { } eligible) lines.Add("Can be executed next time:" + PuloniaCooldownText.Time(eligible));
        if (status.State == PuloniaRouteCooldownState.Unmatched)
            lines.Add("There are no known material or category directories in the path and will not be skipped after success; a custom cycle can be selected in 'Sharing Settings → Route CD'.");
        else
            lines.Add("This run will be skipped; the record can be cleared in 'Shared Settings → Route CD'.");
        return (text, status.State == PuloniaRouteCooldownState.Unmatched, string.Join("\n", lines));
    }

    /// <summary>Summary tags for groupings, directory references, and plan references. </summary>
    private static (string? Text, bool Caution, string? ToolTip) DescribeGroup(PuloniaCooldownSummary summary)
    {
        var text = summary.Skipped > 0
            ? summary.HasDirectory ? $"{summary.Skipped} items on CD" : $"{summary.Skipped}/{summary.Total}in CD"
            : summary.Unmatched > 0 ? $"{summary.Unmatched} items not recognized CD" : null;
        if (text is null) return (null, false, null);
        var lines = new List<string>
        {
            $"Subordinate enabled route:{(summary.HasDirectory ? "known" : "")}{summary.Total}Article, will be skipped this time{summary.Skipped}strips (on CD or completed in one go),"
            + $"Refresh rules not recognized {summary.Unmatched}"
        };
        if (summary.EarliestNext is { } next) lines.Add("The earliest executable:" + PuloniaCooldownText.Time(next));
        if (summary.HasDirectory) lines.Add("Directory references are not expanded and only records still on the CD are counted; use 'Preview this execution' for itemized results.");
        return (text, summary.Skipped == 0, string.Join("\n", lines));
    }

    /// <summary>Plan summary at the top of the mission tab; hidden when there is no map to follow the route. </summary>
    private static (string? Text, string? ToolTip) DescribeDocumentSummary(PuloniaCooldownSummary summary, PuloniaCooldownAccount account)
    {
        if (summary.Total == 0 && !summary.HasDirectory) return (null, null);
        var parts = new List<string>();
        if (summary.Skipped > 0) parts.Add($"This time {summary.Skipped} items will be skipped due to CD");
        if (summary.Unmatched > 0) parts.Add($"{summary.Unmatched} unrecognized refresh rules");
        var text = "Route CD:" + (parts.Count == 0 ? "Enabled routes can be executed" : string.Join(" · ", parts));
        var toolTip = $"{PuloniaCooldownText.Account(account.Name)}. Calculated based on the planned running account and the current rules of each node; when running to each node, it will be re-determined based on the running account."
                      + (summary.EarliestNext is { } next ? "\nEarliest executable:" + PuloniaCooldownText.Time(next) : string.Empty)
                      + (summary.HasDirectory ? "\nDirectory references only count for records still on the CD; use 'Preview this execution' for itemized results." : string.Empty);
        return (text, toolTip);
    }

    /// <summary>A prompt will be returned when other nodes on the same route use different rules; the decision is based on the own rules of each node at runtime. </summary>
    private string? FindRuleConflict(PuloniaTaskNodeViewModel node, PuloniaRouteRefreshRule rule)
    {
        foreach (var document in AllDocuments)
        foreach (var other in document.EnumerateNodes())
        {
            if (ReferenceEquals(other, node) || document.ResolveCooldownRule(other) is not { } otherRule
                || otherRule.FileIdentity != rule.FileIdentity || otherRule.Description == rule.Description)
                continue;
                return $"The same route is used in '{document.Name} / {other.Name}' with different rules ({otherRule.Description})."
                   + "The two places share the same completion record, and each is judged according to its own rules.";
        }
        return null;
    }
}
