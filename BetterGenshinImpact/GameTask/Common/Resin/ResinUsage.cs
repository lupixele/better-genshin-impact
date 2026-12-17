using System.Linq;
using System.Diagnostics.CodeAnalysis;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Resin settings shared by the prize-receiving tasks; used as value objects, replaced as a whole when saving, and the shared instance will not be modified in place. </summary>
public sealed record ResinUsage
{
    /// <summary>Allowed resins; use default switch for JSON null. </summary>
    private ResinKindValues<bool> _allowed = new() { Condensed = true, Original = true };

    /// <summary> Various target times; use all 0 for JSON null. </summary>
    private ResinKindValues<int> _counts = new();

    /// <summary>How to use. </summary>
    public ResinUsageMode Mode { get; set; } = ResinUsageMode.Exhaust;

    /// <summary>The number of times to successfully claim the prize when specifying the number of times to claim the prize. </summary>
    public int RunCount { get; set; } = 1;

    /// <summary>The resin allowed to be used when brushed until exhausted and specified times. </summary>
    [AllowNull]
    public ResinKindValues<bool> Allowed
    {
        get => _allowed;
        set => _allowed = value ?? new() { Condensed = true, Original = true };
    }

    /// <summary>The number of awards received for each type of resin when specified separately by resin. </summary>
    [AllowNull]
    public ResinKindValues<int> Counts
    {
        get => _counts;
        set => _counts = value ?? new();
    }

    /// <summary>Original resin level. </summary>
    public OriginalResinTier OriginalTier { get; set; } = OriginalResinTier.Default;

    /// <summary>Verification based on task capabilities; fields that are not read in the current method retain their original values ​​and do not participate in verification. </summary>
    /// <param name="capability">Mission Capability Statement. </param>
    /// <returns>User-oriented error description; returns null if valid. </returns>
    public string? Validate(ResinUsageCapability capability)
    {
        // All methods should check the usage method and the supported range of gears.
        if (!capability.Modes.Contains(Mode))
            return "This task does not support current resin usage.";
        if (!capability.Tiers.Contains(OriginalTier))
            return "This task does not support the current original resin level.";

        if (Mode == ResinUsageMode.PerType)
        {
            // Specify only the number of reads respectively, and do not verify the retained switches and the total number of times.
            foreach (var kind in ResinKinds.InOrder)
            {
                if (Counts[kind] is < 0 or > 999)
                    return $"{ResinUsageText.DisplayName(kind)}The number of times to receive prizes must be 0–999.";
                if (!capability.IsSupported(kind) && Counts[kind] != 0)
                    return $"{ResinUsageText.DisplayName(kind)} cannot be used in this task, and the number of times to receive rewards must be 0.";
            }
            return ResinKinds.InOrder.Any(kind => Counts[kind] > 0) ? null : ResinUsageText.MissingCount;
        }

        // Depleted and specified times only read switches; only one locks open when using resin directly.
        foreach (var kind in ResinKinds.InOrder)
        {
            if (Allowed[kind] && !capability.IsSupported(kind))
                return $"{ResinUsageText.DisplayName(kind)} cannot be used for this task.";
        }
        if (capability.LockedKind is { } locked && !Allowed[locked])
            return $"This mission must be enabled {ResinUsageText.DisplayName(locked)}.";
        if (!ResinKinds.InOrder.Any(kind => Allowed[kind]))
            return ResinUsageText.MissingAllowed;
        if (Mode == ResinUsageMode.RunCount && RunCount == 0)
            return ResinUsageText.MissingCount;
        if (Mode == ResinUsageMode.RunCount && RunCount is < 1 or > 999)
            return "The number of times to claim the prize must be 1–999.";
        return null;
    }
}
