using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Editable, persistent task tree node; running status is not written to this model.
/// </summary>
public sealed class PuloniaTask
{
    /// <summary>
    /// Stable node IDs that remain unchanged when renaming and moving nodes.
    /// </summary>
    [JsonProperty("id", Required = Required.Always)]
    public string Id { get; set; } = PuloniaId.NewTaskId();

    /// <summary>
    /// User-visible task name.
    /// </summary>
    [JsonProperty("name", Required = Required.Always)]
    public string Name { get; set; } = "new tasks";

    /// <summary>
    /// A unique type-discriminating field, such as group, pathing, or builtin.mail.
    /// </summary>
    [JsonProperty("task_type", Required = Required.Always)]
    public string TaskType { get; set; } = "group";

    /// <summary>
    /// Resource location; does not participate in node identity determination.
    /// </summary>
    [JsonProperty("path")]
    public string? Path { get; set; }

    /// <summary>Explicit sources and confirmed repository versions of remote resources; old path references continue to be read-compatible. </summary>
    [JsonProperty("resource", NullValueHandling = NullValueHandling.Ignore)]
    public ScriptResourceReference? Resource { get; set; }

    /// <summary>The capability description matches the resource identity used, and the remote source contains the warehouse ID. </summary>
    [JsonIgnore]
    public string? ResourceKey => Resource?.ScopeKey ?? Path;

    /// <summary>
    /// Fixed resource content fingerprint when created or explicitly updated; refuses to execute silently when the resource changes.
    /// </summary>
    [JsonProperty("resource_version")]
    public string? ResourceVersion { get; set; }

    /// <summary>
    /// The node's own switch; closing the parent group does not modify the child node switch.
    /// </summary>
    [JsonProperty("is_enabled")]
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Task parameters that only belong to this task and are not propagated downward; retain the difference between default, null, false, 0 and set. Grouping holds empty objects.
    /// </summary>
    [JsonProperty("parameters", Required = Required.DisallowNull)]
    public JObject Parameters { get; set; } = new();

    /// <summary>
    /// Shared setting coverage of this node: a sparse collection of setting item IDs to values, writable by any node, propagated downward; an empty object indicates all inheritance.
    /// </summary>
    [JsonProperty("settings", Required = Required.DisallowNull)]
    public JObject Settings { get; set; } = new();

    /// <summary>
    /// The setting scheme ID used by this node; the scheme takes effect before this node's own <see cref="Settings"/> in the setting chain.
    /// </summary>
    [JsonProperty("profile_id", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProfileId { get; set; }

    /// <summary>
    /// The order of subtasks is the order of execution, and leaf tasks must be empty.
    /// </summary>
    [JsonProperty("children", Required = Required.DisallowNull)]
    public List<PuloniaTask> Children { get; set; } = [];

    /// <summary>
    /// The number of times the group completes the execution of the subtask list; both null and 1 mean execution only once.
    /// </summary>
    [JsonProperty("repeat_count", NullValueHandling = NullValueHandling.Ignore)]
    public int? RepeatCount { get; set; }

    /// <summary>
    /// Inheritable execution strategy, inheritance will continue if the fields are not filled in.
    /// </summary>
    [JsonProperty("policy", Required = Required.DisallowNull)]
    public PuloniaTaskPolicy Policy { get; set; } = new();

    /// <summary>
    /// The source of a catalog or plan reference; references and editable subtasks are mutually exclusive.
    /// </summary>
    [JsonProperty("source")]
    public PuloniaTaskSource? Source { get; set; }

    // The tree view expanded state does not belong to the plan and is stored in the editor's plan-view-state.json.
}
