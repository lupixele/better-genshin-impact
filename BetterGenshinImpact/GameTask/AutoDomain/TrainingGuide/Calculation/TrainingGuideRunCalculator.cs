using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>
/// A pure calculator for training plans. It does not access configurations, screenshots or input devices and is safe for post-scan estimation and post-prize recalculation.
/// </summary>
public static class TrainingGuideRunCalculator
{
    public const int MaxCraftingBonusReservePercent = 20;

    /// <summary>
    /// The actual reservation rate used in this calculation is obtained based on the brushing preference.
    /// Preference 0 uses user configuration; Preference 1 must rely entirely on inventory, drops, and normal crafting, so 0 is returned.
    /// </summary>
    public static int ResolveCraftingBonusReservePercent(int runPreference, int configuredPercent)
    {
        if (configuredPercent is < 0 or > MaxCraftingBonusReservePercent)
        {
            throw new ArgumentOutOfRangeException(nameof(configuredPercent),
                $"The synthetic income reservation rate must be between 0～{MaxCraftingBonusReservePercent}");
        }

        return runPreference switch
        {
            0 => configuredPercent,
            1 => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(runPreference), "Unknown training plan brushing preferences")
        };
    }

    /// <summary>
    /// Sequentially enumerates the number of brushes that meet all level requirements for the first time. Returns null if the limit cannot be met.
    /// </summary>
    public static int? FindMinimumRuns(
        IReadOnlyList<TrainingGuideMaterialLevel> levels,
        int craftingBonusReservePercent,
        int maxRuns = 10_000)
    {
        Validate(levels, craftingBonusReservePercent, maxRuns);

        for (var runs = 0; ; runs++)
        {
            if (IsSatisfiedAfterRuns(levels, runs, craftingBonusReservePercent))
            {
                return runs;
            }
            if (runs == maxRuns)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Simulates level-by-level retention and 3:1 compositing after a specified number of brushes.
    /// </summary>
    private static bool IsSatisfiedAfterRuns(
        IReadOnlyList<TrainingGuideMaterialLevel> levels,
        int runs,
        int craftingBonusReservePercent)
    {
        var carry = 0;
        var allSatisfied = true;

        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            var availableLong = level.Stock + level.ExpectedDropPerRun * runs + carry;
            if (availableLong > int.MaxValue)
            {
                throw new OverflowException("Material quantity exceeds supported range");
            }

            var available = (int)decimal.Floor(availableLong);
            var shortage = Math.Max(level.Required - available, 0);
            allSatisfied &= shortage == 0;

            var surplus = Math.Max(available - level.Required, 0);
            var crafted = i == levels.Count - 1 ? 0 : surplus / 3;
            // Percents are integers, calculated using rational numbers to avoid floating point errors on integer boundaries.
            var reservedBonus = (int)((long)crafted * craftingBonusReservePercent /
                                      (100 - craftingBonusReservePercent));
            carry = crafted + reservedBonus;
        }

        return allSatisfied;
    }

    private static void Validate(
        IReadOnlyList<TrainingGuideMaterialLevel> levels,
        int craftingBonusReservePercent,
        int nonNegativeValue)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count == 0)
        {
            throw new ArgumentException("Material family needs to contain at least one level", nameof(levels));
        }

        if (craftingBonusReservePercent is < 0 or > MaxCraftingBonusReservePercent)
        {
            throw new ArgumentOutOfRangeException(nameof(craftingBonusReservePercent),
                $"The synthetic income reservation rate must be between 0～{MaxCraftingBonusReservePercent}");
        }

        if (nonNegativeValue < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nonNegativeValue));
        }

        foreach (var level in levels)
        {
            if (level is null)
            {
                throw new ArgumentException("Material grade data cannot be missing", nameof(levels));
            }
            if (level.Stock < 0 || level.Required < 0 || level.ExpectedDropPerRun < 0)
            {
                throw new ArgumentException("Inventory, demand and expected drops cannot be negative", nameof(levels));
            }
        }
    }
}
