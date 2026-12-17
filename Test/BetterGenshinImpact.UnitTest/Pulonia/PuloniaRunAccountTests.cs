using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Determine the running account when the operation starts: follow the UID comparison of the current account and "Undetermined", and overwrite the current account of the instance after the specified account is switched.
/// Use a fake number cutter and a lease that does not touch the game, only verify the account process of the task service.
/// </summary>
public sealed class PuloniaRunAccountTests : IDisposable
{
    /// <summary>Directory exclusive to this test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>If the current account does not have a UID, the UID is not read and is recorded as unmatched. The running account is the current account of the instance. </summary>
    [Fact] public async Task FollowCurrentWithoutUidSkipsComparison()
    {
        using var context = await TestContext.CreateAsync(_directory);
        var run = await context.RunAsync(await context.SavePlanAsync());
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
        Assert.Equal(context.MyAccount.Id, run.AccountId);
        Assert.Equal(PuloniaTaskAccountSource.InstanceCurrent, run.AccountSource);
        Assert.Equal(PuloniaTaskUidCheck.Skipped, run.UidCheck);
        Assert.Null(run.VerifiedUid); Assert.Null(run.ObservedUid);
        Assert.Equal(0, context.Switcher.ReadCalls);
        // The running account obtained by the executor is consistent with the running record (the number of times the leader receives awards is calculated according to it)
        Assert.Equal(context.MyAccount.Id, Assert.Single(context.Executor.AccountIds));
    }

    /// <summary>The current account has a UID and the same UID is read in the game and is recorded as consistent. The UID is no longer verified when the node is executed. </summary>
    [Fact] public async Task FollowCurrentWithMatchingUid()
    {
        using var context = await TestContext.CreateAsync(_directory, myUid: "100000001");
        context.Switcher.GameUid = "100000001";
        var run = await context.RunAsync(await context.SavePlanAsync());
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
        Assert.Equal(PuloniaTaskUidCheck.Matched, run.UidCheck);
        Assert.Null(run.ObservedUid);
        Assert.Equal(1, context.Switcher.ReadCalls);
        Assert.Equal(0, context.Switcher.VerifyCalls);
    }

    /// <summary>UID inconsistency only records the warning and the read UID. The operation proceeds as usual, and the progress is still recorded under the current account name of the instance. </summary>
    [Fact] public async Task FollowCurrentWithMismatchedUidStillRuns()
    {
        using var context = await TestContext.CreateAsync(_directory, myUid: "100000001");
        context.Switcher.GameUid = "100000002";
        var run = await context.RunAsync(await context.SavePlanAsync());
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
        Assert.Equal(PuloniaTaskUidCheck.Mismatched, run.UidCheck);
        Assert.Equal("100000002", run.ObservedUid);
        Assert.Equal(context.MyAccount.Id, run.AccountId);
        Assert.Equal(1, context.Executor.Executions);
        // If the UID cannot be read (not in the main interface), it will be recorded as unmatched.
        context.Switcher.GameUid = null;
        var unread = await context.RunAsync(await context.SavePlanAsync());
        Assert.Equal(PuloniaTaskUidCheck.Skipped, unread.UidCheck);
    }

