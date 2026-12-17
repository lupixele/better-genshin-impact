using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Instance.MessageHandlers;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// One-step delivery (pulonia.run.*): The delivery client of the main instance is connected to the delivery host of the sub-instance through the in-process loopback channel, and the messages are sent back and forth according to the frame format of the real instance communication.
/// Both sides pass through the message processor of instance communication (including direction verification). The child instance is a complete local coordinator, with running status and history written in its own instance directory in the shared directory.
/// Coverage: If the revision number is consistent, it will be queued and the run ID will be returned, if it is inconsistent, it will be rejected; it can only stop the issued run and does not wait for the end of the run; only report the issued run;
/// Disconnection does not cancel the operation, reconnection reissues; direction verification.
/// </summary>
public sealed class PuloniaRunDispatchTests : IDisposable
{
    /// <summary>Pulonia directory exclusive to each test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>The instance key of the sub-instance (Yun Yuanshen instance "Test"). </summary>
    private static readonly string ChildKey = PuloniaInstanceKey.ForWebView("Test");

    /// <summary>The revision number is the same: the sub-instance fixes the snapshot, puts it in its own queue and returns the running ID; the running record indicates the execution instance and the delivery source, and the main instance displays the reported final status. </summary>
    [Fact]
    public async Task Submit_WithCurrentRevision_EnqueuesOnChildAndReturnsRunId()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        harness.Registry.Register("test.op", (_, _, _) => Task.FromResult(PuloniaTaskOutcome.Success("子实例完成")));
        var plan = await harness.SavePlanAsync("test.op");

