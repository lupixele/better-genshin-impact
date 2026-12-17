using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.ResinTests;

/// <summary>Validate parameter JSON contracts, JS-compatible projections, and combined assignment normalization. </summary>
public sealed class ResinParameterTests
{
    /// <summary>When the old one-stop write-only mode switch is used without writing Count, the respective specified times will not be overwritten into the old total count. </summary>
    [Theory]
    [InlineData(false, false, ResinUsageMode.PerType)]
    [InlineData(false, true, ResinUsageMode.PerType)]
    [InlineData(true, true, ResinUsageMode.PerType)]
    [InlineData(true, false, ResinUsageMode.Exhaust)]
    public void LeyLine_LegacySwitchesPreservePerTypeWithoutExplicitCount(bool exhaustion, bool min, ResinUsageMode expected)
    {
        var param = ResinParameterTestFactory.LeyLine();
        param.ResinUsage = new() { Mode = ResinUsageMode.PerType, RunCount = 99, Counts = new() { Condensed = 2, Original = 4 } };
        param.IsResinExhaustionMode = exhaustion;
        param.OpenModeCountMin = min;
        param.ResolveResinUsage();
        Assert.Equal(expected, param.ResinUsage.Mode);
        Assert.Equal(99, param.ResinUsage.RunCount);
        Assert.Equal(new ResinKindValues<int> { Condensed = 2, Original = 4 }, param.ResinUsage.Counts);
        param.IsResinExhaustionMode = false;
        param.Count = 6;
        param.ResolveResinUsage();
        Assert.Equal(ResinUsageMode.RunCount, param.ResinUsage.Mode);
        Assert.Equal(6, param.ResinUsage.RunCount);
    }

    /// <summary>The secret mode and the three original times are assigned in all 24 orders, and the normalized results are the same. </summary>
    [Theory]
    [InlineData(0, 0, 3, 3, OriginalResinTier.Prefer40)]
    [InlineData(0, 2, 0, 2, OriginalResinTier.Only20)]
    [InlineData(0, 2, 3, 5, OriginalResinTier.Default)]
    [InlineData(4, 2, 0, 6, OriginalResinTier.Default)]
    [InlineData(4, 0, 3, 7, OriginalResinTier.Default)]
    [InlineData(4, 2, 3, 9, OriginalResinTier.Default)]
    public void Domain_LegacyAssignmentOrderDoesNotMatter(int original, int original20, int original40,
        int expected, OriginalResinTier tier)
    {
        foreach (var order in Orders(4))
        {
            var param = ResinParameterTestFactory.Domain();
            param.CondensedResinUseCount = 2;
            param.ResinUsage.Allowed.Transient = true;
            Action[] setters = [() => param.SpecifyResinUse = true, () => param.OriginalResinUseCount = original,
                () => param.OriginalResin20UseCount = original20, () => param.OriginalResin40UseCount = original40];
            foreach (var index in order) setters[index]();
            param.ResolveResinUsage();
            Assert.Equal(ResinUsageMode.PerType, param.ResinUsage.Mode);
            Assert.Equal(expected, param.ResinUsage.Counts.Original);
            Assert.Equal(tier, param.ResinUsage.OriginalTier);
            Assert.Equal(2, param.ResinUsage.Counts.Condensed);
            Assert.True(param.ResinUsage.Allowed.Transient);
            var snapshot = param.ResinUsage.Clone();
            param.ResolveResinUsage();
            Assert.Equal(snapshot, param.ResinUsage);
        }
    }

    /// <summary>The four switch combinations of Leyline Flower are normalized according to the order of all 120 assignments, and other fields of the new model are retained. </summary>
    [Theory]
    [InlineData(false, false, ResinUsageMode.RunCount)]
    [InlineData(false, true, ResinUsageMode.RunCount)]
    [InlineData(true, false, ResinUsageMode.Exhaust)]
    [InlineData(true, true, ResinUsageMode.RunCount)]
    public void LeyLine_LegacyAssignmentOrderDoesNotMatter(bool exhaustion, bool min, ResinUsageMode expected)
    {
        foreach (var order in Orders(5))
        {
            var param = ResinParameterTestFactory.LeyLine();
            param.ResinUsage.Allowed.Condensed = false;
            param.ResinUsage.OriginalTier = OriginalResinTier.Only20;
            param.ResinUsage.Counts.Original = 7;
            Action[] setters = [() => param.IsResinExhaustionMode = exhaustion, () => param.OpenModeCountMin = min,
                () => param.Count = 9, () => param.UseTransientResin = true, () => param.UseFragileResin = true];
            foreach (var index in order) setters[index]();
            Assert.Equal(9, param.Count);
            param.ResolveResinUsage();
            Assert.Equal(expected, param.ResinUsage.Mode);
            Assert.Equal(9, param.ResinUsage.RunCount);
            Assert.True(param.ResinUsage.Allowed.Transient);
            Assert.True(param.ResinUsage.Allowed.Fragile);
            Assert.False(param.ResinUsage.Allowed.Condensed);
            Assert.Equal(OriginalResinTier.Only20, param.ResinUsage.OriginalTier);
            Assert.Equal(7, param.ResinUsage.Counts.Original);
            var snapshot = param.ResinUsage.Clone();
            param.ResolveResinUsage();
            Assert.Equal(snapshot, param.ResinUsage);
        }
    }

