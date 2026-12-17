using System.Windows.Input;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>Schedule, configuration form, and durable scheduling return; applications or games will not be launched. </summary>
public sealed class PuloniaTaskTriggerTests : IDisposable
{
    /// <summary>The temporary directory is exclusive to this test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>All fields that trigger cursor persistence (sorted by name). </summary>
    private static readonly string[] CursorFields = ["last_occurrence_utc", "plan_id", "trigger_activated_at_utc", "trigger_id"];

    /// <summary>Common day, week, month and numeric cron next occurrence uses an explicit time zone. </summary>
    [Theory]
    [InlineData("0 4 * * *", "2026-10-04T03:59:00+08:00", "2026-10-04T04:00:00+08:00")]
    [InlineData("0 4 * * 1", "2026-10-04T04:00:00+08:00", "2026-10-05T04:00:00+08:00")]
    [InlineData("0 4 31 * *", "2026-04-01T00:00:00+08:00", "2026-05-31T04:00:00+08:00")]
    [InlineData("*/15 4,20 * * *", "2026-10-04T04:45:00+08:00", "2026-10-04T20:00:00+08:00")]
    [InlineData("0 4 * * 7", "2026-10-03T12:00:00+08:00", "2026-10-04T04:00:00+08:00")]
    public void Cron_NextUsesCalendarAndTimezone(string cron, string after, string expected)
        => Assert.Equal(DateTimeOffset.Parse(expected).ToUniversalTime(), new PuloniaCronExpression(cron)
            .Next(DateTimeOffset.Parse(after), TimeSpan.FromHours(8)));

    /// <summary> Quartz, out-of-bounds fields and zero steps are not accepted. </summary>
    [Theory]
    [InlineData("0 0 4 * * *")]
    [InlineData("60 4 * * *")]
    [InlineData("0 24 * * *")]
    [InlineData("*/0 4 * * *")]
    [InlineData("0 4 ? * 1")]
    [InlineData("0 4 L * *")]
    [InlineData("0 4 * * MON")]
    [InlineData("0, 4 * * *")]
    public void Cron_RejectsUnsupportedDialect(string cron) => Assert.Throws<FormatException>(() => new PuloniaCronExpression(cron));

    /// <summary>The server time zone is a fixed offset: the US server’s daylight saving time switching date in the United States is also calculated according to UTC-5, exactly once a day, and the interpretation of Latest and Next is consistent. </summary>
    [Fact]
    public void Cron_FixedOffsetIgnoresDaylightSaving()
    {
        var offset = PuloniaTaskSchedule.GetUtcOffset(PuloniaTaskServerTimeZone.America);
        var cron = new PuloniaCronExpression("30 2 * * *");
        var first = DateTimeOffset.Parse("2026-03-08T07:30:00Z");
        Assert.Equal(first, cron.Next(DateTimeOffset.Parse("2026-03-08T05:00:00Z"), offset));
        Assert.Equal(first.AddDays(1), cron.Next(first, offset));
        Assert.Equal(first, cron.Latest(first.AddHours(1), first.AddHours(-2), offset));
    }

    /// <summary>The day and week are restricted to intersect, and "month 1st and Monday" are not interpreted as every Monday. </summary>
    [Fact]
    public void Cron_DayAndWeekdayUseIntersection()
        => Assert.Equal(DateTimeOffset.Parse("2026-06-01T04:00:00Z"), new PuloniaCronExpression("0 4 1 * 1")
            .Next(DateTimeOffset.Parse("2026-04-02T00:00:00Z"), TimeSpan.Zero));

