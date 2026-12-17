using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Display convention for running status classification, independent of WPF.
/// </summary>
public sealed class PuloniaTaskResultDisplayTests
{
    /// <summary>The fixed time used by the test. </summary>
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The one-stop operation status is summarized according to the complete address prefix, and the priority is executing, failed, pending verification, and completed. </summary>
    [Fact]
    public void SubtreeStatus_UsesAddressPrefixAndPriority()
    {
        const string row = "plan/root/row";
        Assert.Equal(PuloniaTaskSubtreeStatus.NotRun, PuloniaTaskRunClassifier.ClassifySubtree(null, "root", "row"));
        Assert.Equal(PuloniaTaskSubtreeStatus.NotRun, Classify(PuloniaTaskRunStatus.Succeeded, null,
            Result("plan/root/row2", PuloniaTaskNodeStatus.Failed)));
        Assert.Equal(PuloniaTaskSubtreeStatus.Running, Classify(PuloniaTaskRunStatus.Cancelling, row + "/child",
            Result(row + "/other", PuloniaTaskNodeStatus.Failed)));
        Assert.Equal(PuloniaTaskSubtreeStatus.Failed, Classify(PuloniaTaskRunStatus.Failed, null,
            Result(row, PuloniaTaskNodeStatus.Succeeded, PuloniaTaskOutcomeKind.ExecutedUnverified),
            Result(row + "/child", PuloniaTaskNodeStatus.TimedOut)));
        Assert.Equal(PuloniaTaskSubtreeStatus.NeedsVerification, Classify(PuloniaTaskRunStatus.Succeeded, null,
            Result(row, PuloniaTaskNodeStatus.Succeeded, PuloniaTaskOutcomeKind.ExecutedUnverified)));
        Assert.Equal(PuloniaTaskSubtreeStatus.Completed, Classify(PuloniaTaskRunStatus.Succeeded, null,
            Result(row, PuloniaTaskNodeStatus.Succeeded)));
        Assert.Equal(PuloniaTaskSubtreeStatus.SkippedOrStopped, Classify(PuloniaTaskRunStatus.Cancelled, null,
            Result(row, PuloniaTaskNodeStatus.Skipped)));

        PuloniaTaskSubtreeStatus Classify(PuloniaTaskRunStatus status, string? current, params PuloniaTaskNodeResult[] results)
            => PuloniaTaskRunClassifier.ClassifySubtree(row, status, current, results);
    }

    /// <summary>The verification prompt looks at any attempt, and the replay confirmation only looks at the last attempt and run of each node to see whether it is pending. </summary>
    [Fact]
    public void UncertainOutcomes_DistinguishAnyAttemptFromLastAttempt()
    {
        var retried = new[]
        {
            Result("plan/root/a", PuloniaTaskNodeStatus.Failed, PuloniaTaskOutcomeKind.PartiallySucceeded),
            Result("plan/root/a", PuloniaTaskNodeStatus.Succeeded)
        };
        Assert.True(PuloniaTaskRunClassifier.HasUncertainAttempt(retried));
        Assert.False(PuloniaTaskRunClassifier.RequiresReplayConfirmation(PuloniaTaskRunStatus.Failed, retried));
        Assert.True(PuloniaTaskRunClassifier.RequiresReplayConfirmation(PuloniaTaskRunStatus.NeedsAttention, retried));
        // Confirmation is required if the last attempt is still partially successful.
        Assert.True(PuloniaTaskRunClassifier.RequiresReplayConfirmation(PuloniaTaskRunStatus.Failed, [retried[1], retried[0]]));

        Assert.Equal(PuloniaTaskRunStatusCategory.Running, PuloniaTaskRunClassifier.Categorize(PuloniaTaskRunStatus.Cancelling));
        Assert.Equal(PuloniaTaskRunStatusCategory.Failed, PuloniaTaskRunClassifier.Categorize(PuloniaTaskRunStatus.TimedOut));
        Assert.Equal(PuloniaTaskRunStatusCategory.Attention, PuloniaTaskRunClassifier.Categorize(PuloniaTaskRunStatus.Interrupted));
        Assert.Equal(PuloniaTaskRunStatusCategory.Neutral, PuloniaTaskRunClassifier.Categorize(PuloniaTaskRunStatus.Queued));
        Assert.True(PuloniaTaskRunClassifier.IsActive(PuloniaTaskRunStatus.Queued));
        Assert.False(PuloniaTaskRunClassifier.IsActive(PuloniaTaskRunStatus.Interrupted));
    }

    /// <summary>The result of a node attempt. </summary>
    private static PuloniaTaskNodeResult Result(string address, PuloniaTaskNodeStatus status,
        PuloniaTaskOutcomeKind? outcome = null)
        => new(address, "节点", "solo.test", 1, status, "结果", Now, Now, outcomeKind: outcome);
}
