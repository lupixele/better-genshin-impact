using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The explicit input prepared for this run does not read parameters from the global business configuration.
/// </summary>
public sealed class PuloniaTaskBuildOptions
{
    /// <summary> Optional editing tree running range, pruning only affects the preparation copy and retains the ancestor configuration. </summary>
    public string? TargetTaskId { get; set; }
    /// <summary>
    /// Description of available types and resources; unregistered types report an error during the preparation phase.
    /// </summary>
    public List<PuloniaTaskDefinition> Definitions { get; init; } = [];

    /// <summary>
    /// Resource base directory, used to resolve relative paths.
    /// </summary>
    public string BaseDirectory { get; init; } = System.AppContext.BaseDirectory;

    /// <summary>
    /// Path variable names and absolute directories, such as pathingRepoFolder.
    /// </summary>
    public Dictionary<string, string> PathVariables { get; init; } = new();

    // The running account comes from the account_id of the plan. The account directory is read by the preparation entry and fixed to the snapshot. It is no longer passed in as a preparation option.

    /// <summary>
    /// This call overrides, using the running node address as the key; the plan will not be rewritten.
    /// </summary>
    public Dictionary<string, JObject> ParameterOverrides { get; init; } = new();

    /// <summary>
    /// Maximum expansion depth, while constraining plan references and task trees.
    /// </summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>
    /// The maximum number of expanded nodes prevents directories and groups from being unbounded and occupying memory in multiple rounds of expansion.
    /// </summary>
    public int MaxNodes { get; init; } = 10000;
}
