using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>The resin usage range supported by the task is shared by parameter verification and subsequent interfaces and orchestration layers. </summary>
public sealed class ResinUsageCapability
{
    /// <summary>Default settings held internally by capabilities and do not expose mutable instances to callers. </summary>
    private ResinUsage _defaults = new();

    /// <summary>Supported usage methods. </summary>
    public required IReadOnlySet<ResinUsageMode> Modes { get; init; }

    /// <summary>The support method for each type of resin. </summary>
    public required ResinKindValues<ResinKindSupport> Kinds { get; init; }

    /// The original gears supported by <summary> are arranged in the order displayed on the interface. </summary>
    public required IReadOnlyList<OriginalResinTier> Tiers { get; init; }

    /// <summary>Default setting; writes and reads are deep copied, and the caller can edit the return value independently. </summary>
    public required ResinUsage Defaults
    {
        get => _defaults.Clone();
        init => _defaults = value.Clone();
    }

    /// <summary>Task-specific instructions; for empty items, the user will provide general copy. </summary>
    public ResinCapabilityHints Hints { get; init; } = new();

    /// <summary>When only one kind of resin is used directly to receive the prize, return the type that must be locked and opened. </summary>
    public ResinKind? LockedKind
    {
        get
        {
            ResinKind? locked = null;
            foreach (var kind in ResinKinds.InOrder)
            {
                if (Kinds[kind] != ResinKindSupport.Direct)
                    continue;
                if (locked is not null)
                    return null;
                locked = kind;
            }
            return locked;
        }
    }

    /// <summary>Determine whether a certain type of resin supports direct reward collection or pre-war replenishment. </summary>
    /// <param name="kind">Resin type. </param>
    /// <returns>True when supported for direct use or supplementation. </returns>
    public bool IsSupported(ResinKind kind) => Kinds[kind] != ResinKindSupport.Unsupported;
}

/// <summary>The mission-specific description of resin abilities does not include interface behavior. </summary>
public sealed class ResinCapabilityHints
{
    /// <summary>Each resin does not support the reason; when the corresponding item is null, use the general description. </summary>
    public ResinKindValues<string?> UnsupportedReasons { get; init; } = new();

    /// <summary>The reason why separate specification by resin is not supported. </summary>
    public string? PerTypeUnsupportedReason { get; init; }

    /// <summary>The specific meaning of the "default" original resin level. </summary>
    public string? DefaultTierDescription { get; init; }
}
