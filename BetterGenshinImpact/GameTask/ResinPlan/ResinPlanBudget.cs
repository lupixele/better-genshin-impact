using System;
using System.Collections.Frozen;
using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Budget calculation of physical plan: Generate resin settings for each subtask based on remaining budget and current holdings. Pure calculation, no game operation.
/// The budget unit is resin points: original is based on actual points, and each condensed one counts 60 points.
/// </summary>
public static class ResinPlanBudget
{
    /// <summary>The points converted into a concentrated resin are also the essence consumed to synthesize a concentrated resin. </summary>
    public const int CondensedPoints = 60;

    /// <summary>The minimum number of original points required to receive a reward from Secret Realm, Nether Realm, and Leyline Flower. </summary>
    public const int MinClaimPoints = 20;

    /// <summary>The leader receives the original points as a reward. </summary>
    public const int BossClaimPoints = 40;

    /// <summary>Concentrated resin holds the upper limit. </summary>
    public const int CondensedCapacity = 5;

    /// <summary>The original points are collected once for 40 levels; once collected for 40 levels, 2 times of transfer are used to double the points. </summary>
    public const int OriginalHighTierPoints = 40;

    /// <summary>The number of times for each migration activity is doubled per day; please follow this arrangement if the remaining number of times today cannot be read. </summary>
    public const int OverflowDailyClaims = 3;

    /// <summary> Calculate remaining budget. </summary>
    /// <param name="maxResin">The most points consumed this time; 0 or negative number means all. </param>
    /// <param name="spentPoints">Points that have been consumed. </param>
    /// <returns>Remaining points; all modes return null, indicating that it is only limited by holdings. </returns>
    public static int? Remaining(int maxResin, int spentPoints)
        => maxResin <= 0 ? null : Math.Max(0, maxResin - spentPoints);

    /// <summary>The resin report of the sub-task is converted into points; the moment and fragility added before the boss battle are also counted at 60 points each. </summary>
    /// <param name="report">Subtask report; null if the subtask has not been started. </param>
    /// <returns>Consumption points. </returns>
    public static int Points(ResinUsageReport? report)
        => report is null
            ? 0
            : report.Consumed.Original + CondensedPoints * (report.Consumed.Condensed + report.Consumed.Transient + report.Consumed.Fragile);

    /// <summary>
    /// Resin setup for generating Rift, Netherland or Leyline Flower stages.
    /// All modes are refreshed until exhausted; limited modes are first arranged to be concentrated according to the budget, and then arranged in 20-point increments to ensure that the budget is not exceeded.
    /// </summary>
    /// <param name="remaining">Remaining budget; null indicates all modes. </param>
    /// <param name="stock">Current holdings. </param>
    /// <returns>Resin setting; returns null if it is less than once. </returns>
    public static ResinUsage? BuildClaimUsage(int? remaining, ResinPlanStock stock)
    {
        if (remaining is not { } budget)
        {
            return stock.CanClaim
                ? new ResinUsage { Mode = ResinUsageMode.Exhaust, Allowed = new() { Condensed = true, Original = true } }
                : null;
        }

        // 1. Enrichments are arranged only according to the identified quantity, each consuming 60 points of budget
        var condensed = Math.Min(stock.KnownCondensed, budget / CondensedPoints);
        // 2. Original uses a fixed 20-point tier, which is limited by holdings and remaining budget.
        var original = Math.Min(stock.Original / MinClaimPoints, (budget - condensed * CondensedPoints) / MinClaimPoints);
        if (condensed + original <= 0)
        {
            return null;
        }

        return new ResinUsage
        {
            Mode = ResinUsageMode.PerType,
            Counts = new() { Condensed = condensed, Original = original },
            OriginalTier = OriginalResinTier.Only20
        };
    }

