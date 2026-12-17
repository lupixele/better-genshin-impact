using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A copy of the mission plan’s meta-information, mission tree, and entry configuration.
/// </summary>
public sealed class PuloniaTaskPlan
{
    /// <summary>
    /// Currently supported file format versions.
    /// </summary>
    /// <remarks>
    /// Version 3 replaces presets and grouped public parameters with shared settings (settings, profile_id);
    /// Version 4 runs the account settings with a single value of <c>account_id</c> replacing the account binding list <c>accounts</c> and removing the trigger's <c>account_id</c>.
    /// During the development period, old versions will not be converted or read, and old plan files need to be deleted and rebuilt.
    /// </remarks>
    public const int CurrentSchemaVersion = 4;

    /// <summary>
    /// Stability plan ID, also used as storage file name.
    /// </summary>
    [JsonProperty("id", Required = Required.Always)]
    public string Id { get; set; } = PuloniaId.NewPlanId();

    /// <summary>
    /// File format version, unknown versions cannot be automatically downgraded for reading.
    /// </summary>
    [JsonProperty("schema_version", Required = Required.Always)]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// Content revision number; 0 for new plans, incremented after successful save.
    /// </summary>
    [JsonProperty("revision", Required = Required.Always)]
    public long Revision { get; set; }

    /// <summary>
    /// The plan display name does not change the ID when modified.
    /// </summary>
    [JsonProperty("name", Required = Required.Always)]
    public string Name { get; set; } = "new plan";

    /// <summary>
    /// User-filled plan description.
    /// </summary>
    [JsonProperty("description")]
    public string? Description { get; set; }

    /// <summary>
    /// Plan usage tag is only used for interface belonging grouping and does not participate in execution logic; old files are read according to the normal plan by default.
    /// </summary>
    [JsonProperty("purpose", Required = Required.DisallowNull)]
    public PuloniaTaskPlanPurpose Purpose { get; set; } = PuloniaTaskPlanPurpose.General;

    /// <summary>
    /// The only root node, the type is fixed to group.
    /// </summary>
    [JsonProperty("root_task", Required = Required.Always)]
    public PuloniaTask RootTask { get; set; } = new() { Name = "root group" };

    /// <summary>
    /// Planned timing and hotkey configuration, running status and scheduling cursor are not written here.
    /// </summary>
    [JsonProperty("triggers", Required = Required.DisallowNull)]
    public List<PuloniaTaskTrigger> Triggers { get; set; } = [];

    /// <summary>
    /// Running account settings: empty (default) means following the current account of the instance and not switching; <c>acc_…</c> means specifying the account and switching to this account first if necessary.
    /// Both normal plans and one-stop plans are supported; only accounts with filled in UID can be specified and checked by run preparation.
    /// </summary>
    [JsonProperty("account_id")]
    public string? AccountId { get; set; }
}
