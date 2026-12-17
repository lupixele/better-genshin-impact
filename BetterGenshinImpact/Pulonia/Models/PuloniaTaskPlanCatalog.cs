using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Saves the interface order of the task plan list; this order does not belong to the execution content of any single plan.
/// </summary>
public sealed class PuloniaTaskPlanCatalog
{
    /// <summary>
    /// Currently supported directory format versions.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Directory file format version.
    /// </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// Stable plan IDs in the order displayed on the interface; IDs that no longer exist are ignored when reading.
    /// </summary>
    [JsonProperty("plan_order", Required = Required.DisallowNull)]
    public List<string> PlanOrder { get; set; } = [];
}