    /// <summary>Submit the request immediately when the point is reached, and restart and callback will not execute the same occurrence time again. </summary>
    [Fact]
    public async Task Scheduler_RunsImmediatelyAndDeduplicatesAcrossRestart()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var plan = Plan(); plan.Triggers.Add(Trigger(clock));
        plan = await store.SavePlanAsync(plan);
        string id;
        await using (var service = Service(store, clock))
        {
            await service.CheckTriggersAsync([plan]);
            id = Assert.Single(await service.ListRunsAsync()).RunId;
            Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(15))).Status);
            await service.CheckTriggersAsync([plan]);
            Assert.Single(await service.ListRunsAsync());
            var persisted = await store.LoadStateAsync(PuloniaInstanceKey.Primary);
            Assert.Equal(DateTimeOffset.Parse("2026-10-04T04:00:00+08:00"),
                Assert.Single(persisted.State.TriggerStates).LastOccurrenceUtc);
            // The cursor only persists anti-duplication fields, and the most recent results are read from the running record by the service.
            var stateJson = JObject.Parse(await File.ReadAllTextAsync(store.GetStatePath(PuloniaInstanceKey.Primary)));
            Assert.Equal(CursorFields,
                ((JObject)stateJson["trigger_states"]![0]!).Properties().Select(item => item.Name).Order().ToArray());
            var status = Assert.Single(service.GetTriggerStatuses());
            Assert.Equal(id, status.RunId);
            Assert.Equal(PuloniaTaskRunStatus.Succeeded, status.RunStatus);
        }
        await using var restarted = Service(store, clock);
        await restarted.CheckTriggersAsync([plan]);
        clock.Advance(TimeSpan.FromMinutes(-20));
        await restarted.CheckTriggersAsync([plan]);
        Assert.Single(await restarted.ListRunsAsync());
        // Post-restart memory feedback is derived from historical runs.
        var restored = Assert.Single(restarted.GetTriggerStatuses());
        Assert.Equal(id, restored.RunId);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, restored.RunStatus);
    }

    /// <summary>The cursor is deleted after deleting the plan or trigger; the deactivated scheduled trigger retains the cursor, and the old hotkey cursor is also cleared. </summary>
    [Fact]
    public async Task Scheduler_PrunesOrphanCursors()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var plan = Plan();
        var active = Trigger(clock);
        var disabled = Trigger(clock); disabled.Enabled = false;
        var hotkey = Trigger(clock); hotkey.Kind = PuloniaTaskTriggerKind.Hotkey;
        plan.Triggers.AddRange([active, disabled, hotkey]);
        plan = await store.SavePlanAsync(plan);
        var occurrence = clock.GetUtcNow().AddDays(-1);
        PuloniaTaskTriggerState Cursor(string planId, string triggerId) => new()
            { PlanId = planId, TriggerId = triggerId, TriggerActivatedAtUtc = active.ActivatedAtUtc, LastOccurrenceUtc = occurrence };
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState
        {
            TriggerStates = [Cursor(plan.Id, disabled.Id), Cursor(plan.Id, hotkey.Id),
                Cursor(PuloniaId.NewPlanId(), PuloniaId.NewTriggerId()), Cursor(plan.Id, PuloniaId.NewTriggerId())]
        });
        await using var service = Service(store, clock);

        await service.CheckTriggersAsync([plan]);

        var cursors = (await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates;
        Assert.Equal(new[] { active.Id, disabled.Id }.Order(), cursors.Select(item => item.TriggerId).Order());
        plan.Triggers.RemoveAll(item => item.Id == active.Id);
        await service.CheckTriggersAsync([plan]);
        Assert.Equal(disabled.Id, Assert.Single((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates).TriggerId);
        await service.CheckTriggersAsync([]);
        Assert.Empty((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates);
    }

    /// <summary>When offline for multiple days, only the latest time within the window will be merged, and the old time will not be run when the supplementary trigger is turned off. </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Scheduler_CatchUpIsBounded(bool catchUp, int expected)
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock(); clock.Advance(TimeSpan.FromHours(2));
        var plan = Plan(); var trigger = Trigger(clock); trigger.ActivatedAtUtc = clock.GetUtcNow().AddDays(-20);
        trigger.CatchUp = catchUp; plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock);
        await service.CheckTriggersAsync([plan]);
        var runs = await service.ListRunsAsync();
        Assert.Equal(expected, runs.Count);
        if (runs.Count > 0) Assert.Equal(clock.GetUtcNow().AddHours(-2).AddSeconds(-2), runs[0].OccurrenceUtc);
    }

    /// <summary>Review again after queuing: Do not start any nodes when expired or disabled, and save the viewable history. </summary>
    [Theory]
    [InlineData(false, PuloniaTaskRunStatus.Expired)]
    [InlineData(true, PuloniaTaskRunStatus.Cancelled)]
    public async Task Queue_RechecksDeadlineAndConfiguration(bool disable, PuloniaTaskRunStatus expected)
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new PuloniaCSharpTaskRegistry();
        registry.Register("test.block", async (_, _, ct) => { entered.SetResult(); await release.Task.WaitAsync(ct); return PuloniaTaskOutcome.Success("退出"); });
        var blocker = Plan("test.block"); blocker = await store.SavePlanAsync(blocker);
        var plan = Plan(); plan.Triggers.Add(Trigger(clock)); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock, registry);
        await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = blocker.Id });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await service.CheckTriggersAsync([plan]);
        var queued = (await service.ListRunsAsync()).Single(item => item.PlanId == plan.Id);
        var id = queued.RunId;
        var durable = (await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State;
        // The request and cursor are submitted in the same state replacement.
        Assert.Equal(queued.OccurrenceUtc, durable.TriggerStates.Single(item => item.TriggerId == plan.Triggers[0].Id).LastOccurrenceUtc);
        Assert.Contains(durable.PendingRequests, item => item.RunId == id);
        Assert.Equal(id, service.GetTriggerStatuses().Single(item => item.TriggerId == plan.Triggers[0].Id).RunId);
        if (disable) { plan.Triggers[0].Enabled = false; await store.SavePlanAsync(plan); }
        else clock.Advance(TimeSpan.FromHours(7));
        release.SetResult();
        var result = await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(expected, result.Status); Assert.Null(result.StartedAt); Assert.Empty(result.NodeResults);
        Assert.Contains(await store.ListHistoryAsync(), item => item.RunId == id && item.Request.TriggerId == plan.Triggers[0].Id);
    }

    /// The <summary> subtree range is not intended to be excluded from resources while retaining the target stable address. </summary>
    [Fact]
    public async Task Builder_SubtreeDoesNotReadOtherResources()
    {
        using var store = new PuloniaTaskStore(_directory);
        var plan = Plan();
        var target = plan.RootTask.Children[0];
        plan.RootTask.Children.Add(new PuloniaTask { Name = "无关资源", TaskType = "pathing", Path = "User/AutoPathing/not-found.json" });
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(plan, new PuloniaTaskBuildOptions
        { TargetTaskId = target.Id, Definitions = new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry()).Definitions.ToList() });
        Assert.True(snapshot.RootTask.Children[0].IsEnabled);
        Assert.False(snapshot.RootTask.Children[1].IsEnabled);
        Assert.EndsWith("/" + target.Id, snapshot.RootTask.Children[0].TaskAddress);
    }

    /// <summary>When restoring a persistent queued request, it must be consumable and the same occurrence cannot be submitted again. </summary>
    [Fact]
    public async Task Restart_RestoresDurableQueueWithCursor()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var plan = Plan(); var trigger = Trigger(clock); plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        var id = PuloniaId.NewRunId(clock.GetUtcNow()); var occurrence = clock.GetUtcNow().AddSeconds(-2);
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(plan, new PuloniaTaskBuildOptions
        { Definitions = new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry()).Definitions.ToList() });
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState
        {
            PendingRequests = [new PuloniaTaskRunRecord
            {
                RunId = id, PlanName = plan.Name, Message = "已排队", Status = PuloniaTaskRunStatus.Queued,
                SnapshotJson = PuloniaTaskJson.Write(snapshot), SubmittedAt = clock.GetUtcNow(),
                Request = new PuloniaTaskRequest { PlanId = plan.Id, Source = "schedule", TriggerId = trigger.Id,
                    TriggerActivatedAtUtc = trigger.ActivatedAtUtc, OccurrenceUtc = occurrence, DeadlineUtc = occurrence.AddHours(6) }
            }],
            TriggerStates = [new PuloniaTaskTriggerState { PlanId = plan.Id, TriggerId = trigger.Id,
                TriggerActivatedAtUtc = trigger.ActivatedAtUtc, LastOccurrenceUtc = occurrence }]
        });
        await using var service = Service(store, clock);
        await service.CheckTriggersAsync([plan]);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        Assert.Single(await service.ListRunsAsync());
    }

    /// <summary>Bounded by the same scheduled busy policy; multiple omissions are only allowed to retain one queue candidate. </summary>
    [Theory]
    [InlineData(PuloniaTaskBusyPolicy.Skip, 1)]
    [InlineData(PuloniaTaskBusyPolicy.QueueOnce, 2)]
    public async Task BusyPolicy_DoesNotAccumulateUnboundedQueue(PuloniaTaskBusyPolicy policy, int expected)
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new PuloniaCSharpTaskRegistry();
        registry.Register("test.block", async (_, _, ct) => { entered.TrySetResult(); await release.Task.WaitAsync(ct); return PuloniaTaskOutcome.Success("退出"); });
        var plan = Plan("test.block"); var trigger = Trigger(clock);
        trigger.BusyPolicy = policy;
        trigger.Cron = "* * * * *";
        plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock, registry);
        await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        for (var i = 0; i < 3; i++) { await service.CheckTriggersAsync([plan]); clock.Advance(TimeSpan.FromMinutes(1)); }
        Assert.Equal(expected, (await service.ListRunsAsync()).Count);
        release.SetResult();
    }

    /// <summary>Stop the current request and only request cancellation. The new task must wait until the old executor is finally cleaned up before it can start. </summary>
    [Fact]
    public async Task StopCurrent_WaitsForExecutorCleanup()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = false; var registry = new PuloniaCSharpTaskRegistry();
        registry.Register("test.block", async (_, _, ct) =>
        {
            entered.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return PuloniaTaskOutcome.Success("不会到达"); }
            finally { await Task.Delay(50); cleaned = true; }
        });
        registry.Register("test.after", (_, _, _) => { Assert.True(cleaned); return Task.FromResult(PuloniaTaskOutcome.Success("已清理")); });
        var blocker = await store.SavePlanAsync(Plan("test.block"));
        var plan = Plan("test.after"); var trigger = Trigger(clock); trigger.BusyPolicy = PuloniaTaskBusyPolicy.StopCurrent;
        plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock, registry);
        var old = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = blocker.Id });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15)); await service.CheckTriggersAsync([plan]);
        var next = (await service.ListRunsAsync()).Single(item => item.PlanId == plan.Id).RunId;
        Assert.Equal(PuloniaTaskRunStatus.Cancelled, (await service.WaitForCompletionAsync(old).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await service.WaitForCompletionAsync(next).WaitAsync(TimeSpan.FromSeconds(15))).Status);
    }

    /// <summary>Global hotkey automatic double-clicking is combined by anti-shake and same-scheduled busy strategies, and does not rely on real hotkey registration. </summary>
    [Fact]
    public async Task Hotkey_RepeatedEventDoesNotDuplicate()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock(); var plan = Plan(); var trigger = Trigger(clock);
        trigger.Kind = PuloniaTaskTriggerKind.Hotkey; plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock);
        await service.FireHotkeyAsync(plan.Id, trigger.Id); await service.FireHotkeyAsync(plan.Id, trigger.Id);
        Assert.Single(await service.ListRunsAsync());
    }

    /// <summary>When offline supplementary triggering is turned off, the point will be run immediately and will not be submitted repeatedly in subsequent scans. </summary>
    [Fact]
    public async Task NoCatchUp_OnTimeOccurrenceRunsImmediately()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock();
        var plan = Plan(); var trigger = Trigger(clock); trigger.CatchUp = false;
        plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock);
        await service.CheckTriggersAsync([plan]);
        var id = Assert.Single(await service.ListRunsAsync()).RunId;
        Assert.Equal(PuloniaTaskRunStatus.Succeeded,
            (await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        clock.Advance(TimeSpan.FromMinutes(10));
        await service.CheckTriggersAsync([plan]);
        Assert.Single(await service.ListRunsAsync());
    }

    /// <summary>When supplementary triggering is turned off, events that reach the point during which there is no polling for a long time between the two rounds of checks (such as system sleep) are still skipped as missed. </summary>
    [Fact]
    public async Task NoCatchUp_OccurrenceAfterPollingGapIsSkipped()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock(); clock.Advance(TimeSpan.FromSeconds(48));
        var plan = Plan(); var trigger = Trigger(clock); trigger.CatchUp = false; trigger.Cron = "1 4 * * *";
        plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock);
        await service.CheckTriggersAsync([plan]);
        clock.Advance(TimeSpan.FromMinutes(10));
        await service.CheckTriggersAsync([plan]);

        Assert.Empty(await service.ListRunsAsync());
        Assert.Equal(PuloniaTaskTriggerOutcome.Missed, Assert.Single(service.GetTriggerStatuses()).Outcome);
        Assert.Equal(DateTimeOffset.Parse("2026-10-04T04:01:00+08:00"),
            Assert.Single((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates).LastOccurrenceUtc);
    }

    /// <summary> Lateness judgment: on time within the tolerance; in continuous polling, arrivals after the last round of inspection are not counted as missed; those exceeding the tolerance after the first round or gap are counted as missed. </summary>
    [Theory]
    [InlineData(3, null, false)]
    [InlineData(11, null, true)]
    [InlineData(11, -10, false)]
    [InlineData(11, 0, true)]
    [InlineData(11, 5, true)]
    public void IsMissedWithoutCatchUp_UsesPreviousObservation(int lateSeconds, int? observedOffsetSeconds, bool expected)
    {
        var due = DateTimeOffset.Parse("2026-10-04T04:01:00+08:00");
        DateTimeOffset? observedSince = observedOffsetSeconds is { } offset ? due.AddSeconds(offset) : null;
        Assert.Equal(expected, PuloniaTaskService.IsMissedWithoutCatchUp(due, due.AddSeconds(lateSeconds), observedSince));
    }

    /// <summary>Hotkey debounce uses monotonic timing: pressing again after the clock is set back will still submit, and the hotkey does not write the scheduling cursor. </summary>
    [Fact]
    public async Task Hotkey_ClockRollbackDoesNotSwallowPress()
    {
        using var store = new PuloniaTaskStore(_directory);
        var clock = new TestClock(); var plan = Plan(); var trigger = Trigger(clock);
        trigger.Kind = PuloniaTaskTriggerKind.Hotkey; plan.Triggers.Add(trigger); plan = await store.SavePlanAsync(plan);
        await using var service = Service(store, clock);
        await service.FireHotkeyAsync(plan.Id, trigger.Id);
        var first = Assert.Single(await service.ListRunsAsync()).RunId;
        await service.WaitForCompletionAsync(first).WaitAsync(TimeSpan.FromSeconds(15));

        clock.Advance(TimeSpan.FromMinutes(-20));
        await Task.Delay(TimeSpan.FromMilliseconds(1100));
        await service.FireHotkeyAsync(plan.Id, trigger.Id);

        Assert.Equal(2, (await service.ListRunsAsync()).Count);
        Assert.Empty((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates);
    }

    /// <summary>Only clean up the exclusive temporary directory generated and verified by this test. </summary>
    public void Dispose()
    {
        var path = Path.GetFullPath(_directory);
        if (!path.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(path).StartsWith("bgi-", StringComparison.Ordinal))
            throw new InvalidOperationException("测试清理目标越界。");
        if (Directory.Exists(path)) Directory.Delete(path, true);
    }

    /// <summary>Build a runnable plan that does not rely on games. </summary>
    private static PuloniaTaskPlan Plan(string operation = "sample.sum") => new()
    { Name = "触发测试", RootTask = new PuloniaTask { Name = "根", Children = [new PuloniaTask
        { Name = "计算", TaskType = "csharp", Parameters = new JObject { ["operation"] = operation, ["values"] = new JArray(1, 2) } }] } };

    /// <summary>Create an enabled schedule that covers the current time of occurrence. </summary>
    private static PuloniaTaskTrigger Trigger(TestClock clock) => new()
    { Enabled = true, ActivatedAtUtc = clock.GetUtcNow().AddHours(-1) };

    /// <summary>Build a scheduling service using only controlled C# executors. </summary>
    private static PuloniaTaskService Service(PuloniaTaskStore store, TestClock clock,
        PuloniaCSharpTaskRegistry? registry = null) => new(store, new PuloniaTaskBuilder(store),
        [new PuloniaCSharpTaskExecutor(registry ?? new PuloniaCSharpTaskRegistry())],
        new PuloniaGameTaskCoordinator(null!), new TaskStopService(NullLogger<TaskStopService>.Instance), clock);

    /// <summary>The UTC test clock can be rolled back, the timer still uses real bounded wait. </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>Test timestamp, atomic read and write. </summary>
        private long _ticks = DateTimeOffset.Parse("2026-10-04T04:00:02+08:00").UtcTicks;
        /// <summary>Read the current test time. </summary>
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        /// <summary>Advance or roll back the test time. </summary>
        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
    }

}
