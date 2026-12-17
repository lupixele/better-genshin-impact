using System.Runtime.CompilerServices;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Cross-instance running view of execution records (Coordinated Design 6.5): Merge the running of this instance, other instances <c>instances/*/state.json</c> and shared history,
/// The same run is based on history; the state.json of this instance is not read from the disk; changes in modification tags are cached by tags; state.json that cannot be read enters the failure list.
/// It also overrides the stop permission of the execution record page (this instance, the main instance is issued, the connection is disconnected, and other instances run themselves),
/// And this instance continues to run the archived runs of other instances after this instance is started. Other instances are simulated with independent storage objects pointing to the same directory, without starting the main program or touching the game.
/// </summary>
public sealed class PuloniaRunOverviewTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not touch the real User/Pulonia of the program. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>The plan ID to which the sample run belongs; the history is written under history/&lt;Plan ID&gt;/. </summary>
    private const string PlanId = "overview-test";

    /// <summary>The instance key of the main instance (this instance). </summary>
    private const string Primary = PuloniaInstanceKey.Primary;

    /// <summary>The instance key of Yunshen instance "a". </summary>
    private static readonly string KeyA = PuloniaInstanceKey.ForWebView("a");

    /// <summary>The instance key of Yunshen instance "b". </summary>
    private static readonly string KeyB = PuloniaInstanceKey.ForWebView("b");

    /// <summary>Simulated online Yunyuan Shenzi instance "b", the main instance delivers and runs to it. </summary>
    private static readonly InstanceEndpoint ChildB = new()
    {
        InstanceType = BetterGiInstanceType.WebView, ProcessId = 3002, WindowsSessionId = 1, InstanceName = "b"
    };

    /// <summary>
    /// Merge: queued, active and to-be-archived runs in the state.json of other instances appear in the results; when the same run is in the state and history of other instances at the same time, the history shall prevail and will not be repeated;
    /// The operation of this instance is taken from the task service, and the state.json of this instance on the disk is not read.
    /// </summary>
    [Fact]
    public async Task List_MergesOtherInstanceStatesWithHistory()
    {
        using var store = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        // 1. Instance a: one queued and one running; instance b: one to be archived and has been written to the shared history (the messages in the history are different)
        var queued = Record(KeyA, PuloniaTaskRunStatus.Queued, "a 排队中");
        var active = Record(KeyA, PuloniaTaskRunStatus.Running, "a 运行中");
        await otherStore.SaveStateAsync(KeyA, new PuloniaTaskState { PendingRequests = [queued], ActiveRun = active });
        var pendingArchive = Record(KeyB, PuloniaTaskRunStatus.Succeeded, "b 待归档");
        await otherStore.SaveStateAsync(KeyB, new PuloniaTaskState { PendingArchives = [pendingArchive] });
        await otherStore.ArchiveRunAsync(Record(KeyB, PuloniaTaskRunStatus.Succeeded, "b 已归档", pendingArchive.RunId));
        // 2. The state.json of this instance on disk has a queued request; this instance only runs from the task service
        var ownOnDisk = Record(Primary, PuloniaTaskRunStatus.Queued, "磁盘上的本实例排队");
        await otherStore.SaveStateAsync(Primary, new PuloniaTaskState { PendingRequests = [ownOnDisk] });
        var service = new FakeTaskService();
        var local = Record(Primary, PuloniaTaskRunStatus.Running, "本实例运行中");
        service.Runs.Add(new PuloniaTaskRunView(local, isHistorical: false));
        var overview = new PuloniaRunOverview(service, store, Primary);

        var result = await overview.ListAsync();

        Assert.Empty(result.StateFailures);
        Assert.Equal(new[] { queued.RunId, active.RunId, pendingArchive.RunId, local.RunId }.Order(),
            result.Runs.Select(run => run.RunId).Order());
        Assert.True(result.Runs.Single(run => run.RunId == queued.RunId) is
            { Status: PuloniaTaskRunStatus.Queued, IsHistorical: false, Message: "a 排队中" });
        Assert.Equal(KeyA, result.Runs.Single(run => run.RunId == active.RunId).Instance);
        var archived = result.Runs.Single(run => run.RunId == pendingArchive.RunId);
        Assert.True(archived.IsHistorical);
        Assert.Equal("b 已归档", archived.Message);
        Assert.Equal("本实例运行中", result.Runs.Single(run => run.RunId == local.RunId).Message);
        Assert.DoesNotContain(result.Runs, run => run.RunId == ownOnDisk.RunId);
        Assert.Equal(overview.GetChangeStamp(), result.ChangeStamp);
        // 3. Runs being executed by other instances (for title bar): only the activity run of a
        var running = Assert.Single(await overview.ListOtherActiveRunsAsync());
        Assert.Equal((KeyA, active.RunId), (running.Key, running.Value.RunId));
    }

    /// <summary>
    /// Modification mark: Changes when other instances write or rewrite state.json or add a new history file; it is the same when there is no change or only the state.json of this instance is modified.
    /// The cached history is reused when the mark remains unchanged (the historical files are rewritten in place and the directory time and file number are kept, and the read result remains unchanged), and re-read after the mark changes.
    /// </summary>
    [Fact]
    public async Task ChangeStamp_TracksOtherStatesAndHistory_AndHistoryIsCachedByStamp()
    {
        using var store = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var overview = new PuloniaRunOverview(new FakeTaskService(), store, Primary);
        var empty = overview.GetChangeStamp();
        Assert.Equal(empty, (await overview.ListAsync()).ChangeStamp);
        Assert.Equal(empty, overview.GetChangeStamp());

        // 1. Other instances write state.json: change; same as when not written again
        await otherStore.SaveStateAsync(KeyA, new PuloniaTaskState { PendingRequests = [Record(KeyA, PuloniaTaskRunStatus.Queued, "排队一")] });
        var withState = overview.GetChangeStamp();
        Assert.NotEqual(empty, withState);
        Assert.Equal(withState, overview.GetChangeStamp());

        // 2. Rewrite state.json: changes
        await otherStore.SaveStateAsync(KeyA, new PuloniaTaskState
        {
            Sequence = 1,
            PendingRequests = [Record(KeyA, PuloniaTaskRunStatus.Queued, "排队一"), Record(KeyA, PuloniaTaskRunStatus.Queued, "排队二")]
        });
        var rewritten = overview.GetChangeStamp();
        Assert.NotEqual(withState, rewritten);

        // 3. This instance’s own state.json is not included in the mark
        await otherStore.SaveStateAsync(Primary, new PuloniaTaskState { PendingRequests = [Record(Primary, PuloniaTaskRunStatus.Queued, "本实例")] });
        Assert.Equal(rewritten, overview.GetChangeStamp());

        // 4. Added new history files: changes; read the results and record the same mark
        var history = Record(KeyA, PuloniaTaskRunStatus.Failed, "原消息");
        await otherStore.ArchiveRunAsync(history);
        var withHistory = overview.GetChangeStamp();
        Assert.NotEqual(rewritten, withHistory);
        var listed = await overview.ListAsync();
        Assert.Equal(withHistory, listed.ChangeStamp);
        Assert.Equal("原消息", listed.Runs.Single(run => run.RunId == history.RunId).Message);
        // Archive another copy of the same plan: changes in the number of files
        await otherStore.ArchiveRunAsync(Record(KeyA, PuloniaTaskRunStatus.Succeeded, "第二份"));
        var withSecond = overview.GetChangeStamp();
        Assert.NotEqual(withHistory, withSecond);
        Assert.Equal(2, (await overview.ListAsync()).Runs.Count(run => run.IsHistorical));

        // 5. Rewrite the historical files in place and restore the directory time (the number of files remains unchanged): the mark remains unchanged, the cache is reused, and the history is not reread.
        var historyRoot = Path.Combine(_directory, "history");
        var planDirectory = Path.Combine(historyRoot, PlanId);
        var rootTime = Directory.GetLastWriteTimeUtc(historyRoot);
        var planTime = Directory.GetLastWriteTimeUtc(planDirectory);
        await File.WriteAllTextAsync(Path.Combine(planDirectory, history.RunId + ".json"),
            PuloniaTaskJson.WriteRunRecord(Record(KeyA, PuloniaTaskRunStatus.Failed, "改写后", history.RunId)));
        Directory.SetLastWriteTimeUtc(planDirectory, planTime);
        Directory.SetLastWriteTimeUtc(historyRoot, rootTime);
        Assert.Equal(withSecond, overview.GetChangeStamp());
        Assert.Equal("原消息", (await overview.ListAsync()).Runs.Single(run => run.RunId == history.RunId).Message);

        // 6. Mark changes after the directory time changes and re-read the history
        Directory.SetLastWriteTimeUtc(planDirectory, planTime.AddMinutes(1));
        Assert.NotEqual(withSecond, overview.GetChangeStamp());
        Assert.Equal("改写后", (await overview.ListAsync()).Runs.Single(run => run.RunId == history.RunId).Message);
    }

    /// <summary>
    /// Other instances of state.json that cannot be read will enter the failure list without being thrown, and other instances will be displayed as usual; the execution record page will prompt accordingly, and the prompt will be cleared after the file is repaired.
    /// </summary>
    [Fact]
    public async Task UnreadableState_IsReportedWithoutThrowing()
    {
        using var store = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var queued = Record(KeyA, PuloniaTaskRunStatus.Queued, "a 排队中");
        await otherStore.SaveStateAsync(KeyA, new PuloniaTaskState { PendingRequests = [queued] });
        var badPath = Path.Combine(_directory, "instances", "webview-b", "state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(badPath)!);
        await File.WriteAllTextAsync(badPath, "{ 损坏");
        var service = new FakeTaskService();
        var overview = new PuloniaRunOverview(service, store, Primary);

        // 1. Bad files enter the failure list, and the running of other instances is displayed as usual; the active running query of the title bar also does not throw
        var result = await overview.ListAsync();
        Assert.Equal(queued.RunId, Assert.Single(result.Runs).RunId);
        var failure = Assert.Single(result.StateFailures);
        Assert.Equal(Path.GetFullPath(badPath), Path.GetFullPath(failure.Path));
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        Assert.Empty(await overview.ListOtherActiveRunsAsync());
        Assert.Equal("{ 损坏", await File.ReadAllTextAsync(badPath));

        // 2. The execution record page displays instructions and clears them after the file is repaired.
        var vm = new PuloniaTaskHistoryViewModel(service, store, overview);
        await vm.RefreshAsync();
        Assert.Contains("云原神 · b", vm.StatusMessage);
        Assert.Contains("无法读取", vm.StatusMessage);
        Assert.Equal(queued.RunId, Assert.Single(vm.Runs).RunId);
        await otherStore.SaveStateAsync(KeyB, new PuloniaTaskState());
        await vm.RefreshAsync();
        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.Empty((await overview.ListAsync()).StateFailures);
    }

    /// <summary>
    /// Stop permission: The activity running of this instance can be stopped; the running activities of other instances cannot be stopped and prompts to stop on the instance interface;
    /// The running that is delivered by the master instance and has a normal connection can be stopped, but cannot be stopped after the connection is disconnected; the running that has ended cannot be stopped.
    /// </summary>
    [Fact]
    public async Task StopAccess_OnlyLocalAndConnectedDispatchedRunsCanStop()
    {
        using var store = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        // 1. This instance is running; a’s own operation; the main instance’s operation sent to b; a’s completed and archived operation
        var service = new FakeTaskService();
        var local = Record(Primary, PuloniaTaskRunStatus.Running, "本实例运行中");
        service.Runs.Add(new PuloniaTaskRunView(local, isHistorical: false));
        var other = Record(KeyA, PuloniaTaskRunStatus.Running, "a 自己的运行");
        await otherStore.SaveStateAsync(KeyA, new PuloniaTaskState { ActiveRun = other });
        var dispatched = Record(KeyB, PuloniaTaskRunStatus.Running, "主实例下发到 b");
        await otherStore.SaveStateAsync(KeyB, new PuloniaTaskState { ActiveRun = dispatched });
        var finished = Record(KeyA, PuloniaTaskRunStatus.Failed, "a 已结束");
        await otherStore.ArchiveRunAsync(finished);
        var transport = new DisconnectableRunTransport();
        var dispatcher = new PuloniaRunDispatcher(() => transport);
        dispatcher.ReceiveChanged(ChildB, PuloniaRunChangedReport.FromView(new PuloniaTaskRunView(dispatched, isHistorical: false)));
        var vm = new PuloniaTaskHistoryViewModel(service, store, new PuloniaRunOverview(service, store, Primary), dispatcher);

        await vm.RefreshAsync();

        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.Equal(4, vm.Runs.Count);
        Assert.True(vm.ShowInstanceBadges);
        // 2. The activity running of this instance: can be stopped
        var localItem = vm.Runs.Single(item => item.RunId == local.RunId);
        Assert.Equal((PuloniaRunStopAccess.Local, true), (localItem.StopAccess, localItem.CanCancel));
        Assert.Equal("停止这次运行，并等待当前任务退出", localItem.StopToolTip);
        // 3. Other instances' own activities are running: the stop button is displayed but cannot be clicked, and prompts to stop on the instance interface.
        var otherItem = vm.Runs.Single(item => item.RunId == other.RunId);
        Assert.True(otherItem.IsActive);
        Assert.Equal((PuloniaRunStopAccess.OtherInstance, false), (otherItem.StopAccess, otherItem.CanCancel));
        Assert.Equal("这次运行在“云原神 · a”执行，请在该实例界面停止", otherItem.StopToolTip);
        // 4. The main instance is delivered and the connection is normal: it can be stopped.
        var dispatchedItem = vm.Runs.Single(item => item.RunId == dispatched.RunId);
        Assert.Equal((PuloniaRunStopAccess.Dispatched, true), (dispatchedItem.StopAccess, dispatchedItem.CanCancel));
        Assert.Equal("运行中", dispatchedItem.StatusText);
        // 5. Ended operation: cannot be stopped
        var finishedItem = vm.Runs.Single(item => item.RunId == finished.RunId);
        Assert.True(finishedItem.IsHistorical);
        Assert.False(finishedItem.IsActive);
        Assert.False(finishedItem.CanCancel);
        // 6. The selected item determines whether the stop command can be executed.
        vm.SelectedRun = otherItem;
        Assert.False(vm.CanCancelRun);
        Assert.False(vm.CancelRunCommand.CanExecute(null));
        vm.SelectedRun = localItem;
        Assert.True(vm.CanCancelRun);
        Assert.True(vm.CancelRunCommand.CanExecute(null));

        // 7. The connection with b is disconnected: the delivered operation cannot be stopped and the reason shall be explained.
        transport.Disconnect(ChildB);
        await vm.RefreshAsync();
        dispatchedItem = vm.Runs.Single(item => item.RunId == dispatched.RunId);
        Assert.Equal((PuloniaRunStopAccess.Disconnected, false), (dispatchedItem.StopAccess, dispatchedItem.CanCancel));
        Assert.Contains("连接已断开", dispatchedItem.StopToolTip);
        // The last status received during a disconnect may be out of date, showing "Disconnected, status unknown" and follow-on coloring
        Assert.Equal(("连接断开，状态未知", "attention"), (dispatchedItem.StatusText, dispatchedItem.StatusKind));
        Assert.True(vm.Runs.Single(item => item.RunId == local.RunId).CanCancel);
    }

    /// <summary>
    /// Continue running: Runs archived by other instances after the service of this instance is started are not in the resident history index of this instance. They can still be found in the shared history through the run ID and continue running in this instance;
    /// The successful node is skipped, and the continued execution instance is recorded as this instance.
    /// </summary>
    [Fact]
    public async Task Resume_RunArchivedByOtherInstanceAfterStartup()
    {
        // Each instance has its own storage object in its own process. Here, create one pointing to the same directory.
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var childStore = new PuloniaTaskStore(_directory);
        var plan = await primaryStore.SavePlanAsync(new PuloniaTaskPlan
        {
            Name = "跨实例续跑",
            RootTask = new PuloniaTask { Name = "根", Children = [Operation("第一步", "test.first"), Operation("第二步", "test.second")] }
        });
        // This example: records how many times each of the two nodes has been executed; sub-example: the first step is successful and the second step fails.
        var primaryFirst = 0;
        var primarySecond = 0;
        var primaryRegistry = new PuloniaCSharpTaskRegistry();
        primaryRegistry.Register("test.first", (_, _, _) =>
        {
            Interlocked.Increment(ref primaryFirst);
            return Task.FromResult(PuloniaTaskOutcome.Success("本实例第一步"));
        });
        primaryRegistry.Register("test.second", (_, _, _) =>
        {
            Interlocked.Increment(ref primarySecond);
            return Task.FromResult(PuloniaTaskOutcome.Success("本实例第二步"));
        });
        var childRegistry = new PuloniaCSharpTaskRegistry();
        childRegistry.Register("test.first", (_, _, _) => Task.FromResult(PuloniaTaskOutcome.Success("子实例第一步")));
        childRegistry.Register("test.second", (_, _, _) => Task.FromResult(PuloniaTaskOutcome.Failure("子实例第二步失败")));

        // 1. This instance service starts first and loads the resident history index (there is no history at this time)
        await using var primary = CreateService(primaryStore, primaryRegistry, Primary);
        Assert.Empty(await primary.ListRunsAsync());

        // 2. The child instance runs and is archived to the shared history after this instance is started.
        PuloniaTaskRunView failed;
        await using (var child = CreateService(childStore, childRegistry, KeyA))
            failed = await child.WaitForCompletionAsync(await child.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id }))
                .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal((PuloniaTaskRunStatus.Failed, KeyA), (failed.Status, failed.Instance));
        Assert.True(primaryStore.HistoryExists(plan.Id, failed.RunId));
        Assert.DoesNotContain(await primary.ListRunsAsync(), run => run.RunId == failed.RunId);

        // 3. Continue running this instance: only execute the unsuccessful second step, and the execution instance is this instance
        var resumed = await primary.WaitForCompletionAsync(await primary.ResumeAsync(failed.RunId)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, resumed.Status);
        Assert.Equal((Primary, failed.RunId), (resumed.Instance, resumed.ResumedFromRunId));
        Assert.Equal((0, 1), (Volatile.Read(ref primaryFirst), Volatile.Read(ref primarySecond)));
    }

    /// <summary>Only clean up the exclusive temporary directory for this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    /// <summary>
    /// Create a running record with all necessary fields for serialization; the unfinished status has no end time, and the queued status has no start time.
    /// </summary>
    /// <param name="instance">Execute instance key </param>
    /// <param name="status">Running status</param>
    /// <param name="message">Status message to distinguish different versions of the same run</param>
    /// <param name="runId">Run ID; if empty, create </param>
    private static PuloniaTaskRunRecord Record(string instance, PuloniaTaskRunStatus status, string message, string? runId = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new PuloniaTaskRunRecord
        {
            RunId = runId ?? PuloniaId.NewRunId(DateTimeOffset.Now),
            Instance = instance,
            Request = new PuloniaTaskRequest { PlanId = PlanId },
            PlanName = "跨实例样本",
            SnapshotJson = "{}",
            Status = status,
            Message = message,
            SubmittedAt = now,
            StartedAt = status == PuloniaTaskRunStatus.Queued ? null : now,
            FinishedAt = PuloniaTaskRunClassifier.IsActive(status) ? null : now
        };
    }

    /// <summary>Create a C# operation node. </summary>
    /// <param name="name">Node name</param>
    /// <param name="operation">C# operation name</param>
    private static PuloniaTask Operation(string name, string operation)
        => new() { Name = name, TaskType = "csharp", Parameters = new JObject { ["operation"] = operation } };

    /// <summary>Create a pure C# service with a specified instance key, simulating the coordinator in the instance process. </summary>
    /// <param name="store">The storage object of this instance</param>
    /// <param name="registry">C# Operation Registry</param>
    /// <param name="instanceKey">Instance Key</param>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, PuloniaCSharpTaskRegistry registry, string instanceKey)
        => new(store, new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(registry)], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance),
            accountService: new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(instanceKey)));

    /// <summary>
    /// The stand-in for the task service of this instance: only provides the given instance to run for cross-instance running view and execution record page to read; other operations should not be called in this test.
    /// </summary>
    private sealed class FakeTaskService : IPuloniaTaskService
    {
        /// <summary>The running in the memory of this instance is filled in directly by the test. </summary>
        public List<PuloniaTaskRunView> Runs { get; } = [];

        /// <inheritdoc />
        public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [];

        /// <inheritdoc />
        public string? RecoveryNotice => null;

        /// <inheritdoc />
        public event EventHandler<PuloniaTaskRunChangedEventArgs>? RunChanged { add { } remove { } }

        /// <inheritdoc />
        public Task<IReadOnlyList<PuloniaTaskRunView>> ListRunsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PuloniaTaskRunView>>(Runs.ToArray());

        /// <inheritdoc />
        public Task<string> EnqueueAsync(PuloniaTaskRequest request, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task<string> EnqueueDispatchedAsync(string planId, long planRevision, string? targetTaskId, CancellationToken ct = default)
            => throw Unexpected();

        /// <inheritdoc />
        public Task<PuloniaTaskRunView> GetRunAsync(string runId, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task<PuloniaTaskRunView> WaitForCompletionAsync(string runId, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task CancelAsync(string runId, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task RequestCancelAsync(string runId, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task<string> ResumeAsync(string runId, string? startTaskAddress = null, bool allowUncertainReplay = false,
            CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task<PuloniaTaskRunPreview> PreviewAsync(PuloniaTaskRequest request, string? accountId = null, CancellationToken ct = default)
            => throw Unexpected();

        /// <inheritdoc />
        public Task CheckTriggersAsync(IReadOnlyList<PuloniaTaskPlan> plans, IReadOnlyCollection<string>? unreadablePlanIds = null,
            CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public Task FireHotkeyAsync(string planId, string triggerId, CancellationToken ct = default) => throw Unexpected();

        /// <inheritdoc />
        public IReadOnlyList<PuloniaTaskTriggerStatus> GetTriggerStatuses() => throw Unexpected();

        /// <summary>Operations that should not be called by this test. </summary>
        /// <param name="member">The called member name</param>
        private static NotSupportedException Unexpected([CallerMemberName] string member = "")
            => new($"跨实例运行视图测试不应调用 {member}。");
    }

    /// <summary>
    /// A stand-in channel that can simulate the disconnection of sub-instances: This test only uses its disconnection notification, without issuing, stopping, or reporting.
    /// </summary>
    private sealed class DisconnectableRunTransport : IPuloniaRunTransport
    {
        /// <inheritdoc />
        public event Action<InstanceEndpoint>? ChildInstanceDisconnected;

        /// <inheritdoc />
        public event Action? RootConnected { add { } remove { } }

        /// <summary>Simulate child instance disconnection. </summary>
        /// <param name="endpoint">Disconnected child instance endpoint </param>
        public void Disconnect(InstanceEndpoint endpoint) => ChildInstanceDisconnected?.Invoke(endpoint);

        /// <inheritdoc />
        public Task<PuloniaRunSubmitResponse> SubmitRunAsync(InstanceEndpoint target, PuloniaRunSubmitRequest request, CancellationToken ct)
            => throw new InvalidOperationException("本测试不下发运行。");

        /// <inheritdoc />
        public Task CancelRunAsync(InstanceEndpoint target, PuloniaRunCancelRequest request, CancellationToken ct)
            => throw new InvalidOperationException("本测试不停止运行。");

        /// <inheritdoc />
        public Task ReportRunChangedAsync(PuloniaRunChangedReport report, CancellationToken ct)
            => throw new InvalidOperationException("主实例不上报运行状态。");
    }
}
