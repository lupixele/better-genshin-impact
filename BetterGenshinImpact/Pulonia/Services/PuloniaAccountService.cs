using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Account application service: Read and write account directories, instance current accounts and account progress, check references to plans and instance settings before deleting accounts, and publish change notifications.
/// All persistence is delegated to <see cref="PuloniaTaskStore"/>, no direct access to files; completion records are cached by file modification tags.
/// Data stored in other modules according to UID (such as Komaugaya records) can be renamed with the UID and deleted with the account through <see cref="IPuloniaAccountDataHandler"/>.
/// This service does not depend on these modules.
/// </summary>
public sealed class PuloniaAccountService : IPuloniaAccountService
{
    /// <summary>Storage entry for account directory, instance settings and plans. </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>Other modules that store data by UID; empty when not registered. </summary>
    private readonly IReadOnlyList<IPuloniaAccountDataHandler> _dataHandlers;

    /// <summary>Record associated data renaming or deletion failure and other issues that do not block saving. </summary>
    private readonly ILogger<PuloniaAccountService> _logger;

    /// <summary>Protect the reading and writing of UID comparison results; reporting comes from the running thread, and clearing comes from the interface thread. </summary>
    private readonly object _uidCheckGate = new();

    /// <summary>The latest UID comparison result of this instance. </summary>
    private PuloniaUidCheckReport? _lastUidCheck;

    /// <summary>The UIDs that have not been resolved in this instance are inconsistent. </summary>
    private PuloniaUidCheckReport? _uidMismatch;

    /// <summary>Protect <see cref="_completionCache"/>; only do dictionary reading and writing, do not wait for files in the lock. </summary>
    private readonly object _progressGate = new();

    /// <summary>
    /// Account ID → The latest read completion record and the file modification mark before reading; if the mark does not change, it will be reused directly, and the corresponding item will be removed after this process writes it.
    /// </summary>
    private readonly Dictionary<string, (PuloniaFileStamp? Stamp, PuloniaRouteCompletionIndex Index)> _completionCache =
        new(StringComparer.Ordinal);

    /// <inheritdoc />
    public event EventHandler<PuloniaAccountProgressChangedEventArgs>? AccountProgressChanged;

    /// <inheritdoc />
    public string CurrentInstanceKey { get; }

    /// <inheritdoc />
    public event EventHandler? AccountsChanged;

    /// <inheritdoc />
    public event EventHandler<PuloniaCurrentAccountChangedEventArgs>? CurrentAccountChanged;

    /// <inheritdoc />
    public event EventHandler? UidCheckChanged;

    /// <inheritdoc />
    public PuloniaUidCheckReport? LastUidCheck
    {
        get { lock (_uidCheckGate) return _lastUidCheck; }
    }

    /// <inheritdoc />
    public PuloniaUidCheckReport? UidMismatch
    {
        get { lock (_uidCheckGate) return _uidMismatch; }
    }

    /// <summary>
    /// Create an account service.
    /// </summary>
    /// <param name="store">Pulonia Storage</param>
    /// <param name="instanceKeyProvider">The instance key of the current process </param>
    /// <param name="dataHandlers"> Other modules that store data by UID; when it is empty, UID modification and account deletion will not affect other modules </param>
    /// <param name="logger">Log; no record if empty </param>
    public PuloniaAccountService(PuloniaTaskStore store, IPuloniaInstanceKeyProvider instanceKeyProvider,
        IEnumerable<IPuloniaAccountDataHandler>? dataHandlers = null, ILogger<PuloniaAccountService>? logger = null)
    {
        _store = store;
        CurrentInstanceKey = instanceKeyProvider.CurrentInstanceKey;
        _dataHandlers = dataHandlers?.ToArray() ?? [];
        _logger = logger ?? NullLogger<PuloniaAccountService>.Instance;
    }

    /// <inheritdoc />
    public Task<PuloniaGenshinAccountSettings> LoadAccountsAsync(CancellationToken ct = default)
        => _store.LoadAccountSettingsAsync(ct);

