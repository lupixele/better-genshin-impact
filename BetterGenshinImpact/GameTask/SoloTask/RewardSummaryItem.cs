namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// An item in the reward summary.
/// </summary>
public sealed class RewardSummaryItem
{
    /// <summary>
    /// Item name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The number observed this time.
    /// </summary>
    public int Count { get; set; }
}
