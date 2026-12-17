using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Status classification of running and node results: whether verification is required, whether it is still active, running status classification and subtree summary status.
/// Only interface-independent derivation is performed, and the display text and color are determined by the interface.
/// </summary>
public static class PuloniaTaskRunClassifier
{
    /// <summary> Reason code for the node not being executed due to shutdown of itself or its ancestors; the interface displays unenabled tasks separately from true skips accordingly. </summary>
    public const string DisabledReason = "task.disabled";

    /// <summary>Reason code when the node is completed in the original run or is located before the explicit starting point and is therefore not executed when the run is resumed. </summary>
    public const string ResumeSkippedReason = "task.resume_skipped";

    /// <summary>
    /// Whether the business results are uncertain: executed but not verified, partially successful, or awaiting manual verification, the game status needs to be verified.
    /// </summary>
    public static bool IsUncertainOutcome(PuloniaTaskOutcomeKind kind)
        => kind is PuloniaTaskOutcomeKind.ExecutedUnverified or PuloniaTaskOutcomeKind.PartiallySucceeded
            or PuloniaTaskOutcomeKind.NeedsAttention;

    /// <summary>
    /// When the business result of any attempt is uncertain, manual verification is prompted; attempts before retrying are also counted to avoid covering up uncertain side effects that have occurred.
    /// </summary>
    public static bool HasUncertainAttempt(IEnumerable<PuloniaTaskNodeResult> results)
        => results.Any(item => IsUncertainOutcome(item.OutcomeKind));

    /// <summary>
    /// Does the user need to explicitly bear the uncertain result before replaying the historical snapshot: the operation is pending, or the result of the last attempt of any node is uncertain.
    /// </summary>
    public static bool RequiresReplayConfirmation(PuloniaTaskRunStatus status, IEnumerable<PuloniaTaskNodeResult> results)
        => status == PuloniaTaskRunStatus.NeedsAttention
           || results.GroupBy(item => item.TaskAddress, StringComparer.Ordinal)
               .Select(group => group.Last())
               .Any(item => IsUncertainOutcome(item.OutcomeKind));

    /// <summary>
    /// Whether the run is not over yet (queued, running, or stopped), you can still request cancellation at this time.
    /// </summary>
    public static bool IsActive(PuloniaTaskRunStatus status)
        => status is PuloniaTaskRunStatus.Queued or PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling;

    /// <summary>
    /// Classify running states into semantic categories for presentation.
    /// </summary>
    public static PuloniaTaskRunStatusCategory Categorize(PuloniaTaskRunStatus status) => status switch
    {
        // Stopping is still an active state that has not ended, and the accent color continues like running.
        PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling => PuloniaTaskRunStatusCategory.Running,
        PuloniaTaskRunStatus.Succeeded => PuloniaTaskRunStatusCategory.Success,
        // Timeouts are handled as failures, consistent with the "Failure/Timeout" grouping of status filtering.
        PuloniaTaskRunStatus.Failed or PuloniaTaskRunStatus.TimedOut => PuloniaTaskRunStatusCategory.Failed,
        // Interruptions usually require manual continuation or verification, and use the same warning color as pending processing.
        PuloniaTaskRunStatus.NeedsAttention or PuloniaTaskRunStatus.Interrupted => PuloniaTaskRunStatusCategory.Attention,
        _ => PuloniaTaskRunStatusCategory.Neutral
    };

    /// <summary>
    /// Summarizes the status of a plan subtree within a run. The node address is in the form of "plan ID/root node ID/node ID/...",
    /// By matching by complete prefix, the reference plan is allowed to use the same node ID as other plans, and duplicate names will not cross each other's status.
    /// </summary>
    /// <param name="run">The run to summarize; empty means there are no runs yet. </param>
    /// <param name="rootTaskId">The root node ID of the running plan. </param>
    /// <param name="taskId">Subtree root node ID. </param>
    public static PuloniaTaskSubtreeStatus ClassifySubtree(PuloniaTaskRunView? run, string rootTaskId, string taskId)
        => run is null
            ? PuloniaTaskSubtreeStatus.NotRun
            : ClassifySubtree(run.PlanId + "/" + rootTaskId + "/" + taskId, run.Status, run.CurrentTaskAddress, run.NodeResults);

    /// <summary>
    /// Summarizes subtree status by full address prefix; either the prefix itself or addresses starting with "prefix/" belong to the subtree.
    /// </summary>
    /// <param name="addressPrefix">The complete address of the subtree root node. </param>
    /// <param name="status">Running status. </param>
    /// <param name="currentTaskAddress">The address of the node on which the current or most recently executed node is running. </param>
    /// <param name="nodeResults">Run all node attempts that have ended. </param>
    public static PuloniaTaskSubtreeStatus ClassifySubtree(string addressPrefix, PuloniaTaskRunStatus status,
        string? currentTaskAddress, IEnumerable<PuloniaTaskNodeResult> nodeResults)
    {
        bool Contains(string? address) => address is not null
            && (address == addressPrefix || address.StartsWith(addressPrefix + "/", StringComparison.Ordinal));
        var results = nodeResults.Where(item => Contains(item.TaskAddress)).ToArray();

        // Priority: Executing > Failed > Pending Verification > All Completed > Not Executed / Skipped or Stopped
        if (status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling && Contains(currentTaskAddress))
            return PuloniaTaskSubtreeStatus.Running;
        if (results.Any(item => item.Status is PuloniaTaskNodeStatus.Failed or PuloniaTaskNodeStatus.TimedOut))
            return PuloniaTaskSubtreeStatus.Failed;
        // The status of partially successful nodes is failure and has been classified in the previous step; only processing nodes and unverified results are considered here.
        if (results.Any(item => item.Status == PuloniaTaskNodeStatus.NeedsAttention
                                || item.OutcomeKind == PuloniaTaskOutcomeKind.ExecutedUnverified))
            return PuloniaTaskSubtreeStatus.NeedsVerification;
        if (results.Length > 0 && results.All(item => item.Status == PuloniaTaskNodeStatus.Succeeded))
            return PuloniaTaskSubtreeStatus.Completed;
        return results.Length == 0 ? PuloniaTaskSubtreeStatus.NotRun : PuloniaTaskSubtreeStatus.SkippedOrStopped;
    }
}