    /// <inheritdoc />
    public async Task<PuloniaGenshinAccountSaveResult> SaveAccountsAsync(PuloniaGenshinAccountSettings settings,
        IReadOnlyDictionary<string, (string UserName, string Password)> credentials, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // 1. Find the accounts that were deleted this time, the accounts with cleared UIDs, and the accounts with changed UIDs, and only check the references for them.
        var previous = await _store.LoadAccountSettingsAsync(ct).ConfigureAwait(false);
        // Duplicate or missing accounts will be uniformly reported errors by the storage layer. Here they are only collected by ID, and no other exceptions will be thrown in advance due to format issues.
        var next = new Dictionary<string, PuloniaGenshinAccountProfile>(StringComparer.Ordinal);
        foreach (var account in settings.Accounts ?? [])
            if (account?.Id is { } id) next.TryAdd(id, account);
        var removed = previous.Accounts.Where(account => !next.ContainsKey(account.Id)).ToArray();
        var uidCleared = previous.Accounts.Where(account => account.Uid is not null
            && next.TryGetValue(account.Id, out var edited) && string.IsNullOrEmpty(edited.Uid)).ToArray();
        // Accounts that originally had a UID but were changed to other UIDs or cleared this time; empty strings are treated as cleared (the storage layer will reject empty strings separately)
        var uidChanges = previous.Accounts
            .Select(account => (Account: account, NewUid: next.TryGetValue(account.Id, out var edited)
                ? (string.IsNullOrEmpty(edited.Uid) ? null : edited.Uid)
                : account.Uid))
            .Where(change => change.Account.Uid is not null && change.NewUid != change.Account.Uid)
            .Select(change => new UidChange(change.Account, change.Account.Uid!, change.NewUid))
            .ToArray();
        // 2. The reference check and the save are not in the same write lock. The narrow race condition in which another instance adds a reference after the check and before the save is not handled. At worst, the run preparation reports "Account does not exist".
        if (FindOccupancyBlocker(removed) is { } occupancyBlocker)
            throw new InvalidOperationException(occupancyBlocker);
        if (await FindPlanBlockerAsync(removed.Concat(uidCleared).ToArray(), ct).ConfigureAwait(false) is { } planBlocker)
            throw new InvalidOperationException(planBlocker);
        if (await FindInstanceBlockerAsync(removed, ct).ConfigureAwait(false) is { } instanceBlocker)
            throw new InvalidOperationException(instanceBlocker);
        // 3. Data stored by other modules according to UID: If the UID modification will make the data have nowhere to put or conflict with existing data, it will be rejected and not saved.
        if (await FindDataBlockerAsync(uidChanges, ct).ConfigureAwait(false) is { } dataBlocker)
            throw new InvalidOperationException(dataBlocker);
        // 4. Entrust the storage layer to verify the directory structure, check revisions and save according to "Save directory first, write credentials later"
        var result = await _store.SaveAccountSettingsAsync(settings, credentials, ct).ConfigureAwait(false);
        // 5. The directory has been saved, and the associated data will be renamed with the UID and deleted with the account; if it fails, the directory will not be rolled back and will be returned to the account page as a warning.
        var dataWarning = await ApplyDataChangesAsync(uidChanges, removed).ConfigureAwait(false);
        AccountsChanged?.Invoke(this, EventArgs.Empty);
        return dataWarning is null ? result : result with { DataWarning = dataWarning };
    }

