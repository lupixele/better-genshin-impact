using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Streamlined plan verification: object rings and duplicate mounts are blocked by node ID uniqueness, Windows reserved name checks are preserved, plan replication is only verified once but bad plans are still rejected.
/// </summary>
public sealed class PuloniaTaskValidatorTests
{
    /// <summary>
    /// When a node is hung under its own subtree to form a loop, an error will be clearly reported and there will be no infinite recursion.
    /// </summary>
    [Fact]
    public void ValidatePlan_RejectsCycleByDuplicateId()
    {
        var plan = new PuloniaTaskPlan { Name = "循环" };
        var group = new PuloniaTask { Name = "分组" };
        plan.RootTask.Children.Add(group);
        group.Children.Add(group);

        var error = Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskValidator.ValidatePlan(plan));
        Assert.Contains("节点 ID 重复", error.Message);
    }

    /// <summary>
    /// When the same node object is hung under two parent nodes at the same time, an error will be clearly reported.
    /// </summary>
    [Fact]
    public void ValidatePlan_RejectsSharedNode()
    {
        var plan = new PuloniaTaskPlan { Name = "共享" };
        var leaf = new PuloniaTask { Name = "叶子", TaskType = "sample.echo" };
        plan.RootTask.Children.Add(new PuloniaTask { Name = "甲", Children = [leaf] });
        plan.RootTask.Children.Add(new PuloniaTask { Name = "乙", Children = [leaf] });

        Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskValidator.ValidatePlan(plan));
        Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskJson.ClonePlan(plan));
    }

    /// <summary>
    /// Plan IDs passed in from the command line are spelled out as file paths, and Windows reserved names are still rejected.
    /// </summary>
    [Theory]
    [InlineData("con")]
    [InlineData("nul")]
    [InlineData("com1")]
    public void ValidateId_RejectsWindowsReservedNames(string id)
        => Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskValidator.ValidateId(id, "cli"));

    /// <summary>
    /// Scheduled replication retains all content and stable IDs, and the copy is verbatim and independent of the original scheduled output.
    /// </summary>
    [Fact]
    public void ClonePlan_KeepsContentAndIsIndependent()
    {
        var plan = new PuloniaTaskPlan { Name = "复制" };
        plan.RootTask.Children.Add(new PuloniaTask
        {
            Name = "叶子", TaskType = "sample.echo",
            Parameters = new JObject { ["value"] = 1.5, ["none"] = null, ["flag"] = false },
            Policy = new PuloniaTaskPolicy { MaxRetries = 2, RetryDelaySeconds = 0 }
        });

        var clone = PuloniaTaskJson.ClonePlan(plan);
        clone.RootTask.Children[0].Parameters["value"] = 2;

        Assert.Equal(1.5, plan.RootTask.Children[0].Parameters.Value<double>("value"));
        clone.RootTask.Children[0].Parameters["value"] = 1.5;
        Assert.Equal(PuloniaTaskJson.WritePlan(plan), PuloniaTaskJson.WritePlan(clone));
    }
}
