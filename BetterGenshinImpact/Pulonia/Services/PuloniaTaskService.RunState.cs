using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Variable running state within the coordinator. </summary>
public sealed partial class PuloniaTaskService
{
    /// <summary>
    /// An unarchived run that is variable only within the coordinator (failed to archive after being queued, executing, or finished).
    /// Writing of variable fields and <see cref="ToRecord"/>, <see cref="CreateView"/> require the caller to hold <see cref="_runsGate"/>;
    /// Fields (such as <see cref="VerifiedUid"/>) that are written only by the execution process of this run and are subsequently read by the same process can be read outside the lock.
    /// </summary>
    private sealed class RunState
    {
        /// <summary>
        /// Run ID; commits, queries, cancellations, and history all use this identity.
        /// </summary>
        public string RunId { get; }

        /// <summary>
        /// The call request is fixed; the request object itself is no longer modified, and the persistent records and views are directly shared.
        /// After the run is started and the running account is determined, the overall replacement server offset is changed to a copy of the account server time zone (see <see cref="UseServerUtcOffset"/>).
        /// </summary>
        public PuloniaTaskRequest Request { get; private set; }

        /// <summary>
        /// Execution instance key: Take this instance when submitting or continuing the run, and write <c>instance</c> in the running record.
        /// </summary>
        public required string Instance { get; init; }

        /// <summary>
        /// The plan name at the time of submission.
        /// </summary>
        public string PlanName { get; }

        /// <summary>
        /// Fixed running snapshot at commit time.
        /// </summary>
        public PuloniaTaskSnapshot Snapshot { get; }

        /// <summary>
        /// Serialized snapshots, no need to repeat serialization when writing state and history.
        /// </summary>
        public string SnapshotJson { get; }

        /// <summary>
        /// Explicitly cancel the currently running token source.
        /// </summary>
        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>
        /// Final state wait sources, asynchronous continuations are not executed within state locks.
        /// </summary>
        public TaskCompletionSource<PuloniaTaskRunView> Completion { get; }
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Completed node attempt results.
        /// </summary>
        public List<PuloniaTaskNodeResult> NodeResults { get; } = [];

        /// <summary>
        /// The route of this completion: After the completion record has been written to the account directory, it will be placed in the running state along with the node results, and then the immutable history will be written along with the run.
        /// </summary>
        public List<PuloniaRouteCompletion> RouteCompletions { get; } = [];

