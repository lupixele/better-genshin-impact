using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Unify the normal end and insufficient results before the start of the reward-receiving task to avoid misreporting unreached goals as partial success. </summary>
public static class ResinClaimResults
{
    /// <summary>
    /// Construction execution result: Skip if it has not started yet and it is confirmed that the resin is insufficient; the brushing is completed according to the resin settings or the material target is reached and the return is successful;
    /// The rest ended prematurely (insufficient resin, no available options found) and returned unverified completion.
    /// </summary>
    /// <param name="selector">This progress. </param>
    /// <param name="reason">End reason. </param>
    /// <param name="ending">The original ending of the task, without final punctuation. </param>
    /// Whether <param name="hasStarted"> has entered the challenge, it is decided whether the execution status should still be reported when zero is claimed. </param>
    /// <param name="rewards">Original reward summary, empty if not recognized. </param>
    /// <param name="targetItemsReached">Whether the material goal has been fully achieved by reward recognition or backpack increment confirmation. </param>
    public static SoloTaskResult<ResinClaimData> Complete(ResinClaimSelector selector, ResinStopReason reason,
        string ending, bool hasStarted, RewardSummary? rewards = null, bool targetItemsReached = false)
    {
        if (!hasStarted && selector.ClaimCount == 0 && reason == ResinStopReason.ResinExhausted)
            return SoloTaskResult.Skipped(SoloTaskReasons.ResinExhausted, ResinUsageText.Skipped);
        var report = selector.BuildReport(reason);
        var data = new ResinClaimData { Rewards = rewards ?? new(), Resin = report };
        var message = ending + "：" + ResinUsageText.Report(report);

        // The material target is determined based on the actual reward identified. If there is evidence of receipt, the reward will be returned successfully.
        if (targetItemsReached)
            return SoloTaskResult.Success(data, message + "All material targets have been met.");
        // The reward will only be recorded after the button is successfully clicked. The completion of brushing according to the resin setting is deemed to be successful; it will end before the setting is reached and the completion status cannot be confirmed.
        return IsResinUsageCompleted(report)
            ? SoloTaskResult.Success(data, message)
            : SoloTaskResult.Unverified(data, message);
    }

    /// <summary> Determine whether the brushing has been completed according to the resin settings: the resin is used up after reaching the specified goal, or brushing to the exhaustion method to claim the prize at least once. </summary>
    /// <param name="report">This resin usage report. </param>
    /// <returns>Returns true when the setting is completed; returns false when it ends early or no available options are found. </returns>
    private static bool IsResinUsageCompleted(ResinUsageReport report)
        => report.StopReason == ResinStopReason.TargetReached
           || (report.Mode == ResinUsageMode.Exhaust && report.StopReason == ResinStopReason.ResinExhausted
               && report.ClaimCount > 0);
}
