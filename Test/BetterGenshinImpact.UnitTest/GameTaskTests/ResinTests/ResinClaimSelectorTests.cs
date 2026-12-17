using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Verify public selection rules, claim and replenishment counts, and reporting snapshots. </summary>
public sealed class ResinClaimSelectorTests
{
    /// <summary>Exhaustion mode supports transient and fragile, the order is fixed, and the categories that are not provided by the interface or are closed this time are filtered. </summary>
    [Fact]
    public void Exhaust_CandidatesFollowOrderAndFilterOfferedAndAllowed()
    {
        var usage = new ResinUsage { Allowed = new() { Condensed = true, Original = true, Transient = true, Fragile = true } };
        var selector = new ResinClaimSelector(usage, ResinCapabilities.Domain);
        var offered = new HashSet<ResinKind> { ResinKind.Fragile, ResinKind.Transient, ResinKind.Original, ResinKind.Condensed };
        Assert.Equal(ResinKinds.InOrder, selector.Candidates(offered));
        offered.Remove(ResinKind.Original);
        Assert.Equal(new[] { ResinKind.Condensed, ResinKind.Transient, ResinKind.Fragile }, selector.Candidates(offered));
        Assert.Empty(selector.Candidates(new HashSet<ResinKind>()));
        Assert.False(selector.IsTargetReached);
        Assert.Empty(selector.ReplenishKinds);

        usage.Allowed.Fragile = false;
        var filtered = new ResinClaimSelector(usage, ResinCapabilities.Domain);
        Assert.Equal(new[] { ResinKind.Condensed, ResinKind.Transient }, filtered.Candidates(offered));
    }