        /// <summary>
        /// The node address does not need to be executed again when running.
        /// </summary>
        public HashSet<string> CompletedTaskAddresses { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Explicit continuation starting point.
        /// </summary>
        public string? ResumeFromTaskAddress { get; }

        /// <summary>
        /// The historical run ID associated with this run.
        /// </summary>
        public string? ResumedFromRunId { get; }

        /// <summary>
        /// Current running status.
        /// </summary>
        public PuloniaTaskRunStatus Status { get; set; } = PuloniaTaskRunStatus.Queued;

        /// <summary>
        /// The current node address; it is only updated in memory and is not written to disk separately (crash recovery relies on snapshots and node results).
        /// </summary>
        public string? CurrentTaskAddress { get; set; }

        /// <summary>
        /// Status summary; during execution, it is user-oriented progress text, and logical judgment does not read it.
        /// </summary>
        public string Message { get; set; } = "The running snapshot is pinned and awaiting serial execution.";

        /// <summary>
        /// Submission time.
        /// </summary>
        public DateTimeOffset SubmittedAt { get; private init; } = DateTimeOffset.UtcNow;

        /// <summary>
        /// Start time.
        /// </summary>
        public DateTimeOffset? StartedAt { get; set; }

        /// <summary>
        /// Completion time.
        /// </summary>
        public DateTimeOffset? FinishedAt { get; set; }

        /// <summary>
        /// The failure description of the most recent node that failed after exhausting retries; empty means no node ultimately failed. When the plan is completed normally, it will be judged as a failure.
        /// </summary>
        public string? FailureMessage { get; set; }

        /// <summary>Specifies the actual UID of the account that has been permanently saved. Editing data cannot overwrite this identity; it is empty when following the current account. </summary>
        public string? VerifiedUid { get; set; }

        /// <summary>
        /// The running account ID is determined when the run starts; the running account of the original run is saved before the continued run starts to check the current account of the instance.
        /// </summary>
        public string? AccountId { get; set; }

        /// <summary>The source of the running account; empty if undetermined. </summary>
        public PuloniaTaskAccountSource? AccountSource { get; set; }

        /// <summary>UID comparison result when following the current account; empty when specifying an account. </summary>
        public PuloniaTaskUidCheck? UidCheck { get; set; }

        /// <summary>UID The UID read in the game when the comparison is inconsistent. </summary>
        public string? ObservedUid { get; set; }

        /// <summary>
        /// The occupied handle of the running account (Overall Design 4.5): obtained after the running account is determined, and released at the end of the running execution process; only in the memory, not dropped to the disk.
        /// Only read and written by the execution process of this run.
        /// </summary>
        public IDisposable? AccountOccupancy { get; set; }

        /// <summary>
        /// Create queue status.
        /// </summary>
        /// <param name="runId">Run ID. </param>
        /// <param name="request">Verified request. </param>
        /// <param name="planName">Plan name. </param>
        /// <param name="snapshot">Fixed snapshot. </param>
        /// <param name="snapshotJson">Snapshot JSON; serialized by snapshot when empty. </param>
        /// <param name="completedTaskAddresses">The address to skip when continuing the run. </param>
        /// <param name="resumeFromTaskAddress">Explicit starting point for continued running. </param>
        /// <param name="resumedFromRunId">Source historical run ID. </param>
        public RunState(string runId, PuloniaTaskRequest request, string planName,
            PuloniaTaskSnapshot snapshot, string? snapshotJson = null, IEnumerable<string>? completedTaskAddresses = null,
            string? resumeFromTaskAddress = null, string? resumedFromRunId = null)
        {
            RunId = runId;
            Request = request;
            PlanName = planName;
            Snapshot = snapshot;
            SnapshotJson = snapshotJson ?? snapshot.ToJson();
            foreach (var address in completedTaskAddresses ?? [])
                CompletedTaskAddresses.Add(address);
            ResumeFromTaskAddress = resumeFromTaskAddress;
            ResumedFromRunId = resumedFromRunId;
        }

        /// <summary>
        /// Restore unarchived runs from state.json; records have been verified by reading, only copied here, no verification request repeated.
        /// </summary>
        /// <param name="record"> Queued request or failed to archive end run. </param>
        public static RunState FromRecord(PuloniaTaskRunRecord record)
        {
            var state = new RunState(record.RunId, record.Request, record.PlanName,
                PuloniaTaskJson.ReadSnapshot(record.SnapshotJson), record.SnapshotJson, record.CompletedTaskAddresses,
                record.ResumeFromTaskAddress, record.ResumedFromRunId)
            {
                Instance = record.Instance,
                Status = record.Status,
                CurrentTaskAddress = record.CurrentTaskAddress,
                Message = record.Message,
                SubmittedAt = record.SubmittedAt,
                StartedAt = record.StartedAt,
                FinishedAt = record.FinishedAt,
                VerifiedUid = record.VerifiedUid,
                AccountId = record.AccountId,
                AccountSource = record.AccountSource,
                UidCheck = record.UidCheck,
                ObservedUid = record.ObservedUid
            };
            state.NodeResults.AddRange(record.NodeResults);
            state.RouteCompletions.AddRange(record.RouteCompletions);
            return state;
        }

        /// <summary>
        /// Replace the request with a copy of the server offset to the specified value; the remaining fields share the same object as the original request (parameter overrides are no longer modified).
        /// The caller must hold <see cref="_runsGate"/>.
        /// </summary>
        /// <param name="serverUtcOffsetMinutes">The minute offset in the time zone of the running account server. </param>
        public void UseServerUtcOffset(int serverUtcOffsetMinutes)
        {
            if (Request.ServerUtcOffsetMinutes == serverUtcOffsetMinutes)
                return;
            var request = Request;
            Request = new PuloniaTaskRequest
            {
                PlanId = request.PlanId,
                ServerUtcOffsetMinutes = serverUtcOffsetMinutes,
                TimeoutSeconds = request.TimeoutSeconds,
                ParameterOverrides = request.ParameterOverrides,
                Source = request.Source,
                TargetTaskId = request.TargetTaskId,
                TriggerId = request.TriggerId,
                OccurrenceUtc = request.OccurrenceUtc,
                DeadlineUtc = request.DeadlineUtc,
                TriggerActivatedAtUtc = request.TriggerActivatedAtUtc,
                BusyPolicy = request.BusyPolicy,
                AllowDisplaceOnlineInstance = request.AllowDisplaceOnlineInstance
            };
        }

        /// <summary>
        /// Establish a record that can be written to the current state or immutable history: the collection is a new copy, and the request, snapshot text, and collection elements inherit the same immutable instance.
        /// The caller must hold <see cref="_runsGate"/>.
        /// </summary>
        public PuloniaTaskRunRecord ToRecord() => new()
        {
            Instance = Instance,
            VerifiedUid = VerifiedUid,
            AccountId = AccountId,
            AccountSource = AccountSource,
            UidCheck = UidCheck,
            ObservedUid = ObservedUid,
            RunId = RunId,
            Request = Request,
            PlanName = PlanName,
            SnapshotJson = SnapshotJson,
            Status = Status,
            CurrentTaskAddress = CurrentTaskAddress,
            Message = Message,
            SubmittedAt = SubmittedAt,
            StartedAt = StartedAt,
            FinishedAt = FinishedAt,
            NodeResults = [.. NodeResults],
            RouteCompletions = [.. RouteCompletions],
            CompletedTaskAddresses = [.. CompletedTaskAddresses],
            ResumeFromTaskAddress = ResumeFromTaskAddress,
            ResumedFromRunId = ResumedFromRunId
        };

        /// <summary>
        /// Create an immutable view of the current state. The caller must hold <see cref="_runsGate"/>.
        /// </summary>
        public PuloniaTaskRunView CreateView() => new(ToRecord(), isHistorical: false);
    }
}
