using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Verify old field mappings line by line and backprojection for getter compatibility. </summary>
public sealed class ResinUsageLegacyMapperTests
{
    /// <summary>The old switches of Secret Realm and Secret Realm are respectively mapped to exhaustion or specified separately, and the times and default switches are retained. </summary>
    [Theory]
    [InlineData(false, ResinUsageMode.Exhaust)]
    [InlineData(true, ResinUsageMode.PerType)]
    public void DomainAndStygian_MapModeAndCounts(bool specify, ResinUsageMode mode)
    {
        var stygian = ResinUsageLegacyMapper.FromStygian(specify, 4, 2, 1, 3);
        var domain = ResinUsageLegacyMapper.FromDomain(specify, 4, 2, 1, 3, 0, 0, out var warning);
        Assert.Equal(stygian, domain);
        Assert.Null(warning);
        Assert.Equal(mode, domain.Mode);
        Assert.Equal(new ResinKindValues<int> { Condensed = 2, Original = 4, Transient = 1, Fragile = 3 }, domain.Counts);
        Assert.Equal(new ResinKindValues<bool> { Condensed = true, Original = true }, domain.Allowed);
        Assert.Equal(OriginalResinTier.Default, domain.OriginalTier);
        Assert.Equal(specify, ResinUsageLegacyMapper.ToSpecifyResinUse(domain));
    }

    /// <summary>The secret realm’s single 20, single 40, mixed with each other and mixed with no gears are normalized according to the design. </summary>
    [Theory]
    [InlineData(0, 0, 3, 3, OriginalResinTier.Prefer40, false)]
    [InlineData(0, 2, 0, 2, OriginalResinTier.Only20, false)]
    [InlineData(0, 2, 3, 5, OriginalResinTier.Default, true)]
    [InlineData(4, 2, 0, 6, OriginalResinTier.Default, true)]
    [InlineData(4, 0, 3, 7, OriginalResinTier.Default, true)]
    [InlineData(4, 2, 3, 9, OriginalResinTier.Default, true)]
    public void Domain_CombinesOriginalTiersAndWarnsOnMixedQuotas(int original, int original20, int original40,
        int expectedCount, OriginalResinTier expectedTier, bool hasWarning)
    {
        var usage = ResinUsageLegacyMapper.FromDomain(true, original, 2, 1, 3, original20, original40, out var warning);
        Assert.Equal(expectedCount, usage.Counts.Original);
        Assert.Equal(expectedTier, usage.OriginalTier);
        Assert.Equal(hasWarning, warning is not null);
        if (hasWarning)
            Assert.Contains("合并领奖次数", warning);
    }

    /// <summary>The old gear field will retain its mapping even if it is hidden, but the depletion method will not be changed to separately specified. </summary>
    [Fact]
    public void Domain_InactiveTierCountsDoNotChangeMode()
    {
        var usage = ResinUsageLegacyMapper.FromDomain(false, 0, 0, 0, 0, 0, 2, out var warning);
        Assert.Equal(ResinUsageMode.Exhaust, usage.Mode);
        Assert.Equal(2, usage.Counts.Original);
        Assert.Equal(OriginalResinTier.Default, usage.OriginalTier);
        Assert.Null(warning);
    }

    /// <summary>Both methods of the boss retain the Moment and Fragile Replenishment switches, and only allow the original to receive the reward directly. </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void Boss_PreservesSupplementSwitches(bool specify, bool transient, bool fragile)
    {
        var usage = ResinUsageLegacyMapper.FromBoss(specify, 6, transient, fragile);
        Assert.Equal(specify ? ResinUsageMode.RunCount : ResinUsageMode.Exhaust, usage.Mode);
        Assert.Equal(6, usage.RunCount);
        Assert.Equal(new ResinKindValues<bool> { Original = true, Transient = transient, Fragile = fragile }, usage.Allowed);
        Assert.Equal(specify, ResinUsageLegacyMapper.ToBossSpecifyRunCount(usage));
        Assert.Null(usage.Validate(ResinCapabilities.Boss));
    }

    /// <summary>The three lines of Leyline Flower manual, depletion taking the smallest value, and pure depletion are completely mapped, and any combination of old switches is determined. </summary>
    [Theory]
    [InlineData(false, false, ResinUsageMode.RunCount)]
    [InlineData(false, true, ResinUsageMode.RunCount)]
    [InlineData(true, true, ResinUsageMode.RunCount)]
    [InlineData(true, false, ResinUsageMode.Exhaust)]
    public void LeyLine_NormalizesLegacyModeCombination(bool exhaustion, bool min, ResinUsageMode expectedMode)
    {
        var usage = ResinUsageLegacyMapper.FromLeyLine(exhaustion, min, 6, true, false);
        Assert.Equal(expectedMode, usage.Mode);
        Assert.Equal(6, usage.RunCount);
        Assert.Equal(new ResinKindValues<bool> { Condensed = true, Original = true, Transient = true }, usage.Allowed);

        // Backprojection uses a canonical combination and cannot recover the old "exhausted and small" original switch combination.
        var projected = ResinUsageLegacyMapper.FromLeyLine(
            ResinUsageLegacyMapper.ToLeyLineIsResinExhaustionMode(usage),
            ResinUsageLegacyMapper.ToLeyLineOpenModeCountMin(usage), usage.RunCount,
            usage.Allowed.Transient, usage.Allowed.Fragile);
        Assert.Equal(usage, projected);
    }

    /// <summary>Non-positive retention quantities are normalized to the default synthesis, and positive numbers remain unchanged. </summary>
    [Theory]
    [InlineData(int.MinValue, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    public void Craft_NormalizesNonPositiveValues(int value, int expected)
        => Assert.Equal(expected, ResinUsageLegacyMapper.NormalizeMinResinToKeep(value));
}
