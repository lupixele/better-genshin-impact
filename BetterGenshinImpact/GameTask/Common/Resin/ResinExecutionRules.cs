using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Inventory forecasting and target calculation shared by the execution layer; does not understand pictures and does not modify parameters. </summary>
public static class ResinExecutionRules
{
    /// <summary> Judge that a certain type of resin may still be used this time; read the remaining times when specified separately, and read the switch in other ways. </summary>
    public static bool CanUse(ResinUsage usage, ResinClaimSelector selector, ResinKind kind)
        => usage.Mode == ResinUsageMode.PerType ? selector.RemainingCounts[kind] > 0 : usage.Allowed[kind];

    /// <summary> Use the inventory in the top column before claiming the prize to predict whether it is the last round; continue if the identification fails or the remaining amount of replenished resin is unknown. </summary>
    /// <param name="usage">This setting. </param>
    /// <param name="selector">The selector that successfully claimed the prize has been recorded. </param>
    /// <param name="originalBefore">The original points before receiving the prize; if the recognition fails, it will be null. </param>
    /// <param name="condensedBefore">The number of condensed items before receiving the prize; if the recognition fails, it will be null. </param>
    /// <param name="claimedKind">The type used this time. </param>
    /// <param name="originalSpent">This time consumes original points. </param>
    public static bool IsLastRound(ResinUsage usage, ResinClaimSelector selector, int? originalBefore,
        int? condensedBefore, ResinKind claimedKind, int originalSpent)
    {
        if (selector.IsTargetReached) return true;
        // The prize pop-up window is not visible for a moment, and the inventory is fragile. After opening, you may play one more round, and it will end when there are no candidates next time.
        if (CanUse(usage, selector, ResinKind.Transient) || CanUse(usage, selector, ResinKind.Fragile)) return false;
        if (originalBefore is null || condensedBefore is null) return false;
        var original = originalBefore.Value - (claimedKind == ResinKind.Original ? originalSpent : 0);
        var condensed = condensedBefore.Value - (claimedKind == ResinKind.Condensed ? 1 : 0);
        return !(CanUse(usage, selector, ResinKind.Condensed) && condensed > 0)
            && !(CanUse(usage, selector, ResinKind.Original) && original >= 20);
    }

    /// <summary>When there are no candidates, there is a resin row or a clear shortage prompt indicating that the inventory is insufficient; when there is no interpretable information in OCR, it means that no option was found. </summary>
    public static ResinStopReason NoCandidateReason(IReadOnlySet<ResinKind> offered, bool shortageDetected)
        => offered.Count > 0 || shortageDetected ? ResinStopReason.ResinExhausted : ResinStopReason.NoUsableOption;

    /// <summary>Convert the inventory into the number of times you are allowed to use to receive rewards. When specifying each category separately, the remaining quota will not be exceeded. </summary>
    /// <param name="usage">This setting. </param>
    /// <param name="inventory">Inventory, the original is points, and the others are quantities. </param>
    /// <param name="remaining">The remaining quota when specified separately; when empty, the initial quota is used. </param>
    public static ResinKindValues<int> AvailableClaims(ResinUsage usage, ResinKindValues<int> inventory,
        ResinKindValues<int>? remaining = null)
    {
        var available = new ResinKindValues<int>();
        foreach (var kind in ResinKinds.InOrder)
        {
            var count = Math.Max(0, inventory[kind]);
            // The default and priority 40 follows the old formula of Leyline Flower: first calculate based on 40 points, and then count again when there is enough 20 points left to avoid running out of exhaustion mode.
            if (kind == ResinKind.Original)
                count = usage.OriginalTier == OriginalResinTier.Only20 ? count / 20 : count / 40 + (count % 40 >= 20 ? 1 : 0);
            available[kind] = usage.Mode == ResinUsageMode.PerType
                ? Math.Min(count, (remaining ?? usage.Counts)[kind]) : usage.Allowed[kind] ? count : 0;
        }
        return available;
    }

    /// <summary> Calculate the number of times this pre-calculated batch can continue to receive rewards; the total number of times and the individual designations will be deducted from the completed goals. </summary>
    public static int TargetRunCount(ResinUsage usage, int availableClaims, int claimCount = 0)
        => usage.Mode switch
        {
            ResinUsageMode.RunCount => Math.Min(availableClaims, Math.Max(0, usage.RunCount - claimCount)),
            ResinUsageMode.PerType => Math.Min(availableClaims, Math.Max(0, ResinKinds.InOrder.Sum(kind => usage.Counts[kind]) - claimCount)),
            _ => availableClaims
        };
}