    /// <summary>Directly compatible with attribute modification parameters’ own nested values, closing the leader’s specified number of times without clearing the supplementary switch. </summary>
    [Fact]
    public void DirectCompatibilityProperties_WriteThroughAndKeepSupplements()
    {
        var stygian = ResinParameterTestFactory.Stygian();
        stygian.SpecifyResinUse = true;
        stygian.OriginalResinUseCount = 4;
        stygian.CondensedResinUseCount = 2;
        stygian.TransientResinUseCount = 1;
        stygian.FragileResinUseCount = 3;
        Assert.Equal(new ResinKindValues<int> { Original = 4, Condensed = 2, Transient = 1, Fragile = 3 }, stygian.ResinUsage.Counts);
        Assert.Equal(ResinUsageMode.PerType, stygian.ResinUsage.Mode);
        var boss = ResinParameterTestFactory.Boss();
        boss.SpecifyRunCount = true;
        boss.RunCount = 6;
        boss.UseTransientResin = true;
        boss.UseFragileResin = true;
        boss.SpecifyRunCount = false;
        Assert.Equal(ResinUsageMode.Exhaust, boss.ResinUsage.Mode);
        Assert.Equal(6, boss.ResinUsage.RunCount);
        Assert.True(boss.ResinUsage.Allowed.Transient);
        Assert.True(boss.ResinUsage.Allowed.Fragile);
    }

    /// <summary>After copying the configuration of the four types of parameters, the number of times or switches to modify the parameters will not pollute the configuration. </summary>
    [Fact]
    public void ConfigurationCopies_AreDeepAndLegacyListsAreNotShared()
    {
        var domainConfig = new AutoDomainConfig { SpecifyResinUse = true, OriginalResinUseCount = 4 };
        var domain = ResinParameterTestFactory.Domain();
        domain.SetAutoDomainConfig(domainConfig);
        domain.OriginalResinUseCount = 9;
        domain.ResolveResinUsage();
        domain.ResinUsage.Allowed.Original = false;
        domain.ResinPriorityList.Clear();
        Assert.Equal(4, domainConfig.EnsureResinUsage().Counts.Original);
        Assert.True(domainConfig.EnsureResinUsage().Allowed.Original);
        Assert.Equal(2, domainConfig.ResinPriorityList.Count);

        var stygianConfig = new AutoStygianOnslaughtConfig { StrategyName = "根据队伍自动选择", SpecifyResinUse = true, CondensedResinUseCount = 2 };
        var stygian = ResinParameterTestFactory.Stygian();
        stygian.SetAutoStygianOnslaughtConfig(stygianConfig);
        stygian.CondensedResinUseCount = 8;
        Assert.Equal(2, stygianConfig.EnsureResinUsage().Counts.Condensed);

        var bossConfig = new AutoBossConfig { SpecifyRunCount = true, RunCount = 6 };
        var boss = ResinParameterTestFactory.Boss();
        boss.SetAutoBossConfig(bossConfig);
        boss.RunCount = 9;
        boss.UseFragileResin = true;
        Assert.Equal(6, bossConfig.EnsureResinUsage().RunCount);
        Assert.False(bossConfig.EnsureResinUsage().Allowed.Fragile);

        var leyConfig = new AutoLeyLineOutcropConfig { Count = 6 };
        var ley = ResinParameterTestFactory.LeyLine();
        ley.SetAutoLeyLineOutcropConfig(leyConfig);
        ley.Count = 9;
        ley.UseTransientResin = true;
        ley.ResolveResinUsage();
        Assert.Equal(6, leyConfig.EnsureResinUsage().RunCount);
        Assert.False(leyConfig.EnsureResinUsage().Allowed.Transient);
    }

    /// <summary>Enumerate all arrangements of the specified number of assignment actions, covering any setter order. </summary>
    private static IEnumerable<int[]> Orders(int count)
    {
        if (count == 0) { yield return []; yield break; }
        foreach (var previous in Orders(count - 1))
            for (var i = 0; i < count; i++)
                yield return previous.Take(i).Append(count - 1).Concat(previous.Skip(i)).ToArray();
    }
}