    /// <inheritdoc />
    public async Task<string?> CheckAccountRemovalAsync(string accountId, CancellationToken ct = default)
    {
        var accounts = await _store.LoadAccountSettingsAsync(ct).ConfigureAwait(false);
        if (accounts.Accounts.SingleOrDefault(account => account.Id == accountId) is not { } target)
            return null;
        return FindOccupancyBlocker([target])
               ?? await FindPlanBlockerAsync([target], ct).ConfigureAwait(false)
               ?? await FindInstanceBlockerAsync([target], ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IDisposable? TryAcquireAccountOccupancy(string accountId, string? runId, out PuloniaLockOwner? occupant)
        => _store.TryAcquireAccountOccupancy(accountId, new PuloniaLockOwner
        {
            InstanceKey = CurrentInstanceKey, RunId = runId, ProcessId = Environment.ProcessId, StartedAt = DateTimeOffset.UtcNow
        }, out occupant);

    /// <inheritdoc />
    public PuloniaLockOwner? GetAccountOccupant(string accountId) => _store.GetAccountOccupant(accountId);

    /// <inheritdoc />
    public bool IsInstanceOnline(string instanceKey) => instanceKey == CurrentInstanceKey || _store.IsInstanceOnline(instanceKey);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListOtherOnlineInstancesUsingAccountAsync(string accountId, CancellationToken ct = default)
    {
        var instances = await _store.ListInstanceSettingsAsync(ct).ConfigureAwait(false);
        return instances.Items
            .Where(item => item.Settings.CurrentAccountId == accountId)
            .Select(item => PuloniaInstanceKey.TryFromDirectoryName(item.DirectoryName))
            .OfType<string>()
            .Where(key => key != CurrentInstanceKey && _store.IsInstanceOnline(key))
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PuloniaAccountPlanUsage>> ListPlansSpecifyingAccountAsync(string accountId,
        CancellationToken ct = default)
    {
        var plans = await _store.ListPlansWithFailuresAsync(ct).ConfigureAwait(false);
        return plans.Items.Where(plan => plan.AccountId == accountId)
            .Select(plan => new PuloniaAccountPlanUsage(plan.Id, plan.Name, plan.Purpose))
            .OrderBy(plan => plan.Purpose).ThenBy(plan => plan.PlanName, StringComparer.CurrentCulture)
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<PuloniaAccountRemovalImpact> DescribeAccountRemovalAsync(string accountId, CancellationToken ct = default)
    {
        var settings = await _store.LoadAccountSettingsAsync(ct).ConfigureAwait(false);
        if (settings.Accounts.FirstOrDefault(account => account.Id == accountId) is not { } target)
            return new PuloniaAccountRemovalImpact(0, 0, false, 0, []);
        // 1. Pulonia’s own data: completion records, number of boss rewards, credentials, and images that are no longer referenced
        var completions = (await ListRouteCompletionsAsync(accountId, ct).ConfigureAwait(false)).Count;
        var bossRewards = await _store.CountBossRewardEntriesAsync(accountId, ct).ConfigureAwait(false);
        var images = _store.ListRemovableAccountImages(target, settings.Accounts).Count;
        // 2. Data stored by UID in other modules: will not be listed if the read fails, but will be tried as usual when deleting.
        var others = new List<string>();
        if (target.Uid is { } uid)
        {
            foreach (var handler in _dataHandlers)
            {
                try
                {
                    if (await handler.HasDataAsync(uid, ct).ConfigureAwait(false))
                        others.Add(handler.DataName);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Failed to read {Data} of account {Account}", accountId, handler.DataName);
                }
            }
        }
        return new PuloniaAccountRemovalImpact(completions, bossRewards, target.CredentialReference is not null, images, others);
    }

    /// <summary>
    /// Reject when the account to be deleted is occupied by a run (or test switch): deletion will also delete its progress directory, and the completion record of the running run will also be written.
    /// </summary>
    /// <param name="accounts">Account </param> to be deleted
    /// <returns>Rejection reason; null if there is no obstacle</returns>
    private string? FindOccupancyBlocker(IReadOnlyCollection<PuloniaGenshinAccountProfile> accounts)
    {
        foreach (var account in accounts)
        {
            if (_store.GetAccountOccupant(account.Id) is { } occupant)
                return $"Account '{account.Name}' is running on {DescribeOccupant(occupant)}, please wait until it ends before deleting it.";
        }
        return null;
    }

    /// <summary>
    /// Description of the occupier, such as "Yun Yuanshen · a (run run_...)"; when the file content cannot be read, it is "another instance".
    /// </summary>
    /// <param name="occupant">Occupier</param>
    internal static string DescribeOccupant(PuloniaLockOwner occupant)
    {
        if (string.IsNullOrEmpty(occupant.InstanceKey))
            return "another instance";
        var instance = PuloniaInstanceKey.Describe(occupant.InstanceKey);
        return occupant.RunId is { } runId ? $"{instance} (running {runId})" : instance;
    }

    /// <inheritdoc />
    public async Task<string?> GetCurrentAccountIdAsync(string instanceKey, CancellationToken ct = default)
        => (await _store.LoadInstanceSettingsAsync(instanceKey, ct).ConfigureAwait(false)).CurrentAccountId;

    /// <inheritdoc />
    public async Task<PuloniaGenshinAccountProfile?> GetCurrentAccountAsync(string instanceKey, CancellationToken ct = default)
    {
        if (await GetCurrentAccountIdAsync(instanceKey, ct).ConfigureAwait(false) is not { } accountId)
            return null;
        // When the account referenced by the setting is no longer in the directory (for example, it has been manually modified), it is also regarded as "undetermined" and other accounts are not guessed.
        var accounts = await _store.LoadAccountSettingsAsync(ct).ConfigureAwait(false);
        return accounts.Accounts.SingleOrDefault(account => account.Id == accountId);
    }

    /// <inheritdoc />
    public async Task SetCurrentAccountAsync(string instanceKey, string? accountId, CancellationToken ct = default)
    {
        await _store.SaveInstanceCurrentAccountAsync(instanceKey, accountId, ct).ConfigureAwait(false);
        // After the current account in this example is modified, the previous comparison results no longer describe the new current account and are cleared together (the inconsistency prompt is removed).
        if (instanceKey == CurrentInstanceKey)
            ClearUidCheck();
        CurrentAccountChanged?.Invoke(this, new PuloniaCurrentAccountChangedEventArgs(instanceKey, accountId));
    }

    /// <inheritdoc />
    public Task<PuloniaTaskFileListResult<PuloniaInstanceSettingsEntry>> ListInstanceSettingsAsync(CancellationToken ct = default)
        => _store.ListInstanceSettingsAsync(ct);

    /// <inheritdoc />
    public void ReportUidCheck(string accountId, PuloniaTaskUidCheck result, string? observedUid)
    {
        ArgumentException.ThrowIfNullOrEmpty(accountId);
        var report = new PuloniaUidCheckReport(accountId, result,
            result == PuloniaTaskUidCheck.Mismatched ? observedUid : null, DateTimeOffset.UtcNow);
        lock (_uidCheckGate)
        {
            _lastUidCheck = report;
            // If they are consistent, resolve the inconsistency; if they are inconsistent, note it down; no comparison (the UID cannot be read) does not mean that the accounts have been matched, and the original inconsistency is retained.
            if (result == PuloniaTaskUidCheck.Matched)
                _uidMismatch = null;
            else if (result == PuloniaTaskUidCheck.Mismatched)
                _uidMismatch = report;
        }
        UidCheckChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PuloniaRouteCompletion>> ListRouteCompletionsAsync(string accountId, CancellationToken ct = default)
        => (await GetRouteCompletionIndexAsync(accountId, ct).ConfigureAwait(false)).Completions;

    /// <inheritdoc />
    public async Task<PuloniaRouteCompletionIndex> GetRouteCompletionIndexAsync(string accountId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(accountId);
        // 1. Get the modification mark first and then read the content: When the file is replaced during reading, the new content is cached with the old mark. The next time it is compared, it must be reread to avoid missing changes.
        var stamp = _store.GetRouteCompletionsStamp(accountId);
        lock (_progressGate)
        {
            if (_completionCache.TryGetValue(accountId, out var cached) && cached.Stamp == stamp)
                return cached.Index;
        }
        // 2. Mark changes (including writes by other instances) or first read: reread and index
        var index = stamp is null
            ? PuloniaRouteCompletionIndex.Empty
            : new PuloniaRouteCompletionIndex(await _store.ReadRouteCompletionsAsync(accountId, ct).ConfigureAwait(false));
        lock (_progressGate)
            _completionCache[accountId] = (stamp, index);
        return index;
    }

    /// <inheritdoc />
    public async Task<bool> RecordRouteCompletionAsync(string accountId, PuloniaRouteCompletion completion, CancellationToken ct = default)
    {
        bool written;
        try { written = await _store.PutRouteCompletionAsync(accountId, completion, ct).ConfigureAwait(false); }
        finally { InvalidateCompletions(accountId); }
        if (written)
            AccountProgressChanged?.Invoke(this, new PuloniaAccountProgressChangedEventArgs(accountId));
        return written;
    }

    /// <inheritdoc />
    public async Task<int> ClearRouteCompletionsAsync(string accountId, IReadOnlyCollection<string> routes, CancellationToken ct = default)
    {
        int removed;
        try { removed = await _store.RemoveRouteCompletionsAsync(accountId, routes, ct).ConfigureAwait(false); }
        finally { InvalidateCompletions(accountId); }
        if (removed > 0)
            AccountProgressChanged?.Invoke(this, new PuloniaAccountProgressChangedEventArgs(accountId));
        return removed;
    }

    /// <inheritdoc />
    public Task<int> GetBossRewardCountAsync(string accountId, string planId, string taskId, string resetId,
        CancellationToken ct = default)
        => _store.ReadBossRewardCountAsync(accountId, planId, taskId, resetId, ct);

    /// <inheritdoc />
    public async Task<int> IncrementBossRewardCountAsync(string accountId, string planId, string taskId, string resetId,
        CancellationToken ct = default)
    {
        var count = await _store.IncrementBossRewardCountAsync(accountId, planId, taskId, resetId, ct).ConfigureAwait(false);
        AccountProgressChanged?.Invoke(this, new PuloniaAccountProgressChangedEventArgs(accountId));
        return count;
    }

    /// <summary>The cache item is removed after writing or clearing by this process (it is also removed when the writing fails, the file may have been partially changed), and the file is re-established next time it is read. </summary>
    /// <param name="accountId">Account ID</param>
    private void InvalidateCompletions(string accountId)
    {
        lock (_progressGate)
            _completionCache.Remove(accountId);
    }

    /// <summary>Clear the UID comparison result of this instance; the event will not be triggered when there is no result. </summary>
    private void ClearUidCheck()
    {
        lock (_uidCheckGate)
        {
            if (_lastUidCheck is null && _uidMismatch is null)
                return;
            _lastUidCheck = null;
            _uidMismatch = null;
        }
        UidCheckChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Check that these accounts are still designated by the plan; the accounts designated by the plan must exist and have UIDs filled in. If the planned file cannot be read, the reference cannot be confirmed and the application will be rejected as well.
    /// </summary>
    /// <param name="accounts">Account </param> will be deleted or cleared with UID
    /// <param name="ct">Cancel token</param>
    /// <returns>Rejection reason; null if there is no obstacle</returns>
    private async Task<string?> FindPlanBlockerAsync(IReadOnlyCollection<PuloniaGenshinAccountProfile> accounts, CancellationToken ct)
    {
        if (accounts.Count == 0)
            return null;
        var plans = await _store.ListPlansWithFailuresAsync(ct).ConfigureAwait(false);
        if (plans.Failures.Count > 0)
            return "There are plan files that cannot be read. It is currently not possible to confirm that the account is not designated by the plan. Please repair or remove these files first:"
                   + string.Join("；", plans.Failures);
        foreach (var account in accounts)
        {
            var users = plans.Items.Where(plan => plan.AccountId == account.Id).Select(plan => "“" + plan.Name + "”").ToArray();
            if (users.Length > 0)
                return $"Plan {string.Join('、', users)} specifies account '{account.Name}', please first change these plans to other accounts or follow the current account.";
        }
        return null;
    }

    /// <summary>
    /// Check whether the account to be deleted is the current account of an instance; if there are instance settings that cannot be read out, it cannot be confirmed and will be rejected as well.
    /// </summary>
    /// <param name="accounts">Account </param> to be deleted
    /// <param name="ct">Cancel token</param>
    /// <returns>Rejection reason; null if there is no obstacle</returns>
    private async Task<string?> FindInstanceBlockerAsync(IReadOnlyCollection<PuloniaGenshinAccountProfile> accounts, CancellationToken ct)
    {
        if (accounts.Count == 0)
            return null;
        var instances = await _store.ListInstanceSettingsAsync(ct).ConfigureAwait(false);
        if (instances.Failures.Count > 0)
            return "Some instance setting files cannot be read, and it is temporarily impossible to confirm that the account is not the current account of an instance. Please repair or remove these files first:"
                   + string.Join("；", instances.Failures);
        foreach (var account in accounts)
        {
            var users = instances.Items.Where(item => item.Settings.CurrentAccountId == account.Id)
                .Select(item => PuloniaInstanceKey.DescribeDirectory(item.DirectoryName)).ToArray();
            if (users.Length > 0)
                return $"Account '{account.Name}' is the current account of {string.Join('、', users)}. Please change these instances to other accounts first.";
        }
        return null;
    }

    /// <summary>
    /// Please check each associated data module for UID modification; if any module refuses, return the reason with the account name. Narrow race conditions between checking and saving are not handled,
    /// If the rename fails after saving, <see cref="ApplyDataChangesAsync"/> is returned as a warning.
    /// </summary>
    /// <param name="changes">Accounts that originally had a UID, were changed to other UIDs this time, or were cleared </param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Rejection reason; null if there is no obstacle</returns>
    private async Task<string?> FindDataBlockerAsync(IReadOnlyCollection<UidChange> changes, CancellationToken ct)
    {
        foreach (var change in changes)
        foreach (var handler in _dataHandlers)
        {
            if (await handler.CheckUidChangeAsync(change.OldUid, change.NewUid, ct).ConfigureAwait(false) is { } reason)
                return $"The UID of account '{change.Account.Name}' cannot be modified: {reason}";
        }
        return null;
    }

    /// <summary>
    /// After the directory is successfully saved, the associated data module is notified one by one: the rename data of the account whose UID has been changed to a new value, and the deletion data of the account that has been deleted and has a UID.
    /// The directory has been saved and this step no longer responds to cancellation; a single item failure is logged and other items continue to be processed.
    /// </summary>
    /// <param name="changes">Accounts that originally had a UID, were changed to other UIDs this time, or were cleared; the cleared account has no data and can be renamed (the case with data has been rejected during the inspection phase) </param>
    /// <param name="removed">Accounts deleted this time</param>
    /// <returns>Failure description; null</returns> when all are completed
    private async Task<string?> ApplyDataChangesAsync(IReadOnlyCollection<UidChange> changes,
        IReadOnlyCollection<PuloniaGenshinAccountProfile> removed)
    {
        if (_dataHandlers.Count == 0)
            return null;
        var failures = new List<string>();
        foreach (var handler in _dataHandlers)
        {
            // 1. The UID is changed to a new value: the data is renamed accordingly
            foreach (var change in changes.Where(item => item.NewUid is not null))
            {
                try { await handler.OnUidChangedAsync(change.OldUid, change.NewUid!, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "The UID of account {Account} has been changed from {OldUid} to {NewUid}, but the name of {Data} has not been changed accordingly.",
                        change.Account.Id, change.OldUid, change.NewUid, handler.DataName);
                    failures.Add($"{handler.DataName} of “{change.Account.Name}” failed to change from UID {change.OldUid} to {change.NewUid}: {ex.Message}");
                }
            }
            // 2. Deleted account: delete its data together; accounts without UID have no data.
            foreach (var account in removed.Where(item => item.Uid is not null))
            {
                try { await handler.OnAccountRemovedAsync(account.Uid!, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Account {Account} (UID {Uid}) has been deleted, but {Data} failed to be deleted", account.Id, account.Uid, handler.DataName);
                    failures.Add($"{handler.DataName} of “{account.Name}” could not be deleted: {ex.Message}");
                }
            }
        }
        return failures.Count == 0 ? null : string.Join("；", failures) + "。";
    }

    /// <summary>Modify the UID of an account in one save. </summary>
    /// <param name="Account">Account saved before modification</param>
    /// <param name="OldUid">Complete UID</param> before modification
    /// <param name="NewUid">The modified complete UID; when cleared, it is null</param>
    private sealed record UidChange(PuloniaGenshinAccountProfile Account, string OldUid, string? NewUid);
}
