using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Format, uniqueness and compatibility regression testing of Pulonia persistent entity short IDs.
/// </summary>
public sealed class PuloniaIdTests
{
    /// <summary>
    /// Each entity uses an explicit type prefix and a fixed-length lowercase Base32 random part.
    /// </summary>
    [Fact]
    public void NewIds_UseTypedBase32Format()
    {
        Assert.Matches("^pln_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", PuloniaId.NewPlanId());
        Assert.Matches("^tsk_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", PuloniaId.NewTaskId());
        Assert.Matches("^prf_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", PuloniaId.NewProfileId());
        Assert.Matches("^trg_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", PuloniaId.NewTriggerId());
        Assert.Matches("^acc_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", PuloniaId.NewAccountId());
        Assert.StartsWith("acc_", new PuloniaGenshinAccountProfile().Id, StringComparison.Ordinal);
    }

    /// <summary>
    /// The run ID has the local time for easy identification in the history directory, and the expanded node ID is deterministically derived from the relative path and ignores case.
    /// </summary>
    [Fact]
    public void RunAndResourceIds_AreReadableAndDeterministic()
    {
        var time = new DateTimeOffset(2026, 10, 24, 15, 30, 12, TimeSpan.Zero);
        var runId = PuloniaId.NewRunId(time);
        Assert.Matches("^run_\\d{8}-\\d{6}-[0123456789abcdefghjkmnpqrstvwxyz]{4}$", runId);
        Assert.StartsWith("run_" + time.ToLocalTime().ToString("yyyyMMdd-HHmmss") + "-", runId, StringComparison.Ordinal);
        PuloniaTaskValidator.ValidateId(runId, "run");

        var resourceId = PuloniaId.FromResourcePath("蒙德/风车菊-01.json");
        Assert.Matches("^res_[0123456789abcdefghjkmnpqrstvwxyz]{16}$", resourceId);
        Assert.Equal(resourceId, PuloniaId.FromResourcePath("蒙德/风车菊-01.JSON"));
        Assert.NotEqual(resourceId, PuloniaId.FromResourcePath("蒙德/风车菊-02.json"));
    }

    /// <summary>
    /// Continuously generated short IDs do not repeat and can pass existing universal ID verification.
    /// </summary>
    [Fact]
    public void NewIds_AreUniqueAndPassValidation()
    {
        var ids = Enumerable.Range(0, 10000).Select(_ => PuloniaId.NewTaskId()).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => PuloniaTaskValidator.ValidateId(id, "test"));
    }

    /// <summary>
    /// Both new models and copy operations use the short ID of the corresponding entity type; the upper limit of the ID is 32 bits to avoid becoming a long segment in the path.
    /// </summary>
    [Fact]
    public void ModelsAndCopies_UseTypedIdsAndLimitLength()
    {
        var plan = new PuloniaTaskPlan
        {
            RootTask = new PuloniaTask
            {
                Children = [new PuloniaTask { Name = "任务", TaskType = "csharp" }]
            },
            Triggers = [new PuloniaTaskTrigger()]
        };

        var copy = PuloniaTaskJson.CopyPlan(plan);

        Assert.StartsWith("pln_", plan.Id, StringComparison.Ordinal);
        Assert.StartsWith("tsk_", plan.RootTask.Id, StringComparison.Ordinal);
        Assert.StartsWith("prf_", new PuloniaSettingsProfile().Id, StringComparison.Ordinal);
        Assert.StartsWith("trg_", plan.Triggers[0].Id, StringComparison.Ordinal);
        Assert.StartsWith("pln_", copy.Id, StringComparison.Ordinal);
        Assert.All(EnumerateTasks(copy.RootTask), task => Assert.StartsWith("tsk_", task.Id, StringComparison.Ordinal));
        Assert.All(copy.Triggers, trigger => Assert.StartsWith("trg_", trigger.Id, StringComparison.Ordinal));

        PuloniaTaskValidator.ValidateId(new string('a', 32), "max");
        Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskValidator.ValidateId(new string('a', 33), "too-long"));
    }

    /// <summary>
    /// Recursively enumerate the task tree, covering all node identities after copying.
    /// </summary>
    private static IEnumerable<PuloniaTask> EnumerateTasks(PuloniaTask task)
    {
        yield return task;
        foreach (var child in task.Children)
            foreach (var descendant in EnumerateTasks(child))
                yield return descendant;
    }
}
