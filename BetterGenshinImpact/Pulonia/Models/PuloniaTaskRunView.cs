using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// An immutable view of the running state provided to page and in-process callers.
/// Pack a running record that is created by the task service and will not be modified thereafter. The attributes directly read the record and the requests in it, without tiled copying field by field.
/// </summary>
public sealed class PuloniaTaskRunView
{
    /// <summary>
    /// The running record of the view package; it is newly created for this view by the task service (or taken from the historical record that no longer changes), and is not modified by any party.
    /// </summary>
    private readonly PuloniaTaskRunRecord _record;

    /// <summary>
    /// The resident history does not save the snapshot text, and loads it from the history file when reading <see cref="SnapshotJson"/> for the first time; the current run is empty, and the snapshot in the record is used directly.
    /// </summary>
    private readonly Lazy<string>? _snapshotJson;

    /// <summary>The actual UID that the specified account's run is verified before execution; empty when following the current account, undetermined run account, or pure calculation run. </summary>
    public string? VerifiedUid => _record.VerifiedUid;

    /// <summary>Running account ID; empty if it does not contain game nodes or has not yet been determined. </summary>
    public string? AccountId => _record.AccountId;

    /// <summary>The source of the running account: the current account of the instance or specified by the plan; empty if undetermined. </summary>
    public PuloniaTaskAccountSource? AccountSource => _record.AccountSource;

    /// <summary>Follows the UID comparison result at the start of the run for the current account; empty when the account is specified or undetermined. </summary>
    public PuloniaTaskUidCheck? UidCheck => _record.UidCheck;

    /// <summary>UID The UID read in the game when the comparison is inconsistent; otherwise it is empty. </summary>
    public string? ObservedUid => _record.ObservedUid;

    /// <summary>
    /// This run ID is generated when submitting; query, cancellation, history and continuation all use this identity association.
    /// </summary>
    public string RunId => _record.RunId;

    /// <summary>
    /// Portal plan ID.
    /// </summary>
    public string PlanId => _record.Request.PlanId;

    /// <summary>
    /// Entry plan name, taken from the plan JSON fixed at submission time.
    /// </summary>
    public string PlanName => _record.PlanName;

    /// <summary>
    /// Call source short text.
    /// </summary>
    public string Source => _record.Request.Source;
    /// <summary>Trigger identity, manual request is empty. </summary>
    public string? TriggerId => _record.Request.TriggerId;
    /// <summary>The subtree limited to this request. </summary>
    public string? TargetTaskId => _record.Request.TargetTaskId;
    /// <summary>The actual time when the timer/hot key occurs. </summary>
    public DateTimeOffset? OccurrenceUtc => _record.Request.OccurrenceUtc;
    /// <summary>The latest start time for automatic requests. </summary>
    public DateTimeOffset? DeadlineUtc => _record.Request.DeadlineUtc;

    /// <summary>
    /// Current running status.
    /// </summary>
    public PuloniaTaskRunStatus Status => _record.Status;

    /// <summary>
    /// The address of the node currently executing or that recently ended.
    /// </summary>
    public string? CurrentTaskAddress => _record.CurrentTaskAddress;

    /// <summary>
    /// Current status summary or final reason.
    /// </summary>
    public string Message => _record.Message;

    /// <summary>
    /// The time at which the request was submitted and the snapshot was completed, in UTC.
    /// </summary>
    public DateTimeOffset SubmittedAt => _record.SubmittedAt;

    /// <summary>
    /// The time when execution actually starts from the serial queue. It is null if it has not yet started.
    /// </summary>
    public DateTimeOffset? StartedAt => _record.StartedAt;

    /// <summary>
    /// Confirm the completion time after the executor exits, or null if it is not completed.
    /// </summary>
    public DateTimeOffset? FinishedAt => _record.FinishedAt;

    /// <summary>
    /// Full running snapshot JSON pinned on commit, used to verify edit isolation.
    /// The history file is read synchronously when the archived history is read for the first time; it is an empty string when the file is no longer readable.
    /// </summary>
    public string SnapshotJson => _snapshotJson?.Value ?? _record.SnapshotJson;

    /// <summary>
    /// Ended node attempt results.
    /// </summary>
    public IReadOnlyList<PuloniaTaskNodeResult> NodeResults { get; }

    /// <summary>
    /// The route completed this time includes records that were placed before the executor was abnormal or the process was interrupted. Properties of completion records can only be set during initialization,
    /// The same object shared internally by the runtime will not be modified by the caller.
    /// </summary>
    public IReadOnlyList<PuloniaRouteCompletion> RouteCompletions { get; }

    /// <summary>
    /// Source history run ID.
    /// </summary>
    public string? ResumedFromRunId => _record.ResumedFromRunId;

    /// <summary>
    /// Explicit continuation starting point.
    /// </summary>
    public string? ResumeFromTaskAddress => _record.ResumeFromTaskAddress;

    /// <summary>
    /// Whether immutable history has been written.
    /// </summary>
    public bool IsHistorical { get; }

    /// <summary>
    /// Execute instance keys (<c>primary</c>, <c>child_session</c>, <c>webview:&lt;lowercase instance name&gt;</c>), and the interface is displayed with <see cref="PuloniaInstanceKey.Describe"/>.
    /// </summary>
    public string Instance => _record.Instance;

    /// <summary>
    /// Whether to send it to the main instance in one step to run the instance (source is <see cref="PuloniaTaskRequest.DispatchSource"/>).
    /// </summary>
    public bool IsDispatched => _record.Request.Source == PuloniaTaskRequest.DispatchSource;

    /// <summary>
    /// The fixed call request can be read internally by the service (trigger feedback, continuation); the caller cannot modify it.
    /// </summary>
    internal PuloniaTaskRequest Request => _record.Request;

    /// <summary>
    /// Package a running record that is unique to this view and will not be modified thereafter.
    /// </summary>
    /// <param name="record">Run records; collection cannot be shared with running status that is still changing. </param>
    /// <param name="isHistorical"> Whether the immutable history has been written. </param>
    /// <param name="loadSnapshotJson">A method to read snapshots on demand when the resident history has no snapshot text; when it is empty, use the snapshot in the record. </param>
    internal PuloniaTaskRunView(PuloniaTaskRunRecord record, bool isHistorical, Func<string>? loadSnapshotJson = null)
    {
        _record = record;
        IsHistorical = isHistorical;
        // Read-only packaging: The caller cannot add or delete node results; the node results themselves are immutable after construction.
        NodeResults = new ReadOnlyCollection<PuloniaTaskNodeResult>(record.NodeResults);
        _snapshotJson = loadSnapshotJson is null ? null : new Lazy<string>(loadSnapshotJson);
        RouteCompletions = new ReadOnlyCollection<PuloniaRouteCompletion>(record.RouteCompletions);
    }
}
