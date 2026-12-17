using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>Independent preview of old data import, no writing to new storage before confirmation. </summary>
public sealed class PuloniaTaskImportResult
{
    /// <summary>For plans to be imported, all IDs are reassigned. </summary>
    public List<PuloniaTaskPlan> Plans { get; } = [];
    /// <summary>Differences that cannot be fully represented or require user verification, with source files and node locations. </summary>
    public List<string> Differences { get; } = [];
    /// <summary>The source file and content fingerprint that has been read will not overwrite or delete the original file. </summary>
    public List<string> Sources { get; } = [];
    /// <summary>Chinese import report that can be copied and saved. </summary>
    public string Report => $"Import preview: {Plans.Count} plans\n\n"
        + string.Join("\n", Plans.Select(p => $"Plan: {p.Name} ({p.RootTask.Children.Count} top-level steps)"))
        + "\n\nCompatibility Difference: \n" + (Differences.Count == 0 ? "There are no known parameter conversion differences." : string.Join("\n", Differences.Select(d => "• " + d)))
        + "\n\nSource (original file retained): \n" + string.Join("\n", Sources)
        + "\n\nOld execution records, CDs, queued requests and breakpoints will not be imported. Missing resources and nodes that cannot be mapped are reserved as disabled steps and need to be modified before being enabled.";
}
