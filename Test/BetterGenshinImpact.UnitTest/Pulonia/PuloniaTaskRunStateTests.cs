using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Robustness returns for running state storage, history and scheduled reads: bad files are only skipped, backups are retained by load flag (per instance), old field compatibility, server time zone origin;
/// The running status is stored by instance, each instance has an independent queue, the running ID is duplicated and shared history is checked, and write locks are retried in a short time. Does not launch apps or games.
/// </summary>
public sealed class PuloniaTaskRunStateTests : IDisposable
{
    /// <summary>The temporary directory is exclusive to this test and does not touch the real User/Pulonia of the program. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>A damaged history file does not affect startup and other history viewing; bad files remain intact and are notified through recovery prompts. </summary>
    [Fact]
    public async Task CorruptHistoryFile_IsSkippedWithoutBlockingStartup()
    {
        using var store = new PuloniaTaskStore(_directory);
        var plan = await store.SavePlanAsync(CreatePlan());
        PuloniaTaskRunView good;
        string badId;
        await using (var service = CreateService(store))
        {
            good = await RunAsync(service, plan);
            badId = (await RunAsync(service, plan)).RunId;
        }
        var badPath = Path.Combine(_directory, "history", plan.Id, badId + ".json");
        await File.WriteAllTextAsync(badPath, "{ 损坏");

        await using var restarted = CreateService(store);

        var listed = Assert.Single(await restarted.ListRunsAsync());
        Assert.Equal(good.RunId, listed.RunId);
        Assert.True(listed.IsHistorical);
        // The resident history does not contain the snapshot body and is loaded from the history file when it is first read.
        Assert.Equal(good.SnapshotJson, listed.SnapshotJson);
        Assert.Contains("无法读取", restarted.RecoveryNotice);
        Assert.Contains(badId, restarted.RecoveryNotice);
        Assert.Equal("{ 损坏", await File.ReadAllTextAsync(badPath));
        var history = await store.ListHistoryWithFailuresAsync();
        Assert.Equal(good.RunId, Assert.Single(history.Items).RunId);
        Assert.Equal(badId, Assert.Single(history.Failures).Id);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => restarted.GetRunAsync(badId));
        // The remaining functions are as usual: the complete history can be read on demand for continued runs, and new runs can also be submitted.
        var resumed = await restarted.WaitForCompletionAsync(await restarted.ResumeAsync(good.RunId)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, resumed.Status);
        Assert.Equal(good.RunId, resumed.ResumedFromRunId);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await RunAsync(restarted, plan)).Status);
    }

    /// <summary>A bad plan only skips itself, and the list still returns other plans, and gives a failure message for the interface to prompt; the file is not deleted. </summary>
    [Fact]
    public async Task CorruptPlanFile_IsSkippedAndReported()
    {
        using var store = new PuloniaTaskStore(_directory);
        var good = await store.SavePlanAsync(CreatePlan("正常计划"));
        var bad = await store.SavePlanAsync(CreatePlan("损坏计划"));
        var badPath = Path.Combine(_directory, "plans", bad.Id + ".json");
        await File.WriteAllTextAsync(badPath, "not json");

        Assert.Equal(good.Id, Assert.Single(await store.ListPlansAsync()).Id);
        var listed = await store.ListPlansWithFailuresAsync();
        Assert.Equal(good.Id, Assert.Single(listed.Items).Id);
        var failure = Assert.Single(listed.Failures);
        Assert.Equal(bad.Id, failure.Id);
        Assert.Equal(badPath, failure.Path);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        Assert.True(File.Exists(badPath));
    }

    /// <summary>The plan that fails to read cannot determine whether the trigger is still there, and the schedule check retains its cursor; it no longer reports a read failure before being eliminated as an orphan. </summary>
    [Fact]
    public async Task CheckTriggers_KeepsCursorsOfUnreadablePlans()
    {
        using var store = new PuloniaTaskStore(_directory);
        var plan = CreatePlan();
        var trigger = new PuloniaTaskTrigger { Enabled = true, ActivatedAtUtc = DateTimeOffset.UtcNow.AddDays(-2) };
        plan.Triggers.Add(trigger);
        plan = await store.SavePlanAsync(plan);
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState
        {
            TriggerStates = [new PuloniaTaskTriggerState { PlanId = plan.Id, TriggerId = trigger.Id,
                TriggerActivatedAtUtc = trigger.ActivatedAtUtc, LastOccurrenceUtc = DateTimeOffset.UtcNow.AddDays(-1) }]
        });
        await using var service = CreateService(store);

        await service.CheckTriggersAsync([], [plan.Id]);
        Assert.Equal(trigger.Id, Assert.Single((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates).TriggerId);

        await service.CheckTriggersAsync([]);
        Assert.Empty((await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.TriggerStates);
    }

    /// <summary>Restore from backup when the official status file is damaged, start writing back the official file but do not move the damaged file to backup; there is no need to read back the old file for judgment. </summary>
    [Fact]
    public async Task CorruptPrimaryState_KeepsValidBackup()
    {
        Directory.CreateDirectory(_directory);
        // The running status of the master instance is in the instance directory
        var statePath = Path.Combine(_directory, "instances", "primary", "state.json");
        using (var writer = new PuloniaTaskStore(_directory))
        {
            // After saving twice, the content of the first time becomes a backup
            await writer.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState { Sequence = 7 });
            await writer.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState { Sequence = 8 });
        }
        var backup = await File.ReadAllTextAsync(statePath + ".bak");
        await File.WriteAllTextAsync(statePath, "{ 损坏");

        using var store = new PuloniaTaskStore(_directory);
        await using (var service = CreateService(store))
        {
            Assert.Empty(await service.ListRunsAsync());
            Assert.Contains("备份", service.RecoveryNotice);
            Assert.Equal(backup, await File.ReadAllTextAsync(statePath + ".bak"));
            var primary = PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(statePath));
            Assert.True(primary.Sequence > 7);
        }

        // After the official file is restored and valid, save it and click "Previous version as backup" to replace it.
        var current = await File.ReadAllTextAsync(statePath);
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, PuloniaTaskJson.ReadState(current));
        Assert.Equal(current, await File.ReadAllTextAsync(statePath + ".bak"));
    }

    /// <summary>The running status is stored by instance: only the state.json in the current instance directory is written, the previous version is kept as .bak in the same directory, and the root directory is no longer written. </summary>
    [Fact]
    public async Task State_IsStoredInInstanceDirectory()
    {
        using var store = new PuloniaTaskStore(_directory);
        await store.SaveStateAsync(PuloniaInstanceKey.ChildSession, new PuloniaTaskState { Sequence = 1 });
        await store.SaveStateAsync(PuloniaInstanceKey.ChildSession, new PuloniaTaskState { Sequence = 2 });

        var path = Path.Combine(_directory, "instances", "child_session", "state.json");
        Assert.Equal(path, store.GetStatePath(PuloniaInstanceKey.ChildSession));
        Assert.Equal(2, PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(path)).Sequence);
        Assert.Equal(1, PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(path + ".bak")).Sequence);
        Assert.False(File.Exists(Path.Combine(_directory, "state.json")));
        Assert.False(File.Exists(store.GetStatePath(PuloniaInstanceKey.Primary)));
        Assert.Equal(2, (await store.LoadStateAsync(PuloniaInstanceKey.ChildSession)).State.Sequence);
        // Empty status is read when other instances do not have a status file.
        Assert.Equal(0, (await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State.Sequence);
    }

    /// <summary>The backup retention flag is distinguished by the status file of the instance: after the main instance is restored from backup, the saves of other instances are still replaced by "previous version as backup". </summary>
    [Fact]
    public async Task BackupPreservation_IsTrackedPerInstance()
    {
        using var store = new PuloniaTaskStore(_directory);
        const string child = "webview:小号a";
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState { Sequence = 1 });
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState { Sequence = 2 });
        await store.SaveStateAsync(child, new PuloniaTaskState { Sequence = 10 });
        await store.SaveStateAsync(child, new PuloniaTaskState { Sequence = 11 });
        var primaryPath = store.GetStatePath(PuloniaInstanceKey.Primary);
        var childPath = store.GetStatePath(child);
        await File.WriteAllTextAsync(primaryPath, "{ 损坏");

        // 1. The official file of the main instance is damaged: restore from backup, and remember to keep this backup for the next time it is saved.
        var recovered = await store.LoadStateAsync(PuloniaInstanceKey.Primary);
        Assert.True(recovered.RecoveredFromBackup);
        Assert.Equal(1, recovered.State.Sequence);
        // 2. Other instances rotate the previous version as backup as usual.
        await store.SaveStateAsync(child, new PuloniaTaskState { Sequence = 12 });
        Assert.Equal(11, PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(childPath + ".bak")).Sequence);
        // 3. The next save of the main instance will not move the damaged files to backup
        await store.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState { Sequence = 3 });
        Assert.Equal(1, PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(primaryPath + ".bak")).Sequence);
        Assert.Equal(3, PuloniaTaskJson.ReadState(await File.ReadAllTextAsync(primaryPath)).Sequence);
    }

    /// <summary>
    /// The coordinators of the two instances each read and write their own running status and consumption queues: when the operation of one instance has not ended, the other instance will execute as usual.
    /// Cursors and active runs of one instance do not appear in the state of another instance and cannot be canceled from another instance; the history directory is shared.
    /// </summary>
    [Fact]
    public async Task TwoInstances_UseSeparateStateAndQueues()
    {
        // Each instance has its own storage object in its own process. Here, create one pointing to the same directory.
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var childStore = new PuloniaTaskStore(_directory);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primaryRegistry = new PuloniaCSharpTaskRegistry();
        primaryRegistry.Register("test.wait", async (_, _, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return PuloniaTaskOutcome.Success("主实例完成");
        });
        var waitPlan = await primaryStore.SavePlanAsync(CreateOperationPlan("test.wait"));
        var sumPlan = await primaryStore.SavePlanAsync(CreatePlan());
        // The main instance already has a timed cursor, which should not appear in the status of the sub-instance.
        await primaryStore.SaveStateAsync(PuloniaInstanceKey.Primary, new PuloniaTaskState
        {
            TriggerStates = [new PuloniaTaskTriggerState { PlanId = waitPlan.Id, TriggerId = PuloniaId.NewTriggerId(),
                TriggerActivatedAtUtc = DateTimeOffset.UtcNow.AddDays(-1), LastOccurrenceUtc = DateTimeOffset.UtcNow.AddHours(-1) }]
        });
        await using var primary = CreateService(primaryStore, primaryRegistry, PuloniaInstanceKey.Primary);
        await using var child = CreateService(childStore, new PuloniaCSharpTaskRegistry(), PuloniaInstanceKey.ChildSession);

        // 1. The running of the main instance enters execution and remains unfinished
        var primaryId = await primary.EnqueueAsync(new PuloniaTaskRequest { PlanId = waitPlan.Id });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        // 2. The operation of the sub-instance is not queued in the queue of the main instance and is completed as usual.
        var childRun = await child.WaitForCompletionAsync(await child.EnqueueAsync(new PuloniaTaskRequest { PlanId = sumPlan.Id }))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, childRun.Status);
        Assert.Equal(PuloniaTaskRunStatus.Running, (await primary.GetRunAsync(primaryId)).Status);
        // 3. The respective status files do not contain each other’s content; canceling is only for the operation of this instance.
        var childState = (await childStore.LoadStateAsync(PuloniaInstanceKey.ChildSession)).State;
        Assert.Null(childState.ActiveRun);
        Assert.Empty(childState.TriggerStates);
        var primaryState = (await primaryStore.LoadStateAsync(PuloniaInstanceKey.Primary)).State;
        Assert.Equal(primaryId, primaryState.ActiveRun!.RunId);
        Assert.Single(primaryState.TriggerStates);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => child.CancelAsync(primaryId));

        // 4. After the main instance ends, both runs are written to the shared history directory.
        release.SetResult();
        Assert.Equal(PuloniaTaskRunStatus.Succeeded,
            (await primary.WaitForCompletionAsync(primaryId).WaitAsync(TimeSpan.FromSeconds(20))).Status);
        Assert.Equal(new[] { primaryId, childRun.RunId }.Order(),
            (await primaryStore.ListHistoryAsync()).Select(item => item.RunId).Order());
    }

    /// <summary>Check the shared history directory when generating a running ID: when other instances have written history files with the same name, change the ID so that it does not conflict with it. </summary>
    [Fact]
    public async Task RunId_SkipsIdAlreadyInSharedHistory()
    {
        using var store = new PuloniaTaskStore(_directory);
        var plan = await store.SavePlanAsync(CreatePlan());
        var now = DateTimeOffset.Now;
        var taken = PuloniaId.NewRunId(now);
        var fresh = PuloniaId.NewRunId(now);
        while (fresh == taken)
            fresh = PuloniaId.NewRunId(now);
        var candidates = new Queue<string>([taken, fresh]);
        await using var service = new PuloniaTaskService(store, new PuloniaTaskBuilder(store),
            [new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance)) { RunIdGenerator = _ => candidates.Dequeue() };
        // The history written by "other instances" after the service is started is not in the memory and can only be discovered from the history directory.
        Assert.Empty(await service.ListRunsAsync());
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(plan, new PuloniaTaskBuildOptions
            { Definitions = new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry()).Definitions.ToList() });
        await store.ArchiveRunAsync(new PuloniaTaskRunRecord
        {
            RunId = taken, PlanName = plan.Name, SnapshotJson = snapshot.ToJson(), Status = PuloniaTaskRunStatus.Succeeded,
            Message = "其他实例的运行", SubmittedAt = now, FinishedAt = now, Request = new PuloniaTaskRequest { PlanId = plan.Id }
        });
        Assert.True(store.HistoryExists(plan.Id, taken));

        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });

        Assert.Equal(fresh, id);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(20))).Status);
        Assert.Equal("其他实例的运行", (await store.LoadHistoryRecordAsync(plan.Id, taken))!.Message);
    }

    /// <summary>When the write lock is briefly occupied by other instances, writing is retried at intervals instead of failing immediately; writing succeeds after the occupation is released. </summary>
    [Fact]
    public async Task WriterLock_BrieflyHeldElsewhere_IsAcquiredAfterRelease()
    {
        using var store = new PuloniaTaskStore(_directory);
        Directory.CreateDirectory(_directory);
        var lockPath = Path.Combine(_directory, ".writer.lock");
        Task<PuloniaTaskPlan> saving;
        Task<FileStream> acquiring;
        // Simulate another instance holding a write lock
        using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            saving = store.SavePlanAsync(CreatePlan());
            await Task.Delay(300);
            Assert.False(saving.IsCompleted);
        }
        Assert.Equal(1, (await saving.WaitAsync(TimeSpan.FromSeconds(10))).Revision);

        using (new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            acquiring = store.AcquireWriterLockAsync();
            await Task.Delay(200);
            Assert.False(acquiring.IsCompleted);
        }
        await using var acquired = await acquiring.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(acquired.CanWrite);
    }

    /// <summary>The time zone of the newly run server is uniformly filled in by the configuration when joining the queue, and the value of the caller is overwritten; the value of the original request is used for continued runs. </summary>
    [Fact]
    public async Task ServerUtcOffset_ComesFromServerTimeAndResumeKeepsOriginal()
    {
        using var store = new PuloniaTaskStore(_directory);
        var plan = await store.SavePlanAsync(CreatePlan());
        // The original run in history is fixed at UTC-5, and there are unfinished nodes that can be continued.
        var snapshot = await new PuloniaTaskBuilder(store).BuildAsync(plan, new PuloniaTaskBuildOptions
            { Definitions = new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry()).Definitions.ToList() });
        var now = DateTimeOffset.UtcNow;
        var original = new PuloniaTaskRunRecord
        {
            RunId = PuloniaId.NewRunId(now.AddMinutes(-5)), PlanName = plan.Name, SnapshotJson = snapshot.ToJson(),
            Status = PuloniaTaskRunStatus.Failed, Message = "失败", SubmittedAt = now.AddMinutes(-5), FinishedAt = now.AddMinutes(-4),
            Request = new PuloniaTaskRequest { PlanId = plan.Id, ServerUtcOffsetMinutes = -300 }
        };
        await store.ArchiveRunAsync(original);
        await using var service = CreateService(store);

        var fresh = await service.WaitForCompletionAsync(await service.EnqueueAsync(
            new PuloniaTaskRequest { PlanId = plan.Id, ServerUtcOffsetMinutes = 60 })).WaitAsync(TimeSpan.FromSeconds(20));
        var resumed = await service.WaitForCompletionAsync(await service.ResumeAsync(original.RunId)).WaitAsync(TimeSpan.FromSeconds(20));

        var history = await store.ListHistoryAsync();
        Assert.Equal(PuloniaServerTime.GetUtcOffsetMinutes(), history.Single(item => item.RunId == fresh.RunId).Request.ServerUtcOffsetMinutes);
        Assert.Equal(-300, history.Single(item => item.RunId == resumed.RunId).Request.ServerUtcOffsetMinutes);
    }

    /// <summary>The game day is switched according to the server time zone at 4 am, which is used for the day and week boundaries of the route CD. </summary>
    [Theory]
    [InlineData("2026-10-12T03:59:59+08:00", 8, "2026-10-11")]
    [InlineData("2026-10-12T04:00:00+08:00", 8, "2026-10-12")]
    [InlineData("2026-10-12T08:30:00+00:00", -5, "2026-10-11")]
    [InlineData("2026-10-12T09:00:00+00:00", -5, "2026-10-12")]
    [InlineData("2026-10-12T08:30:00+00:00", 1, "2026-10-12")]
    [InlineData("2026-10-12T02:30:00+00:00", 1, "2026-10-11")]
    public void GameDate_SwitchesAtFourInServerTime(string instant, int offsetHours, string expected)
        => Assert.Equal(DateTime.Parse(expected), PuloniaServerTime.GetGameDate(DateTimeOffset.Parse(instant), TimeSpan.FromHours(offsetHours)));

    /// <summary>Create a plan that only performs a C# sum. </summary>
    private static PuloniaTaskPlan CreatePlan(string name = "运行状态测试") => new()
    {
        Name = name,
        RootTask = new PuloniaTask
        {
            Name = "根", Children = [new PuloniaTask { Name = "计算", TaskType = "csharp",
                Parameters = new JObject { ["operation"] = "sample.sum", ["values"] = new JArray(1, 2) } }]
        }
    };

    /// <summary>Create a plan with only one specified C# action node. </summary>
    private static PuloniaTaskPlan CreateOperationPlan(string operation) => new()
    {
        Name = "操作 " + operation,
        RootTask = new PuloniaTask
        {
            Name = "根", Children = [new PuloniaTask { Name = "操作", TaskType = "csharp",
                Parameters = new JObject { ["operation"] = operation } }]
        }
    };

    /// <summary>Create a pure C# service with a specified instance key, simulating the coordinator in the instance process. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, PuloniaCSharpTaskRegistry registry, string instanceKey)
        => new(store, new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(registry)], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance),
            accountService: new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(instanceKey)));

    /// <summary>Submit and wait for one run to complete to avoid infinite waiting. </summary>
    private static async Task<PuloniaTaskRunView> RunAsync(PuloniaTaskService service, PuloniaTaskPlan plan)
        => await service.WaitForCompletionAsync(await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id }))
            .WaitAsync(TimeSpan.FromSeconds(20));

    /// <summary>Create a pure C# service without starting a game session. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store) => new(store, new PuloniaTaskBuilder(store),
        [new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())], new PuloniaGameTaskCoordinator(null!),
        new TaskStopService(NullLogger<TaskStopService>.Instance));

    /// <summary>Only clean up the exclusive temporary directory for this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
