namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Semantic classification of running status, for lists and details to be displayed by category, and does not participate in scheduling judgment.
/// </summary>
public enum PuloniaTaskRunStatusCategory
{
    /// <summary>Neutral status such as queued, stopped, expired, etc. </summary>
    Neutral,

    /// <summary>Running or stopped, it is still an active operation that has not ended. </summary>
    Running,

    /// <summary>Run completed. </summary>
    Success,

    /// <summary>Failed to run or timed out. </summary>
    Failed,

    /// <summary>Pending or interrupted, manual resumption or verification is required. </summary>
    Attention
}
