namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Resin usage report for one run, does not include mission result types or game operations. </summary>
public sealed class ResinUsageReport
{
    /// <summary>How to use this time. </summary>
    public ResinUsageMode Mode { get; set; }

    /// <summary>The number of times you successfully claimed the prize. </summary>
    public int ClaimCount { get; set; }

    /// <summary>Target times: Specify the number of times as the total target, respectively specify as the sum of each type, and exhaustion is null. </summary>
    public int? TargetCount { get; set; }

    /// <summary>Specify snapshots of various targets respectively, for outputting copywriting such as "Original 3/4"; other methods are null. </summary>
    public ResinKindValues<int>? TargetCounts { get; set; }

    /// <summary>The number of times each type of resin is used to receive rewards; the leader only has the original essence. </summary>
    public ResinKindValues<int> Claims { get; set; } = new();

    /// <summary>Consumption: The original points are points, and the rest are numbers; replenishment before the war is only counted here, not the number of times you receive the prize. </summary>
    public ResinKindValues<int> Consumed { get; set; } = new();

    /// <summary>End reason. </summary>
    public ResinStopReason StopReason { get; set; }
}
