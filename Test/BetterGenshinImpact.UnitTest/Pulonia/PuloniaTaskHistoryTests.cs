using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.ClearScript.V8;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// History persistence, type-specific display and selection regression without launching WPF apps, games or screenshotters.
/// </summary>
public sealed class PuloniaTaskHistoryTests : IDisposable
{
    /// <summary>
    /// Temporary directory exclusive to each test, does not use the program's real User/Pulonia.
    /// </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    // The archive and restart regression of this completed route is covered by PuloniaRouteCooldownTests as a file-level CD.

    /// <summary>
    /// After reopening the storage, the type-specific return values, multi-line Chinese logs, and structured evidence are still intact.
    /// </summary>
    [Fact]
    public async Task LocalArchive_KeepsResultDataAndEvidence()
    {
        var record = CreateRecord();
        record.NodeResults.Add(new PuloniaTaskNodeResult("history-test/shell", "Shell 日志", "shell", 1,
            PuloniaTaskNodeStatus.Succeeded, "进程结束", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            new JObject { ["exit_code"] = 0, ["standard_output"] = "中文日志\n下一行", ["standard_output_truncated"] = true },
            PuloniaTaskOutcomeKind.ExecutedUnverified,
            [new PuloniaTaskEvidence { Source = "history-test", Data = new JObject { ["proof"] = 42 } }]));
        using (var store = new PuloniaTaskStore(_directory))
            await store.ArchiveRunAsync(record);
        using var reopened = new PuloniaTaskStore(_directory);
        var restored = Assert.Single(await reopened.ListHistoryAsync());
        var node = Assert.Single(restored.NodeResults);
        Assert.Equal("中文日志\n下一行", node.Data.Value<string>("standard_output"));
        Assert.True(node.Data.Value<bool>("standard_output_truncated"));
        Assert.Equal(PuloniaTaskOutcomeKind.ExecutedUnverified, node.OutcomeKind);
        Assert.Equal(42, Assert.Single(node.Evidence).Data.Value<int>("proof"));
    }

