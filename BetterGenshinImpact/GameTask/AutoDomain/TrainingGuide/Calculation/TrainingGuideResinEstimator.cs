using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>The resin is estimated based on the material actually read at the entrance; every 20 body expectations of this difficulty can be passed in, and unread high-level requirements will not be calculated. </summary>
public static class TrainingGuideResinEstimator
{
    public static int? Estimate(IReadOnlyList<TrainingGuideMaterialReading> readings, int reservePercent,
        int resinPerClaim, IReadOnlyList<decimal>? expectedDropsPer20 = null)
    {
        if (resinPerClaim is not (20 or 40 or 60)) throw new ArgumentOutOfRangeException(nameof(resinPerClaim));
        if (reservePercent is < 0 or > TrainingGuideRunCalculator.MaxCraftingBonusReservePercent) throw new ArgumentOutOfRangeException(nameof(reservePercent));
        var targets = readings.Where(r => r.IsTarget).ToArray();
        if (targets.Length == 0) return 0;
        if (readings.Select(r => r.Material.Family).Distinct().Count() != 1) return null;
        var maxTier = targets.Max(r => r.Material.Tier);
        var levels = new TrainingGuideMaterialReading[maxTier + 1];
        for (var tier = 0; tier <= maxTier; tier++)
        {
            var candidates = readings.Where(r => r.Material.Tier == tier).Distinct().ToArray();
            if (candidates.Length != 1) return null;
            levels[tier] = candidates[0];
        }
        var drops = TrainingGuideDropExpectations.Per20(targets[0].Material.IsWeapon);
        if (expectedDropsPer20 != null)
        {
            if (expectedDropsPer20.Count != drops.Length || expectedDropsPer20.Any(value => value < 0))
                throw new ArgumentException("Drop expectation does not match material level", nameof(expectedDropsPer20));
            drops = expectedDropsPer20.ToArray();
        }
        var calculationLevels = levels.Select((level, tier) => new TrainingGuideMaterialLevel(
            level.Material.Name, level.Stock, level.Required, drops[tier] * resinPerClaim / 20m)).ToArray();
        var runs = TrainingGuideRunCalculator.FindMinimumRuns(calculationLevels, reservePercent);
        return runs is int count ? checked(count * resinPerClaim) : null;
    }
}
