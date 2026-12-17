using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Pulonia account application services: account directory, current account of each instance and account progress (completion record, number of times the leader has received rewards). Storage is handled by <see cref="PuloniaTaskStore"/>,
/// This is responsible for cross-file rules (reference checking before deleting an account), change notifications, caching of completion records by modification time, and the latest UID comparison result of this instance (only in memory).
/// </summary>
/// <remarks>
/// Account occupancy (<c>run.lock</c>) and online marking (<c>online.lock</c>) are judged through shared files, and account progress reading and writing also does not go through IPC.
/// </remarks>
public interface IPuloniaAccountService
{
    /// <summary>
    /// This process is triggered immediately after writing or clearing the account progress of an account; it is triggered on the writing thread, and the subscriber is responsible for switching to its own UI thread.
    /// Writing of other instances is not triggered and can be found by comparing the modification time with <see cref="ListRouteCompletionsAsync"/>.
    /// </summary>
    event EventHandler<PuloniaAccountProgressChangedEventArgs>? AccountProgressChanged;

    /// <summary>
    /// Read completion records for an account (one per route). Cache according to the file modification time, and re-read only when the file changes.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Read-only list; record object cannot be modified</returns>
    Task<IReadOnlyList<PuloniaRouteCompletion>> ListRouteCompletionsAsync(string accountId, CancellationToken ct = default);

    /// <summary>
    /// Read the completion record of an account indexed by route identity, sharing the same cache with <see cref="ListRouteCompletionsAsync"/>;
    /// Used for run determination, task tree marking and run preview search by route.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    Task<PuloniaRouteCompletionIndex> GetRouteCompletionIndexAsync(string accountId, CancellationToken ct = default);

    /// <summary>
    /// Write a completion record (only the latest is retained for the same route; the same run, node, and repeated writing attempts are idempotent), and trigger <see cref="AccountProgressChanged"/> after placing the order.
    /// </summary>
    /// <param name="accountId">Run Account ID</param>
    /// <param name="completion">The route completed this time</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Whether a new record is written; false for idempotent repetition</returns>
    Task<bool> RecordRouteCompletionAsync(string accountId, PuloniaRouteCompletion completion, CancellationToken ct = default);

    /// <summary>
    /// Clear the completion records of specified routes in an account so that these routes can be executed as usual next time; the running history is not affected and cannot be undone.
    /// Triggered when a record is deleted <see cref="AccountProgressChanged"/>.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="routes">Route identity to clear</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Number of items deleted</returns>
    Task<int> ClearRouteCompletionsAsync(string accountId, IReadOnlyCollection<string> routes, CancellationToken ct = default);

    /// <summary>
    /// Read the cumulative number of successful reward claims for an account in the current reset batch of a boss crusade node.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="planId">Plan ID</param>
    /// <param name="taskId">Node ID</param>
    /// <param name="resetId">Reset batch </param>
    /// <param name="ct">Cancel token</param>
    Task<int> GetBossRewardCountAsync(string accountId, string planId, string taskId, string resetId, CancellationToken ct = default);

    /// <summary>
    /// After confirming a successful prize claim, add 1 to the cumulative number of times the account has been run and place the order immediately, and then trigger <see cref="AccountProgressChanged"/>.
    /// </summary>
    /// <param name="accountId">Run Account ID</param>
    /// <param name="planId">Plan ID</param>
    /// <param name="taskId">Node ID</param>
    /// <param name="resetId">Reset batch </param>
    /// <param name="ct">Cancel token</param>
    /// The cumulative number of times after adding 1 to <returns></returns>
    Task<int> IncrementBossRewardCountAsync(string accountId, string planId, string taskId, string resetId, CancellationToken ct = default);

    /// <summary>The instance key of this instance. </summary>
    string CurrentInstanceKey { get; }

    /// <summary>Triggered after this process successfully saves the account directory; triggered on the saving thread, the subscriber is responsible for switching to its own UI thread. </summary>
    event EventHandler? AccountsChanged;

    /// <summary>Triggered after this process modifies the current account of any instance; triggered on the modification thread, the subscriber is responsible for switching to its own UI thread. </summary>
    event EventHandler<PuloniaCurrentAccountChangedEventArgs>? CurrentAccountChanged;

    /// <summary>
    /// The result of the latest UID comparison of this instance is only in memory; it is null after it has not been compared or the current account of this instance has been modified.
    /// </summary>
    PuloniaUidCheckReport? LastUidCheck { get; }

    /// <summary>
    /// The UID inconsistency that has not been resolved in this instance: After the latest inconsistency, there has been no consistency in the comparison, nor has the current account of this instance been modified; if not, it is null.
    /// The "unmatched" result does not resolve the inconsistency.
    /// </summary>
    PuloniaUidCheckReport? UidMismatch { get; }

    /// <summary>
    /// Triggered after a new UID comparison result is reported, or the current account of this instance is modified and the result is cleared; triggered on the report or modification thread, the subscriber is responsible for switching to its own UI thread.
    /// </summary>
    event EventHandler? UidCheckChanged;

