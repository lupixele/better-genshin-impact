using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Cross-instance account coordination (overall design 4.5, 4.6): account occupation and online marking, occupation preventing account deletion, the same account cannot run on two instances at the same time,
/// A squeeze-out check before switching, and a rule that "runs on" a pre-commit check. Each instance uses a storage object pointing to the same directory to simulate different processes;
/// Game nodes use fake number cutters and leases that don't touch the game.
/// </summary>
public sealed class PuloniaAccountCoordinationTests : IDisposable
{
    /// <summary>The instance key of Yunshen instance a. </summary>
    private const string KeyA = "webview:a";

    /// <summary>The instance key of Yunshen instance b. </summary>
    private const string KeyB = "webview:b";

    /// <summary>The upper limit of waiting for the operation to end or the condition to be met. </summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    /// <summary>This test is an exclusive directory and does not have access to the user’s real data. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>The account occupies only one holder at the same time: other instances cannot obtain and read the holder, and can obtain it again after release. </summary>
    [Fact] public async Task AccountOccupancyIsExclusiveUntilReleased()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var account = (await primaryStore.LoadAccountSettingsAsync()).Accounts[0];
        Assert.Null(primaryStore.GetAccountOccupant(account.Id));

        // 1. The operation of Yunyuanshen a obtains occupancy
        var runId = PuloniaId.NewRunId(DateTimeOffset.Now);
        var held = otherStore.TryAcquireAccountOccupancy(account.Id, Owner(KeyA, runId), out var none);
        Assert.NotNull(held);
        Assert.Null(none);

        // 2. The main instance cannot be obtained and the holder is read
        Assert.Null(primaryStore.TryAcquireAccountOccupancy(account.Id, Owner(PuloniaInstanceKey.Primary, null), out var occupant));
        Assert.Equal((KeyA, runId), (occupant?.InstanceKey, occupant?.RunId));
        Assert.Equal(KeyA, primaryStore.GetAccountOccupant(account.Id)?.InstanceKey);
        Assert.Equal($"云原神 · a（运行 {runId}）", PuloniaAccountService.DescribeOccupant(occupant!));

