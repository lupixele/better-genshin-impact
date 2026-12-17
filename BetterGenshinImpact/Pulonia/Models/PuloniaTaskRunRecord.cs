using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A complete run record shared by the state file and the immutable history file.
/// </summary>
public sealed class PuloniaTaskRunRecord
{
    /// <summary>
    /// Execution instance keys (<c>primary</c>, <c>child_session</c>, <c>webview:&lt;lowercase instance name&gt;</c>): When submitting, take the instance that executes this run, and for continuation, take the instance that initiated the continuation.
    /// The status and history of this run are only written by this instance; the execution record indicates which instance it is running on.
    /// </summary>
    [JsonProperty("instance", Required = Required.Always)]
    public string Instance { get; set; } = PuloniaInstanceKey.Primary;

    /// <summary>The actual UID that the specified account's run will be fully verified before execution. Press it to verify again when continuing the run; it will be empty to follow the current account's run. </summary>
    [JsonProperty("verified_uid")]
    public string? VerifiedUid { get; set; }

    /// <summary>
    /// Run account ID, a run with game nodes is determined before executing the first node; it is empty if it does not contain a game node or has not yet started.
    /// When resuming the run, the values ​​from the original run will be used first, and the values ​​will be checked according to the resumption rules at the beginning. The route CD judgment and completion records, and the number of times the leader has received rewards are all read and written according to it.
    /// </summary>
    [JsonProperty("account_id")]
    public string? AccountId { get; set; }

    /// <summary>The source of the running account: the current account of the instance or specified by the plan; it is empty when the running account is not determined. </summary>
    [JsonProperty("account_source")]
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public PuloniaTaskAccountSource? AccountSource { get; set; }

    /// <summary>Follows the UID comparison result when the current account starts running; it is empty when the account is specified or the running account is not determined. </summary>
    [JsonProperty("uid_check")]
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public PuloniaTaskUidCheck? UidCheck { get; set; }

    /// <summary>UID The UID read in the game when the comparison is inconsistent; otherwise it is empty. </summary>
    [JsonProperty("observed_uid")]
    public string? ObservedUid { get; set; }

    /// <summary>
    /// Run ID, in the form <c>run_yyyyMMdd-HHmmss-xxxx</c>; the idempotent keys for submission, query, cancellation, history file name, and completion record all use this identity.
    /// </summary>
    [JsonProperty("run_id", Required = Required.Always)]
    public string RunId { get; set; } = string.Empty;

    /// <summary>
    /// Fixed call request.
    /// </summary>
    [JsonProperty("request", Required = Required.Always)]
    public PuloniaTaskRequest Request { get; set; } = new();

    /// <summary>
    /// The plan name at the time of submission.
    /// </summary>
    [JsonProperty("plan_name", Required = Required.Always)]
    public string PlanName { get; set; } = string.Empty;

    /// <summary>
    /// Full snapshot JSON fixed on commit.
    /// </summary>
    [JsonProperty("snapshot_json", Required = Required.Always)]
    public string SnapshotJson { get; set; } = string.Empty;

    /// <summary>
    /// Current or final operating status.
    /// </summary>
    [JsonProperty("status", Required = Required.Always)]
    public PuloniaTaskRunStatus Status { get; set; }

    /// <summary>
    /// Current node address.
    /// </summary>
    [JsonProperty("current_task_address")]
    public string? CurrentTaskAddress { get; set; }

    /// <summary>
    /// Status summary.
    /// </summary>
    [JsonProperty("message", Required = Required.Always)]
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// Submission time.
    /// </summary>
    [JsonProperty("submitted_at", Required = Required.Always)]
    public DateTimeOffset SubmittedAt { get; set; }

    /// <summary>
    /// Start time.
    /// </summary>
    [JsonProperty("started_at")]
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>
    /// end time.
    /// </summary>
    [JsonProperty("finished_at")]
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>
    /// Node attempt results.
    /// </summary>
    [JsonProperty("node_results", Required = Required.DisallowNull)]
    public List<PuloniaTaskNodeResult> NodeResults { get; set; } = [];

    /// <summary>
    /// The route completed this time: After each map tracking route is successfully completed, the completion record of the running account is first written, and then the node results are written here;
    /// The same structure as the completion record, saving details of each success. If not, it is an empty collection and will not be rebuilt based on the execution status.
    /// </summary>
    [JsonProperty("route_completions", Required = Required.Always)]
    public List<PuloniaRouteCompletion> RouteCompletions { get; set; } = [];

    /// <summary>
    /// Addresses that have been confirmed to be completed before this run and skipped due to continuation.
    /// </summary>
    [JsonProperty("completed_task_addresses", Required = Required.DisallowNull)]
    public List<string> CompletedTaskAddresses { get; set; } = [];

    /// <summary>
    /// The address to explicitly start at this node; empty to continue with unfinished nodes.
    /// </summary>
    [JsonProperty("resume_from_task_address")]
    public string? ResumeFromTaskAddress { get; set; }

    /// <summary>
    /// Source run ID; empty for normal new runs.
    /// </summary>
    [JsonProperty("resumed_from_run_id")]
    public string? ResumedFromRunId { get; set; }

    /// <summary>
    /// Make a shallow copy that replaces only the snapshot JSON; requests and collections inherit the same instance and neither party can modify it later.
    /// Use this to remove the snapshot body when running history in memory, and the snapshot is read from the history file on demand.
    /// </summary>
    /// <param name="snapshotJson">The snapshot JSON used by the replica; the resident history is passed an empty string. </param>
    /// <returns>New record object. </returns>
    internal PuloniaTaskRunRecord WithSnapshotJson(string snapshotJson) => new()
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
        SnapshotJson = snapshotJson,
        Status = Status,
        CurrentTaskAddress = CurrentTaskAddress,
        Message = Message,
        SubmittedAt = SubmittedAt,
        StartedAt = StartedAt,
        FinishedAt = FinishedAt,
        NodeResults = NodeResults,
        RouteCompletions = RouteCompletions,
        CompletedTaskAddresses = CompletedTaskAddresses,
        ResumeFromTaskAddress = ResumeFromTaskAddress,
        ResumedFromRunId = ResumedFromRunId
    };
}