    /// <summary>
    /// "Routes completed this time" that are corrupted or do not belong to this run may not bypass run history identity verification.
    /// </summary>
    [Fact]
    public void History_RejectsInvalidRouteCompletion()
    {
        var record = CreateRecord();
        record.RouteCompletions.Add(new PuloniaRouteCompletion { Attempt = 0, TaskAddress = "wrong" });
        Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskJson.ReadRunRecord(PuloniaTaskJson.WriteRunRecord(record)));
        // Fields are complete but run ID is not this run
        record.RouteCompletions[0] = new PuloniaRouteCompletion
        {
            Route = "local:c:/a.json", CompletedAt = DateTimeOffset.UtcNow, RunId = PuloniaId.NewRunId(DateTimeOffset.Now.AddDays(-1)),
            TaskAddress = "history-test/a", Attempt = 1, Instance = PuloniaInstanceKey.Primary,
            Rule = new PuloniaRouteCompletionRule { Mode = PuloniaRouteRefreshMode.Disabled }
        };
        Assert.Throws<PuloniaTaskValidationException>(() => PuloniaTaskJson.ReadRunRecord(PuloniaTaskJson.WriteRunRecord(record)));
    }

    /// <summary>
    /// Stopping the running environment should interrupt the game and wait. It will remain stopped until the cleanup is completed. Afterwards, refresh and restart will show the stopped (cancelled) local history.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RuntimeStop_FinishesAndArchivesAfterExecutorCleanup(bool usesCancellationToken)
    {
        using var store = new PuloniaTaskStore(_directory);
        var stopService = new TaskStopService(NullLogger<TaskStopService>.Instance);
        var registry = new PuloniaCSharpTaskRegistry();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtimeAvailable = 1;
        var cleaned = false;
        registry.Register("test.runtime_wait", async (_, _, ct) =>
        {
            try
            {
                // Reuse the production wait boundary and replace the window survival query; do not load the application log host of TaskControl.
                var wait = new GameTaskWait(() =>
                {
                    entered.TrySetResult();
                    return Volatile.Read(ref runtimeAvailable) == 1;
                }, usesCancellationToken ? ct : CancellationToken.None);
                await Task.Run(() => wait.Sleep(60000));
                return PuloniaTaskOutcome.Success("不应完成整段等待");
            }
            finally
            {
                cleanupEntered.TrySetResult();
                await allowCleanup.Task;
                cleaned = true;
            }
        });
        registry.Register("test.after_cleanup", (_, _, _) =>
        {
            Assert.True(cleaned);
            return Task.FromResult(PuloniaTaskOutcome.Success("旧执行器已释放资源"));
        });
        var plan = await store.SavePlanAsync(CreatePlan("停止游戏运行环境", "test.runtime_wait"));
        var nextPlan = await store.SavePlanAsync(CreatePlan("清理后运行", "test.after_cleanup"));
        string requestId;
        await using (var service = CreateService(store, registry, stopService))
        {
            try
            {
                requestId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                var model = new PuloniaTaskHistoryViewModel(service, store);
                await model.RefreshAsync(requestId);
                Assert.Equal("运行中", model.SelectedRun!.StatusText);

                // The order of shutting down the running environment is the same: broadcasting is stopped first, and then the original environment is made unavailable.
                stopService.StopAll(TaskStopReason.RuntimeStopped);
                Volatile.Write(ref runtimeAvailable, 0);
                await cleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                var stopping = await service.GetRunAsync(requestId);
                Assert.Equal(PuloniaTaskRunStatus.Cancelling, stopping.Status);
                Assert.Contains("运行环境已停止", stopping.Message);
                Assert.False(stopping.IsHistorical);
                Assert.False(service.WaitForCompletionAsync(requestId).IsCompleted);
                await model.RefreshAsync(requestId);
                Assert.Equal("停止中", model.SelectedRun!.StatusText);

                var nextId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = nextPlan.Id });
                Assert.Equal(PuloniaTaskRunStatus.Queued, (await service.GetRunAsync(nextId)).Status);
                allowCleanup.TrySetResult();
                var finished = await service.WaitForCompletionAsync(requestId).WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(PuloniaTaskRunStatus.Cancelled, finished.Status);
                Assert.True(finished.IsHistorical);
                Assert.NotNull(finished.FinishedAt);
                Assert.Null(finished.CurrentTaskAddress);
                Assert.Equal(PuloniaTaskNodeStatus.Cancelled, Assert.Single(finished.NodeResults).Status);
                Assert.Equal(PuloniaTaskRunStatus.Succeeded,
                    (await service.WaitForCompletionAsync(nextId).WaitAsync(TimeSpan.FromSeconds(15))).Status);
                var savedState = (await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State;
                Assert.Null(savedState.ActiveRun);
                Assert.Empty(savedState.PendingRequests);
                Assert.Empty(savedState.PendingArchives);

                await model.RefreshAsync();
                Assert.Equal(requestId, model.SelectedRun!.RunId);
                Assert.Equal("已停止", model.SelectedRun.StatusText);
                Assert.True(model.SelectedRun.IsHistorical);
                Assert.False(model.SelectedRun.CanCancel);
                Assert.Equal(PuloniaTaskRunStatus.Cancelled,
                    (await store.ListHistoryAsync()).Single(item => item.RunId == requestId).Status);
            }
            finally
            {
                // Assertion failure also releases the controlled cleanup gate to prevent the test service shutdown from being blocked by its own double.
                Volatile.Write(ref runtimeAvailable, 0);
                allowCleanup.TrySetResult();
            }
        }

        await using var restarted = CreateService(store);
        var restored = await restarted.GetRunAsync(requestId);
        Assert.Equal(PuloniaTaskRunStatus.Cancelled, restored.Status);
        Assert.True(restored.IsHistorical);
        Assert.Equal("已停止", new PuloniaTaskRunItemViewModel(restored).StatusText);
    }

    /// <summary>
    /// After the shortcut key stops the waiting route in JS, the real V8 interrupt must also complete the unarchiving, and cannot leave the stop or start the next node in advance.
    /// </summary>
    [Fact]
    public async Task HotkeyStop_JavaScriptRouteFinishesAndPersistsStoppedHistory()
    {
        using var store = new PuloniaTaskStore(_directory);
        var stopService = new TaskStopService(NullLogger<TaskStopService>.Instance);
        var registry = new PuloniaCSharpTaskRegistry();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = false;
        registry.Register("test.js_route", async (_, _, ct) =>
        {
            // Use the real script lifecycle, only changing the game route to a controllable host; no application loading, screenshots or input backends.
            await ScriptExecution.ExecuteAsync(token =>
            {
                var engine = new V8ScriptEngine(V8ScriptEngineFlags.EnableTaskPromiseConversion);
                engine.AddHostObject("route", new Func<Task>(async () =>
                {
                    using var operation = ScriptHostOperations.Enter();
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        cleanupEntered.TrySetResult();
                        await allowCleanup.Task.ConfigureAwait(false);
                        cleaned = true;
                    }
                }));
                return engine;
            }, engine => engine.Evaluate("(async () => { try { await route(); } catch (error) {} })()"), ct);
            return PuloniaTaskOutcome.Success("不应在停止后返回成功");
        });
        registry.Register("test.js_after", (_, _, _) =>
        {
            Assert.True(cleaned);
            return Task.FromResult(PuloniaTaskOutcome.Success("JS 路线已收尾"));
        });
        var plan = await store.SavePlanAsync(CreatePlan("快捷键停止 JS 路线", "test.js_route"));
        var nextPlan = await store.SavePlanAsync(CreatePlan("JS 清理后运行", "test.js_after"));
        string requestId;
        await using (var service = CreateService(store, registry, stopService))
        {
            try
            {
                requestId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                // Hotkey entries also broadcast UserRequested without creating another set of stopped or running states.
                stopService.StopAll(TaskStopReason.UserRequested);
                await cleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(PuloniaTaskRunStatus.Cancelling, (await service.GetRunAsync(requestId)).Status);
                var nextId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = nextPlan.Id });
                Assert.Equal(PuloniaTaskRunStatus.Queued, (await service.GetRunAsync(nextId)).Status);
                allowCleanup.TrySetResult();

                var finished = await service.WaitForCompletionAsync(requestId).WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(PuloniaTaskRunStatus.Cancelled, finished.Status);
                Assert.True(finished.IsHistorical);
                Assert.NotNull(finished.FinishedAt);
                Assert.Equal(PuloniaTaskNodeStatus.Cancelled, Assert.Single(finished.NodeResults).Status);
                Assert.Equal(PuloniaTaskRunStatus.Succeeded,
                    (await service.WaitForCompletionAsync(nextId).WaitAsync(TimeSpan.FromSeconds(15))).Status);
                var model = new PuloniaTaskHistoryViewModel(service, store);
                await model.RefreshAsync(requestId);
                Assert.Equal("已停止", model.SelectedRun!.StatusText);
                Assert.False(model.SelectedRun.CanCancel);
                Assert.Equal(PuloniaTaskRunStatus.Cancelled,
                    (await store.ListHistoryAsync()).Single(item => item.RunId == requestId).Status);
            }
            finally
            {
                allowCleanup.TrySetResult();
            }
        }
        await using var restarted = CreateService(store);
        var restored = await restarted.GetRunAsync(requestId);
        Assert.True(restored.IsHistorical);
        Assert.Equal("已停止", new PuloniaTaskRunItemViewModel(restored).StatusText);
    }

    /// <summary>
    /// Elapsed times less than two hours cannot be shown as two hours due to rounding.
    /// </summary>
    [Fact]
    public void Duration_DoesNotRoundHoursUp()
    {
        var start = DateTimeOffset.UtcNow;
        Assert.Equal("1 小时 40 分", PuloniaTaskHistoryText.Duration(start, start.AddMinutes(100)));
    }

    /// <summary>
    /// Create a pure C# service that is never used by the game coordinator's runtime and does not start a game session.
    /// </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store,
        PuloniaCSharpTaskRegistry? registry = null, TaskStopService? stopService = null) => new(store,
        new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(registry ?? new PuloniaCSharpTaskRegistry())],
        new PuloniaGameTaskCoordinator(null!), stopService ?? new TaskStopService(NullLogger<TaskStopService>.Instance));

    /// <summary>
    /// Establish a controlled computing plan.
    /// </summary>
    private static PuloniaTaskPlan CreatePlan(string name, string operation) => new()
    {
        Name = name,
        RootTask = new PuloniaTask
        {
            Name = "根分组", Children =
            [new PuloniaTask
            {
                Name = "测试节点", TaskType = "csharp",
                Parameters = new JObject { ["operation"] = operation, ["values"] = new JArray(1, 2, 3) }
            }]
        }
    };

    /// <summary>
    /// Create a historical sample with all necessary fields for serialization.
    /// </summary>
    private static PuloniaTaskRunRecord CreateRecord() => new()
    {
        RunId = PuloniaId.NewRunId(DateTimeOffset.Now), Request = new PuloniaTaskRequest { PlanId = "history-test" },
        PlanName = "历史样本", SnapshotJson = "{}", Status = PuloniaTaskRunStatus.Succeeded,
        Message = "测试结束", SubmittedAt = DateTimeOffset.UtcNow
    };

    /// <summary>
    /// Only cleans the only temporary directory generated by this test and does not touch the real program data.
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
