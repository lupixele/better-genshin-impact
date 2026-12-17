using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Result data of the reward task: reward summary and resin usage report. </summary>
public sealed class ResinClaimData
{
    /// <summary> Rewards recognized; the collection is empty when reward recognition is not enabled. </summary>
    public RewardSummary Rewards { get; set; } = new();

    /// <summary>Resin usage this time. </summary>
    public ResinUsageReport Resin { get; set; } = new();
}
