using System;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A completion record: the last time an account successfully executed a certain route. In the account progress <c>route-completions.json</c>, only the latest route is retained;
/// The "route completed this time" (<c>route_completions</c>) in the running record uses the same structure to save the details of each success.
/// It is considered immutable after writing: the read list and the cache share the same object, and can only be replaced or deleted in its entirety, and cannot be modified in place.
/// </summary>
public sealed class PuloniaRouteCompletion
{
    /// <summary>route identity: warehouse route <c>repository:&lt;warehouse ID&gt;/&lt;lowercase relative path&gt;</c>, local route <c>local:&lt;lowercase absolute path&gt;</c>. </summary>
    [JsonProperty("route", Required = Required.Always)]
    public string Route { get; init; } = string.Empty;

    /// <summary>Completion time (the time when the route file execution ends), UTC. </summary>
    [JsonProperty("completed_at", Required = Required.Always)]
    public DateTimeOffset CompletedAt { get; init; }

    /// <summary>The run ID that generated this record. </summary>
    [JsonProperty("run_id", Required = Required.Always)]
    public string RunId { get; init; } = string.Empty;

    /// <summary>The snapshot node address that generated this record. </summary>
    [JsonProperty("task_address", Required = Required.Always)]
    public string TaskAddress { get; init; } = string.Empty;

    /// <summary>The number of attempts to generate this record, starting from 1; used together with the run ID and node address as idempotent keys. </summary>
    [JsonProperty("attempt", Required = Required.Always)]
    public int Attempt { get; init; }

    /// <summary>Execute instance keys, such as <c>primary</c>, <c>webview: small a</c>. </summary>
    [JsonProperty("instance", Required = Required.Always)]
    public string Instance { get; init; } = string.Empty;

    /// <summary>The refresh rule summary during recording is only used to display the "recording rules" in the overview; the current rules are used when judging CD. </summary>
    [JsonProperty("rule", Required = Required.Always)]
    public PuloniaRouteCompletionRule Rule { get; init; } = new();

    /// <summary>
    /// Whether it comes from the same run, the same node, and the same attempt as another record; this is used to maintain idempotence when writing repeatedly.
    /// </summary>
    /// <param name="other">Another completed record. </param>
    public bool IsSameAttempt(PuloniaRouteCompletion other)
        => RunId == other.RunId && TaskAddress == other.TaskAddress && Attempt == other.Attempt;
}
