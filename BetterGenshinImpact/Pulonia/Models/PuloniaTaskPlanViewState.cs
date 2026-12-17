using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The interface state of the task plan editor (plan-view-state.json), which is the same level as plan-order.json;
/// Does not belong to any plan, does not enter running snapshots or execution records, and does not change plan revisions.
/// </summary>
public sealed class PuloniaTaskPlanViewState
{
    /// <summary>
    /// Currently supported format versions.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// File format version.
    /// </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// Record the collapsed task node ID according to the plan ID; unrecorded nodes are expanded by default, and plans or nodes that no longer exist are ignored when reading.
    /// </summary>
    [JsonProperty("collapsed_task_ids", Required = Required.DisallowNull)]
    public Dictionary<string, List<string>> CollapsedTaskIds { get; set; } = new(StringComparer.Ordinal);
}
