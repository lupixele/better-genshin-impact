using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The task type, default parameters and verification instructions provided by the executor.
/// </summary>
public sealed class PuloniaTaskDefinition
{
    /// <summary>
    /// The name of the capability displayed to users.
    /// </summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>
    /// A description of the capability usage displayed to users.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// Whether a game session must be prepared and task input exclusive before this ability can be executed.
    /// </summary>
    public bool RequiresGameSession { get; init; }

    /// <summary>
    /// The default root directory of the relative resource path; when empty, the base directory of this build is used.
    /// </summary>
    public string? ResourceBaseDirectory { get; init; }

    /// <summary>
    /// Task type.
    /// </summary>
    public string TaskType { get; init; } = string.Empty;

    /// <summary>
    /// The bound resource identifier; JS must be filled in and consistent with the node Path.
    /// </summary>
    public string? ResourceId { get; init; }

    /// <summary>
    /// Parameter format version.
    /// </summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>
    /// Type default parameters.
    /// </summary>
    public JObject DefaultParameters { get; init; } = new();

    /// <summary>
    /// Supported JSON Schema subsets: type, properties, required, additionalProperties, items, enum, minimum.
    /// </summary>
    public JObject ParameterSchema { get; init; } = new() { ["type"] = "object" };

    /// <summary>
    /// Shared settings used by this ability: Set item ID to parameter path (dot separated). Unbound setting items have no effect on this ability;
    /// Top-level parameters overridden by bindings do not accept node task parameters or call overrides for direct writing.
    /// </summary>
    public IReadOnlyDictionary<string, string> SettingBindings { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Whether capabilities are provided by the standalone task registry; add a menu to collapse them into the "Independent Tasks" submenu.
    /// </summary>
    public bool IsSoloTask { get; init; }

    /// <summary>
    /// Menu group name, no separator line is inserted between capabilities in the same group.
    /// </summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>
    /// The menu is sorted with the smallest value first.
    /// </summary>
    public int Order { get; init; }

    /// <summary>
    /// The default order when creating a new one-stop configuration; 0 means not to join by default.
    /// </summary>
    public int OneDragonOrder { get; init; }
}
