using System.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Unified JSON reading, writing and copying entry, maintaining parameter types and rejecting implicit format migration.
/// </summary>
public static class PuloniaTaskJson
{
    /// <summary>
    /// Reads from JSON and validates the current plan format; does not generate a new ID if one is missing.
    /// </summary>
    public static PuloniaTaskPlan ReadPlan(string json)
    {
        var plan = Read<PuloniaTaskPlan>(json);
        PuloniaTaskValidator.ValidatePlan(plan);
        return plan;
    }

    /// <summary>
    /// After verification, the plan JSON is output.
    /// </summary>
    public static string WritePlan(PuloniaTaskPlan plan)
    {
        PuloniaTaskValidator.ValidatePlan(plan);
        return Write(plan);
    }

    /// <summary>
    /// Read and verify the settings scheme from JSON.
    /// </summary>
    public static PuloniaSettingsProfile ReadProfile(string json)
    {
        var profile = Read<PuloniaSettingsProfile>(json);
        PuloniaTaskValidator.ValidateProfile(profile);
        return profile;
    }

    /// <summary>
    /// After verification, the setting scheme JSON is output.
    /// </summary>
    public static string WriteProfile(PuloniaSettingsProfile profile)
    {
        PuloniaTaskValidator.ValidateProfile(profile);
        return Write(profile);
    }

    /// <summary>
    /// Deep copy settings scheme for editing drafts.
    /// </summary>
    public static PuloniaSettingsProfile CloneProfile(PuloniaSettingsProfile profile) => ReadProfile(WriteProfile(profile));

    /// <summary>
    /// Deep copy plan, retaining all stable IDs; run preparation using this entry.
    /// Verify only once before serialization: the content of the JSON round-trip of a plan that passes verification remains unchanged, and the copy does not need to be verified again.
    /// </summary>
    public static PuloniaTaskPlan ClonePlan(PuloniaTaskPlan plan) => Read<PuloniaTaskPlan>(WritePlan(plan));

    /// <summary>
    /// Copy the entire plan and rebuild identities and internal node references; copy triggers are disabled by default to avoid repeated automatic executions.
    /// </summary>
    public static PuloniaTaskPlan CopyPlan(PuloniaTaskPlan plan)
    {
        var copy = ClonePlan(plan);
        copy.Id = PuloniaId.NewPlanId();
        copy.Revision = 0;

        // After the node identity changes, the trigger target must point to the replica node synchronously.
        var taskIds = new Dictionary<string, string>(StringComparer.Ordinal);
        AssignNewIds(copy.RootTask, taskIds);
        foreach (var trigger in copy.Triggers)
        {
            trigger.Id = PuloniaId.NewTriggerId();
            trigger.Enabled = false;
            if (trigger.TargetTaskId is { } targetId)
                trigger.TargetTaskId = taskIds[targetId];
        }
        PuloniaTaskValidator.ValidatePlan(copy);
        return copy;
    }

    /// <summary>
    /// Read the explicit options for running the preparation sample, the business model uses the same JSON type rules as the options.
    /// </summary>
    public static PuloniaTaskBuildOptions ReadBuildOptions(string json) => Read<PuloniaTaskBuildOptions>(json);

    /// <summary>
    /// Immutable running snapshot fixed at commit time when restoring from history.
    /// </summary>
    public static PuloniaTaskSnapshot ReadSnapshot(string json) => Read<PuloniaTaskSnapshot>(json);

