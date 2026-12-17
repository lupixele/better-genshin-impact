using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Execution instance of trigger (Overall Design 6.4): Timing is checked by the execution instance and submitted locally, and the cursor has its own state.json;
/// The plan hotkey only takes effect on the master instance, and the execution instance cannot be selected. It also includes the conversion of instance directory names and instance keys. Does not launch apps or games.
/// </summary>
public sealed class PuloniaTriggerInstanceTests : IDisposable
{
    /// <summary>The instance key of Yunshen instance a. </summary>
    private const string KeyA = "webview:a";

    /// <summary>The upper limit of waiting for the end of the run. </summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    /// <summary>A temporary directory exclusive to this test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>When the execution instance is empty, only the main instance is responsible for timing; when execution instances are listed, only they are responsible; hotkey triggers are not processed by any instance according to timing. </summary>
    [Fact] public void ScheduleIsCheckedByListedInstancesOnly()
    {
        var primaryOnly = new PuloniaTaskTrigger();
        Assert.True(primaryOnly.IsScheduledOn(PuloniaInstanceKey.Primary));
        Assert.False(primaryOnly.IsScheduledOn(KeyA));

        var listed = new PuloniaTaskTrigger { Instances = [KeyA, PuloniaInstanceKey.ChildSession] };
        Assert.False(listed.IsScheduledOn(PuloniaInstanceKey.Primary));
        Assert.True(listed.IsScheduledOn(KeyA));
        Assert.True(listed.IsScheduledOn(PuloniaInstanceKey.ChildSession));

        Assert.False(new PuloniaTaskTrigger { Kind = PuloniaTaskTriggerKind.Hotkey }.IsScheduledOn(PuloniaInstanceKey.Primary));
        // The copy retains the execution instance and has no influence on the original configuration.
        var clone = listed.Clone();
        clone.Instances.Add(PuloniaInstanceKey.Primary);
        Assert.Equal([KeyA, PuloniaInstanceKey.ChildSession], listed.Instances);
    }

    /// <summary>Verify the execution instance when saving the plan: hot keys cannot select execution instances, and the instance keys must be valid and non-duplicate. </summary>
    [Fact] public void ValidatorRejectsInvalidTriggerInstances()
    {
        ValidateWith(new PuloniaTaskTrigger { Instances = [KeyA, PuloniaInstanceKey.Primary] });
        ValidateWith(new PuloniaTaskTrigger { Kind = PuloniaTaskTriggerKind.Hotkey });

        Assert.Contains("热键触发器不能选择执行实例", Assert.Throws<PuloniaTaskValidationException>(() =>
            ValidateWith(new PuloniaTaskTrigger { Kind = PuloniaTaskTriggerKind.Hotkey, Instances = [PuloniaInstanceKey.Primary] })).Message);
        Assert.Contains("执行实例重复", Assert.Throws<PuloniaTaskValidationException>(() =>
            ValidateWith(new PuloniaTaskTrigger { Instances = [KeyA, KeyA] })).Message);
        Assert.Throws<PuloniaTaskValidationException>(() => ValidateWith(new PuloniaTaskTrigger { Instances = ["webview:A"] }));
        Assert.Throws<PuloniaTaskValidationException>(() => ValidateWith(new PuloniaTaskTrigger { Instances = ["other"] }));
    }

