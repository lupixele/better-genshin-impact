using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The input collected by the new task form is verified by PuloniaTaskCreationService and the task node is established.
/// </summary>
public sealed class PuloniaTaskCreationRequest
{
    /// <summary>Node name, the caller has removed the leading and trailing spaces. </summary>
    public required string Name { get; init; }

    /// <summary>Selected capability definition. </summary>
    public required PuloniaTaskDefinition Definition { get; init; }

    /// <summary>Selected resources; tasks without resources such as Shell and in-process C# are empty. </summary>
    public PuloniaTaskResourceDescriptor? Resource { get; init; }

    /// <summary>Explicit parameters that change from the default value of relative capabilities are directly saved as parameters of nodes or groups. </summary>
    public JObject Overrides { get; init; } = new();

    /// <summary>Add method when selecting route or recording directory. </summary>
    public PuloniaTaskDirectoryImportMode DirectoryImportMode { get; init; } = PuloniaTaskDirectoryImportMode.Reference;

    /// <summary>Whether to include all subdirectories when adding directories in batches. </summary>
    public bool IncludeSubdirectories { get; init; } = true;
}