    /// <summary>The specified number of times will only increase after successfully claiming the prize. There are no candidates when the standard is reached. The report contains the actual points and number. </summary>
    [Fact]
    public void RunCount_ReachesTargetAndBuildsAccurateReport()
    {
        var usage = new ResinUsage { Mode = ResinUsageMode.RunCount, RunCount = 3 };
        var selector = new ResinClaimSelector(usage, ResinCapabilities.Domain);
        var offered = ResinKinds.InOrder.ToHashSet();
        Assert.False(selector.IsTargetReached);
        Assert.Equal(0, selector.ClaimCount);
        selector.RecordClaim(ResinKind.Condensed, 0);
        selector.RecordClaim(ResinKind.Original, 40);
        Assert.False(selector.IsTargetReached);
        selector.RecordClaim(ResinKind.Original, 20);
        Assert.True(selector.IsTargetReached);
        Assert.Empty(selector.Candidates(offered));
        var report = selector.BuildReport(ResinStopReason.TargetReached);
        Assert.Equal(ResinUsageMode.RunCount, report.Mode);
        Assert.Equal(3, report.ClaimCount);
        Assert.Equal(3, report.TargetCount);
        Assert.Null(report.TargetCounts);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 2 }, report.Claims);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 60 }, report.Consumed);
        Assert.Equal(ResinStopReason.TargetReached, report.StopReason);
    }

    /// <summary>When there is insufficient resin or there are no interface options, it can end early and the report will retain unfinished goals. </summary>
    [Theory]
    [InlineData(ResinStopReason.ResinExhausted)]
    [InlineData(ResinStopReason.NoUsableOption)]
    public void RunCount_ReportsEarlyStopWithoutPretendingTargetReached(ResinStopReason reason)
    {
        var selector = new ResinClaimSelector(new() { Mode = ResinUsageMode.RunCount, RunCount = 6 }, ResinCapabilities.Domain);
        selector.RecordClaim(ResinKind.Condensed, 0);
        Assert.Empty(selector.Candidates(new HashSet<ResinKind>()));
        Assert.False(selector.IsTargetReached);
        var report = selector.BuildReport(reason);
        Assert.Equal(1, report.ClaimCount);
        Assert.Equal(6, report.TargetCount);
        Assert.Equal(reason, report.StopReason);
    }

    /// When <summary> is specified separately, the completed categories are no longer candidates. You can still jump to the next category when the previous category is not in the interface. </summary>
    [Fact]
    public void PerType_SkipsCompletedAndUnavailableKinds()
    {
        var selector = new ResinClaimSelector(new()
        {
            Mode = ResinUsageMode.PerType, Allowed = new(), Counts = new() { Condensed = 1, Original = 2, Transient = 1 }
        }, ResinCapabilities.Domain);
        var offered = ResinKinds.InOrder.ToHashSet();
        Assert.Equal(new[] { ResinKind.Condensed, ResinKind.Original, ResinKind.Transient }, selector.Candidates(offered));
        Assert.Equal(new[] { ResinKind.Original }, selector.Candidates(new HashSet<ResinKind> { ResinKind.Original }));
        selector.RecordClaim(ResinKind.Condensed, 0);
        Assert.Equal(new[] { ResinKind.Original, ResinKind.Transient }, selector.Candidates(offered));
        Assert.Equal(new ResinKindValues<int> { Original = 2, Transient = 1 }, selector.RemainingCounts);
        selector.RecordClaim(ResinKind.Original, 40);
        selector.RecordClaim(ResinKind.Original, 20);
        Assert.Equal(new[] { ResinKind.Transient }, selector.Candidates(offered));
        selector.RecordClaim(ResinKind.Transient, 0);
        Assert.True(selector.IsTargetReached);
        Assert.Empty(selector.Candidates(offered));
        Assert.Equal(new ResinKindValues<int>(), selector.RemainingCounts);
        var report = selector.BuildReport(ResinStopReason.TargetReached);
        Assert.Equal(4, report.TargetCount);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 2, Transient = 1 }, report.TargetCounts);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 60, Transient = 1 }, report.Consumed);
    }

    /// <summary>The leader replenishment is sorted by moment and fragility. The replenishment consumption is not counted in the number of times to receive rewards, and cannot be directly selected. </summary>
    [Theory]
    [InlineData(ResinUsageMode.Exhaust)]
    [InlineData(ResinUsageMode.RunCount)]
    public void Boss_SeparatesReplenishmentFromDirectClaims(ResinUsageMode mode)
    {
        var usage = ResinCapabilities.Boss.Defaults;
        usage.Mode = mode;
        usage.RunCount = 6;
        usage.Allowed.Transient = true;
        usage.Allowed.Fragile = true;
        var selector = new ResinClaimSelector(usage, ResinCapabilities.Boss);
        Assert.Equal(new[] { ResinKind.Transient, ResinKind.Fragile }, selector.ReplenishKinds);
        Assert.Equal(new[] { ResinKind.Original }, selector.Candidates(ResinKinds.InOrder.ToHashSet()));
        selector.RecordConsumed(ResinKind.Transient, 2);
        selector.RecordConsumed(ResinKind.Fragile, 1);
        Assert.Equal(0, selector.ClaimCount);
        selector.RecordClaim(ResinKind.Original, 40);
        var report = selector.BuildReport(ResinStopReason.ResinExhausted);
        Assert.Equal(new ResinKindValues<int> { Original = 1 }, report.Claims);
        Assert.Equal(new ResinKindValues<int> { Original = 40, Transient = 2, Fragile = 1 }, report.Consumed);
        Assert.Equal(mode == ResinUsageMode.RunCount ? 6 : (int?)null, report.TargetCount);
        usage.Allowed.Transient = false;
        Assert.Equal(new[] { ResinKind.Fragile }, new ResinClaimSelector(usage, ResinCapabilities.Boss).ReplenishKinds);
        usage.Allowed.Fragile = false;
        Assert.Empty(new ResinClaimSelector(usage, ResinCapabilities.Boss).ReplenishKinds);
    }

    /// <summary>The depletion method will never meet the standard on its own, and it is not the original method to directly use accounting by number. </summary>
    [Fact]
    public void Exhaust_HasNoTargetAndRecordsEveryDirectKind()
    {
        var usage = new ResinUsage { Allowed = new() { Condensed = true, Original = true, Transient = true, Fragile = true } };
        var selector = new ResinClaimSelector(usage, ResinCapabilities.Domain);
        foreach (var kind in ResinKinds.InOrder)
            selector.RecordClaim(kind, kind == ResinKind.Original ? 40 : 0);
        Assert.False(selector.IsTargetReached);
        var report = selector.BuildReport(ResinStopReason.ResinExhausted);
        Assert.Null(report.TargetCount);
        Assert.Equal(4, report.ClaimCount);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 1, Transient = 1, Fragile = 1 }, report.Claims);
        Assert.Equal(new ResinKindValues<int> { Condensed = 1, Original = 40, Transient = 1, Fragile = 1 }, report.Consumed);
    }
}