    /// <summary>
    /// The locally running UID comparison results are reported to the account service (only in memory): inconsistencies will be retained until the comparison is consistent or the current account of this instance is modified.
    /// Inconsistencies will not be resolved without comparison.
    /// </summary>
    [Fact] public async Task UidCheckResultsAreReportedToAccountService()
    {
        using var context = await TestContext.CreateAsync(_directory, myUid: "100000001");
        var changes = 0;
        context.Accounts.UidCheckChanged += (_, _) => changes++;
        var plan = await context.SavePlanAsync();
        // 1. Inconsistency: note the UID read
        context.Switcher.GameUid = "100000002";
        await context.RunAsync(plan);
        Assert.Equal(PuloniaTaskUidCheck.Mismatched, context.Accounts.LastUidCheck?.Result);
        Assert.Equal("100000002", context.Accounts.UidMismatch?.ObservedUid);
        Assert.Equal(context.MyAccount.Id, context.Accounts.UidMismatch?.AccountId);
        // 2. Unable to read UID: recorded as unmatched, inconsistencies will remain
        context.Switcher.GameUid = null;
        await context.RunAsync(plan);
        Assert.Equal(PuloniaTaskUidCheck.Skipped, context.Accounts.LastUidCheck?.Result);
        Assert.NotNull(context.Accounts.UidMismatch);
        // 3. Compare consistent: resolve inconsistency
        context.Switcher.GameUid = "100000001";
        await context.RunAsync(plan);
        Assert.Equal(PuloniaTaskUidCheck.Matched, context.Accounts.LastUidCheck?.Result);
        Assert.Null(context.Accounts.UidMismatch);
        // 4. Modify the current account of this instance after another inconsistency: all results will be cleared; modifying the current account of other instances will not affect this instance.
        context.Switcher.GameUid = "100000002";
        await context.RunAsync(plan);
        Assert.NotNull(context.Accounts.UidMismatch);
        await context.Accounts.SetCurrentAccountAsync(PuloniaInstanceKey.ChildSession, context.MyAccount.Id);
        Assert.NotNull(context.Accounts.UidMismatch);
        await context.Accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, context.MyAccount.Id);
        Assert.Null(context.Accounts.UidMismatch);
        Assert.Null(context.Accounts.LastUidCheck);
        Assert.Equal(5, changes);
    }

    /// <summary>When the current account of this instance is "undetermined", it will follow the operation of the current account and enter pending processing, and no node will be executed. </summary>
    [Fact] public async Task FollowCurrentWithUndeterminedAccountNeedsAttention()
    {
        using var context = await TestContext.CreateAsync(_directory);
        await context.Accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, null);
        var run = await context.RunAsync(await context.SavePlanAsync());
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, run.Status);
        Assert.Equal("本实例当前账户未确定，请先在标题栏或账户页设置。", run.Message);
        Assert.Equal(0, context.Executor.Executions);
        Assert.Null(run.AccountId);
    }

    /// <summary>Specify account: After the switch and verification are successful, change the current account of this instance to the target account, and write the verification UID in the running record. </summary>
    [Fact] public async Task SpecifiedAccountUpdatesInstanceCurrentAccount()
    {
        using var context = await TestContext.CreateAsync(_directory);
        var target = await context.AddAccountAsync("小号", "100000002");
        context.Switcher.GameUid = "100000009";
        var run = await context.RunAsync(await context.SavePlanAsync(target.Id));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
        Assert.Equal(target.Id, run.AccountId);
        Assert.Equal(PuloniaTaskAccountSource.Specified, run.AccountSource);
        Assert.Equal("100000002", run.VerifiedUid);
        Assert.Null(run.UidCheck);
        Assert.Contains(run.NodeResults, result => result.TaskType == "genshin.account.prepare");
        Assert.Equal(target.Id, await context.Accounts.GetCurrentAccountIdAsync(PuloniaInstanceKey.Primary));
        // Node-level UID verification maintains existing behavior
        Assert.Equal(1, context.Switcher.VerifyCalls);
    }

    /// <summary>Specified account: The switch fails after it has been started, and the operation enters pending processing. The current account of this instance is changed to "Undetermined". </summary>
    [Fact] public async Task SpecifiedAccountFailureAfterSwitchStartedClearsCurrentAccount()
    {
        using var context = await TestContext.CreateAsync(_directory);
        var target = await context.AddAccountAsync("小号", "100000002");
        context.Switcher.GameUid = "100000009";
        context.Switcher.FailAfterSwitchStarted = true;
        var run = await context.RunAsync(await context.SavePlanAsync(target.Id));
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, run.Status);
        Assert.Contains("验证码", run.Message);
        Assert.Equal(0, context.Executor.Executions);
        Assert.Null(await context.Accounts.GetCurrentAccountIdAsync(PuloniaInstanceKey.Primary));
    }

    /// <summary>Specify account: If the switch fails before starting (for example, there is no login information), the current account of this instance will not be changed. </summary>
    [Fact] public async Task SpecifiedAccountFailureBeforeSwitchKeepsCurrentAccount()
    {
        using var context = await TestContext.CreateAsync(_directory);
        var target = await context.AddAccountAsync("小号", "100000002");
        context.Switcher.GameUid = "100000009";
        context.Switcher.FailBeforeSwitch = true;
        var run = await context.RunAsync(await context.SavePlanAsync(target.Id));
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, run.Status);
        Assert.Equal(context.MyAccount.Id, await context.Accounts.GetCurrentAccountIdAsync(PuloniaInstanceKey.Primary));
    }

    /// <summary>When the continuation follows the running of the current account, the current account of this instance must be the same as the original running account, otherwise it will enter pending processing. </summary>
    [Fact] public async Task ResumeRequiresSameInstanceCurrentAccount()
    {
        using var context = await TestContext.CreateAsync(_directory);
        var other = await context.AddAccountAsync("小号", "100000002");
        context.Executor.FailNext = true;
        var plan = await context.SavePlanAsync();
        var failed = await context.RunAsync(plan);
        Assert.Equal(PuloniaTaskRunStatus.Failed, failed.Status);
        Assert.Equal(context.MyAccount.Id, failed.AccountId);

        await context.Accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, other.Id);
        var mismatched = await context.ResumeAsync(failed.RunId);
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, mismatched.Status);
        Assert.Contains("续跑", mismatched.Message);

        await context.Accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, context.MyAccount.Id);
        var resumed = await context.ResumeAsync(failed.RunId);
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, resumed.Status);
        Assert.Equal(context.MyAccount.Id, resumed.AccountId);
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>A set of shared storage, account services, fake number cutter, game executor and task services for testing. </summary>
    private sealed class TestContext : IDisposable
    {
        /// <summary>Pulonia storage in temporary directory. </summary>
        public PuloniaTaskStore Store { get; }
        /// <summary>The account service of the master instance. </summary>
        public PuloniaAccountService Accounts { get; }
        /// <summary>Fake number cutter. </summary>
        public FakeSwitcher Switcher { get; } = new();
        /// <summary>Requires a fake executor for the game session. </summary>
        public GameExecutor Executor { get; } = new();
        /// <summary>Task service. </summary>
        public PuloniaTaskService Service { get; }
        /// <summary>The account directory initially comes with “My Account”. </summary>
        public PuloniaGenshinAccountProfile MyAccount { get; private set; } = null!;

        /// <summary>Create a test environment; replace the lease with an empty lease that does not touch the game. </summary>
        private TestContext(string directory)
        {
            Store = new PuloniaTaskStore(directory);
            Accounts = new PuloniaAccountService(Store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
            Service = new PuloniaTaskService(Store, new PuloniaTaskBuilder(Store), [Executor], new PuloniaGameTaskCoordinator(null!),
                new TaskStopService(NullLogger<TaskStopService>.Instance), accountSwitcher: Switcher, accountService: Accounts)
            {
                GameLeaseFactory = _ => Task.FromResult(new PuloniaGameTaskLease(null!, () => { }))
            };
        }

        /// <summary>Create the environment and optionally fill in the UID for "My Account". </summary>
        public static async Task<TestContext> CreateAsync(string directory, string? myUid = null)
        {
            var context = new TestContext(directory);
            var settings = await context.Accounts.LoadAccountsAsync();
            if (myUid is not null)
            {
                settings.Accounts[0].Uid = myUid;
                settings = (await context.Accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
            }
            context.MyAccount = settings.Accounts[0];
            return context;
        }

        /// <summary>Add a new account with UID. </summary>
        public async Task<PuloniaGenshinAccountProfile> AddAccountAsync(string name, string uid)
        {
            var settings = await Accounts.LoadAccountsAsync();
            var account = new PuloniaGenshinAccountProfile { Name = name, Uid = uid, ListText = "123****45" };
            settings.Accounts.Add(account);
            await Accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
            return account;
        }

        /// <summary>Save a plan containing only one game node. </summary>
        public Task<PuloniaTaskPlan> SavePlanAsync(string? accountId = null) => Store.SavePlanAsync(new PuloniaTaskPlan
        {
            Name = "账户测试", AccountId = accountId,
            RootTask = new PuloniaTask { Children = [new PuloniaTask { Name = "游戏任务", TaskType = GameExecutor.TaskType }] }
        });

        /// <summary>Submit and wait for one run to complete. </summary>
        public async Task<PuloniaTaskRunView> RunAsync(PuloniaTaskPlan plan)
        {
            var id = await Service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
            return await Service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(20));
        }

        /// <summary>Continue running and wait for the end. </summary>
        public async Task<PuloniaTaskRunView> ResumeAsync(string runId)
        {
            var id = await Service.ResumeAsync(runId, allowUncertainReplay: true);
            return await Service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(20));
        }

        /// <summary>Synchronically release task services and storage. </summary>
        public void Dispose()
        {
            Service.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Store.Dispose();
        }
    }

    /// <summary>Fake number switcher: The UID in the game is set by the test, which can simulate failure before switching or after switching starts. </summary>
    private sealed class FakeSwitcher : IPuloniaGenshinAccountSwitcher
    {
        /// <summary>The UID currently displayed by the game; if it is empty, it means it is not in the main interface and cannot be read. </summary>
        public string? GameUid { get; set; }
        /// <summary>A verification code error was thrown after starting the switch. </summary>
        public bool FailAfterSwitchStarted { get; set; }
        /// <summary>Throw an error before starting the switch. </summary>
        public bool FailBeforeSwitch { get; set; }
        /// <summary>The number of times to read only the UID. </summary>
        public int ReadCalls { get; private set; }
        /// <summary>The number of node verifications. </summary>
        public int VerifyCalls { get; private set; }

        /// <inheritdoc />
        public Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted, CancellationToken ct)
        {
            if (GameUid == account.Uid) return Task.FromResult(account.Uid!);
            if (FailBeforeSwitch) throw new InvalidOperationException("目标账户尚未配置登录资料，未登出当前账户。");
            switchStarted();
            if (FailAfterSwitchStarted) throw new InvalidOperationException("登录需要验证码，请人工处理后重新运行。");
            GameUid = account.Uid;
            return Task.FromResult(account.Uid!);
        }

        /// <inheritdoc />
        public Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
        {
            VerifyCalls++;
            return GameUid == expectedUid ? Task.CompletedTask : throw new InvalidOperationException("UID 不一致。");
        }

        /// <inheritdoc />
        public Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct)
        {
            ReadCalls++;
            return Task.FromResult(GameUid);
        }

        /// <inheritdoc />
        public Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId, CancellationToken ct)
            => throw new InvalidOperationException("测试不采集图片。");
    }

    /// <summary>Requires a fake executor for the game session, logging the received running account. </summary>
    private sealed class GameExecutor : IPuloniaTaskExecutor
    {
        /// <summary>Task type. </summary>
        public const string TaskType = "test.game";
        /// <summary>The number of executions. </summary>
        public int Executions { get; private set; }
        /// <summary>The next execution returns failure. </summary>
        public bool FailNext { get; set; }
        /// <summary>The running account ID received for each execution. </summary>
        public List<string?> AccountIds { get; } = [];
        /// <inheritdoc />
        public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new()
        {
            TaskType = TaskType, RequiresGameSession = true,
            ParameterSchema = new JObject { ["type"] = "object", ["additionalProperties"] = true }
        }];
        /// <inheritdoc />
        public Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task, PuloniaTaskExecutionContext context, CancellationToken ct)
        {
            Executions++;
            AccountIds.Add(context.AccountId);
            if (!FailNext) return Task.FromResult(PuloniaTaskOutcome.Success("完成"));
            FailNext = false;
            return Task.FromResult(PuloniaTaskOutcome.Failure("模拟失败"));
        }
    }
}