    /// <summary>
    /// Read and verify the current running status file; only the current format version is accepted, and old version files will not be upgraded during the development period.
    /// </summary>
    public static PuloniaTaskState ReadState(string json)
    {
        var state = Read<PuloniaTaskState>(json);
        if (state.SchemaVersion != PuloniaTaskState.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException("state.json",
                $"Running status format version {state.SchemaVersion} is not supported, and the old format will not be converted during the development period. Please delete this instance directory"
                + "User/Pulonia/instances/<实例目录名>/ 下的 state.json 与 state.json.bak 后重新启动（主实例为 instances/primary）。");
        if (state.Sequence < 0 || state.PendingRequests is null || state.PendingArchives is null
            || state.TriggerStates is null)
            throw new PuloniaTaskValidationException("state.json", "The running status content is incomplete or the sequence is invalid.");
        if (state.PendingRequests.Count > 10000 || state.PendingArchives.Count > 10000
            || state.TriggerStates.Count > 10000)
            throw new PuloniaTaskValidationException("state.json", "The running status collection exceeds the supported limit.");
        var triggerKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trigger in state.TriggerStates)
        {
            if (trigger is null || !triggerKeys.Add(trigger.PlanId + "/" + trigger.TriggerId))
                throw new PuloniaTaskValidationException("state.json/trigger_states", "Trigger status is empty or duplicate.");
            PuloniaTaskValidator.ValidateId(trigger.PlanId, "trigger_state/plan_id");
            PuloniaTaskValidator.ValidateId(trigger.TriggerId, "trigger_state/trigger_id");
            if (trigger.TriggerActivatedAtUtc == default)
                throw new PuloniaTaskValidationException("state.json/trigger_states", "The trigger configuration version is invalid.");
        }
        var runIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in state.PendingRequests)
        {
            ValidateRunRecord(record, "state.json/pending_requests");
            if (record.Status != PuloniaTaskRunStatus.Queued)
                throw new PuloniaTaskValidationException("state.json", "Pending requests must be queued.");
            AddRunIdentity(record, runIds, "state.json");
        }
        if (state.ActiveRun is { } active)
        {
            ValidateRunRecord(active, "state.json/active_run");
            if (active.Status is not (PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling))
                throw new PuloniaTaskValidationException("state.json", "Activity running status is invalid.");
            AddRunIdentity(active, runIds, "state.json");
        }
        foreach (var record in state.PendingArchives)
        {
            ValidateRunRecord(record, "state.json/pending_archives");
            if (record.Status is PuloniaTaskRunStatus.Queued or PuloniaTaskRunStatus.Running
                or PuloniaTaskRunStatus.Cancelling)
                throw new PuloniaTaskValidationException("state.json", "The pending archive run has not yet ended.");
            AddRunIdentity(record, runIds, "state.json");
        }
        return state;
    }

    /// <summary>
    /// Output the current running status file.
    /// </summary>
    public static string WriteState(PuloniaTaskState state) => Write(state);

    /// <summary>
    /// Read immutable history.
    /// </summary>
    public static PuloniaTaskRunRecord ReadRunRecord(string json)
    {
        var record = Read<PuloniaTaskRunRecord>(json);
        ValidateRunRecord(record, "history");
        return record;
    }

    /// <summary>
    /// Output immutable history.
    /// </summary>
    public static string WriteRunRecord(PuloniaTaskRunRecord record) => Write(record);

    /// <summary>
    /// Required fields for running records common to verification status and history.
    /// </summary>
    private static void ValidateRunRecord(PuloniaTaskRunRecord record, string path)
    {
        if (record.Request is null
            || string.IsNullOrWhiteSpace(record.PlanName) || string.IsNullOrWhiteSpace(record.SnapshotJson)
            || string.IsNullOrWhiteSpace(record.Message) || record.NodeResults is null
            || record.CompletedTaskAddresses is null || record.RouteCompletions is null)
            throw new PuloniaTaskValidationException(path, "Necessary fields in the run record are missing.");
        PuloniaTaskValidator.ValidateId(record.RunId, path + "/run_id");
        PuloniaInstanceKey.Validate(record.Instance);
        if (record.ResumedFromRunId is { } resumedFrom)
            PuloniaTaskValidator.ValidateId(resumedFrom, path + "/resumed_from_run_id");
        PuloniaTaskValidator.ValidateId(record.Request.PlanId, path + "/plan_id");
        if (record.AccountId is not null)
            PuloniaTaskValidator.ValidateId(record.AccountId, path + "/account_id");
        if (record.Request.ParameterOverrides is null)
            throw new PuloniaTaskValidationException(path, "Run request parameter override cannot be empty.");
        var attempts = new HashSet<(string, int)>();
        foreach (var completion in record.RouteCompletions)
        {
            // The route completed this time must belong to this run, and there is only one attempt at the same node.
            PuloniaTaskStore.ValidateRouteCompletion(completion, path + "/route_completions");
            if (completion.RunId != record.RunId || !attempts.Add((completion.TaskAddress, completion.Attempt)))
                throw new PuloniaTaskValidationException(path, "The route completed this time does not belong to this run, or the same node is repeated in the same attempt.");
        }
    }

    /// <summary>
    /// Verify that the running identity in the current state is not repeated.
    /// </summary>
    private static void AddRunIdentity(PuloniaTaskRunRecord record, ISet<string> runIds, string path)
    {
        if (!runIds.Add(record.RunId))
            throw new PuloniaTaskValidationException(path, "The run ID is repeated in the current state.");
    }

    /// <summary>
    /// The subtree is copied for pasting; a new ID is generated for each node and parameters are still read in the same format.
    /// </summary>
    public static PuloniaTask CopySubtree(PuloniaTask task)
    {
        // Use temporary roots to verify the same set of structures; when the same object hangs in multiple places or forms a loop, it will be rejected due to repeated node IDs and will not enter serialization.
        var wrapper = new PuloniaTaskPlan();
        wrapper.RootTask.Children.Add(task);
        var clone = ClonePlan(wrapper).RootTask.Children[0];
        AssignNewIds(clone);
        return clone;
    }

    /// <summary>
    /// Read a single object and reject duplicate keys, extra root values, unknown properties, and deep JSON.
    /// </summary>
    /// <param name="json">JSON text. </param>
    internal static T Read<T>(string json)
    {
        using var input = new StringReader(json);
        using var reader = new JsonTextReader(input) { DateParseHandling = DateParseHandling.None, MaxDepth = 256 };
        var token = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (reader.Read())
            throw new JsonSerializationException("No other content can be included after the JSON root object.");
        return token.ToObject<T>(JsonSerializer.Create(CreateSettings()))
               ?? throw new JsonSerializationException("JSON objects cannot be empty.");
    }

    /// <summary>
    /// Fixed format output; does not use the project's System.Text.Json configuration.
    /// </summary>
    internal static string Write(object value) => JsonConvert.SerializeObject(value, CreateSettings());

    /// <summary>
    /// All read-write shared contract parser. DefaultContractResolver is thread-safe and caches contracts by type;
    /// Each new creation will invalidate the cache, and high-frequency state replication and snapshot reads and writes must be re-reflected.
    /// </summary>
    private static readonly DefaultContractResolver SharedContractResolver = new()
    {
        NamingStrategy = new SnakeCaseNamingStrategy()
    };

    /// <summary>
    /// Create independent serialization configurations each time, do not share mutable JsonSerializer instances; contract resolvers are shared to reuse the contract cache.
    /// </summary>
    private static JsonSerializerSettings CreateSettings() => new()
    {
        Formatting = Formatting.Indented,
        DateParseHandling = DateParseHandling.None,
        TypeNameHandling = TypeNameHandling.None,
        MissingMemberHandling = MissingMemberHandling.Error,
        ContractResolver = SharedContractResolver,
        MaxDepth = 256
    };

    /// <summary>
    /// Recursively update the replica identity without changing the original tree.
    /// </summary>
    private static void AssignNewIds(PuloniaTask task, IDictionary<string, string>? taskIds = null)
    {
        var originalId = task.Id;
        task.Id = PuloniaId.NewTaskId();
        taskIds?.Add(originalId, task.Id);
        foreach (var child in task.Children)
            AssignNewIds(child, taskIds);
    }

}
