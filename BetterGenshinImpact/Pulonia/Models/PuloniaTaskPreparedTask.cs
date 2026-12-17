using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Run the read-only execution node to be generated, retaining the source location but not writing the execution behavior into the model.
/// </summary>
public sealed class PuloniaTaskPreparedTask
{
    /// <summary>
    /// The parameters copied and frozen during construction are never exposed to the outside world to prevent the caller from modifying the running configuration through JToken.
    /// </summary>
    private readonly JObject _parameters;

    /// <summary>
    /// Strategies that are copied and frozen during construction are never exposed to the outside world.
    /// </summary>
    private readonly PuloniaTaskPolicy _policy;

    /// <summary>
    /// Original plan ID.
    /// </summary>
    [JsonProperty("plan_id")]
    public string PlanId { get; }

    /// <summary>
    /// Expand the node ID; the directory resource uses a stable ID generated from a relative path.
    /// </summary>
    [JsonProperty("task_id")]
    public string TaskId { get; }

    /// <summary>
    /// The source node ID is edited in the tree and the catalog expansion is positioned to its reference group.
    /// </summary>
    [JsonProperty("source_task_id")]
    public string SourceTaskId { get; }

    /// <summary>
    /// Contains the planned call path and the address of the grouped execution round, without relying on names or array subscripts.
    /// </summary>
    [JsonProperty("task_address")]
    public string TaskAddress { get; }

    /// <summary>
    /// Fixed name when preparing.
    /// </summary>
    [JsonProperty("name")]
    public string Name { get; }

    /// <summary>
    /// Node type.
    /// </summary>
    [JsonProperty("task_type")]
    public string TaskType { get; }

    /// <summary>
    /// Contains the valid enabled state of the ancestor switch.
    /// </summary>
    [JsonProperty("is_enabled")]
    public bool IsEnabled { get; }

    /// <summary>
    /// The absolute path after local resource resolution; the warehouse resource is empty, and the executor presses <see cref="Resource"/> to read from the reserved archive.
    /// Running snapshots do not record local cache locations.
    /// </summary>
    [JsonProperty("path")]
    public string? Path { get; }

    /// <summary>This is a fixed source version, and JS internal resource reading inherits the same positioning. </summary>
    [JsonProperty("resource", NullValueHandling = NullValueHandling.Ignore)]
    public ScriptResourceReference? Resource { get; }

    /// <summary>
    /// Resource content SHA-256 or directory listing fingerprint; does not mean the resource has been cached.
    /// </summary>
    [JsonProperty("resource_version")]
    public string? ResourceVersion { get; }

    /// <summary> Fixed route refresh rules during preparation (only used for map tracking nodes); snapshots are restored by original resource positioning by default. </summary>
    [JsonProperty("refresh_rule", NullValueHandling = NullValueHandling.Ignore)]
    public PuloniaRouteRefreshRule? RefreshRule { get; }

    /// <summary>
    /// Defensive copy of valid parameters; modifying the return value does not affect the run tree.
    /// </summary>
    [JsonProperty("parameters")]
    public JObject Parameters => (JObject)_parameters.DeepClone();

    /// <summary>
    /// The final source of each top-level parameter; top-level parameters written by shared settings are recorded as settings, see <see cref="SettingSources"/> for details.
    /// </summary>
    [JsonProperty("parameter_sources")]
    public IReadOnlyDictionary<string, string> ParameterSources { get; }

    /// <summary>
    /// The source of each shared setting item used by this task: default, node/&lt;Address&gt; or profile/&lt;Scheme ID&gt;@&lt;Address&gt;; the old snapshot is empty.
    /// </summary>
    [JsonProperty("setting_sources")]
    public IReadOnlyDictionary<string, string> SettingSources { get; }

    /// <summary>Do not write out when there is no shared setting source. The old snapshot is read in and then written out to keep it consistent word for word. </summary>
    public bool ShouldSerializeSettingSources() => SettingSources.Count > 0;

    /// <summary>
    /// A defensive copy of a valid policy; modifying the return value does not affect the run tree.
    /// </summary>
    [JsonProperty("policy")]
    public PuloniaTaskPolicy Policy => _policy.Clone();

    /// <summary>
    /// The expanded read-only subtree is in the same order as the user's arrangement.
    /// </summary>
    [JsonProperty("children")]
    public IReadOnlyList<PuloniaTaskPreparedTask> Children { get; }

    /// <summary>
    /// The data prepared this time is fixed, and all variable objects are copied and saved.
    /// </summary>
    [JsonConstructor]
    internal PuloniaTaskPreparedTask(string planId, string taskId, string sourceTaskId, string taskAddress,
        string name, string taskType, bool isEnabled, string? path, string? resourceVersion, JObject parameters,
        IDictionary<string, string> parameterSources, PuloniaTaskPolicy policy,
        IEnumerable<PuloniaTaskPreparedTask> children, ScriptResourceReference? resource = null,
        PuloniaRouteRefreshRule? refreshRule = null, IDictionary<string, string>? settingSources = null)
    {
        PlanId = planId;
        TaskId = taskId;
        SourceTaskId = sourceTaskId;
        TaskAddress = taskAddress;
        Name = name;
        TaskType = taskType;
        IsEnabled = isEnabled;
        Path = path;
        Resource = resource;
        ResourceVersion = resourceVersion;
        RefreshRule = refreshRule;
        _parameters = (JObject)parameters.DeepClone();
        _policy = policy.Clone();
        ParameterSources = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(parameterSources));
        SettingSources = new ReadOnlyDictionary<string, string>(settingSources is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(settingSources));
        Children = System.Array.AsReadOnly(children.ToArray());
    }
}
