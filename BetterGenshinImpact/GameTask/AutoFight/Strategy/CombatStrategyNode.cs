using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary>An immutable file or folder node in the policy directory tree. </summary>
public sealed class CombatStrategyNode
{
    /// <summary>Folder name or policy name without extension. </summary>
    public required string Name { get; init; }
    /// <summary>The path relative to the root directory. </summary>
    public required string RelativePath { get; init; }
    /// <summary>Whether it is a folder. </summary>
    public bool IsFolder { get; init; }
    /// <summary>Policy reference for files, null for folders. </summary>
    public CombatStrategyRef? Strategy { get; init; }
    /// <summary>Creation time, used for the default ordering of recordings. </summary>
    public DateTime CreationTimeUtc { get; init; }
    /// <summary>Modification time, used for sorting and metadata cache invalidation. </summary>
    public DateTime LastWriteTimeUtc { get; init; }
    /// <summary>Child node, folder first; file is an empty list. </summary>
    public IReadOnlyList<CombatStrategyNode> Children { get; init; } = [];
    /// <summary>The number of policy files in the subtree, the file is 1. </summary>
    public int FileCount { get; init; }
}
