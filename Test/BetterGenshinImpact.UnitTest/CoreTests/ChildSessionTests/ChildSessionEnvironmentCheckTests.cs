using System;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Service.ChildSession;

namespace BetterGenshinImpact.UnitTest.CoreTests.ChildSessionTests;

/// <summary>
/// Structural testing of desktop clone environment preflight.
///
/// These conclusions vary from machine to machine, so we only assert the "structure and decision rules" and do not assert what a certain machine will definitely detect:
/// It can still run with a clean machine, and it will not fail when detecting problems.
/// </summary>
public class ChildSessionEnvironmentCheckTests
{
    [Fact]
    public void CollectAll_ShouldCoverEveryCheckWithUniqueId()
    {
        var all = ChildSessionEnvironmentCheck.CollectAll();

        Assert.NotEmpty(all);
        Assert.Equal(all.Count, all.Select(issue => issue.Id).Distinct().Count());

        // When adding/deleting check items, the area will be directly red, making it easier to see who is missing than just checking the number.
        string[] expectedIds =
        [
            "child-session-api-missing",
            "termservice-disabled",
            "termservice-stopped",
            "rdp-disabled",
            "hello-only",
            "rdp-wrapper",
            "termservice-dll-type",
            "termservice-key-broken",
            "rdp-tool-persistence",
            "termsrv-dll-tampered"
        ];

        var actualIds = all.Select(issue => issue.Id).ToHashSet(StringComparer.Ordinal);
        Assert.True(
            actualIds.SetEquals(expectedIds),
            "检查项集合与预期不一致。多出来：" + string.Join("、", actualIds.Except(expectedIds))
            + "；缺了：" + string.Join("、", expectedIds.Except(actualIds)));

        foreach (var issue in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(issue.Id));
            Assert.False(string.IsNullOrWhiteSpace(issue.Title));
            Assert.False(string.IsNullOrWhiteSpace(issue.Summary));
            Assert.False(string.IsNullOrWhiteSpace(issue.Detail));
        }
    }

    [Fact]
    public void Collect_ShouldOnlyReturnTriggeredIssues()
    {
        var triggered = ChildSessionEnvironmentCheck.Collect();
        var all = ChildSessionEnvironmentCheck.CollectAll();

        // Trigger items must be a subset of all check items and cannot have Normal severity.
        foreach (var issue in triggered)
        {
            Assert.NotEqual(ChildSessionIssueSeverity.Normal, issue.Severity);
            Assert.Contains(all, candidate => candidate.Id == issue.Id);
        }
    }

    [Fact]
    public void UntriggeredIssues_ShouldNotOfferAutoFix()
    {
        var all = ChildSessionEnvironmentCheck.CollectAll();

        foreach (var issue in all.Where(issue => issue.Severity == ChildSessionIssueSeverity.Normal))
        {
            // If it's not triggered, there's nothing to fix, and giving the button will be misread as "something's wrong here."
            Assert.False(issue.CanAutoFix);
            Assert.Contains("未触发", issue.Summary);
        }
    }

    [Fact]
    public void Collect_ShouldNotThrowWhenEnvironmentIsUnusual()
    {
        // Preflight appears on the path to startup failure, and throwing exceptions by itself will lead users in a worse direction.
        var exception = Record.Exception(() => ChildSessionEnvironmentCheck.Collect());
        Assert.Null(exception);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void IsServiceDllHijacked_ShouldIgnoreEmptyValues(string? serviceDll, bool expected)
    {
        // Leave the null value to the conclusion "ServiceDll is missing", which is not considered a hijacking.
        Assert.Equal(expected, ChildSessionEnvironmentCheck.IsServiceDllHijacked(serviceDll));
    }

    [Fact]
    public void IsServiceDllHijacked_ShouldAcceptNativePath()
    {
        Assert.False(ChildSessionEnvironmentCheck.IsServiceDllHijacked(
            ChildSessionEnvironmentCheck.GetNativeServiceDllPath()));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\superrdp.dll")]
    [InlineData(@"C:\Windows\System32\rdpwrap.dll")]
    [InlineData(@"%SystemRoot%\System32\RDPWrappers.dll")]
    public void IsServiceDllHijacked_ShouldReportForeignDllByName(string serviceDll)
    {
        // The judgment is based on "whether it is equal to the native path", so the renamed version (superrdp, etc.) can also be caught.
        Assert.True(ChildSessionEnvironmentCheck.IsServiceDllHijacked(serviceDll));
    }

    [Fact]
    public void IsServiceDllHijacked_ShouldTreatMalformedPathAsSuspicious()
    {
        // When the path is abnormal, it cannot be released silently.
        Assert.True(ChildSessionEnvironmentCheck.IsServiceDllHijacked("::not-a-path::"));
    }

    [Fact]
    public void QueryTermService_ShouldReturnKnownState()
    {
        var (state, startType) = ChildSessionEnvironmentCheck.QueryTermService();

        Assert.Contains(state, new[] { "Stopped", "StartPending", "StopPending", "Running", "Unknown" });
        Assert.Contains(startType, new[] { "Automatic", "Manual", "Disabled", "Unknown" });
    }

    [Fact]
    public void BuildSummary_ShouldBeEmptyWithoutIssues()
    {
        Assert.Equal(string.Empty, ChildSessionEnvironmentCheck.BuildSummary([]));
    }

    [Fact]
    public void BuildSummary_ShouldContainTitleAndSummary()
    {
        var issue = new ChildSessionEnvironmentCheck.Issue(
            "sample",
            "示例问题",
            "一句话结论。",
            "详细说明。",
            ChildSessionIssueSeverity.Warning,
            CanAutoFix: false);

        var text = ChildSessionEnvironmentCheck.BuildSummary([issue]);

        Assert.Contains("示例问题", text);
        Assert.Contains("一句话结论。", text);
    }
}
