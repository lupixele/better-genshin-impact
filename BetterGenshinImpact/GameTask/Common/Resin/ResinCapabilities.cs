using System;
using System.Collections.Frozen;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>The resin capability statement for the four types of award-winning tasks can be directly quoted for subsequent task types. </summary>
public static class ResinCapabilities
{
    /// <summary>Secret Realm: three methods, four types of direct use, three original gears, refreshed until exhausted by default. </summary>
    public static ResinUsageCapability Domain { get; } = CreateRewardPromptCapability(
        new ResinUsage(), "By default, the current level of the prize collection interface is used.");

    /// <summary>The Secret Realm: The support range and default settings are the same as those in the Secret Realm. </summary>
    public static ResinUsageCapability StygianOnslaught { get; } = CreateRewardPromptCapability(
        new ResinUsage(), "By default, the current level of the prize collection interface is used.");

    /// <summary>Leyline Flower: three methods, four types of direct use, three levels, and the default reward is 6 times. </summary>
    public static ResinUsageCapability LeyLineOutcrop { get; } = CreateRewardPromptCapability(
        new ResinUsage { Mode = ResinUsageMode.RunCount, RunCount = 6 },
        "Switch to 40 when the activity is doubled, and use the current gear of the interface for the rest of the time.");

    /// <summary>Boss: The original essence can directly receive the reward, and it can be replenished for a moment and fragile before the battle. By default, only the original essence is used until it is exhausted. </summary>
    public static ResinUsageCapability Boss { get; } = new()
    {
        Modes = new[] { ResinUsageMode.Exhaust, ResinUsageMode.RunCount }.ToFrozenSet(),
        Kinds = new()
        {
            Condensed = ResinKindSupport.Unsupported,
            Original = ResinKindSupport.Direct,
            Transient = ResinKindSupport.Replenish,
            Fragile = ResinKindSupport.Replenish
        },
        Tiers = Array.AsReadOnly(new[] { OriginalResinTier.Default }),
        Defaults = new ResinUsage { Allowed = new() { Original = true } },
        Hints = new()
        {
            UnsupportedReasons = new() { Condensed = "Condensed resin is not currently supported in boss crusade." },
            PerTypeUnsupportedReason = "Boss crusade is only controlled by the number of times you receive rewards.",
            DefaultTierDescription = "The boss always uses 40 raw resin"
        }
    };

    /// <summary>Create independent capability objects for prize-receiving pop-up tasks to avoid sharing variable type declarations between different tasks. </summary>
    /// <param name="defaults">Task default settings. </param>
    /// <param name="defaultTierDescription">Default gear meaning. </param>
    /// <returns>Supports three methods, three gears, and four types of ability to directly use resin. </returns>
    private static ResinUsageCapability CreateRewardPromptCapability(ResinUsage defaults, string defaultTierDescription) => new()
    {
        Modes = new[] { ResinUsageMode.Exhaust, ResinUsageMode.RunCount, ResinUsageMode.PerType }.ToFrozenSet(),
        Kinds = new()
        {
            Condensed = ResinKindSupport.Direct,
            Original = ResinKindSupport.Direct,
            Transient = ResinKindSupport.Direct,
            Fragile = ResinKindSupport.Direct
        },
        Tiers = Array.AsReadOnly(new[] { OriginalResinTier.Default, OriginalResinTier.Prefer40, OriginalResinTier.Only20 }),
        Defaults = defaults,
        Hints = new() { DefaultTierDescription = defaultTierDescription }
    };
}
