using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Pulonia provides a unified in-process portal for plan submission, status query, waiting, and cancellation.
/// </summary>
public interface IPuloniaTaskService
{
    /// <summary>
    /// Description of task capabilities that have been registered for the current process, for reuse in task creation and parameter editing interfaces.
    /// </summary>
    IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

    /// <summary>
    /// Startup recovery prompts: backup rollback, last run that did not end normally, skipped damaged history files, runs that cannot write history; empty if there are no these events.
    /// </summary>
    string? RecoveryNotice { get; }

    /// <summary>
    /// Triggered after any running state changes; the subscriber should then read the immutable state view.
    /// </summary>
    event EventHandler<PuloniaTaskRunChangedEventArgs>? RunChanged;

    /// <summary>
    /// Pins the saved scheduled run snapshot and adds it to the serial queue, returning the run ID (in the form <c>run_yyyyMMdd-HHmmss-xxxx</c>).
    /// </summary>
    Task<string> EnqueueAsync(PuloniaTaskRequest request, CancellationToken ct = default);

    /// <summary>
    /// Accept the operation of one-step delivery (<c>pulonia.run.submit</c>) from the master instance: read the shared plan, and reject if the revision number is inconsistent with <paramref name="planRevision"/>;
    /// When consistent, the snapshot is fixed and put into the queue of this instance in the same way as local submission. The source is recorded as <see cref="PuloniaTaskRequest.DispatchSource"/>.
    /// The running account is determined according to the current account of this instance or the account specified in the plan when the operation starts.
    /// </summary>
    /// <param name="planId">Plan ID. </param>
    /// <param name="planRevision">The plan revision number after the master instance is saved. </param>
    /// <param name="targetTaskId">Execution scope; empty means the entire plan. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>New run ID. </returns>
    /// <exception cref="InvalidOperationException">The plan has changed ("The plan has changed, please run again."). </exception>
    Task<string> EnqueueDispatchedAsync(string planId, long planRevision, string? targetTaskId, CancellationToken ct = default);

    /// <summary>
    /// Query the latest immutable state of the specified run.
    /// </summary>
    Task<PuloniaTaskRunView> GetRunAsync(string runId, CancellationToken ct = default);

    /// <summary>
    /// Lists the current status and the immutable history that has been placed in reverse order by submission time; <see cref="PuloniaTaskRunView.SnapshotJson"/> of the history view is only loaded from the history file when it is read for the first time.
    /// </summary>
    Task<IReadOnlyList<PuloniaTaskRunView>> ListRunsAsync(CancellationToken ct = default);

    /// <summary>
    /// Waiting for the run to enter the final state; the caller's token only cancels this wait and does not cancel the run.
    /// </summary>
    Task<PuloniaTaskRunView> WaitForCompletionAsync(string runId, CancellationToken ct = default);

    /// <summary>
    /// Explicitly cancels a queued or executing run and waits for the current executor to confirm exit.
    /// </summary>
    Task CancelAsync(string runId, CancellationToken ct = default);

    /// <summary>
    /// Only issue cancellations and do not wait for the executor to exit: Queued requests are directly converted to canceled and archived, and running operations are converted to stopped; completed runs are ignored.
    /// Used for cross-instance cancellation (<c>pulonia.run.cancel</c>) to avoid instance communication responses waiting for the end of the run.
    /// </summary>
    /// <param name="runId">Run ID. </param>
    /// <param name="ct">Cancel token. </param>
    /// <exception cref="KeyNotFoundException">Run does not exist. </exception>
    Task RequestCancelAsync(string runId, CancellationToken ct = default);

    /// <summary>
    /// Continue to unfinished nodes using a fixed snapshot of the historical run, or start from a specified node explicitly; returns the new run ID.
    /// </summary>
    Task<string> ResumeAsync(string runId, string? startTaskAddress = null,
        bool allowUncertainReplay = false, CancellationToken ct = default);

    // Completion records belong to account progress: read, clear and change notifications see IPuloniaAccountService.

    /// <summary>
    /// Predict a run with the current configuration of the saved plan: prepare the snapshot as for commit, but without enqueueing or writing run status.
    /// Each leaf gives predictions of execution, disablement, skipping due to route CD, or repetition this time, and will still be re-determined when running to the node.
    /// Read the completion record of which account: <paramref name="accountId"/> If it is not empty, it will be this account; otherwise, if you plan to specify an account, this account will be
    /// When following the current account, it is the current account of this instance. If it is not determined, it returns to the first account in the list and explains it in the result. The day is cut according to the server time zone of the account.
    /// </summary>
    /// <param name="request">Run the request. </param>
    /// <param name="accountId">The interface temporarily switches the account ID to be viewed; when it is empty, it is selected according to the planned running account settings. </param>
    /// <param name="ct">Cancel token. </param>
    Task<PuloniaTaskRunPreview> PreviewAsync(PuloniaTaskRequest request, string? accountId = null, CancellationToken ct = default);

    /// <summary>
    /// Check the timing trigger according to the current plan and submit the request to the point; each recovery only merges the latest one that can still be delayed, and does not make up for the entire offline history.
    /// </summary>
    /// <param name="plans">All currently readable plans; cursors of plans or timed triggers that are not among them will be removed, and the caller cannot pass only part of the plan. </param>
    /// <param name="unreadablePlanIds">The plan ID that failed to read in this round, its cursor and feedback remain unchanged; empty means there is no plan that failed to read. </param>
    /// <param name="ct">Cancel signal. </param>
    Task CheckTriggersAsync(IReadOnlyList<PuloniaTaskPlan> plans, IReadOnlyCollection<string>? unreadablePlanIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// Handle hotkey trigger once: use the same admission and busy policy as timed trigger. Repeated pressing within 1 second will only be counted once, and the scheduling cursor will not be written.
    /// </summary>
    /// <param name="planId">The plan ID to which the hotkey belongs. </param>
    /// <param name="triggerId">Hotkey trigger ID. </param>
    /// <param name="ct">Cancel signal. </param>
    Task FireHotkeyAsync(string planId, string triggerId, CancellationToken ct = default);

    /// <summary>
    /// Obtain an independent copy of the latest processing results of each enabled trigger; the status and messages of the associated runs are read according to the current run record.
    /// </summary>
    IReadOnlyList<PuloniaTaskTriggerStatus> GetTriggerStatuses();
}
