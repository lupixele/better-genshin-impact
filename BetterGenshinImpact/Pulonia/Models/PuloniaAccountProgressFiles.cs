using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Completion record file in account progress <c>User/Pulonia/accounts/&lt;Account ID&gt;/route-completions.json</c>: Only the latest one is retained for each route.
/// </summary>
public sealed class PuloniaRouteCompletionFile
{
    /// <summary>Currently supported format version. </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version, missing or different, refuses to read. </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Complete recording; route identities are not repeated. </summary>
    [JsonProperty("completions", Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<PuloniaRouteCompletion> Completions { get; set; } = [];
}

/// <summary>
/// The number of times the boss has received rewards in the account progress file <c>User/Pulonia/accounts/&lt;Account ID&gt;/boss-rewards.json</c>.
/// </summary>
public sealed class PuloniaBossRewardFile
{
    /// <summary>Currently supported format version. </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version, missing or different, refuses to read. </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>The cumulative number of each (plan, node, reset batch); the key is not repeated. </summary>
    [JsonProperty("rewards", Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<PuloniaBossRewardEntry> Rewards { get; set; } = [];
}

/// <summary>
/// The cumulative number of successful reward collections for a leader crusade node within a reset batch.
/// </summary>
public sealed class PuloniaBossRewardEntry
{
    /// <summary>
    /// SHA-256 hex string calculated from (plan ID, node ID, reset batch) (see PuloniaTaskStore.GetBossRewardKey),
    /// Same file name as the old <c>boss-rewards/&lt;hash&gt;.json</c>, executors and migrations get the same key.
    /// </summary>
    [JsonProperty("key", Required = Required.Always)]
    public string Key { get; set; } = string.Empty;

    /// <summary>The cumulative number of successful reward claims is not negative. </summary>
    [JsonProperty("count", Required = Required.Always)]
    public int Count { get; set; }

    /// <summary>Plan ID; recorded when new is written, old entries are not migrated. </summary>
    [JsonProperty("plan_id", NullValueHandling = NullValueHandling.Ignore)]
    public string? PlanId { get; set; }

    /// <summary>Node ID; recorded when new is written, old entries are not migrated. </summary>
    [JsonProperty("task_id", NullValueHandling = NullValueHandling.Ignore)]
    public string? TaskId { get; set; }

    /// <summary>Reset batch; new entries are recorded, old entries are not migrated. </summary>
    [JsonProperty("reset_id", NullValueHandling = NullValueHandling.Ignore)]
    public string? ResetId { get; set; }
}