        // 3. After the release, the file is still there, but it is no longer occupied and can be obtained by the main instance.
        held!.Dispose();
        Assert.Null(primaryStore.GetAccountOccupant(account.Id));
        using var next = primaryStore.TryAcquireAccountOccupancy(account.Id, Owner(PuloniaInstanceKey.Primary, null), out _);
        Assert.NotNull(next);
    }

    /// <summary>The online mark is valid while the handle is held; when a process with the same instance key is already online, the second process cannot obtain it. </summary>
    [Fact] public void InstancePresenceIsHeldUntilDisposed()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        Assert.False(primaryStore.IsInstanceOnline(KeyA));

        var presence = otherStore.TryAcquireInstancePresence(Owner(KeyA, null));
        Assert.NotNull(presence);
        Assert.True(primaryStore.IsInstanceOnline(KeyA));
        Assert.Null(primaryStore.TryAcquireInstancePresence(Owner(KeyA, null)));

        presence!.Dispose();
        Assert.False(primaryStore.IsInstanceOnline(KeyA));
    }

    /// <summary>Check the listed instances before switching: the current account is this account and other online instances; this instance and offline instances are not listed. This instance is always considered online. </summary>
    [Fact] public async Task OnlineInstancesUsingAccountExcludeSelfAndOffline()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var accounts = Accounts(primaryStore, PuloniaInstanceKey.Primary);
        var my = (await accounts.LoadAccountsAsync()).Accounts[0];
        var alt = await AddAccountAsync(accounts, "乙", "100000002");
        foreach (var key in new[] { PuloniaInstanceKey.Primary, PuloniaInstanceKey.ChildSession, KeyA })
            await accounts.SetCurrentAccountAsync(key, alt.Id);
        await accounts.SetCurrentAccountAsync(KeyB, my.Id);
        // Yun Yuanshen a and b are online, but the desktop clone is not online.
        using var presenceA = otherStore.TryAcquireInstancePresence(Owner(KeyA, null));
        using var presenceB = otherStore.TryAcquireInstancePresence(Owner(KeyB, null));

        Assert.Equal([KeyA], await accounts.ListOtherOnlineInstancesUsingAccountAsync(alt.Id));
        Assert.Equal([KeyB], await accounts.ListOtherOnlineInstancesUsingAccountAsync(my.Id));
        Assert.True(accounts.IsInstanceOnline(PuloniaInstanceKey.Primary));
        Assert.True(accounts.IsInstanceOnline(KeyA));
        Assert.False(accounts.IsInstanceOnline(PuloniaInstanceKey.ChildSession));
    }

    /// <summary>Refuse to delete when the account is occupied by the operation, and the directory will not be saved; it can be deleted after the occupation is released. </summary>
    [Fact] public async Task OccupiedAccountCannotBeRemoved()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var accounts = Accounts(primaryStore, PuloniaInstanceKey.Primary);
        var alt = await AddAccountAsync(accounts, "乙", "100000002");
        var held = otherStore.TryAcquireAccountOccupancy(alt.Id, Owner(KeyA, PuloniaId.NewRunId(DateTimeOffset.Now)), out _);
        Assert.NotNull(held);

        // 1. During the occupation period: both checking and saving before deletion are rejected
        Assert.Contains("正在云原神 · a", await accounts.CheckAccountRemovalAsync(alt.Id));
        var settings = await accounts.LoadAccountsAsync();
        settings.Accounts.RemoveAll(account => account.Id == alt.Id);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>()));
        Assert.Contains("请等它结束后再删除", error.Message);
        Assert.Equal(2, (await accounts.LoadAccountsAsync()).Accounts.Count);

        // 2. Can be deleted after release
        held!.Dispose();
        Assert.Null(await accounts.CheckAccountRemovalAsync(alt.Id));
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        Assert.Single((await accounts.LoadAccountsAsync()).Accounts);
    }

    /// <summary>The account page overview lists the plans that specify the account: ordinary plans are in front, one-stop plans are in the back, and similar plans are sorted by name; plans that follow the current account are not listed. </summary>
    [Fact] public async Task PlansSpecifyingAccountAreListedByPurposeAndName()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = Accounts(store, PuloniaInstanceKey.Primary);
        var my = (await accounts.LoadAccountsAsync()).Accounts[0];
        var alt = await AddAccountAsync(accounts, "乙", "100000002");
        var dragon = await store.SavePlanAsync(new PuloniaTaskPlan
            { Name = "乙的一条龙", Purpose = PuloniaTaskPlanPurpose.OneDragon, AccountId = alt.Id });
        var second = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "乙计划B", AccountId = alt.Id });
        var first = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "乙计划A", AccountId = alt.Id });
        await store.SavePlanAsync(new PuloniaTaskPlan { Name = "跟随当前账户" });

        var usages = await accounts.ListPlansSpecifyingAccountAsync(alt.Id);

        Assert.Equal([first.Id, second.Id, dragon.Id], usages.Select(usage => usage.PlanId));
        Assert.Equal(("乙的一条龙", PuloniaTaskPlanPurpose.OneDragon), (usages[2].PlanName, usages[2].Purpose));
        Assert.Empty(await accounts.ListPlansSpecifyingAccountAsync(my.Id));
    }

    /// <summary>
    /// The current accounts of the two instances are the same: the run that starts first holds the account occupation, and the run of the other instance does not wait or queue, and directly enters the pending process without executing any nodes;
    /// After the run started first ends, the other instance can run normally (A7).
    /// </summary>
    [Fact] public async Task SameAccountCannotRunOnTwoInstancesAtOnce()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var primaryAccounts = Accounts(primaryStore, PuloniaInstanceKey.Primary);
        var my = (await primaryAccounts.LoadAccountsAsync()).Accounts[0];
        await primaryAccounts.SetCurrentAccountAsync(KeyA, my.Id);
        var blocking = new GameExecutor { Block = true };
        var otherExecutor = new GameExecutor();
        await using var primary = Service(primaryStore, primaryAccounts, blocking, new FakeSwitcher());
        await using var other = Service(otherStore, Accounts(otherStore, KeyA), otherExecutor, new FakeSwitcher());
        var plan = await primaryStore.SavePlanAsync(GamePlan());

        // 1. The main instance starts running and holds the occupation of "My Account"
        var first = await primary.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        await blocking.Entered.Task.WaitAsync(WaitLimit);
        Assert.Equal(PuloniaInstanceKey.Primary, primaryStore.GetAccountOccupant(my.Id)?.InstanceKey);

        // 2. Yunyuanshen a is running for the same account: enter pending processing and indicate where the account is running.
        var refused = await RunAsync(other, new PuloniaTaskRequest { PlanId = plan.Id });
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, refused.Status);
        Assert.Contains("正在主实例", refused.Message);
        Assert.Contains("请为每个实例设置不同的当前账户", refused.Message);
        Assert.Equal(0, otherExecutor.Executions);

        // 3. After the main instance ends and releases its occupancy, Yunyuanshen a can run
        blocking.Release.SetResult();
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await primary.WaitForCompletionAsync(first).WaitAsync(WaitLimit)).Status);
        await WaitUntilAsync(() => primaryStore.GetAccountOccupant(my.Id) is null);
        var accepted = await RunAsync(other, new PuloniaTaskRequest { PlanId = plan.Id });
        Assert.Equal((PuloniaTaskRunStatus.Succeeded, KeyA), (accepted.Status, accepted.Instance));
        Assert.Equal(1, otherExecutor.Executions);
    }

    /// <summary>
    /// When switching will push another online instance offline (4.6): If there is no confirmation, or the confirmation comes from a source other than the interface, the switch will not be switched and it will enter pending processing. The current account of this instance will remain unchanged;
    /// This instance interface is manually run and confirmed before switching. After success, the current account of this instance is changed to the target account.
    /// </summary>
    [Fact] public async Task SwitchThatDisplacesOnlineInstanceNeedsLocalConfirmation()
    {
        using var primaryStore = new PuloniaTaskStore(_directory);
        using var otherStore = new PuloniaTaskStore(_directory);
        var accounts = Accounts(primaryStore, PuloniaInstanceKey.Primary);
        var my = (await accounts.LoadAccountsAsync()).Accounts[0];
        var alt = await AddAccountAsync(accounts, "乙", "100000002");
        // Yunyuan Shen a is online, and the current account is B; in this example game, the user logged in is another account and needs to be switched.
        await accounts.SetCurrentAccountAsync(KeyA, alt.Id);
        using var presence = otherStore.TryAcquireInstancePresence(Owner(KeyA, null));
        var switcher = new FakeSwitcher { GameUid = "100000009" };
        var executor = new GameExecutor();
        await using var service = Service(primaryStore, accounts, executor, switcher);
        var plan = await primaryStore.SavePlanAsync(GamePlan(alt.Id));

        // 1. No confirmation; or with confirmation but the source is not the interface (automatically requested confirmation is ignored)
        foreach (var request in new[]
                 {
                     new PuloniaTaskRequest { PlanId = plan.Id, Source = "ui" },
                     new PuloniaTaskRequest { PlanId = plan.Id, Source = "cli", AllowDisplaceOnlineInstance = true }
                 })
        {
            var refused = await RunAsync(service, request);
            Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, refused.Status);
            Assert.Contains("云原神 · a的当前账户是“乙”且正在线", refused.Message);
            Assert.Contains("挤下线", refused.Message);
        }
        Assert.Equal((0, 0), (switcher.Switches, executor.Executions));
        Assert.Equal(my.Id, await accounts.GetCurrentAccountIdAsync(PuloniaInstanceKey.Primary));

        // 2. Manually run and confirm this instance interface: execute as usual after switching
        var confirmed = await RunAsync(service,
            new PuloniaTaskRequest { PlanId = plan.Id, Source = "ui", AllowDisplaceOnlineInstance = true });
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, confirmed.Status);
        Assert.Equal((1, 1), (switcher.Switches, executor.Executions));
        Assert.Equal(alt.Id, await accounts.GetCurrentAccountIdAsync(PuloniaInstanceKey.Primary));
    }

    /// <summary>
    /// "Run on" pre-submission check (4.5, 4.6, 9.4): The current account is not determined, several targets are running under the same account, the account is occupied by other instances, Yuanyuanshen cannot be switched,
    /// Switching will crowd out the line. The push offline of this instance is confirmed separately, and the one sent to the sub-instance is used as a problem prompt; it is not prompted when it is occupied by the target instance itself, or Yuanyuan Shen has logged in to the target account.
    /// </summary>
    [Fact] public void RunTargetCheckReportsAccountConflicts()
    {
        var my = new PuloniaGenshinAccountProfile { Name = "甲", Uid = "100000001" };
        var alt = new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" };
        var third = new PuloniaGenshinAccountProfile { Name = "丙", Uid = "100000003" };
        PuloniaGenshinAccountProfile[] accounts = [my, alt, third];

        // 1. Follow current account: Undetermined and duplicate
        var follow = PuloniaRunTargetCheck.Evaluate(null,
            [Target(PuloniaInstanceKey.Primary, true, my.Id), Target(KeyA, false, my.Id), Target(KeyB, false, null)],
            accounts, [], _ => null);
        Assert.Equal(["云原神 · b的当前账户未确定，请先为它选择当前账户。",
            "主实例、云原神 · a都会为“甲”运行，同一账户不能同时在两个实例运行，后开始的会进入待处理。"], follow.Problems);
        Assert.Null(follow.LocalDisplacement);

        // 2. Prompt when the account is occupied by other instances; if it is occupied by the target instance itself, it will only be queued at the back of its queue.
        var occupied = PuloniaRunTargetCheck.Evaluate(null,
            [Target(PuloniaInstanceKey.Primary, true, my.Id), Target(KeyA, false, alt.Id)], accounts, [],
            accountId => accountId == my.Id ? new PuloniaLockOwner { InstanceKey = PuloniaInstanceKey.ChildSession }
                : accountId == alt.Id ? new PuloniaLockOwner { InstanceKey = KeyA } : null);
        Assert.Equal("账户“甲”正在桌面分身运行，主实例的运行开始时会进入待处理。", Assert.Single(occupied.Problems));

        // 3. Designated account: Yunyuanshen cannot switch when the current account is not the target account; no prompt will be prompted when it is already the target account.
        var cloud = PuloniaRunTargetCheck.Evaluate(third.Id,
            [Target(KeyA, false, alt.Id, third.Id)], accounts, [], _ => null);
        Assert.Equal("云原神 · a的当前账户是“乙”，云原神实例不能切换到“丙”。", Assert.Single(cloud.Problems));
        Assert.Empty(PuloniaRunTargetCheck.Evaluate(third.Id,
            [Target(KeyA, false, third.Id, third.Id)], accounts, [(KeyA, third.Id)], _ => null).Problems);

        // 4. Specify an account and need to switch, and the current account of another online instance is the target account: the operation of this instance is confirmed separately, and the issued operation is used as a problem prompt.
        IReadOnlyList<(string InstanceKey, string? CurrentAccountId)> online = [(KeyB, third.Id), (PuloniaInstanceKey.Primary, my.Id)];
        var local = PuloniaRunTargetCheck.Evaluate(third.Id,
            [Target(PuloniaInstanceKey.Primary, true, my.Id, third.Id)], accounts, online, _ => null);
        Assert.Empty(local.Problems);
        Assert.Equal("云原神 · b的当前账户是“丙”且正在线，主实例切换到“丙”会把它挤下线。", local.LocalDisplacement);
        var dispatched = PuloniaRunTargetCheck.Evaluate(third.Id,
            [Target(PuloniaInstanceKey.ChildSession, false, my.Id, third.Id)], accounts, online, _ => null);
        Assert.Null(dispatched.LocalDisplacement);
        Assert.EndsWith("下发的运行不会挤下线，会进入待处理。", Assert.Single(dispatched.Problems));
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Create a pre-submission situation of the target instance, and the display name is generated by the instance key. </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="isLocal"> Whether to submit </param> locally in this instance
    /// <param name="currentAccountId">Instance current account </param>
    /// <param name="planAccountId">The account specified by the plan; if empty, it means following the current account </param>
    private static PuloniaRunTargetState Target(string instanceKey, bool isLocal, string? currentAccountId, string? planAccountId = null)
        => new(instanceKey, PuloniaInstanceKey.Describe(instanceKey), isLocal, currentAccountId, planAccountId ?? currentAccountId);

    /// <summary>Occupies the holder written in the file. </summary>
    /// <param name="instanceKey">holder instance key </param>
    /// <param name="runId">Occupies the running ID of the account; the online mark is empty </param>
    private static PuloniaLockOwner Owner(string instanceKey, string? runId) => new()
        { InstanceKey = instanceKey, RunId = runId, ProcessId = Environment.ProcessId, StartedAt = DateTimeOffset.UtcNow };

    /// <summary>Specify the account service of the instance. </summary>
    /// <param name="store">The storage object of this instance</param>
    /// <param name="instanceKey">Instance Key</param>
    private static PuloniaAccountService Accounts(PuloniaTaskStore store, string instanceKey)
        => new(store, new PuloniaInstanceKeyProvider(instanceKey));

    /// <summary>Add a new account with UID and login information. </summary>
    /// <param name="accounts">Account Service</param>
    /// <param name="name">Account Name</param>
    /// <param name="uid">UID</param>
    private static async Task<PuloniaGenshinAccountProfile> AddAccountAsync(PuloniaAccountService accounts, string name, string uid)
    {
        var settings = await accounts.LoadAccountsAsync();
        var account = new PuloniaGenshinAccountProfile { Name = name, Uid = uid, ListText = "123****45" };
        settings.Accounts.Add(account);
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        return account;
    }

    /// <summary>A plan with only one game node. </summary>
    /// <param name="accountId">The account specified by the plan; if empty, it means following the current account </param>
    private static PuloniaTaskPlan GamePlan(string? accountId = null) => new()
    {
        Name = "占用测试", AccountId = accountId,
        RootTask = new PuloniaTask { Children = [new PuloniaTask { Name = "游戏任务", TaskType = GameExecutor.TaskType }] }
    };

    /// <summary>Create a task service for an instance; the lease is replaced with an empty lease that does not touch the game. </summary>
    /// <param name="store">The storage object of this instance</param>
    /// <param name="accounts">The account service of this instance determines the instance key </param>
    /// <param name="executor">Game Node Executor</param>
    /// <param name="switcher">Fake number cutter</param>
    private static PuloniaTaskService Service(PuloniaTaskStore store, PuloniaAccountService accounts, GameExecutor executor,
        FakeSwitcher switcher)
        => new(store, new PuloniaTaskBuilder(store), [executor], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountSwitcher: switcher, accountService: accounts)
        {
            GameLeaseFactory = _ => Task.FromResult(new PuloniaGameTaskLease(null!, () => { }))
        };

    /// <summary>Submit and wait for one run to complete. </summary>
    /// <param name="service">Task Service</param>
    /// <param name="request">Run request</param>
    private static async Task<PuloniaTaskRunView> RunAsync(PuloniaTaskService service, PuloniaTaskRequest request)
    {
        var id = await service.EnqueueAsync(request);
        return await service.WaitForCompletionAsync(id).WaitAsync(WaitLimit);
    }

    /// <summary>Poll until the condition is met; fail when the upper limit is exceeded. </summary>
    /// <param name="condition">Waiting conditions</param>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("等待条件成立超时。");
            await Task.Delay(50);
        }
    }

    /// <summary>Fake number switcher: The UID in the game is set by testing. When switching is required, the number of times is recorded and changed to the target UID. </summary>
    private sealed class FakeSwitcher : IPuloniaGenshinAccountSwitcher
    {
        /// <summary>The UID currently displayed by the game; empty means it cannot be read. </summary>
        public string? GameUid { get; set; }

        /// <summary>The actual number of switching times. </summary>
        public int Switches { get; private set; }

        /// <inheritdoc />
        public Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted, CancellationToken ct)
        {
            if (GameUid == account.Uid)
                return Task.FromResult(account.Uid!);
            // About to leave the main interface: the task service can refuse to switch here
            switchStarted();
            Switches++;
            GameUid = account.Uid;
            return Task.FromResult(account.Uid!);
        }

        /// <inheritdoc />
        public Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
            => GameUid == expectedUid ? Task.CompletedTask : throw new InvalidOperationException("UID 不一致。");

        /// <inheritdoc />
        public Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct) => Task.FromResult(GameUid);

        /// <inheritdoc />
        public Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId, CancellationToken ct)
            => throw new InvalidOperationException("测试不采集图片。");
    }

    /// <summary>A fake executor that requires a game session; can be used to overlap two runs by waiting for the test to be released during execution. </summary>
    private sealed class GameExecutor : IPuloniaTaskExecutor
    {
        /// <summary>Task type. </summary>
        public const string TaskType = "test.game";

        /// <summary>The number of executions is accumulated across threads. </summary>
        private int _executions;

        /// Whether to wait for <see cref="Release"/> when executing <summary>. </summary>
        public bool Block { get; init; }

        /// <summary> Completed when first entering execution. </summary>
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The test releases blocked execution. </summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The number of executions. </summary>
        public int Executions => Volatile.Read(ref _executions);

        /// <inheritdoc />
        public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
        {
            TaskType = TaskType, RequiresGameSession = true,
            ParameterSchema = new JObject { ["type"] = "object", ["additionalProperties"] = true }
        }];

        /// <inheritdoc />
        public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task, PuloniaTaskExecutionContext context,
            CancellationToken ct)
        {
            Interlocked.Increment(ref _executions);
            Entered.TrySetResult();
            if (Block)
                await Release.Task.WaitAsync(ct);
            return PuloniaTaskOutcome.Success("完成");
        }
    }
}
