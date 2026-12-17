using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Account page: Use the account data in the temporary directory to construct the view model and page, and actually instantiate and layout the XAML in the STA thread.
/// Do not start the main program, do not display the window, and do not touch the game. Also verify the rules for cleaning up account pictures and running account portals when deleting accounts.
/// </summary>
public sealed class PuloniaAccountsPageTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not have access to the user’s real account and credentials. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>Display a list when there are multiple accounts. Each row contains the UID tail number, the current account and login information status of which instances, and the layout does not throw an exception. </summary>
    [Fact] public Task PageInstantiatesAndLaysOutWithMultipleAccounts() => RunSta(async () =>
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        // Test data: "My Account" plus two accounts with UIDs; the current account of Yunyuanshen instance "Small A" is "B"
        var settings = await accounts.LoadAccountsAsync();
        settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002", ListText = "138****0000" });
        settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "丙", Uid = "100000003", ServerTimeZone = PuloniaTaskServerTimeZone.Europe });
        settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
        await accounts.SetCurrentAccountAsync("webview:小号a", settings.Accounts[1].Id);

        await using var service = CreateService(store, accounts);
        var vm = CreatePage(store, accounts, service);
        await vm.LoadAsync(force: false);
        Assert.Equal(3, vm.Accounts.Count);
        Assert.True(vm.ShowAccountList);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal(settings.Accounts[0].Id, vm.CurrentAccountId);
        Assert.Equal(3, vm.CurrentAccountOptions.Count);
        Assert.Equal("主实例（本实例）", vm.Accounts[0].InstancesText);
        Assert.Equal("云原神 · 小号a", vm.Accounts[1].InstancesText);
        Assert.Equal("UID 尾号 0002", vm.Accounts[1].UidText);
        Assert.True(vm.Accounts[1].HasLoginProfile);
        Assert.False(vm.Accounts[2].HasLoginProfile);
        // The selected "My Account" does not have a UID and the switch cannot be tested.
        Assert.False(vm.TestSwitchCommand.CanExecute(null));

        var page = new PuloniaAccountsPage(vm);
        Layout(page, 1100, 720);
        Assert.True(page.ActualWidth > 0);
        var list = Assert.Single(VisualChildren(page).OfType<ListBox>().Where(box => ReferenceEquals(box.ItemsSource, vm.Accounts)));
        Assert.Equal(Visibility.Visible, ((FrameworkElement)list.Parent).Visibility);
        Assert.Equal(3, list.Items.Count);
        Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
        // Select the current account of this instance by account ID in the current account drop-down box at the top.
        var current = Assert.Single(VisualChildren(page).OfType<ComboBox>().Where(box => ReferenceEquals(box.ItemsSource, vm.CurrentAccountOptions)));
        Assert.Equal(settings.Accounts[0].Id, current.SelectedValue);

        // Select other accounts, switch to the "Login Information" tab, and then rearrange the layout. The draft modifications are marked as unsaved.
        vm.SelectedAccount = vm.Accounts[2];
        vm.SelectedDetailTabIndex = 1;
        Layout(page, 1100, 720);
        vm.Accounts[2].ListText = "139****1111";
        Assert.True(vm.HasUnsavedChanges);
        Assert.True(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.TestSwitchCommand.CanExecute(null));
        // Save after adjusting the order, write the directory in the new order, and clear the modifications.
        vm.MoveUpCommand.Execute(null);
        Assert.Equal("丙", vm.Accounts[1].Name);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.HasUnsavedChanges);
        var saved = await accounts.LoadAccountsAsync();
        Assert.Equal(["我的账户", "丙", "乙"], saved.Accounts.Select(account => account.Name));
        Assert.Equal("139****1111", saved.Accounts[1].ListText);

        // "Komaga House" tab: Actual instantiation and layout; the button is unavailable when there is no navigation in the test, and the description text changes with the UID of the selected account
        vm.SelectedDetailTabIndex = PuloniaAccountsPageViewModel.AccountRecordsTabIndex;
        Layout(page, 1100, 720);
        var open = Assert.Single(VisualChildren(page).OfType<Button>().Where(button => Equals(button.Content, "打开狛荷屋")));
        Assert.Same(vm.OpenAccountRecordsCommand, open.Command);
        Assert.False(open.IsEnabled);
        Assert.Equal("打开狛荷屋，查看 UID 100000003 的库存记录。", vm.AccountRecordsHint);
        vm.Accounts[1].Uid = "100000009";
        Assert.Equal("UID 有未保存的修改，请先保存，再打开狛荷屋。", vm.AccountRecordsHint);
        vm.SelectedAccount = vm.Accounts[0];
        Assert.StartsWith("这个账户还没有保存 UID", vm.AccountRecordsHint);
    });

    /// <summary>When there is only one account, the list will be closed and the details of the account will be displayed directly. The description at the top of the page will be as designed. </summary>
    [Fact] public Task PageCollapsesListWithSingleAccount() => RunSta(async () =>
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider("webview:小号a"));
        await using var service = CreateService(store, accounts);
        var vm = CreatePage(store, accounts, service);
        await vm.LoadAsync(force: false);
        Assert.True(vm.IsSingleAccount);
        Assert.Same(vm.Accounts[0], vm.SelectedAccount);
        Assert.StartsWith("只有一个账号时不需要任何设置。", vm.HeaderText);
        Assert.False(vm.DeleteAccountCommand.CanExecute(null));
        // Yuanyuanshen instance cannot be tested for switching
        Assert.True(vm.IsCloudInstance);
        Assert.Equal("云原神实例不能切换账户。", vm.TestSwitchHint);

        var page = new PuloniaAccountsPage(vm);
        Layout(page, 900, 640);
        var list = Assert.Single(VisualChildren(page).OfType<ListBox>().Where(box => ReferenceEquals(box.ItemsSource, vm.Accounts)));
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)list.Parent).Visibility);
        // The name input box of the details is bound to a unique account
        Assert.Contains(VisualChildren(page).OfType<TextBox>(), box => box.Text == PuloniaGenshinAccountProfile.MyAccountName);
    });

    /// <summary>After deleting an account, the account pictures that are no longer referenced by it (including the replaced old pictures) will also be deleted, and the pictures of other accounts will be retained. </summary>
    [Fact] public async Task RemovingAccountDeletesItsUnreferencedImages()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        var target = new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" };
        var other = new PuloniaGenshinAccountProfile { Name = "丙", Uid = "100000003" };
        var oldImage = await store.CreateAccountImageAsync(target.Id, [1, 2, 3]);
        target.ImagePath = await store.CreateAccountImageAsync(target.Id, [4, 5, 6]);
        other.ImagePath = await store.CreateAccountImageAsync(other.Id, [7, 8, 9]);
        settings.Accounts.Add(target);
        settings.Accounts.Add(other);
        settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
        Assert.Null(await accounts.CheckAccountRemovalAsync(target.Id));

        settings.Accounts.RemoveAll(account => account.Id == target.Id);
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        Assert.False(File.Exists(store.GetAccountImagePath(oldImage)));
        Assert.False(File.Exists(store.GetAccountImagePath(target.ImagePath!)));
        Assert.True(File.Exists(store.GetAccountImagePath(other.ImagePath!)));
    }

    /// <summary>Run account entry: not displayed when there is only one account and following the current account; only accounts with UID can be specified; prompts when the specified account is unavailable. </summary>
    [Fact] public void RunAccountRulesMatchBothPages()
    {
        var my = PuloniaGenshinAccountProfile.CreateMyAccount(PuloniaTaskServerTimeZone.UtcPlus8);
        var alt = new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" };
        Assert.False(PuloniaRunAccountText.ShouldShow(null, 1));
        Assert.True(PuloniaRunAccountText.ShouldShow(null, 2));
        Assert.True(PuloniaRunAccountText.ShouldShow(alt.Id, 1));
        var options = PuloniaRunAccountText.BuildOptions([my, alt]);
        Assert.Equal([PuloniaRunAccountText.FollowCurrentKey, alt.Id], options.Select(option => option.Key));
        Assert.False(PuloniaRunAccountText.CanSpecify(my.Id, [my, alt]));
        Assert.True(PuloniaRunAccountText.CanSpecify(alt.Id, [my, alt]));
        Assert.Equal("运行账户：跟随当前账户", PuloniaRunAccountText.Describe(null, [my, alt]));
        Assert.Equal("运行账户：乙", PuloniaRunAccountText.Describe(alt.Id, [my, alt]));
        Assert.Null(PuloniaRunAccountText.GetProblem(alt.Id, [my, alt]));
        Assert.Contains("已删除", PuloniaRunAccountText.GetProblem("acc_missing", [my]));
        Assert.Contains("没有 UID", PuloniaRunAccountText.GetProblem(my.Id, [my]));
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Create a task service without an executor and without touching the game (the queue is empty and no operations will be performed); the account page only uses it to construct an editing session. </summary>
    private static PuloniaTaskService CreateService(PuloniaTaskStore store, IPuloniaAccountService accounts)
        => new(store, new PuloniaTaskBuilder(store), [], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts);

    /// <summary>Establish the account page view model: the editing session and the page share the same account service, and the game operation is replaced with an empty implementation that will fail the test. </summary>
    private static PuloniaAccountsPageViewModel CreatePage(PuloniaTaskStore store, IPuloniaAccountService accounts,
        IPuloniaTaskService service)
        => new(accounts, store, new PuloniaGameTaskCoordinator(null!), new NoGameSwitcher(),
            new PuloniaPlanEditingSession(store, new PuloniaTaskClipboardService(), service, new PuloniaTaskResourceCatalog(), accounts));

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
