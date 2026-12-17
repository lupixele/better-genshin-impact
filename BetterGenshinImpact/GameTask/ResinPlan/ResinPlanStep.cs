using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Execution record of a stage in the physical plan: which subtask was called, results, resin usage and rewards for this step.
/// Only skip reasons are recorded for unexecuted stages.
/// </summary>
public sealed class ResinPlanStep
{
    /// <summary> stage. </summary>
    public ResinPlanStage Stage { get; set; }

    /// The Chinese name of the <summary> stage for execution record display. </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The subtask identifier called. </summary>
    public string TaskId { get; set; } = string.Empty;

    /// <summary>The object of this step, such as the name of the secret realm, the name of the leader or the type of leyline flower; if there is no such thing, it will be empty. </summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>Whether the subtask is actually called; when false, the stage is skipped before starting. </summary>
    public bool Executed { get; set; }

    /// <summary>Result type. </summary>
    public SoloTaskResultKind Kind { get; set; } = SoloTaskResultKind.Skipped;

    /// <summary>Machine-readable reason code. </summary>
    public string? ReasonCode { get; set; }

    /// <summary>Explanation of result or skip reason. </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>The resin usage report of the subtask; null when the subtask has not been executed or the subtask has not started to receive rewards. </summary>
    public ResinUsageReport? Resin { get; set; }

    /// <summary>The reward recognized in this step. </summary>
    public RewardSummary Rewards { get; set; } = new();

    /// <summary>Whether the subtask has reward recognition; when it is false, the empty reward list does not mean that no reward has been obtained. </summary>
    public bool RewardsRecognized { get; set; }

    /// <summary>The actual number of concentrated parts synthesized in the synthesis stage; null in other stages. </summary>
    public int? CraftedCount { get; set; }
}
