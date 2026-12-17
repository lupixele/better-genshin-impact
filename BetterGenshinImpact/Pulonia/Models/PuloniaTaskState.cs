using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The running status file model of an instance exists in <c>User/Pulonia/instances/&lt;Instance directory name&gt;/state.json</c>, and is only written by this instance.
/// </summary>
public sealed class PuloniaTaskState
{
    /// <summary>
    /// Currently supported status format versions. 4. From now on, the running of this instance enters the serial queue of this instance. There is only one active running.
    /// And remove the pending operations of the general quota framework, and the trigger cursor only saves the anti-duplication fields;
    /// 5 requests no longer carry account IDs, and the running records add running account, source and UID comparison results;
    /// Delete <c>ledger</c> starting from 6 (completion records are moved to route-completions.json of each account), and run record <c>confirmed_effects</c> is changed to <c>route_completions</c>;
    /// 7 requests no longer carry <c>execution_target</c> (node-by-node distribution has been deleted), and the execution instance <c>instance</c> is added to the running record.
    /// Old versions will not be converted during the development period, and only the current version will be accepted for reading; old files need to be deleted and rebuilt.
    /// </summary>
    public const int CurrentSchemaVersion = 7;

    /// <summary>
    /// Status format version.
    /// </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// An incrementing sequence of states is saved with each success.
    /// </summary>
    [JsonProperty("sequence", Required = Required.Always)]
    public long Sequence { get; set; }

    /// <summary>
    /// Snapshot pinned, request not yet started.
    /// </summary>
    [JsonProperty("pending_requests", Required = Required.DisallowNull)]
    public List<PuloniaTaskRunRecord> PendingRequests { get; set; } = [];

    /// <summary>
    /// The only active run in the queue of this instance; the runs sent by the main instance to this instance are also executed in the queue of this instance.
    /// </summary>
    [JsonProperty("active_run")]
    public PuloniaTaskRunRecord? ActiveRun { get; set; }

    /// <summary>
    /// A run that has ended but not yet confirmed writing to the immutable history file.
    /// </summary>
    [JsonProperty("pending_archives", Required = Required.DisallowNull)]
    public List<PuloniaTaskRunRecord> PendingArchives { get; set; } = [];

    // The completion record belongs to the account progress, exists in accounts/<账户 ID>/route-completions.json, and is not in the instance running status.

    /// <summary>
    /// The scheduled trigger cursor of the processed schedule is shared by recovery, supplementary triggering and clock rollback; the hotkey does not write the cursor.
    /// Each existing scheduled trigger can have at most one, and will be eliminated by scheduling check after the plan or trigger is deleted.
    /// </summary>
    public List<PuloniaTaskTriggerState> TriggerStates { get; set; } = [];
}
