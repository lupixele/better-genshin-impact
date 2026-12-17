using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Interface logic for viewing routes by account CD and leader receiving rewards (overall design 5.6, 9.3): default value and restoration of "CD by account" on the task planning page, account selection for running preview,
/// The fixed account mode of the CD overview, the "View Route CD" request and the "Boss Rewards" list on the account page, and the cumulative number of times displayed by account in the boss crusade settings.
/// Only the view model is constructed (the account page is actually instantiated and laid out on the STA thread), and the main program is not started, the window is not displayed, and the game is not touched.
/// </summary>
public sealed class PuloniaAccountProgressViewTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not have access to users’ real accounts and plans. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>
    /// "CD by account": displayed after the account directory is read; the default is to run the account according to the plan; temporarily change the selection to only record it in the session and do not modify the plan, and return to the default and pass null;
    /// Switch plans and resume when leaving the page; in this example, after the current account changes, the plan following the current account changes accordingly.
    /// </summary>
    [Fact]
    public async Task TaskPlanCooldownAccount_DefaultsToPlanAccountAndResets()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var (my, alt) = await AddAltAccountAsync(accounts);
        await using var service = CreateService(store, accounts);
        var session = CreateSession(store, service, accounts);
        var page = new PuloniaTaskPlanViewModel(session, new PuloniaTaskHistoryViewModel(service, store));
        var follow = AddDocument(session, new PuloniaTaskPlan { Name = "跟随", RootTask = new PuloniaTask { Name = "根" } });
        var specified = AddDocument(session,
            new PuloniaTaskPlan { Name = "指定", AccountId = alt.Id, RootTask = new PuloniaTask { Name = "根" } });

        // 1. The account directory is not displayed before reading; after reading, all accounts are listed, and the plan that follows the current account defaults to the current account of this instance.
        page.SelectedDocument = follow;
        Assert.False(page.ShowCooldownAccountSelector);
        await session.ReloadCooldownsAsync();
        Assert.True(page.ShowCooldownAccountSelector);
        Assert.Equal([my.Id, alt.Id], page.CooldownAccountOptions.Select(option => option.Key));
        Assert.Equal(my.Id, page.SelectedCooldownAccountId);
        Assert.False(page.HasCooldownAccountNotice);

        // 2. Temporarily change to another account: record the temporary account in the session, indicating that the operation is still based on the default account and the plan remains unchanged.
        page.SelectedCooldownAccountId = alt.Id;
        Assert.Equal(alt.Id, session.CooldownViewAccountId);
        Assert.Equal(alt.Id, page.SelectedCooldownAccountId);
        Assert.Equal("仅改变本页显示，运行仍按“我的账户”", page.CooldownAccountNotice);
        Assert.Null(follow.Plan.AccountId);

        // 3. Restore the scheduled settings when returning to the default account
        page.SelectedCooldownAccountId = my.Id;
        Assert.Null(session.CooldownViewAccountId);
        Assert.False(page.HasCooldownAccountNotice);

        // 4. Recovery when switching plans: The plan of the specified account is based on the account
        page.SelectedCooldownAccountId = alt.Id;
        page.SelectedDocument = specified;
        Assert.Null(session.CooldownViewAccountId);
        Assert.Equal(alt.Id, page.SelectedCooldownAccountId);

        // 5. After the current account in this example changes, follow the plan of the current account and change to the new account.
        page.SelectedDocument = follow;
        await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, alt.Id);
        await session.ReloadCooldownsAsync();
        Assert.Equal(alt.Id, page.SelectedCooldownAccountId);

        // 6. Restore when leaving the page, new one-stop pages and other shared session pages will not be affected
        page.SelectedCooldownAccountId = my.Id;
        Assert.Equal(my.Id, session.CooldownViewAccountId);
        await page.OnNavigatedFromAsync();
        Assert.Null(session.CooldownViewAccountId);
        Assert.Equal(alt.Id, session.GetCooldownAccount(follow)?.Id);
    }

    /// <summary>
    /// Run preview "CD by account": The default is the account currently displayed on the task schedule page; after changing the selection, set the PreviewAccountId and re-predict.
    /// Restores the default when selecting an account set according to plan; only affects this window and does not change the temporary selection of the page.
    /// </summary>
    [Fact]
    public async Task RunPreviewAccount_StartsFromPageAccountAndOnlyAffectsWindow()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var (my, alt) = await AddAltAccountAsync(accounts);
        await using var service = new PuloniaTaskService(store, new PuloniaTaskBuilder(store),
            [new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts);
        var session = CreateSession(store, service, accounts);
        var plan = await store.SavePlanAsync(new PuloniaTaskPlan
        {
            Name = "预览",
            RootTask = new PuloniaTask
            {
                Name = "根",
                Children = [new PuloniaTask { Name = "计算", TaskType = "csharp",
                    Parameters = new JObject { ["operation"] = "sample.sum", ["values"] = new JArray(1, 2) } }]
            }
        });
        var document = AddDocument(session, plan);
        await session.ReloadCooldownsAsync();

        // 1. When the page is displayed according to the plan settings, the preview is also set according to the plan (follow the current account: My Account)
        var preview = new PuloniaTaskRunPreviewViewModel(session, document);
        Assert.True(preview.ShowAccountSelector);
        Assert.Equal(my.Id, preview.SelectedAccountId);
        Assert.Null(preview.PreviewAccountId);
        await preview.LoadCommand.ExecuteAsync(null);
        Assert.Null(preview.ErrorText);
        Assert.Contains("CD 按账户：我的账户", preview.SummaryText);

        // 2. Re-forecast after changing the selection, indicating that the account will still be run as planned after execution is started; the selection on the page remains unchanged.
        preview.SelectedAccountId = alt.Id;
        Assert.Equal(alt.Id, preview.PreviewAccountId);
        await preview.LoadCommand.ExecutionTask!;
        Assert.Contains("CD 按账户：乙", preview.SummaryText);
        Assert.Equal("仅改变本窗口显示，开始执行后仍按“我的账户”判定", preview.AccountNotice);
        Assert.Null(session.CooldownViewAccountId);

        // 3. When the page temporarily views other accounts, the new window starts from that account; when the default account is selected, the scheduled settings are restored.
        session.SetCooldownViewAccount(alt.Id);
        var fromPage = new PuloniaTaskRunPreviewViewModel(session, document);
        Assert.Equal((alt.Id, alt.Id), (fromPage.SelectedAccountId, fromPage.PreviewAccountId));
        fromPage.SelectedAccountId = my.Id;
        Assert.Null(fromPage.PreviewAccountId);
        Assert.False(fromPage.HasAccountNotice);
        await fromPage.LoadCommand.ExecutionTask!;
        Assert.Contains("CD 按账户：我的账户", fromPage.SummaryText);
        Assert.Equal(alt.Id, session.CooldownViewAccountId);
    }

    /// <summary> Fixed account mode of CD overview: only the records of this account are listed and the account filtering is hidden. The keyword filtering is as usual; when the account has not been selected, it is empty and explained. </summary>
    [Fact]
    public async Task RouteCooldownOverview_FixedAccountListsOnlyThatAccount()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var (my, alt) = await AddAltAccountAsync(accounts);
        await using var service = CreateService(store, accounts);
        var session = CreateSession(store, service, accounts);
        // Test data: My account completed "No. 1", and B completed "No. 1" and "No. 2" (Luoluoberry, still on CD within 46 hours after success)
        await accounts.RecordRouteCompletionAsync(my.Id, Completion("一号"));
        await accounts.RecordRouteCompletionAsync(alt.Id, Completion("一号"));
        await accounts.RecordRouteCompletionAsync(alt.Id, Completion("二号"));
        using var overview = new PuloniaRouteCooldownOverviewViewModel(session);
        await session.ReloadCooldownsAsync();

        // 1. Unfixed: List the records of all accounts and display account filtering
        Assert.True(overview.IsAccountFilterVisible);
        Assert.Equal(3, overview.Entries.Count);

        // 2. Fixed as B: Only B’s records are listed and account filtering is hidden. The selection of account filtering is no longer effective.
        overview.SetFixedAccount(alt.Id);
        Assert.False(overview.IsAccountFilterVisible);
        Assert.Equal(2, overview.Entries.Count);
        Assert.All(overview.Entries, entry => Assert.Equal(alt.Id, entry.Key.AccountId));
        overview.SelectedAccount = overview.AccountOptions.First(option => option.Key == my.Id);
        Assert.Equal(2, overview.Entries.Count);
        overview.SearchText = "二号";
        Assert.Equal("二号", Assert.Single(overview.Entries).RouteName);
        overview.SearchText = string.Empty;

        // 3. It is empty when the account has not been selected.
        overview.SetFixedAccount(null);
        Assert.Empty(overview.Entries);
        Assert.Equal("请先选择账户。", overview.EmptyText);
    }

    /// <summary>
    /// Account page: "View Route CD" requires selecting an account after entering the page, switching to "Route CD" and filtering by plan; "Leader Receives Prize" lists each plan according to the selected account (including one-stop configuration)
    /// The number of times the leader has conquered the current batch of nodes will be stated if there is no record; both new tabs can be actually instantiated and laid out.
    /// </summary>
    [Fact]
    public Task AccountsPage_AppliesRouteCooldownRequestAndListsBossRewards() => RunSta(async () =>
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var (my, alt) = await AddAltAccountAsync(accounts);
        // Test data: Normal plan "daily" (leader crusade under grouping "weekly", batch batch, upper limit 10) and B's one-stop configuration each have one boss crusade node
        var boss = new PuloniaTask
        {
            Name = "讨伐", TaskType = BossTaskType,
            Parameters = new JObject
            {
                [PuloniaSoloTaskExecutor.BossRewardCountResetParameter] = "batch",
                [PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter] = 10
            }
        };
        var plan = await store.SavePlanAsync(new PuloniaTaskPlan
        {
            Name = "日常",
            RootTask = new PuloniaTask { Name = "根", Children = [new PuloniaTask { Name = "周常", TaskType = "group", Children = [boss] }] }
        });
        var dragonBoss = new PuloniaTask { Name = "首领", TaskType = BossTaskType };
        var dragon = await store.SavePlanAsync(new PuloniaTaskPlan
        {
            Name = "乙的一条龙", Purpose = PuloniaTaskPlanPurpose.OneDragon, AccountId = alt.Id,
            RootTask = new PuloniaTask { Name = "根", Children = [dragonBoss] }
        });
        // B received the prize 2 times in the current batch of "daily" (1 time in the old batch is not included), and received the prize 1 time in the one-stop service; there is no record in my account
        await accounts.IncrementBossRewardCountAsync(alt.Id, plan.Id, boss.Id, "batch");
        await accounts.IncrementBossRewardCountAsync(alt.Id, plan.Id, boss.Id, "batch");
        await accounts.IncrementBossRewardCountAsync(alt.Id, plan.Id, boss.Id, "old");
        await accounts.IncrementBossRewardCountAsync(alt.Id, dragon.Id, dragonBoss.Id, "");
        await using var service = CreateService(store, accounts);
        var vm = new PuloniaAccountsPageViewModel(accounts, store, new PuloniaGameTaskCoordinator(null!), new NoGameSwitcher(),
            CreateSession(store, service, accounts));

        // 1. Write down the request before entering the page: After the account list is ready, select B, switch to "Route CD", and after the plan options are created, filter by one-stop configuration
        vm.RequestShowRouteCooldowns(alt.Id, dragon.Id);
        await vm.OnNavigatedToAsync();
        Assert.Equal(alt.Id, vm.SelectedAccount?.Id);
        Assert.Equal(PuloniaAccountsPageViewModel.RouteCooldownTabIndex, vm.SelectedDetailTabIndex);
        Assert.False(vm.RouteCooldowns.IsAccountFilterVisible);
        await vm.RouteCooldowns.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(dragon.Id, vm.RouteCooldowns.SelectedPlan?.Key);

        // 2. The leader receives the prize: B’s current number of batches in the two plans
        await vm.BossRewards.LoadAsync();
        Assert.Equal([("日常", "周常 / 讨伐", "2 次（上限 10）"), ("一条龙：乙的一条龙", "首领", "1 次")],
            vm.BossRewards.Entries.Select(entry => (entry.PlanName, entry.NodeName, entry.CountText)));
        Assert.StartsWith("共 2 个自动首领讨伐任务，其中 2 个", vm.BossRewards.SummaryText);

        // 3. Switch to an account without records: the list is empty and explained
        vm.SelectedAccount = vm.Accounts.First(item => item.Id == my.Id);
        await vm.BossRewards.LoadAsync();
        Assert.Empty(vm.BossRewards.Entries);
        Assert.Equal("这个账户在当前重置批次内还没有首领领奖记录。", vm.BossRewards.EmptyText);
        Assert.False(vm.HasUnsavedChanges);

        // 4. Both new tabs can be actually instantiated and laid out
        var page = new PuloniaAccountsPage(vm);
        vm.SelectedDetailTabIndex = PuloniaAccountsPageViewModel.RouteCooldownTabIndex;
        Layout(page, 1100, 720);
        Assert.Contains(VisualChildren(page).OfType<ListBox>(), list => list.Name == "CooldownList");
        vm.SelectedDetailTabIndex = PuloniaAccountsPageViewModel.BossRewardTabIndex;
        Layout(page, 1100, 720);
        Assert.Contains(VisualChildren(page).OfType<TextBlock>(),
            text => text.Text == vm.BossRewards.EmptyText && text.Visibility == Visibility.Visible);
        await vm.OnNavigatedFromAsync();
    });

    /// <summary>Leader crusade settings: When the account directory has only one account, only one line will be displayed, and the account name will not appear. </summary>
    [Fact]
    public async Task AutoBossCount_SingleAccountShowsOneLine()
    {
        using var store = new PuloniaTaskStore(_directory);
        var my = (await store.LoadAccountSettingsAsync()).Accounts[0];
        await store.IncrementBossRewardCountAsync(my.Id, "plan", "task", "");
        var settings = new AutoBossSettingsViewModel(new JObject(), store);
        await settings.SetProgressScopeAsync("plan", "task", my.Id);
        Assert.Equal("累计成功领奖：1 次。", settings.CompletedRunCountText);
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>The task type of automatic boss subjugation node. </summary>
    private static string BossTaskType => PuloniaSoloTaskExecutor.ToTaskType(AutoBossTask.TaskId);

    /// <summary>Add account "B" with UID in addition to "My Account" and return the two saved accounts. </summary>
    private static async Task<(PuloniaGenshinAccountProfile My, PuloniaGenshinAccountProfile Alt)> AddAltAccountAsync(
        IPuloniaAccountService accounts)
    {
        var settings = await accounts.LoadAccountsAsync();
        settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" });
        settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
        return (settings.Accounts[0], settings.Accounts[1]);
    }

    /// <summary>Create a task service without an executor and without touching the game (the queue is empty and no operations will be performed); only used to construct an editing session. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, IPuloniaAccountService accounts)
        => new(store, new PuloniaTaskBuilder(store), [], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts);

    /// <summary>Establish an editing session with the page-shared account service. </summary>
    private static PuloniaPlanEditingSession CreateSession(PuloniaTaskStore store, IPuloniaTaskService service,
        IPuloniaAccountService accounts)
        => new(store, new PuloniaTaskClipboardService(), service, new PuloniaTaskResourceCatalog(), accounts);

    /// <summary>Put the plan directly into the normal plan list of the session without loading it for the first time. </summary>
    private static PuloniaTaskPlanDocumentViewModel AddDocument(PuloniaPlanEditingSession session, PuloniaTaskPlan plan)
    {
        var document = new PuloniaTaskPlanDocumentViewModel(plan, [], session.Clipboard, isNew: false);
        session.Documents.Add(document);
        return document;
    }

    /// <summary>Create a newly completed record for a route in the "Luoluoberry" directory. </summary>
    /// <param name="routeName">Route file name (without extension). </param>
    private PuloniaRouteCompletion Completion(string routeName)
    {
        var rule = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "落落莓", routeName + ".json"), null, new JObject());
        return new PuloniaRouteCompletion
        {
            Route = rule.FileIdentity, CompletedAt = DateTimeOffset.UtcNow,
            RunId = PuloniaId.NewRunId(DateTimeOffset.Now) + BetterGenshinImpact.Helpers.ShortId.Create(null, 4),
            TaskAddress = "plan/task", Attempt = 1, Instance = PuloniaInstanceKey.Primary, Rule = PuloniaRouteCompletionRule.From(rule)
        };
    }

    /// <summary>Measure and arrange according to the given size, and complete a layout. </summary>
    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    /// <summary>Traverse the controls generated by the actual template and verify the internal bindings of the template instead of just verifying the outer dimensions. </summary>
    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in VisualChildren(child)) yield return descendant;
        }
    }

    /// <summary> Provide the WPF scheduling context to the asynchronous ViewModel and end the thread when completed. </summary>
    private static Task RunSta(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await action(); completion.SetResult(); }
                catch (Exception ex) { completion.SetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    /// The <summary> page test does not perform gameplay; any calls will fail the test. </summary>
    private sealed class NoGameSwitcher : IPuloniaGenshinAccountSwitcher
    {
        /// <inheritdoc />
        public Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted, CancellationToken ct)
            => throw new InvalidOperationException("页面测试不应切换账户。");

        /// <inheritdoc />
        public Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
            => throw new InvalidOperationException("页面测试不应核验 UID。");

        /// <inheritdoc />
        public Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct)
            => throw new InvalidOperationException("页面测试不应读取 UID。");

        /// <inheritdoc />
        public Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId, CancellationToken ct)
            => throw new InvalidOperationException("页面测试不应采集图片。");
    }
}