    /// <summary>
    /// The resin ability of the leader in the stamina plan: the designated number of times and brushing until exhausted are used for the leader, only the original essence is used, and no temporary or fragile replenishment is provided.
    /// The resin editor in the boss subquest settings is shown with this ability.
    /// </summary>
    public static ResinUsageCapability BossCapability { get; } = new()
    {
        Modes = new[] { ResinUsageMode.Exhaust, ResinUsageMode.RunCount }.ToFrozenSet(),
        Kinds = new()
        {
            Condensed = ResinKindSupport.Unsupported,
            Original = ResinKindSupport.Direct,
            Transient = ResinKindSupport.Unsupported,
            Fragile = ResinKindSupport.Unsupported
        },
        Tiers = Array.AsReadOnly(new[] { OriginalResinTier.Default }),
        Defaults = new ResinUsage { Mode = ResinUsageMode.RunCount, RunCount = 1, Allowed = new() { Original = true } },
        Hints = new()
        {
            UnsupportedReasons = new()
            {
                Condensed = "Concentrated resin cannot be used in boss fights",
                Transient = "The physical strength program uses only original and concentrated resins",
                Fragile = "The physical strength program uses only original and concentrated resins"
            },
            PerTypeUnsupportedReason = "Boss crusade is only controlled by the number of times you receive rewards.",
            DefaultTierDescription = "The boss always uses 40 raw resin"
        }
    };

    /// <summary>The upper limit of the number of crusades is taken from the leader's own resin setting: this is the number of times when the number is specified, and there is no limit when the number of times is exhausted. </summary>
    /// <param name="usage">Boss resin settings. </param>
    /// <returns>Maximum number of times; null means no limit, only subject to budget and holdings. </returns>
    public static int? BossRunLimit(ResinUsage usage)
        => usage.Mode == ResinUsageMode.RunCount ? Math.Max(1, usage.RunCount) : null;

    /// <summary>Resin settings for the boss generation stage: only use the original essence, do not use the moment, fragile replenishment, the number of times is limited by the remaining budget and holdings. </summary>
    /// <param name="remaining">Remaining budget; null indicates all modes. </param>
    /// <param name="stock">Current holdings. </param>
    /// <param name="runLimit">The upper limit of times in the boss settings; null means grinding until exhausted. </param>
    /// <returns>Resin setting; returns null when the original value is less than one crusade. </returns>
    public static ResinUsage? BuildBossUsage(int? remaining, ResinPlanStock stock, int? runLimit)
    {
        var points = remaining is { } budget ? Math.Min(stock.Original, budget) : stock.Original;
        var count = points / BossClaimPoints;
        if (runLimit is { } limit)
        {
            count = Math.Min(limit, count);
        }

        return count <= 0
            ? null
            : new ResinUsage { Mode = ResinUsageMode.RunCount, RunCount = count, Allowed = new() { Original = true } };
    }

    /// <summary>
    /// Calculate the number of concentrated copies to be synthesized in priority: the original essence can be used first to deduct the reservation that can only be used later, and then converted at 60 points per copy, not exceeding the holding limit.
    /// In limited mode, existing concentrates will occupy the budget first to avoid synthesizing concentrates that are not used this time.
    /// </summary>
    /// <param name="remaining">Remaining budget; null indicates all modes. </param>
    /// <param name="stock">Current holding amount; not synthesized when the condensed quantity is unknown. </param>
    /// <param name="originalReserve">Essential points needed to be reserved for subsequent stages (e.g. boss crusade). </param>
    /// <returns>The number of synthesis parts, 0 means no synthesis. </returns>
    public static int CraftCount(int? remaining, ResinPlanStock stock, int originalReserve)
    {
        if (stock.Condensed is not { } condensed)
        {
            return 0;
        }

        var original = remaining is { } budget
            ? Math.Min(stock.Original, budget - condensed * CondensedPoints)
            : stock.Original;
        // Reserve may be "reserve all" (int.MaxValue), subtract by long to avoid overflow
        var available = (long)original - originalReserve;
        if (available < CondensedPoints)
        {
            return 0;
        }

        return (int)Math.Max(0, Math.Min(CondensedCapacity - condensed, available / CondensedPoints));
    }

