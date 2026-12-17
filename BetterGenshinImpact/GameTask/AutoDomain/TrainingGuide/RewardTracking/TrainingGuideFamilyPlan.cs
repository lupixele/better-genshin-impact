using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>Record the material inventory, resin consumption and drop samples of the specified entrance and difficulty to estimate the remaining budget. </summary>
public sealed class TrainingGuideFamilyPlan
{
    public List<TrainingGuideMaterialReading> Materials { get; private set; }
    public int KnownResinSpent { get; private set; }
    public bool HasMissingRewards { get; private set; }
    private readonly Dictionary<string, long> _observedDrops = new();
    private int _observedResinSpent;
    private int? _initialResinBudget;
    public int Difficulty { get; }
    public TrainingGuideFamilyPlan(IEnumerable<TrainingGuideMaterialReading> materials, int difficulty = 4)
    {
        Materials = materials.ToList();
        // Use independent plans for different difficulties, and drop samples and initial budgets cannot be mixed.
        TrainingGuideDropExpectations.Per20(Materials[0].Material.IsWeapon, difficulty);
        Difficulty = difficulty;
    }
    public void Refresh(IEnumerable<TrainingGuideMaterialReading> materials)
    {
        Materials = materials.ToList();
        HasMissingRewards = false;
    }

    public void MarkRewardsMissing() => HasMissingRewards = true;

    public void RecordResinSpent(int resin)
    {
        if (resin <= 0) throw new ArgumentOutOfRangeException(nameof(resin));
        KnownResinSpent = checked(KnownResinSpent + resin);
    }

    /// <summary>When updating inventory without using rewards, actual consumption will be deducted from the first estimated budget. </summary>
    public int? RemainingInitialResin(int reservePercent)
    {
        _initialResinBudget ??= RemainingResin(reservePercent);
        return _initialResinBudget is int budget ? Math.Max(0, budget - KnownResinSpent) : null;
    }

    public bool ApplyRewards(IReadOnlyDictionary<string, int>? rewards, int resin)
    {
        RecordResinSpent(resin);
        if (rewards == null || rewards.Count == 0 || rewards.Any(r => r.Value <= 0)) return false;
        var family = Materials[0].Material.Family;
        // Materials with unknown names or other families cause verification to fail, and it is up to the caller to stop the task or switch the fixed budget as configured.
        foreach (var name in rewards.Keys)
        {
            var material = TrainingGuideMaterialCatalog.Find(name);
            if (material != null && material.Family != family) return false;
            if (material == null && name is not ("Mora" or "adventure experience" or "role experience" or "favorable experience")) return false;
        }
        var drops = rewards.Select(r => (Material: TrainingGuideMaterialCatalog.Find(r.Key), Count: r.Value))
            .Where(r => r.Material?.Family == family).ToArray();
        if (drops.Length == 0) return false;
        foreach (var drop in drops)
        {
            var index = Materials.FindIndex(m => m.Material == drop.Material);
            if (index >= 0)
                Materials[index] = Materials[index] with { Stock = checked(Materials[index].Stock + drop.Count) };
            if (resin > 0 && index >= 0)
                _observedDrops[drop.Material!.Name] = checked(_observedDrops.GetValueOrDefault(drop.Material.Name) + drop.Count);
        }
        if (resin > 0) _observedResinSpent = checked(_observedResinSpent + resin);
        return true;
    }

    public int? RemainingResin(int reservePercent)
    {
        var expected = TrainingGuideDropExpectations.Per20(Materials[0].Material.IsWeapon, Difficulty);
        // Keep a 20-body prior experience to avoid setting the expectations of a small number of samples to zero when they have not yet dropped high-level materials.
        if (_observedResinSpent > 0)
            foreach (var item in Materials.Select(m => m.Material))
                expected[item.Tier] = (expected[item.Tier] + _observedDrops.GetValueOrDefault(item.Name)) * 20m / (_observedResinSpent + 20m);
        return TrainingGuideResinEstimator.Estimate(Materials, reservePercent, 20, expected);
    }
}
