using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A task-capable read-only lightweight resource index and scan diagnostics.
/// </summary>
public sealed class PuloniaTaskResourceIndex
{
    /// <summary>
    /// A list of resources stably sorted by relative paths.
    /// </summary>
    public IReadOnlyList<PuloniaTaskResourceDescriptor> Resources { get; }

    /// <summary>
    /// Whether the scan was truncated due to the safety limit.
    /// </summary>
    public bool IsTruncated { get; }

    /// <summary>
    /// The number of inaccessible directories to skip during scanning.
    /// </summary>
    public int SkippedDirectoryCount { get; }

    /// <summary>
    /// Create an immutable resource index.
    /// </summary>
    public PuloniaTaskResourceIndex(IReadOnlyList<PuloniaTaskResourceDescriptor> resources,
        bool isTruncated, int skippedDirectoryCount)
    {
        Resources = resources;
        IsTruncated = isTruncated;
        SkippedDirectoryCount = skippedDirectoryCount;
    }
}