    /// <summary>
    /// Resin settings for generating transfers: only use the original essence, because the concentrate neither enjoys nor consumes double.
    /// When it is strictly closed, use level 40 to receive ⌈r/2⌉ times, and play a few times less; when it is strictly opened, or when the budget is insufficient for 40 levels, use level 20 to receive min(r, ⌊P/20⌋) times.
    /// Use double as often as possible. P is the original essence that can be used for this collection: all modes are holdings, and limited modes are limited by the remaining budget.
    /// </summary>
    /// <param name="remaining">Remaining budget; null indicates all modes. </param>
    /// <param name="stock">Current holdings. </param>
    /// <param name="doubles">The number of doubles remaining today is r. </param>
    /// <param name="strict"> Whether to strictly use level 20. </param>
    /// <returns>Resin setting; returns null if it cannot be obtained at one time. </returns>
    public static ResinUsage? BuildOverflowUsage(int? remaining, ResinPlanStock stock, int doubles, bool strict)
    {
        if (doubles <= 0)
        {
            return null;
        }

        var points = remaining is { } budget ? Math.Min(stock.Original, budget) : stock.Original;

        // 1. Strictly closed: 40 levels are collected; use them directly when the original content is enough. When the 40 levels are not reached, the sub-task will use 20 levels instead, which will only be less.
        if (!strict)
        {
            var highTierClaims = (doubles + 1) / 2;
            if (points >= highTierClaims * OriginalHighTierPoints)
            {
                return OriginalOnly(highTierClaims, OriginalResinTier.Prefer40);
            }
        }

        // 2. Strictly open, or the original content is not enough for 40 levels: 20 levels are collected, and each time you use it, you will get double the amount.
        var claims = Math.Min(doubles, points / MinClaimPoints);
        return claims > 0 ? OriginalOnly(claims, OriginalResinTier.Only20) : null;
    }

    /// <summary>The number of original points reserved for a transfer before synthesis and concentration: strictly closed is 40 × ⌈r/2⌉, strictly opened is 20 × r. </summary>
    /// <param name="doubles">The number of doubles remaining today is r. </param>
    /// <param name="strict"> Whether to strictly use level 20. </param>
    /// <returns>Reserved points. </returns>
    public static int OverflowReserve(int doubles, bool strict)
        => doubles <= 0 ? 0 : strict ? doubles * MinClaimPoints : (doubles + 1) / 2 * OriginalHighTierPoints;

    /// <summary>Saturated addition: Returns int.MaxValue (all reserved) when the sum of the two reserved items exceeds the int range. </summary>
    /// <param name="left">First item. </param>
    /// <param name="right">Second item. </param>
    /// <returns> and; int.MaxValue on overflow. </returns>
    public static int SaturatingAdd(int left, int right)
        => (int)Math.Min(int.MaxValue, (long)left + right);

    /// <summary>Only use the original resin and receive the resin settings several times according to the specified gear. </summary>
    /// <param name="claims">Number of prizes received. </param>
    /// <param name="tier">Original gear. </param>
    /// <returns>Resin settings. </returns>
    private static ResinUsage OriginalOnly(int claims, OriginalResinTier tier) => new()
    {
        Mode = ResinUsageMode.PerType,
        Counts = new() { Original = claims },
        OriginalTier = tier
    };

    /// <summary>The number of essence points that need to be reserved in the boss stage; when the boss is exhausted, all the essence points will be retained and will no longer be synthesized. </summary>
    /// <param name="enabled"> Whether the leader participates. </param>
    /// <param name="runLimit">The upper limit of times in the boss settings; null means grinding until exhausted. </param>
    /// <returns>Reserved points. </returns>
    public static int BossReserve(bool enabled, int? runLimit)
        => !enabled ? 0 : runLimit is { } limit ? Math.Max(0, limit) * BossClaimPoints : int.MaxValue;
}
