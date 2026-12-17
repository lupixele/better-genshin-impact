using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Summarize the stage records of the physical strength plan and present the final results. Pure calculation, no game operation.
/// </summary>
public static class ResinPlanResults
{
    /// <summary>
    /// The rewards and resin usage of each stage are combined, and the result type of the entire run is determined according to the stage results:
    /// When there are failed steps, if the reward has been received, it is partially completed, otherwise it is failed; if there is no reward, it is skipped; if there are unverified steps, it is not verified; and the rest are successful.
    /// </summary>
    /// <param name="data">The result data of this run; rewards and total resin usage will be overwritten. </param>
    /// <returns>Task results with result data. </returns>
    public static SoloTaskResult<ResinPlanData> Complete(ResinPlanData data)
    {
        // 1. Merge rewards and resin usage
        var exhausted = IsExhausted(data);
        data.Rewards = MergeRewards(data.Steps);
        data.Resin = Aggregate(data.Steps, exhausted);
        var summary = "End of physical plan:" + ResinUsageText.Report(data.Resin);

        // 2. Determine the result of the entire run based on the stage results.
        var failed = data.Steps.FirstOrDefault(step => step.Kind == SoloTaskResultKind.Failed);
        if (failed is not null)
        {
            var kind = data.Resin.ClaimCount > 0 ? SoloTaskResultKind.Partial : SoloTaskResultKind.Failed;
            return new SoloTaskResult<ResinPlanData>(kind, $"{summary}{failed.Name} failed: {failed.Message}",
                failed.ReasonCode ?? ResinPlanReasons.TaskException, data);
        }

        if (data.Resin.ClaimCount == 0)
        {
            return exhausted
                ? new SoloTaskResult<ResinPlanData>(SoloTaskResultKind.Skipped, ResinUsageText.Skipped, SoloTaskReasons.ResinExhausted, data)
                : new SoloTaskResult<ResinPlanData>(SoloTaskResultKind.Skipped, "End of stamina plan: no rewards to claim.", ResinPlanReasons.NothingClaimed, data);
        }

        var unverified = data.Steps.Any(step => step.Executed
            && step.Kind is SoloTaskResultKind.Unverified or SoloTaskResultKind.Partial);
        return unverified ? SoloTaskResult.Unverified(data, summary) : SoloTaskResult.Success(data, summary);
    }

    /// <summary>The result when the preparation phase fails will still be accompanied by the existing result data. </summary>
    /// <param name="data">Result data. </param>
    /// <param name="reasonCode">Reason code. </param>
    /// <param name="message">Failure reason. </param>
    /// <returns>Failure result. </returns>
    public static SoloTaskResult<ResinPlanData> Failed(ResinPlanData data, string reasonCode, string message)
        => new(SoloTaskResultKind.Failed, message, reasonCode, data);

    /// <summary>
    /// Determine whether the available resin has been used up this time: some stages will be skipped due to insufficient resin or reaching the upper limit of dosage.
    /// Or the last prize-collecting stage ends due to resin exhaustion.
    /// </summary>
    /// <param name="data">Result data. </param>
    /// <returns>Returns true when the available resin has been used up. </returns>
    internal static bool IsExhausted(ResinPlanData data)
        => data.Steps.Any(step => !step.Executed
               && step.ReasonCode is SoloTaskReasons.ResinExhausted or ResinPlanReasons.BudgetReached)
           || data.Steps.LastOrDefault(step => step.Resin is not null)?.Resin?.StopReason == ResinStopReason.ResinExhausted
           || ResinPlanBudget.Remaining(data.Budget.MaxResin, data.Budget.SpentPoints) is < ResinPlanBudget.MinClaimPoints;

    /// <summary>Merge the rewards recognized in each stage by name, keeping the order of first appearance. </summary>
    /// <param name="steps"> stage record. </param>
    /// <returns>Reward after merger. </returns>
    internal static RewardSummary MergeRewards(IEnumerable<ResinPlanStep> steps)
    {
        var merged = new Dictionary<string, int>();
        foreach (var item in steps.SelectMany(step => step.Rewards.Items))
        {
            merged[item.Name] = merged.GetValueOrDefault(item.Name) + item.Count;
        }

        return RewardSummary.From(merged);
    }

    /// <summary>The total number of prizes and consumption in each stage is used as the resin usage report for the entire run. </summary>
    /// <param name="steps"> stage record. </param>
    /// <param name="exhausted">Whether the available resin has been used up determines the end statement of the report. </param>
    /// <returns>Total report. </returns>
    internal static ResinUsageReport Aggregate(IEnumerable<ResinPlanStep> steps, bool exhausted)
    {
        var report = new ResinUsageReport
        {
            Mode = ResinUsageMode.Exhaust,
            StopReason = exhausted ? ResinStopReason.ResinExhausted : ResinStopReason.TargetReached
        };
        foreach (var resin in steps.Select(step => step.Resin).OfType<ResinUsageReport>())
        {
            report.ClaimCount += resin.ClaimCount;
            foreach (var kind in ResinKinds.InOrder)
            {
                report.Claims[kind] += resin.Claims[kind];
                report.Consumed[kind] += resin.Consumed[kind];
            }
        }

        return report;
    }
}