    /// <summary>
    /// The main instance and Yunyuanshen a check the same plan: each submits only the timing for which it is responsible, the cursor is written to its own state.json, and the run is recorded as being executed on this instance;
    /// After the execution instance removes a, a no longer processes the trigger and cleans up the cursor.
    /// </summary>
    [Fact] public async Task ScheduleRunsOnResponsibleInstanceAndPrunesCursor()
    {
        // Each instance has its own storage object in its own process. Here, create one pointing to the same directory.
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var plan = Plan();
        var primaryOnly = Trigger(clock);
        var onA = Trigger(clock);
        onA.Instances = [KeyA];
        plan.Triggers.AddRange([primaryOnly, onA]);
        plan = await primaryStore.SavePlanAsync(plan);
        await using var primary = Service(primaryStore, clock, PuloniaInstanceKey.Primary);
        await using var other = Service(otherStore, clock, KeyA);

        // 1. Both instances are checked: each is submitted once, and the trigger corresponds to the execution instance.
        await primary.CheckTriggersAsync([plan]);
        await other.CheckTriggersAsync([plan]);
        var primaryRun = await SingleRunAsync(primary, PuloniaInstanceKey.Primary);
        var otherRun = await SingleRunAsync(other, KeyA);
        Assert.Equal(primaryOnly.Id, primaryRun.TriggerId);
        Assert.Equal(onA.Id, otherRun.TriggerId);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await primary.WaitForCompletionAsync(primaryRun.RunId).WaitAsync(WaitLimit)).Status);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await other.WaitForCompletionAsync(otherRun.RunId).WaitAsync(WaitLimit)).Status);
        Assert.Equal(primaryOnly.Id, Assert.Single((await primaryStore.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates).TriggerId);
        Assert.Equal(onA.Id, Assert.Single((await otherStore.LoadStateAsync(KeyA)).State.TriggerStates).TriggerId);

        // 2. Check again to avoid repeated submissions at the same time of occurrence.
        await other.CheckTriggersAsync([plan]);
        await SingleRunAsync(other, KeyA);

        // 3. Change the execution instance to only the main instance: a. Clean the cursor and no longer submit it.
        plan.Triggers.Single(trigger => trigger.Id == onA.Id).Instances = [PuloniaInstanceKey.Primary];
        await other.CheckTriggersAsync([plan]);
        Assert.Empty((await otherStore.LoadStateAsync(KeyA)).State.TriggerStates);
        await SingleRunAsync(other, KeyA);
    }

    /// <summary>Instance directory name and instance key are converted to each other; unrecognized or illegal directory names return null. </summary>
    [Theory]
    [InlineData("primary", "primary")]
    [InlineData("child_session", "child_session")]
    [InlineData("webview-小号a", "webview:小号a")]
    [InlineData("webview-", null)]
    [InlineData("webview-ABC", null)]
    [InlineData("webview:abc", null)]
    [InlineData("other", null)]
    public void InstanceKeyFromDirectoryName(string directoryName, string? expected)
    {
        Assert.Equal(expected, PuloniaInstanceKey.TryFromDirectoryName(directoryName));
        if (expected is not null)
            Assert.Equal(directoryName, PuloniaInstanceKey.ToDirectoryName(expected));
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Add the trigger to a runnable plan and verify it according to the saving rules. </summary>
    /// <param name="trigger">Trigger to be verified</param>
    private static void ValidateWith(PuloniaTaskTrigger trigger)
    {
        var plan = Plan();
        plan.Triggers.Add(trigger);
        PuloniaTaskValidator.ValidatePlan(plan);
    }

    /// <summary>The only run performed by this instance; only the run of this instance is viewed and is not affected by the runs of other instances in the shared history. </summary>
    /// <param name="service">Task Service</param>
    /// <param name="instanceKey">The instance key of this instance</param>
    private static async Task<PuloniaTaskRunView> SingleRunAsync(PuloniaTaskService service, string instanceKey)
        => Assert.Single((await service.ListRunsAsync()).Where(run => run.Instance == instanceKey));

    /// <summary>Build a runnable plan that does not rely on games. </summary>
    private static PuloniaTaskPlan Plan() => new()
    {
        Name = "执行实例测试", RootTask = new PuloniaTask { Name = "根", Children = [new PuloniaTask
        { Name = "计算", TaskType = "csharp", Parameters = new JObject { ["operation"] = "sample.sum", ["values"] = new JArray(1, 2) } }] }
    };

    /// <summary>Create an enabled schedule that covers the current time of occurrence. </summary>
    /// <param name="clock">Test clock</param>
    private static PuloniaTaskTrigger Trigger(TestClock clock) => new() { Enabled = true, ActivatedAtUtc = clock.GetUtcNow().AddHours(-1) };

    /// <summary>Create an instance of a scheduling service using only controlled C# executors. </summary>
    /// <param name="store">The storage object of this instance</param>
    /// <param name="clock">Test clock</param>
    /// <param name="instanceKey">Instance Key</param>
    private static PuloniaTaskService Service(PuloniaTaskStore store, TestClock clock, string instanceKey)
        => new(store, new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())],
            new PuloniaGameTaskCoordinator(null!), new TaskStopService(NullLogger<TaskStopService>.Instance), clock,
            accountService: new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(instanceKey)));

    /// <summary> Fixed UTC test clock, timer still uses real bounded wait. </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>Test timestamp: just after 04:00 UTC+8, the occurrence time of the default schedule. </summary>
        private readonly long _ticks = DateTimeOffset.Parse("2026-10-04T04:00:02+08:00").UtcTicks;

        /// <summary>Read the current test time. </summary>
        public override DateTimeOffset GetUtcNow() => new(_ticks, TimeSpan.Zero);
    }
}
