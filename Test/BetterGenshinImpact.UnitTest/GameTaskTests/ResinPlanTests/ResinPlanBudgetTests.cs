using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.ResinPlan;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinPlanTests;

/// <summary>Stamina plan budget calculation: Resin settings, synthesis parts and point conversion at each stage without starting the game. </summary>
public sealed class ResinPlanBudgetTests
{
    /// <summary>0 means all, there is no upper budget limit; the consumed points will be deducted during the limit, and there will be no negative numbers. </summary>
    [Fact]
    public void Remaining_AllModeIsUnlimitedAndLimitedModeNeverNegative()
    {
        Assert.Null(ResinPlanBudget.Remaining(0, 500));
        Assert.Equal(40, ResinPlanBudget.Remaining(120, 80));
        Assert.Equal(0, ResinPlanBudget.Remaining(120, 200));
    }

    /// <summary>The limited mode first arranges the condensed items according to the budget, and then arranges the original items in 20-point steps, so that the total does not exceed the budget. </summary>
    [Theory]
    [InlineData(120, 160, 1, 1, 3)]
    [InlineData(30, 160, 2, 0, 1)]
    [InlineData(200, 40, 5, 3, 1)]
    [InlineData(120, 40, null, 0, 2)]
    public void ClaimUsage_LimitedModeStaysWithinBudget(int budget, int original, int? condensed,
        int expectedCondensed, int expectedOriginal)
    {
        var usage = ResinPlanBudget.BuildClaimUsage(budget, new ResinPlanStock(original, 200, condensed));
        Assert.NotNull(usage);
        Assert.Equal(ResinUsageMode.PerType, usage.Mode);
        Assert.Equal(OriginalResinTier.Only20, usage.OriginalTier);
        Assert.Equal(expectedCondensed, usage.Counts.Condensed);
        Assert.Equal(expectedOriginal, usage.Counts.Original);
        Assert.True(usage.Counts.Condensed * 60 + usage.Counts.Original * 20 <= budget);
        Assert.Null(usage.Validate(ResinCapabilities.LeyLineOutcrop));
    }

    /// <summary>Skip if the budget or holding amount is less than one claim. </summary>
    [Theory]
    [InlineData(10, 160, 2)]
    [InlineData(120, 10, 0)]
    public void ClaimUsage_LimitedModeSkipsWhenNotEnough(int budget, int original, int condensed)
        => Assert.Null(ResinPlanBudget.BuildClaimUsage(budget, new ResinPlanStock(original, 200, condensed)));

    /// <summary>The leader only uses the original essence and does not replenish it. The number of times is limited by the leader settings, budget and holdings; when it is exhausted, it is only limited by the budget and holdings. </summary>
    [Theory]
    [InlineData(null, 100, 3, 2)]
    [InlineData(40, 160, 3, 1)]
    [InlineData(null, 200, 2, 2)]
    [InlineData(null, 200, null, 5)]
    [InlineData(120, 200, null, 3)]
    public void BossUsage_RespectsRunCountBudgetAndStock(int? budget, int original, int? runLimit, int expected)
    {
        var usage = ResinPlanBudget.BuildBossUsage(budget, new ResinPlanStock(original, 200, 0), runLimit);
        Assert.NotNull(usage);
        Assert.Equal(ResinUsageMode.RunCount, usage.Mode);
        Assert.Equal(expected, usage.RunCount);
        Assert.True(usage.Allowed.Original);
        Assert.False(usage.Allowed.Condensed || usage.Allowed.Transient || usage.Allowed.Fragile);
        Assert.Null(usage.Validate(ResinCapabilities.Boss));
    }

    /// <summary>Skip if the original essence is less than one crusade. </summary>
    [Fact]
    public void BossUsage_SkipsWhenOriginalBelowOneClaim()
        => Assert.Null(ResinPlanBudget.BuildBossUsage(null, new ResinPlanStock(30, 200, 5), 2));

    /// <summary>The number of synthesized copies will be deducted from the leader’s reservation first, and will not exceed the holding limit; in limited mode, the condensed amount will occupy the budget first; when the condensed quantity is unknown, it will not be synthesized. </summary>
    [Theory]
    [InlineData(null, 200, 0, 0, 3)]
    [InlineData(null, 200, 3, 0, 2)]
    [InlineData(null, 200, 0, 80, 2)]
    [InlineData(null, 50, 0, 0, 0)]
    [InlineData(120, 200, 1, 0, 1)]
    [InlineData(120, 200, 2, 0, 0)]
    public void CraftCount_ReservesBossAndRespectsCapacity(int? budget, int original, int condensed, int reserve, int expected)
        => Assert.Equal(expected, ResinPlanBudget.CraftCount(budget, new ResinPlanStock(original, 200, condensed), reserve));

    /// <summary>Not synthesized when the concentrated quantity is unknown. </summary>
    [Fact]
    public void CraftCount_UnknownCondensedDoesNotCraft()
        => Assert.Equal(0, ResinPlanBudget.CraftCount(null, new ResinPlanStock(200, 200, null), 0));

    /// <summary>The essence is calculated in points, and the condensed and pre-battle supplemented moments and fragility are each worth 60 points. </summary>
    [Fact]
    public void Points_CountsCondensedAndReplenishAsSixty()
    {
        var report = new ResinUsageReport { Consumed = new() { Original = 80, Condensed = 2, Transient = 1 } };
        Assert.Equal(260, ResinPlanBudget.Points(report));
        Assert.Equal(0, ResinPlanBudget.Points(null));
        Assert.Equal(120, ResinPlanBudget.BossReserve(true, 3));
        Assert.Equal(0, ResinPlanBudget.BossReserve(false, 3));
    }
}
