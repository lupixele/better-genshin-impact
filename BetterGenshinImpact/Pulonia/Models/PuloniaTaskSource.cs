using Newtonsoft.Json;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Positioning information for a plan reference or directory reference.
/// </summary>
public sealed class PuloniaTaskSource
{
    /// <summary>
    /// Source type: plan or directory.
    /// </summary>
    [JsonProperty("kind", Required = Required.Always)]
    public string Kind { get; set; } = "directory";

    /// <summary>
    /// Plan reference target ID.
    /// </summary>
    [JsonProperty("plan_id")]
    public string? PlanId { get; set; }

    /// <summary>
    /// Directory location, supports path variables provided when running preparation.
    /// </summary>
    [JsonProperty("path")]
    public string? Path { get; set; }

    /// The confirmed warehouse location referenced by the <summary> directory, and the file list is expanded from this version. </summary>
    [JsonProperty("resource", NullValueHandling = NullValueHandling.Ignore)]
    public ScriptResourceReference? Resource { get; set; }

    /// <summary>
    /// Resource type in directory; prototype supports pathing and keymouse JSON files.
    /// </summary>
    [JsonProperty("task_type")]
    public string? TaskType { get; set; }

    /// <summary>
    /// Whether to include subdirectories; always skip reparse points.
    /// </summary>
    [JsonProperty("recursive")]
    public bool Recursive { get; set; } = true;

    /// <summary>
    /// Optional expected directory listing fingerprint to reject silent replacement when changed.
    /// </summary>
    [JsonProperty("version")]
    public string? Version { get; set; }
}