        var runId = await harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, plan.Id, plan.Revision);

        var run = await harness.Child.WaitForCompletionAsync(runId).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
        Assert.Equal(ChildKey, run.Instance);
        Assert.True(run.IsDispatched);
        Assert.Equal("子实例完成", Assert.Single(run.NodeResults).Message);
        // The main instance only displays: the reported final status is no longer queued after it arrives.
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().SingleOrDefault()?.Status == PuloniaTaskRunStatus.Succeeded);
        var shown = Assert.Single(harness.Dispatcher.ListRuns());
        Assert.Equal((runId, plan.Id, ChildKey, "云原神 · Test"), (shown.RunId, shown.PlanId, shown.Instance, shown.InstanceName));
        // The status and history are written in the sub-instance's own instance directory and shared history. The main instance directory has no running status.
        Assert.True(File.Exists(Path.Combine(_directory, "instances", "webview-test", "state.json")));
        Assert.False(File.Exists(harness.Store.GetStatePath(PuloniaInstanceKey.Primary)));
        var archived = Assert.Single(await harness.Store.ListHistoryAsync());
        Assert.Equal((ChildKey, PuloniaTaskRequest.DispatchSource), (archived.Instance, archived.Request.Source));
        var historyJson = JObject.Parse(await File.ReadAllTextAsync(Path.Combine(_directory, "history", plan.Id, runId + ".json")));
        Assert.Equal(ChildKey, historyJson.Value<string>("instance"));
        Assert.False(((JObject)historyJson["request"]!).ContainsKey("execution_target"));
    }

    /// <summary>Inconsistent revision numbers: The sub-instance refuses to merge and returns the reason, no queuing request is generated, and the main instance does not track it. </summary>
    [Fact]
    public async Task Submit_WithStaleRevision_IsRejected()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        var plan = await harness.SavePlanAsync("test.op");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, plan.Id, plan.Revision - 1));

        Assert.Contains("计划已变更，请重新运行", error.Message);
        Assert.Empty(await harness.Child.ListRunsAsync());
        Assert.Empty(harness.Dispatcher.ListRuns());
    }

    /// <summary>Invalid plan and other preparation failures: The reason is returned to the main instance with the failure response. </summary>
    [Fact]
    public async Task Submit_MissingPlan_ReturnsReasonToPrimary()
    {
        await using var harness = await Harness.CreateAsync(_directory);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, PuloniaId.NewPlanId(), 1));

        Assert.Contains("不存在", error.Message);
        Assert.Empty(await harness.Child.ListRunsAsync());
    }

    /// <summary>
    /// Stop: The run submitted by the sub-instance cannot be stopped by the main instance; the issued run only responds with a cancellation, and the request has been returned while the executor is still exiting.
    /// The final status is then reported to the master instance.
    /// </summary>
    [Fact]
    public async Task Cancel_OnlyStopsDispatchedRuns_AndDoesNotWaitForExit()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        var localEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Registry.Register("test.local", async (_, _, ct) =>
        {
            localEntered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return PuloniaTaskOutcome.Success("不应自然结束");
        });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Registry.Register("test.stubborn", async (_, _, _) =>
        {
            // Not observing cancellation tokens: Simulating executors that wind up slowly
            entered.TrySetResult();
            await release.Task;
            return PuloniaTaskOutcome.Success("收尾完成");
        });
        var localPlan = await harness.SavePlanAsync("test.local");
        var dispatchedPlan = await harness.SavePlanAsync("test.stubborn");

        // 1. A run submitted by the sub-instance itself: the stop request of the main instance is rejected and the run is not affected.
        var localId = await harness.Child.EnqueueAsync(new PuloniaTaskRequest { PlanId = localPlan.Id, Source = "ui" });
        await localEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ((IPuloniaRunTransport)harness.Loopback).CancelRunAsync(harness.Loopback.ChildEndpoint,
                new PuloniaRunCancelRequest { RunId = localId }, CancellationToken.None));
        Assert.Contains("只能停止主实例下发的运行", rejected.Message);
        Assert.Equal(PuloniaTaskRunStatus.Running, (await harness.Child.GetRunAsync(localId)).Status);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => harness.Dispatcher.CancelAsync(localId));
        await harness.Child.CancelAsync(localId).WaitAsync(TimeSpan.FromSeconds(15));

        // 2. Issued operation: the stop request returns before the executor exits
        var runId = await harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, dispatchedPlan.Id, dispatchedPlan.Revision);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await harness.Dispatcher.CancelAsync(runId).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(release.Task.IsCompleted);
        Assert.Equal(PuloniaTaskRunStatus.Cancelling, (await harness.Child.GetRunAsync(runId)).Status);
        // The main instance first displays "Stop"; old reports that are already in progress may be temporarily overwritten, and subsequent reports will cause "Stop" again.
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().Single(run => run.RunId == runId).Status == PuloniaTaskRunStatus.Cancelling);

        // 3. After the executor exits, the run is recorded as canceled, and the final status is reported to the main instance.
        release.TrySetResult();
        Assert.Equal(PuloniaTaskRunStatus.Cancelled,
            (await harness.Child.WaitForCompletionAsync(runId).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().Single(run => run.RunId == runId).Status == PuloniaTaskRunStatus.Cancelled);
    }

    /// <summary>Status reporting is only for runs issued by the main instance; runs submitted by the sub-instance itself do not go through instance communication. </summary>
    [Fact]
    public async Task Changed_ReportsOnlyDispatchedRuns()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        harness.Registry.Register("test.op", (_, _, _) => Task.FromResult(PuloniaTaskOutcome.Success("完成")));
        var plan = await harness.SavePlanAsync("test.op");

        var localId = await harness.Child.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id, Source = "ui" });
        await harness.Child.WaitForCompletionAsync(localId).WaitAsync(TimeSpan.FromSeconds(15));
        var runId = await harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, plan.Id, plan.Revision);
        await harness.Child.WaitForCompletionAsync(runId).WaitAsync(TimeSpan.FromSeconds(15));
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().SingleOrDefault()?.Status == PuloniaTaskRunStatus.Succeeded);

        var reported = harness.Loopback.GetReportedRunIds();
        Assert.NotEmpty(reported);
        Assert.All(reported, item => Assert.Equal(runId, item));
        Assert.Equal(runId, Assert.Single(harness.Dispatcher.ListRuns()).RunId);
    }

    /// <summary>
    /// Disconnected: The operation on the sub-instance is executed as usual, the main instance displays "Connection Disconnected" and cannot be stopped remotely; the operation ended during the disconnection period,
    /// After reconnection, the final status is reissued and the main instance resumes display.
    /// </summary>
    [Fact]
    public async Task Disconnect_DoesNotCancelRun_AndReconnectResendsState()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = false;
        harness.Registry.Register("test.wait", async (_, _, ct) =>
        {
            entered.TrySetResult();
            try { await release.Task.WaitAsync(ct); }
            catch (OperationCanceledException) { cancelled = true; throw; }
            return PuloniaTaskOutcome.Success("断开期间完成");
        });
        var plan = await harness.SavePlanAsync("test.wait");
        var runId = await harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, plan.Id, plan.Revision);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().Single().Status == PuloniaTaskRunStatus.Running);

        // 1. Disconnect: The main instance mark status is unknown and cannot be stopped remotely; the operation of the sub-instance is not affected.
        harness.Loopback.Disconnect();
        var shown = Assert.Single(harness.Dispatcher.ListRuns());
        Assert.True(shown.IsDisconnected);
        Assert.False(shown.CanCancel);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Dispatcher.CancelAsync(runId));
        Assert.Contains("连接已断开", error.Message);
        await Task.Delay(200);
        Assert.False(cancelled);
        Assert.Equal(PuloniaTaskRunStatus.Running, (await harness.Child.GetRunAsync(runId)).Status);

        // 2. The operation ends during disconnection: the final status cannot be delivered, and the main instance still shows disconnection
        release.TrySetResult();
        Assert.Equal(PuloniaTaskRunStatus.Succeeded,
            (await harness.Child.WaitForCompletionAsync(runId).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        Assert.True(Assert.Single(harness.Dispatcher.ListRuns()).IsDisconnected);

        // 3. Reconnect: Final status of reissue not delivered
        harness.Loopback.Reconnect();
        await WaitUntilAsync(() => harness.Dispatcher.ListRuns().Single() is { IsDisconnected: false, Status: PuloniaTaskRunStatus.Succeeded });
        Assert.False(cancelled);
    }

    /// <summary>
    /// Restart the main instance: The new delivery client does not know the previously delivered runs; after the sub-instance reconnects, the delivered runs that have not yet been completed are reissued, and the new client displays accordingly and can stop it.
    /// </summary>
    [Fact]
    public async Task Reconnect_ResendsUnfinishedRuns_ToRestartedPrimary()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Registry.Register("test.wait", async (_, _, ct) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return PuloniaTaskOutcome.Success("不应自然结束");
        });
        var plan = await harness.SavePlanAsync("test.wait");
        var runId = await harness.Dispatcher.SubmitAsync(harness.Loopback.ChildEndpoint, plan.Id, plan.Revision);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // 1. The main instance crashes and restarts: the connection is disconnected, and the new client has no records.
        harness.Loopback.Disconnect();
        var restarted = new PuloniaRunDispatcher(() => harness.Loopback);
        harness.Loopback.ConnectPrimary(restarted);
        Assert.Empty(restarted.ListRuns());

        // 2. Sub-instance reconnects: reissues unfinished runs
        harness.Loopback.Reconnect();
        await WaitUntilAsync(() => restarted.ListRuns().SingleOrDefault()?.Status == PuloniaTaskRunStatus.Running);
        var learned = Assert.Single(restarted.ListRuns());
        Assert.Equal((runId, plan.Id, ChildKey, false), (learned.RunId, learned.PlanId, learned.Instance, learned.IsDisconnected));

        // 3. New clients can stop it
        await restarted.CancelAsync(runId).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(PuloniaTaskRunStatus.Cancelled,
            (await harness.Child.WaitForCompletionAsync(runId).WaitAsync(TimeSpan.FromSeconds(15))).Status);
        await WaitUntilAsync(() => restarted.ListRuns().Single().Status == PuloniaTaskRunStatus.Cancelled);
    }

    /// <summary>
    /// Direction verification: submit and cancel only accept requests from the main instance, but not the main instance; changed only accepts reports from registered sub-instances to the main instance.
    /// </summary>
    [Fact]
    public async Task Handlers_EnforceDirection()
    {
        await using var harness = await Harness.CreateAsync(_directory);
        var submit = InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunSubmit,
            new PuloniaRunSubmitRequest { PlanId = PuloniaId.NewPlanId(), PlanRevision = 1 });
        var cancel = InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunCancel, new PuloniaRunCancelRequest { RunId = "run_x" });
        var changed = InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunChanged,
            new PuloniaRunChangedReport { RunId = "run_x", PlanId = PuloniaId.NewPlanId() });
        var child = harness.Loopback.ChildHandler;
        var primary = harness.Loopback.PrimaryHandler;
        var root = harness.Loopback.RootEndpoint;
        var sibling = harness.Loopback.ChildEndpoint;

        // 1. The sub-instance only accepts delivery and stop from the main instance: connections from other sub-instances or unregistered connections are rejected.
        await Assert.ThrowsAsync<InvalidOperationException>(() => child.HandleSubmitAsync(sibling, submit, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => child.HandleSubmitAsync(null, submit, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => child.HandleCancelAsync(sibling, cancel, CancellationToken.None));
        // 2. The main instance does not accept delivery and stop
        await Assert.ThrowsAsync<InvalidOperationException>(() => primary.HandleSubmitAsync(root, submit, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => primary.HandleCancelAsync(root, cancel, CancellationToken.None));
        // 3. Status reports can only be sent to the main instance from registered sub-instances
        Assert.Throws<InvalidOperationException>(() => child.HandleChanged(root, changed));
        Assert.Throws<InvalidOperationException>(() => primary.HandleChanged(root, changed));
        Assert.Throws<InvalidOperationException>(() => primary.HandleChanged(null, changed));
        Assert.Empty(harness.Dispatcher.ListRuns());
        Assert.Empty(await harness.Child.ListRunsAsync());
        // 4. Legal directions can be passed
        Assert.True(primary.HandleChanged(sibling, changed).Success);
        Assert.Equal("run_x", Assert.Single(harness.Dispatcher.ListRuns()).RunId);
    }

    /// <summary>The polling waiting condition is established, up to 15 seconds; the report is sent in the background, and the test cannot assume that the synchronization is completed. </summary>
    /// <param name="condition">Conditions to wait</param>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("等待条件成立超时。");
            await Task.Delay(20);
        }
    }

    /// <summary>Only clean up the exclusive temporary directory for this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    /// <summary>
    /// Test device: the sub-instance coordinator and delivery host in the shared directory, the delivery client of the main instance, and the loopback channels on both sides of the connection.
    /// </summary>
    private sealed class Harness : IAsyncDisposable
    {
        /// <summary>Shared Pulonia storage (same User/Pulonia directory). </summary>
        public required PuloniaTaskStore Store { get; init; }

        /// <summary>The C# action registry used by the subinstance executor. </summary>
        public required PuloniaCSharpTaskRegistry Registry { get; init; }

        /// <summary>The local coordinator for the child instance. </summary>
        public required PuloniaTaskService Child { get; init; }

        /// <summary>The delivery host of the sub-instance. </summary>
        public required PuloniaRunDispatchHost Host { get; init; }

        /// <summary>The client delivered by the master instance. </summary>
        public required PuloniaRunDispatcher Dispatcher { get; init; }

        /// <summary>Connect the loop channels on both sides. </summary>
        public required LoopbackRunTransport Loopback { get; init; }

        /// <summary>
        /// Set up the device and let the child instance host start reporting.
        /// </summary>
        /// <param name="directory">Test Directory</param>
        public static Task<Harness> CreateAsync(string directory)
        {
            var store = new PuloniaTaskStore(directory);
            var registry = new PuloniaCSharpTaskRegistry();
            var keyProvider = new PuloniaInstanceKeyProvider(ChildKey);
            var child = new PuloniaTaskService(store, new PuloniaTaskBuilder(store), [new PuloniaCSharpTaskExecutor(registry)],
                new PuloniaGameTaskCoordinator(null!), new TaskStopService(NullLogger<TaskStopService>.Instance),
                accountService: new PuloniaAccountService(store, keyProvider));
            var loopback = new LoopbackRunTransport();
            var host = new PuloniaRunDispatchHost(child, keyProvider, () => loopback);
            var dispatcher = new PuloniaRunDispatcher(() => loopback);
            loopback.ConnectChild(host);
            loopback.ConnectPrimary(dispatcher);
            host.Start();
            return Task.FromResult(new Harness
            {
                Store = store, Registry = registry, Child = child, Host = host, Dispatcher = dispatcher, Loopback = loopback
            });
        }

        /// <summary>Save a plan with only a single C# node. </summary>
        /// <param name="operation">C# operation name</param>
        public Task<PuloniaTaskPlan> SavePlanAsync(string operation)
            => Store.SavePlanAsync(new PuloniaTaskPlan
            {
                Name = "下发 " + operation,
                RootTask = new PuloniaTask
                {
                    Name = "根",
                    Children = [new PuloniaTask { Name = "节点", TaskType = "csharp", Parameters = new JObject { ["operation"] = operation } }]
                }
            });

        /// <summary>Stop reporting and release the child instance coordinator and storage. </summary>
        public async ValueTask DisposeAsync()
        {
            Host.Stop();
            await Child.DisposeAsync();
            Store.Dispose();
        }
    }

    /// <summary>
    /// In-process loopback channel: The main instance side calls the message processor transferred to the sub-instance, and the sub-instance side reports the message processor transferred to the main instance;
    /// Requests and responses are written and read according to the frame format of real instance communication. Expected errors thrown by the processor are converted into failure responses according to the rules of instance communication.
    /// </summary>
    private sealed class LoopbackRunTransport : IPuloniaRunTransport
    {
        /// <summary>The simulated master instance endpoint. </summary>
        public InstanceEndpoint RootEndpoint { get; } = new()
        {
            InstanceType = BetterGiInstanceType.Primary, ProcessId = 1000, WindowsSessionId = 1
        };

        /// <summary>Simulated Yunyuan Shenzi instance endpoint. </summary>
        public InstanceEndpoint ChildEndpoint { get; } = new()
        {
            InstanceType = BetterGiInstanceType.WebView, ProcessId = 4242, WindowsSessionId = 1, InstanceName = "Test"
        };

        /// <summary>Message processor on the child instance side. </summary>
        public PuloniaRunMessageHandler ChildHandler { get; private set; } = null!;

        /// <summary>Message processor on the main instance side. </summary>
        public PuloniaRunMessageHandler PrimaryHandler { get; private set; } = null!;

        /// <summary>The running ID of status reports received by the master instance (in order of arrival), written within <see cref="_deliveryGate"/>. </summary>
        private readonly List<string> _reportedRunIds = [];

        /// <summary>The running ID snapshot of the status report that the master instance has received. </summary>
        public string[] GetReportedRunIds()
        {
            lock (_deliveryGate)
                return [.. _reportedRunIds];
        }

        /// <summary>Is the connection normal? </summary>
        private volatile bool _online = true;

        /// <summary>Serialized status reporting processing, disconnection, and reconnection, simulating the sequence of messages and disconnection notifications in a real connection. </summary>
        private readonly object _deliveryGate = new();

        /// <inheritdoc />
        public event Action<InstanceEndpoint>? ChildInstanceDisconnected;

        /// <inheritdoc />
        public event Action? RootConnected;

        /// <summary>Access to the sub-instance side: The processor of the sub-instance context only uses the delivery host. </summary>
        /// <param name="host">The delivery host of the sub-instance </param>
        public void ConnectChild(PuloniaRunDispatchHost host)
            => ChildHandler = new PuloniaRunMessageHandler(new InstanceContext(BetterGiInstanceType.WebView, "test-pipe", null, "Test"),
                () => host, () => throw new InvalidOperationException("子实例不使用下发客户端。"));

        /// <summary>Connect to (or replace with the restarted) main instance side: The processor of the main instance context only uses the client. </summary>
        /// <param name="dispatcher">The client delivered to the master instance</param>
        public void ConnectPrimary(PuloniaRunDispatcher dispatcher)
            => PrimaryHandler = new PuloniaRunMessageHandler(new InstanceContext(BetterGiInstanceType.Primary, "test-pipe", null),
                () => throw new InvalidOperationException("主实例不使用下发宿主。"), () => dispatcher);

        /// <summary>Simulated connection disconnection: The main instance receives the sub-instance disconnection notification, and subsequent sending in both directions fails. </summary>
        public void Disconnect()
        {
            lock (_deliveryGate)
            {
                _online = false;
                ChildInstanceDisconnected?.Invoke(ChildEndpoint);
            }
        }

        /// <summary>Simulate the sub-instance to reconnect to the main instance and complete the registration. </summary>
        public void Reconnect()
        {
            lock (_deliveryGate)
                _online = true;
            RootConnected?.Invoke();
        }

        /// <inheritdoc />
        public async Task<PuloniaRunSubmitResponse> SubmitRunAsync(InstanceEndpoint target, PuloniaRunSubmitRequest request,
            CancellationToken ct)
        {
            var envelope = await RoundtripAsync(InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunSubmit, request));
            var response = await InvokeAsync(envelope, () => ChildHandler.HandleSubmitAsync(RootEndpoint, envelope, ct));
            return response.Data!.ToObject<PuloniaRunSubmitResponse>(InstanceIpcProtocol.Serializer)!;
        }

        /// <inheritdoc />
        public async Task CancelRunAsync(InstanceEndpoint target, PuloniaRunCancelRequest request, CancellationToken ct)
        {
            var envelope = await RoundtripAsync(InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunCancel, request));
            await InvokeAsync(envelope, () => ChildHandler.HandleCancelAsync(RootEndpoint, envelope, ct));
        }

        /// <inheritdoc />
        public async Task ReportRunChangedAsync(PuloniaRunChangedReport report, CancellationToken ct)
        {
            var envelope = await RoundtripAsync(InstanceIpcEnvelope.Request(InstanceOperations.PuloniaRunChanged, report));
            InstanceIpcEnvelope response;
            // Just like a real connection: the report is either processed before the disconnection or rejected after the disconnection, and does not arrive after the disconnection notification.
            lock (_deliveryGate)
            {
                if (!_online)
                    throw new InvalidOperationException("当前尚未连接 BetterGI 根实例。");
                try
                {
                    response = PrimaryHandler.HandleChanged(ChildEndpoint, envelope);
                    _reportedRunIds.Add(report.RunId);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    response = InstanceIpcEnvelope.Failure(envelope, "invalid_request", exception.GetBaseException().Message);
                }
            }
            response = await RoundtripAsync(response);
            if (response.Success != true)
                throw new InvalidOperationException(response.ErrorMessage ?? "实例 IPC 请求失败。");
        }

        /// <summary>
        /// Call the peer processor: when disconnected, it refuses to send like a real channel; expected errors are converted into failure responses according to the instance communication rules, and then converted into exceptions by the sender.
        /// </summary>
        /// <param name="request">Request envelope</param>
        /// <param name="handle">Peer end processing</param>
        /// <returns>Successful response envelope (frame format round tripped) </returns>
        private async Task<InstanceIpcEnvelope> InvokeAsync(InstanceIpcEnvelope request, Func<Task<InstanceIpcEnvelope>> handle)
        {
            if (!_online)
                throw new InvalidOperationException("当前尚未连接 BetterGI 根实例。");
            InstanceIpcEnvelope response;
            try
            {
                response = await handle();
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException
                                                  or TimeoutException or Newtonsoft.Json.JsonException)
            {
                response = InstanceIpcEnvelope.Failure(request, "invalid_request", exception.GetBaseException().Message);
            }
            response = await RoundtripAsync(response);
            if (response.Success != true)
                throw new InvalidOperationException(response.ErrorMessage ?? "实例 IPC 请求失败。");
            return response;
        }

        /// <summary>Write and read an envelope according to the frame format of the instance communication. </summary>
        /// <param name="envelope">Envelope</param>
        private static async Task<InstanceIpcEnvelope> RoundtripAsync(InstanceIpcEnvelope envelope)
        {
            using var stream = new MemoryStream();
            await InstanceIpcProtocol.WriteJsonAsync(stream, envelope, CancellationToken.None);
            stream.Position = 0;
            var frame = await InstanceIpcProtocol.ReadFrameAsync(stream, CancellationToken.None);
            return InstanceIpcProtocol.ReadJson(frame!.Value);
        }
    }
}
