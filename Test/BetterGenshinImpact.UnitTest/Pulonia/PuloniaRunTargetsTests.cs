using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Controls;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// "Run on" shared by the task planning page and the new one-stop page (Coordinated Design 9.4): default instance rules, display conditions, single and multiple selections, restoration of defaults after sub-instances go offline,
/// Summary text, when multiple-select is submitted, the instance is locally enqueued, the sub-instance is delivered once each through the stand-in channel, and the actual instantiation and layout of the view in the STA thread.
/// The sub-instance endpoint is directly provided by the test, and the recorded avatar channel is issued to return the running ID. The main program is not started, the window is not displayed, the real instance is not connected, and the game is not touched.
/// </summary>
public sealed class PuloniaRunTargetsTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not have access to users’ real accounts and plans. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>The instance key of the main instance (this instance). </summary>
    private const string Primary = PuloniaInstanceKey.Primary;

    /// <summary>Simulated online Yunyuan Shenzi instance "A". </summary>
    private static readonly InstanceEndpoint ChildA = new()
    {
        InstanceType = BetterGiInstanceType.WebView, ProcessId = 2001, WindowsSessionId = 1, InstanceName = "A"
    };

    /// <summary>Simulated online Yunyuan Shenzi instance "B". </summary>
    private static readonly InstanceEndpoint ChildB = new()
    {
        InstanceType = BetterGiInstanceType.WebView, ProcessId = 2002, WindowsSessionId = 1, InstanceName = "B"
    };

    /// <summary>Instance key of sub-instance "A" (instance name converted to lower case). </summary>
    private static readonly string KeyA = PuloniaInstanceKey.ForWebView("A");

    /// <summary>The instance key of sub-instance "B" (the instance name is converted to lowercase). </summary>
    private static readonly string KeyB = PuloniaInstanceKey.ForWebView("B");

    /// <summary>
    /// Default instance: When specifying an account, the current account selected is the first instance of the account (this instance is at the first place); if there is no match, this instance is selected;
    /// Select this instance when following the current account, even if the current account of other instances is "undetermined".
    /// </summary>
    [Fact]
    public void DefaultTargetKey_FollowsPlanAccountRules()
    {
        (string, string?)[] instances = [(Primary, "acc_my"), (KeyA, "acc_alt"), (KeyB, "acc_alt")];

        // 1. Specify account: the current account is the first instance of this account
        Assert.Equal(KeyA, PuloniaRunTargetsViewModel.GetDefaultTargetKey("acc_alt", instances, Primary));
        Assert.Equal(Primary, PuloniaRunTargetsViewModel.GetDefaultTargetKey("acc_my", instances, Primary));
        // 2. The current account without an instance is this account: this instance
        Assert.Equal(Primary, PuloniaRunTargetsViewModel.GetDefaultTargetKey("acc_none", instances, Primary));
        // 3. Follow the current account: this example; the "undetermined" (null) current account cannot be mismatched with "Follow the current account" (null)
        Assert.Equal(Primary, PuloniaRunTargetsViewModel.GetDefaultTargetKey(null, instances, Primary));
        Assert.Equal(Primary, PuloniaRunTargetsViewModel.GetDefaultTargetKey(null, [(Primary, "acc_my"), (KeyA, null)], Primary));
    }

    /// <summary>
    /// Display conditions: Hide before first reading and when there is no online sub-instance, with only one item for this instance; displayed when there is an online sub-instance, each item is "Instance Name - Current Account".
    /// </summary>
    [Fact]
    public async Task Choice_IsVisibleOnlyWithOnlineChildren()
    {
        await using var context = await Context.CreateAsync(_directory);

        // 1. There are sub-instances: hidden before reading for the first time, and listing this instance and online sub-instances after reading
        var withChildren = context.CreateTargets(() => [ChildA, ChildB]);
        Assert.False(withChildren.IsChoiceVisible);
        Assert.True(Assert.Single(withChildren.Options) is { IsLocal: true, IsSelected: true, InstanceKey: Primary });
        await withChildren.RefreshAsync();
        Assert.True(withChildren.IsChoiceVisible);
        Assert.Equal([Primary, KeyA, KeyB], withChildren.Options.Select(option => option.InstanceKey));
        Assert.Equal(["主实例 — 我的账户", "云原神 · A — 乙", "云原神 · B — 我的账户"],
            withChildren.Options.Select(option => option.Display));
        Assert.Equal([true, false, false], withChildren.Options.Select(option => option.IsLocal));
        // The account directory has two accounts, and the current account can be modified on the spot.
        Assert.All(withChildren.Options, option => Assert.True(option.CanChangeAccount));
        Assert.Equal(string.Empty, withChildren.Message);

        // 2. Main instance but no online child instances: hidden
        var noChildren = context.CreateTargets(() => []);
        await noChildren.RefreshAsync();
        Assert.False(noChildren.IsChoiceVisible);
        Assert.Single(noChildren.Options);

        // 3. Not the main instance (cannot be delivered): hidden
        var notRoot = context.CreateTargets(null);
        await notRoot.RefreshAsync();
        Assert.False(notRoot.IsChoiceVisible);
        Assert.Single(notRoot.Options);
    }

    /// <summary>
    /// Plans for specified accounts can only be selected individually: the current account selected by default is the instance of that account, and checking one will cancel the others; after the selected instance goes offline, it will be restored to the default according to the rules.
    /// </summary>
    [Fact]
    public async Task SpecifiedAccountPlan_IsSingleSelect_AndRestoresDefaultWhenSelectedGoesOffline()
    {
        await using var context = await Context.CreateAsync(_directory);
        var children = new List<InstanceEndpoint> { ChildA, ChildB };
        var vm = context.CreateTargets(() => children);
        await vm.RefreshAsync();

        // 1. Specify "B": single choice, A whose current account is B is selected by default
        vm.SetPlan("plan-specified", context.Alt.Id);
        Assert.False(vm.IsMultiSelect);
        Assert.All(vm.Options, option => Assert.False(option.IsMultiSelect));
        Assert.StartsWith("计划指定了运行账户", vm.HintText);
        Assert.Equal([KeyA], SelectedKeys(vm));
        Assert.Equal("运行于：云原神 · A", vm.SummaryText);

        // 2. Check this instance to cancel A, and then check B to cancel this instance.
        vm.Options[0].IsSelected = true;
        Assert.Equal([Primary], SelectedKeys(vm));
        vm.Options[2].IsSelected = true;
        Assert.Equal([KeyB], SelectedKeys(vm));
        Assert.Equal("运行于：云原神 · B", vm.SummaryText);
        // The user's selections are retained across refreshes of the instance collection unchanged
        await vm.RefreshAsync();
        Assert.Equal([KeyB], SelectedKeys(vm));

        // 3. B goes offline: The selected items are removed along with the options and restored to default according to the rules (the current account is B's A)
        children.Remove(ChildB);
        await vm.RefreshAsync();
        Assert.Equal([Primary, KeyA], vm.Options.Select(option => option.InstanceKey));
        Assert.Equal([KeyA], SelectedKeys(vm));
        Assert.Equal("运行于：云原神 · A", vm.SummaryText);
    }

    /// <summary>
    /// Multiple selections can be made to follow the plan of the current account: only this instance is selected by default, and multiple instances can be selected at the same time; only the remaining instances will be restored to default after they are offline; a summary prompt will appear when all are cancelled.
    /// </summary>
    [Fact]
    public async Task FollowCurrentAccountPlan_IsMultiSelect_AndSummaryListsSelectedInstances()
    {
        await using var context = await Context.CreateAsync(_directory);
        var children = new List<InstanceEndpoint> { ChildA, ChildB };
        var vm = context.CreateTargets(() => children);
        await vm.RefreshAsync();

        // 1. Follow the current account: multiple selections, only this instance is selected by default
        vm.SetPlan("plan-follow", null);
        Assert.True(vm.IsMultiSelect);
        Assert.All(vm.Options, option => Assert.True(option.IsMultiSelect));
        Assert.StartsWith("计划跟随当前账户", vm.HintText);
        Assert.Equal([Primary], SelectedKeys(vm));
        Assert.Equal("运行于：主实例", vm.SummaryText);

        // 2. Then check A and B: all three are selected, and the summary is listed in order of options.
        vm.Options[1].IsSelected = true;
        vm.Options[2].IsSelected = true;
        Assert.Equal([Primary, KeyA, KeyB], SelectedKeys(vm));
        Assert.Equal("运行于：主实例、云原神 · A、云原神 · B", vm.SummaryText);
        await vm.RefreshAsync();
        Assert.Equal([Primary, KeyA, KeyB], SelectedKeys(vm));

        // 3. Only B is left, B is offline: no valid selection, restore to default (this example)
        vm.Options[0].IsSelected = false;
        vm.Options[1].IsSelected = false;
        Assert.Equal("运行于：云原神 · B", vm.SummaryText);
        children.Remove(ChildB);
        await vm.RefreshAsync();
        Assert.Equal([Primary], SelectedKeys(vm));
        Assert.Equal("运行于：主实例", vm.SummaryText);

        // 4. Cancel all: summary prompt selection
        vm.Options[0].IsSelected = false;
        Assert.Empty(SelectedKeys(vm));
        Assert.Equal("运行于：请选择实例", vm.SummaryText);

        // 5. Change plans and restore default selections
        vm.SetPlan("plan-other", null);
        Assert.Equal([Primary], SelectedKeys(vm));
    }

    /// <summary>
    /// Submission target: When the component is hidden, it is only submitted to this instance; when it is not the currently displayed plan (for example, running directly from the plan card), the default instance is taken according to the running account setting of the plan.
    /// </summary>
    [Fact]
    public async Task Targets_UseDefaultForOtherPlans_AndLocalWhenHidden()
    {
        await using var context = await Context.CreateAsync(_directory);
        var vm = context.CreateTargets(() => [ChildA]);
        await vm.RefreshAsync();
        vm.SetPlan("plan-shown", null);
        vm.Options[1].IsSelected = true;
        var shown = CreateDocument(context, "plan-shown", null);
        Assert.Equal([Primary, KeyA], vm.GetTargets(shown).Select(target => target.InstanceKey));

        // 1. Other plans: When specifying "B", it is A whose current account is B, and when following the current account, it is this instance
        Assert.Equal([KeyA], vm.GetTargets(CreateDocument(context, "plan-other", context.Alt.Id)).Select(target => target.InstanceKey));
        Assert.Equal([Primary], vm.GetTargets(CreateDocument(context, "plan-other", null)).Select(target => target.InstanceKey));

        // 2. There is no online sub-instance (component is hidden): only submit to this instance
        var hidden = context.CreateTargets(() => []);
        await hidden.RefreshAsync();
        var target = Assert.Single(hidden.GetTargets(CreateDocument(context, "plan-other", context.Alt.Id)));
        Assert.True(target.IsLocal);
    }

    /// <summary>
    /// Multi-select submission: When this instance and sub-instance A are selected, this instance is added to the queue locally once, A is delivered once through the delivery channel (with the saved revision number), and the results are returned by instance.
    /// </summary>
    [Fact]
    public async Task Submit_LocalAndChild_EnqueuesLocallyAndDispatchesOnce()
    {
        await using var context = await Context.CreateAsync(_directory);
        var document = await context.AddPlanAsync();
        var vm = context.CreateTargets(() => [ChildA]);
        await vm.RefreshAsync();
        vm.SetPlan(document.Id, null);
        vm.Options.Single(option => option.InstanceKey == KeyA).IsSelected = true;
        IReadOnlyList<PuloniaRunTargetOptionViewModel>? confirmed = null;
        vm.ConfirmTargetsAsync = (_, targets) =>
        {
            confirmed = targets;
            return Task.FromResult<PuloniaRunTargetConfirmation?>(PuloniaRunTargetConfirmation.Proceed);
        };

        var results = await vm.SubmitAsync(document);

        // 1. Confirm that the extension point receives two selected instances; the results are returned by instance and both have been submitted.
        Assert.Equal([Primary, KeyA], confirmed!.Select(target => target.InstanceKey));
        Assert.Equal([("主实例", true), ("云原神 · A", false)], results.Select(result => (result.InstanceName, result.IsLocal)));
        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error));
        // 2. This instance joins the queue locally once and completes the execution.
        var local = await context.Service.WaitForCompletionAsync(results[0].RunId!).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, local.Status);
        Assert.Equal(Primary, local.Instance);
        Assert.Equal(results[0].RunId, Assert.Single(await context.Service.ListRunsAsync()).RunId);
        // 3. The sub-instance is delivered once through the channel, with the revision number on the disk; the client starts tracking after the delivery
        var submitted = Assert.Single(context.Transport.Submissions);
        Assert.Same(ChildA, submitted.Target);
        Assert.Equal((document.Id, document.Revision, results[1].RunId), (submitted.Request.PlanId, submitted.Request.PlanRevision, submitted.RunId));
        var tracked = Assert.Single(context.Dispatcher.ListRuns());
        Assert.Equal((results[1].RunId, KeyA), (tracked.RunId, tracked.Instance));
    }

    /// <summary>When the confirmation extension point returns false, it will not be submitted to any instance; when no instance is selected, the pop-up layer prompt will be expanded, and the confirmation extension point will not be called. </summary>
    [Fact]
    public async Task Submit_DeclinedOrNothingSelected_DoesNotSubmit()
    {
        await using var context = await Context.CreateAsync(_directory);
        var document = await context.AddPlanAsync();
        var vm = context.CreateTargets(() => [ChildA]);
        await vm.RefreshAsync();
        vm.SetPlan(document.Id, null);
        vm.Options[1].IsSelected = true;
        var confirmCalls = 0;
        vm.ConfirmTargetsAsync = (_, _) =>
        {
            confirmCalls++;
            return Task.FromResult<PuloniaRunTargetConfirmation?>(null);
        };

        // 1. Confirmation failed: neither join the team nor be issued
        Assert.Empty(await vm.SubmitAsync(document));
        Assert.Equal(1, confirmCalls);
        Assert.Empty(context.Transport.Submissions);
        Assert.Empty(context.Dispatcher.ListRuns());
        Assert.Empty(await context.Service.ListRunsAsync());

        // 2. No instance is selected: prompt and expand without calling the confirmation extension point; prompt to clear after reselecting
        foreach (var option in vm.Options)
            option.IsSelected = false;
        Assert.Empty(await vm.SubmitAsync(document));
        Assert.Equal(1, confirmCalls);
        Assert.True(vm.IsOpen);
        Assert.Equal("请至少选择一个实例。", vm.Message);
        Assert.True(vm.HasMessage);
        vm.Options[0].IsSelected = true;
        Assert.False(vm.HasMessage);
        Assert.Empty(context.Transport.Submissions);
    }

    /// <summary>
    /// View: "Run on" is actually instantiated and laid out in the STA thread, and the button displays a summary when it is collapsed; the option list in the pop-up layer (without opening the pop-up window) is laid out separately,
    /// A checkbox is displayed in each row for multi-selection, and a radio button is displayed for single-selection. The checked state is consistent with the view model.
    /// </summary>
    [Fact]
    public Task View_InstantiatesAndLaysOut() => RunSta(async () =>
    {
        await using var context = await Context.CreateAsync(_directory);
        var vm = context.CreateTargets(() => [ChildA]);
        await vm.RefreshAsync();
        vm.SetPlan("plan-view", null);

        // 1. Collapsed state: button displays summary
        var view = new PuloniaRunTargetsView { DataContext = vm };
        Layout(view, 280, 40);
        Assert.True(view.ActualWidth > 0);
        Assert.Contains(VisualChildren(view).OfType<TextBlock>(), text => text.Text == "运行于：主实例");

        // 2. Options list in the pop-up layer: display check boxes when multiple selections are made
        var items = Assert.Single(LogicalDescendants(view).OfType<ItemsControl>()
            .Where(control => ReferenceEquals(control.ItemsSource, vm.Options)));
        Layout(items, 460, 200);
        var checkBoxes = VisualChildren(items).OfType<CheckBox>().ToArray();
        Assert.Equal(2, checkBoxes.Length);
        Assert.All(checkBoxes, box => Assert.Equal(Visibility.Visible, box.Visibility));
        Assert.Equal([true, false], checkBoxes.Select(box => box.IsChecked == true));
        Assert.All(VisualChildren(items).OfType<RadioButton>(), radio => Assert.Equal(Visibility.Collapsed, radio.Visibility));

        // 3. Specify account: Change to radio button, select A whose current account is B
        vm.SetPlan("plan-view-specified", context.Alt.Id);
        Layout(items, 460, 200);
        var radios = VisualChildren(items).OfType<RadioButton>().ToArray();
        Assert.Equal(2, radios.Length);
        Assert.All(radios, radio => Assert.Equal(Visibility.Visible, radio.Visibility));
        Assert.Equal([false, true], radios.Select(radio => radio.IsChecked == true));
    });

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Measure and arrange according to the given size, and complete a layout. </summary>
    /// <param name="element">The element to be laid out</param>
    /// <param name="width">Available width</param>
    /// <param name="height">Available height</param>
    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    /// <summary>Traverse the controls generated by the actual template and verify the internal bindings of the template instead of just verifying the outer dimensions. </summary>
    /// <param name="parent">Start</param>
    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in VisualChildren(child)) yield return descendant;
        }
    }

    /// <summary>Traverse the logical tree; when the pop-up layer is not opened, its content is not in the visual tree and can only be found through the logical tree. </summary>
    /// <param name="parent">Start</param>
    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalDescendants(child)) yield return descendant;
        }
    }

    /// <summary> Provide the WPF scheduling context to the asynchronous ViewModel and end the thread when completed. </summary>
    /// <param name="action">Test content executed on STA thread</param>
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

    /// <summary>Select the instance key of the instance in order of options. </summary>
    /// <param name="vm"> "Running on" </param>
    private static string[] SelectedKeys(PuloniaRunTargetsViewModel vm)
        => vm.Options.Where(option => option.IsSelected).Select(option => option.InstanceKey).ToArray();

    /// <summary> Create an unsaved plan document that is only used to read the plan ID and run account settings. </summary>
    /// <param name="context">Test device</param>
    /// <param name="planId">Plan ID</param>
    /// <param name="accountId">Run account settings; empty means follow the current account </param>
    private static PuloniaTaskPlanDocumentViewModel CreateDocument(Context context, string planId, string? accountId)
        => new(new PuloniaTaskPlan { Id = planId, Name = planId, AccountId = accountId, RootTask = new PuloniaTask { Name = "根" } },
            [], context.Session.Clipboard, isNew: true);

    /// <summary>
    /// Test device: The account directory has "My Account" and "B", and the current account of sub-instance A is B; the editing session uses pure C# task service and record delivery channel.
    /// </summary>
    private sealed class Context : IAsyncDisposable
    {
        /// <summary>Shared Pulonia storage. </summary>
        public required PuloniaTaskStore Store { get; init; }

        /// <summary>The task service of the main instance performs local enqueuing operations. </summary>
        public required PuloniaTaskService Service { get; init; }

        /// <summary>Record the stand-in channel that issued the request. </summary>
        public required RecordingRunTransport Transport { get; init; }

        /// <summary>The client delivered by the master instance. </summary>
        public required PuloniaRunDispatcher Dispatcher { get; init; }

        /// <summary>Edit session. </summary>
        public required PuloniaPlanEditingSession Session { get; init; }

        /// <summary>Account "B" with UID, the current account of sub-instance A. </summary>
        public required PuloniaGenshinAccountProfile Alt { get; init; }

        /// <summary>
        /// Create the device.
        /// </summary>
        /// <param name="directory">Test Directory</param>
        public static async Task<Context> CreateAsync(string directory)
        {
            var store = new PuloniaTaskStore(directory);
            var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(Primary));
            // 1. Account directory: add "B" to my account; A's current account is B, and B is initialized to the first account when it is read for the first time.
            var settings = await accounts.LoadAccountsAsync();
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" });
            settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
            var alt = settings.Accounts[1];
            await accounts.SetCurrentAccountAsync(KeyA, alt.Id);

            // 2. Task service, client delivery and editing session of the main instance
            var service = new PuloniaTaskService(store, new PuloniaTaskBuilder(store),
                [new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())], new PuloniaGameTaskCoordinator(null!),
                new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts);
            var transport = new RecordingRunTransport();
            var dispatcher = new PuloniaRunDispatcher(() => transport);
            var session = new PuloniaPlanEditingSession(store, new PuloniaTaskClipboardService(), service,
                new PuloniaTaskResourceCatalog(), accounts, dispatcher);
            return new Context
            {
                Store = store, Service = service, Transport = transport, Dispatcher = dispatcher, Session = session, Alt = alt
            };
        }

        /// <summary>Creates "Run on" with the specified online sub-instance source. </summary>
        /// <param name="listChildren"> is listed in online sub-instances; empty means it is not the main instance </param>
        public PuloniaRunTargetsViewModel CreateTargets(Func<IReadOnlyList<InstanceEndpoint>>? listChildren)
            => new(Session, listChildren);

        /// <summary>Save a plan with just the C# summation node and place it directly into the session's normal plan list. </summary>
        public async Task<PuloniaTaskPlanDocumentViewModel> AddPlanAsync()
        {
            var plan = await Store.SavePlanAsync(new PuloniaTaskPlan
            {
                Name = "运行于",
                RootTask = new PuloniaTask
                {
                    Name = "根",
                    Children = [new PuloniaTask { Name = "计算", TaskType = "csharp",
                        Parameters = new JObject { ["operation"] = "sample.sum", ["values"] = new JArray(1, 2) } }]
                }
            });
            var document = new PuloniaTaskPlanDocumentViewModel(plan, [], Session.Clipboard, isNew: false);
            document.SetDefinitions(Service.Definitions);
            Session.Documents.Add(document);
            return document;
        }

        /// <summary>Release task services and storage. </summary>
        public async ValueTask DisposeAsync()
        {
            await Service.DisposeAsync();
            Store.Dispose();
        }
    }

    /// <summary>
    /// Record the stand-in channel for issuing requests: the sub-instance immediately accepts and returns the new run ID; this test does not stop or report the run.
    /// </summary>
    private sealed class RecordingRunTransport : IPuloniaRunTransport
    {
        /// <summary>Protect <see cref="_submissions"/>. </summary>
        private readonly object _gate = new();

        /// <summary>Received delivery requests and returned running IDs, in order of arrival. </summary>
        private readonly List<(InstanceEndpoint Target, PuloniaRunSubmitRequest Request, string RunId)> _submissions = [];

        /// <summary>Snapshot of delivery request received. </summary>
        public (InstanceEndpoint Target, PuloniaRunSubmitRequest Request, string RunId)[] Submissions
        {
            get
            {
                lock (_gate)
                    return [.. _submissions];
            }
        }

        /// <inheritdoc />
        public event Action<InstanceEndpoint>? ChildInstanceDisconnected { add { } remove { } }

        /// <inheritdoc />
        public event Action? RootConnected { add { } remove { } }

        /// <inheritdoc />
        public Task<PuloniaRunSubmitResponse> SubmitRunAsync(InstanceEndpoint target, PuloniaRunSubmitRequest request, CancellationToken ct)
        {
            var runId = PuloniaId.NewRunId(DateTimeOffset.Now);
            lock (_gate)
                _submissions.Add((target, request, runId));
            return Task.FromResult(new PuloniaRunSubmitResponse { RunId = runId });
        }

        /// <inheritdoc />
        public Task CancelRunAsync(InstanceEndpoint target, PuloniaRunCancelRequest request, CancellationToken ct)
            => throw new InvalidOperationException("本测试不停止下发的运行。");

        /// <inheritdoc />
        public Task ReportRunChangedAsync(PuloniaRunChangedReport report, CancellationToken ct)
            => throw new InvalidOperationException("主实例不上报运行状态。");
    }
}
