using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.GameTask.Common.Reward;

/// <summary>
/// Rift reward stop target.
/// </summary>
public partial class TargetItem : ObservableObject
{
    public TargetItem()
    {
    }

    public TargetItem(string itemName, int targetCount)
    {
        ItemName = itemName;
        TargetCount = targetCount;
    }

    /// <summary>
    /// Target item name.
    /// </summary>
    [ObservableProperty]
    private string _itemName = string.Empty;

    /// <summary>
    /// Target quantity.
    /// </summary>
    [ObservableProperty]
    private int _targetCount = 1;

    partial void OnTargetCountChanged(int value)
    {
        if (value < 1)
        {
            TargetCount = 1;
        }
    }

    /// <summary>
    /// Deep copy the target list to avoid configuration and task parameters sharing mutable objects.
    /// </summary>
    public static List<TargetItem> CloneAll(IEnumerable<TargetItem>? source)
    {
        return source?.Select(x => new TargetItem
        {
            ItemName = x.ItemName,
            TargetCount = x.TargetCount
        }).ToList() ?? [];
    }
}

/// <summary>
/// Target definition used by pure calculator.
/// </summary>
public sealed record TargetItemSpec(string ItemName, int TargetCount);

/// <summary>
/// Progress towards a single goal.
/// </summary>
public sealed record TargetItemProgress(string ItemName, int TargetCount, int CountedCount, bool IsSatisfied);

/// <summary>
/// Progress against a set of goals.
/// </summary>
public sealed record TargetProgress(IReadOnlyList<TargetItemProgress> Targets)
{
    /// <summary>
    /// Whether all goals have been met; empty goals do not count as met.
    /// </summary>
    public bool AllSatisfied => Targets.Count > 0 && Targets.All(x => x.IsSatisfied);
}

/// <summary>
/// Crafting recipe edge.
/// </summary>
public sealed record RewardCraftRecipe(string InputName, string OutputName, int InputCount, int OutputCount);

/// <summary>
/// Secret type.
/// </summary>
public enum RewardDomainType
{
    /// <summary>
    /// Secret realm of talent materials.
    /// </summary>
    TalentMaterial,

    /// <summary>
    /// Secret realm of weapon materials.
    /// </summary>
    WeaponMaterial
}

/// <summary>
/// Secret realm drop files.
/// </summary>
public sealed record DomainRewardProfile(
    string Name,
    RewardDomainType Type,
    IReadOnlyList<TargetItemOption> Drops);

/// <summary>
/// Chief file.
/// </summary>
public sealed record BossProfile(string Name, string BossMaterial, IReadOnlyList<BossGemFamily> GemFamilies);

/// <summary>
/// Boss Gem Series.
/// </summary>
public sealed record BossGemFamily(string Name, IReadOnlyList<BossGemRarityItem> Items);

/// <summary>
/// A single-tier item in the Gem Collection.
/// </summary>
public sealed record BossGemRarityItem(int Rarity, string ItemName);

/// <summary>
/// Secret realm item drop-down option.
/// </summary>
public sealed record TargetItemOption(string Name, string DisplayName);

/// <summary>
/// Experience book option.
/// </summary>
public sealed record ExpItemOption(string Name, int ExpValue);

/// <summary>
/// Rewards stop configuration error.
/// </summary>
public sealed class TargetItemConfigurationException : Exception
{
    public TargetItemConfigurationException(string message) : base(message)
    {
    }
}