    /// <summary>
    /// Read the account directory; create a directory containing only "My Account" when using it for the first time.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>A separate copy of the account directory</returns>
    Task<PuloniaGenshinAccountSettings> LoadAccountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Save the account directory and the login credentials filled in this time (save the directory first, then write the credentials). Accounts whose UIDs have been deleted or cleared are still assigned by the plan,
    /// Or refuse to save when the deleted account is the current account of an instance.
    /// When <see cref="IPuloniaAccountDataHandler"/> has been registered, the UID modification will be checked by each module first (if the new UID already has a record of Komaga House, it will be rejected);
    /// After the directory is saved, the associated data will be renamed along with the UID and deleted along with the account. Failure will be indicated by <see cref="PuloniaGenshinAccountSaveResult.DataWarning"/> in the result.
    /// <see cref="AccountsChanged"/> is triggered only after the associated data processing is completed.
    /// </summary>
    /// <param name="settings">Draft directory to be saved, caller object will not be modified</param>
    /// <param name="credentials">New login credentials keyed by account ID</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Failed description of directory and credential writing after saving and associated data warning</returns>
    /// <exception cref="InvalidOperationException">The directory is illegal, revision conflicts, deletion is rejected, or UID modification is rejected by the associated data module</exception>
    Task<PuloniaGenshinAccountSaveResult> SaveAccountsAsync(PuloniaGenshinAccountSettings settings,
        IReadOnlyDictionary<string, (string UserName, string Password)> credentials, CancellationToken ct = default);

    /// <summary>
    /// Checks if an account can now be deleted: is still designated by the plan, is the current account for an instance, or returns a reason if the reference cannot be confirmed.
    /// </summary>
    /// <param name="accountId">Account ID to be deleted</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Reason for refusing deletion; null if deletion is allowed</returns>
    Task<string?> CheckAccountRemovalAsync(string accountId, CancellationToken ct = default);

    /// <summary>
    /// Read the current account ID of the instance; it is initialized to the first account in the account list when the instance is used for the first time.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Current account ID; null if "undetermined"</returns>
    Task<string?> GetCurrentAccountIdAsync(string instanceKey, CancellationToken ct = default);

    /// <summary>
    /// Read the information of the current account of the instance.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>A separate copy of the current account; null if "undetermined" or the account is no longer in the directory</returns>
    Task<PuloniaGenshinAccountProfile?> GetCurrentAccountAsync(string instanceKey, CancellationToken ct = default);

    /// <summary>
    /// Modify the current account of the instance and save it immediately; running tasks will not be affected and will take effect when the next run starts.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="accountId">New current account ID; empty means "undetermined" </param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="InvalidOperationException">Account does not exist</exception>
    Task SetCurrentAccountAsync(string instanceKey, string? accountId, CancellationToken ct = default);

    /// <summary>
    /// Lists each instance of the created setting file and its current account; the setting file that cannot be read fails to be recorded. The account page displays "as the current account for which instances".
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Settings of each instance directory and files that failed to read</returns>
    Task<PuloniaTaskFileListResult<PuloniaInstanceSettingsEntry>> ListInstanceSettingsAsync(CancellationToken ct = default);

    /// <summary>
    /// Reports the result of a UID comparison for this instance (consistent, inconsistent or unmatched), only saves it in memory and triggers <see cref="UidCheckChanged"/>.
    /// </summary>
    /// <param name="accountId">The instance’s current account ID at the time of comparison</param>
    /// <param name="result">Comparison result</param>
    /// <param name="observedUid">The complete UID read in the game when inconsistent; other results are ignored</param>
    void ReportUidCheck(string accountId, PuloniaTaskUidCheck result, string? observedUid);

    /// <summary>
    /// Try to obtain account occupation (Overall Design 4.5): The same account can only be occupied by one run at the same time, no matter which instance it is in; no waiting or queuing.
    /// The occupier is this instance; the returned handle is released when the run ends or the test switch ends.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="runId">Occupies the running ID of the account; non-running operations such as account page test switching are null</param>
    /// <param name="occupant">The current occupier when the acquisition fails; if it cannot be read, it is null</param>
    /// <returns> holds the occupied handle; when the account is occupied, it is null</returns>
    IDisposable? TryAcquireAccountOccupancy(string accountId, string? runId, out PuloniaLockOwner? occupant);

    /// <summary>
    /// The account's current occupier (any running or test switch using this account in any instance); null if not occupied.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    PuloniaLockOwner? GetAccountOccupant(string accountId);

    /// <summary>
    /// Whether the instance is online: This instance is always online, and other instances are judged by its online mark.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    bool IsInstanceOnline(string instanceKey);

    /// <summary>
    /// List other instances (excluding this instance) in which the current account is the specified account and are online for checking before switching (Overall Design 4.6): switching to this account will push these instances offline.
    /// Unreadable instance settings are skipped.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Instance key </returns> for these instances
    Task<IReadOnlyList<string>> ListOtherOnlineInstancesUsingAccountAsync(string accountId, CancellationToken ct = default);

    /// <summary>
    /// Plans that specify this account as the running account (normal plans and one-stop configuration) are sorted by plan name; unreadable plan files are skipped.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    Task<IReadOnlyList<PuloniaAccountPlanUsage>> ListPlansSpecifyingAccountAsync(string accountId, CancellationToken ct = default);

    /// <summary>
    /// Data that will be deleted when the account is deleted: login credentials, account pictures that are no longer referenced, completion records, number of times the leader has received rewards, and data stored by UID in other modules.
    /// Only read, not deleted; when the account is not in the directory, each item will be empty.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    Task<PuloniaAccountRemovalImpact> DescribeAccountRemovalAsync(string accountId, CancellationToken ct = default);
}
