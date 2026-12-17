using System.IO;
using System.Threading;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.View.Controls;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;
using BetterGenshinImpact.ViewModel.Controls;
using BetterGenshinImpact.ViewModel.Pages;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.ServiceTests;

/// <summary>Use an independent STA message loop to verify account switching and in-place refresh without starting the main program or displaying the window. </summary>
public sealed class InventoryViewRefreshTests
{
    /// <summary> Switching to loading or saving display preferences after failed reading must not overwrite the latest retention limit. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Preferences_PreserveRetentionDuringFailedUidSwitch(bool duringLoading) => RunSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryViewTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var catalog = new InventoryCatalog();
            var store = new InventoryStore(catalog, root);
            var vm = new AccountRecordsInventoryViewModel(store, catalog, new InventoryIconCache());
            await vm.LoadPreferencesAsync();
            // Simulate other portal update settings so that the cache of this page also lags behind the disk.
            await store.ConfigureAsync(new() { RecentLimit = 10, SnapshotLimit = 30, EventLimit = 50000 });
            var loading = vm.SelectUidAsync("invalid-uid");
            if (!duringLoading) await loading;
            await vm.ToggleExpirationColumnCommand.ExecuteAsync(null);
            await loading;
            await vm.ToggleImageCacheCommand.ExecuteAsync(null);
            await vm.ToggleMissingIconRowNumbersCommand.ExecuteAsync(null);
            await vm.ToggleSourceNamesCommand.ExecuteAsync(null);
            await vm.ToggleSnapshotsCommand.ExecuteAsync(null);
            var settings = await store.GetSettingsAsync();
            Assert.Equal(10, settings.RecentLimit);
            Assert.Equal(30, settings.SnapshotLimit);
            Assert.Equal(50000, settings.EventLimit);
        }
        finally { Directory.Delete(root, true); }
    });

    /// <summary>
    /// The UID drop-down box comes from the Pulonia account directory: only the accounts that fill in the available UID of Koga House are listed, and the "name (UID)" is displayed, and the order is consistent with the account list;
    /// The current account of this instance is selected when opening it for the first time; the account is renamed and updated in place, and the same account is still selected after the UID is modified; the selection request on the account page takes priority; it prompts when there is no account.
    /// </summary>
    [Fact]
    public Task UidOptions_FollowAccountDirectory() => RunSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryViewTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var csv = Path.Combine(root, "items.csv");
            File.WriteAllText(csv, "item_name,material_type\n摩拉,货币\n");
            var catalog = new InventoryCatalog(csv);
            var store = new InventoryStore(catalog, Path.Combine(root, "records"));
            using var puloniaStore = new PuloniaTaskStore(Path.Combine(root, "pulonia"));
            var accounts = new PuloniaAccountService(puloniaStore, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
            // Test data: My account (no UID), B, C with the first digit being 0 (not supported by Koga House), D; the current account in this example is D
            var settings = await accounts.LoadAccountsAsync();
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" });
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "丙", Uid = "012345678" });
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "丁", Uid = "100000004" });
            settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
            await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, settings.Accounts[3].Id);
            var page = new AccountRecordsPageViewModel(store, new AccountRecordsInventoryViewModel(store, catalog, new InventoryIconCache()), accounts);

            await page.LoadCommand.ExecuteAsync(null);
            Assert.Equal(["乙（100000002）", "丁（100000004）"], page.UidOptions.Select(option => option.DisplayText));
            Assert.Equal("100000004", page.SelectedUid);
            Assert.False(page.HasNoAccounts);

            // Rename the account page to B and modify D's UID: B's option is renamed in place, but D is still selected and changed to the new UID.
            var first = page.UidOptions[0];
            settings = await accounts.LoadAccountsAsync();
            settings.Accounts[1].Name = "戊";
            settings.Accounts[3].Uid = "100000005";
            await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
            await page.LoadCommand.ExecuteAsync(null);
            Assert.Same(first, page.UidOptions[0]);
            Assert.Equal(["戊（100000002）", "丁（100000005）"], page.UidOptions.Select(option => option.DisplayText));
            Assert.Equal("100000005", page.SelectedUid);

            // The request to "Open Koga House" on the account page takes precedence over the original selection.
            page.RequestSelectUid("100000002");
            await page.LoadCommand.ExecuteAsync(null);
            Assert.Equal("100000002", page.SelectedUid);

            // When there is only "My Account" without UID, the list is empty and you are prompted to go to the account page to fill in the UID.
            settings = await accounts.LoadAccountsAsync();
            await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, settings.Accounts[0].Id);
            settings.Accounts.RemoveRange(1, settings.Accounts.Count - 1);
            await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
            await page.LoadCommand.ExecuteAsync(null);
            Assert.Empty(page.UidOptions);
            Assert.Null(page.SelectedUid);
            Assert.True(page.HasNoAccounts);
        }
        finally { Directory.Delete(root, true); }
    });

    /// <summary> Actual instantiation and layout of the Koga House page: The UID drop-down box is bound to the account option and displays "Name (UID)"; the "Manage Account" prompt is not displayed when there is an account, and is displayed when there is no account. </summary>
    [Fact]
    public Task Page_InstantiatesAndLaysOutAccountSelector() => RunSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryViewTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var csv = Path.Combine(root, "items.csv");
            File.WriteAllText(csv, "item_name,material_type\n摩拉,货币\n");
            var catalog = new InventoryCatalog(csv);
            var store = new InventoryStore(catalog, Path.Combine(root, "records"));
            using var puloniaStore = new PuloniaTaskStore(Path.Combine(root, "pulonia"));
            var accounts = await CreateAccountsAsync(puloniaStore, "100000002");
            var vm = new AccountRecordsPageViewModel(store, new AccountRecordsInventoryViewModel(store, catalog, new InventoryIconCache()), accounts);
            await vm.LoadCommand.ExecuteAsync(null);
            var page = new AccountRecordsPage(vm);
            // The local style in the tab template, BasedOn WPF-UI default style, requires the merged dictionary of App.xaml, and the entire page cannot be laid out during the test;
            // Only the UID selector and "Manage Account" prompt modified this time are laid out here. They have been instantiated during page construction.
            var selector = Assert.IsType<ComboBox>(page.FindName("UidSelector"));
            Layout(selector, 220, 34);
            Assert.Same(vm.UidOptions, selector.ItemsSource);
            Assert.Same(vm.UidOptions[0], selector.SelectedItem);
            Assert.Contains(VisualChildren(selector).OfType<TextBlock>(), text => text.Text == "账户 100000002（100000002）");
            var notice = Assert.Single(LogicalChildren(page).OfType<Border>()
                .Where(border => border.Child is DockPanel panel && panel.Children.OfType<TextBlock>().Any(text => text.Text.StartsWith("账户目录中还没有"))));
            Assert.Equal(Visibility.Collapsed, notice.Visibility);
            var manage = Assert.Single(((DockPanel)notice.Child).Children.OfType<Button>());
            Assert.Same(vm.ManageAccountsCommand, manage.Command);

            // Delete the only account with UID and re-read: the options are cleared, the prompt is visible and can be laid out
            var settings = await accounts.LoadAccountsAsync();
            settings.Accounts.RemoveAt(1);
            await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
            await vm.LoadCommand.ExecuteAsync(null);
            Layout(selector, 220, 34);
            Assert.Null(selector.SelectedItem);
            Assert.Equal(Visibility.Visible, notice.Visibility);
            Layout(notice, 800, 60);
            Assert.True(manage.ActualWidth > 0);
        }
        finally { Directory.Delete(root, true); }
    });

    /// <summary>There are multiple cards at the bottom of the actual layout, and the verification template buttons are bound to their respective cards and the current view model. </summary>
    [Fact]
    public Task NoticeCards_InstantiateAndBindIndependentActions() => RunSta(async () =>
    {
        var catalog = new InventoryCatalog();
        var vm = new AccountRecordsInventoryViewModel(new InventoryStore(catalog), catalog, new InventoryIconCache());
        vm.NoticeCards.Add(new() { Name = "材料", State = "Warning", Title = "提醒", Message = "历史错误已核实", CanArchive = true });
        vm.NoticeCards.Add(new() { Name = "材料", State = "Pending", Title = "增减待核实", Message = "+1" });
        vm.Status = "测试";
        var view = new AccountRecordsInventoryView { DataContext = vm };
        view.Measure(new Size(1000, 700));
        view.Arrange(new Rect(0, 0, 1000, 700));
        view.UpdateLayout();
        var cards = Assert.Single(VisualChildren(view).OfType<ItemsControl>().Where(control => ReferenceEquals(control.ItemsSource, vm.NoticeCards)));
        Assert.Equal(2, cards.Items.Count);
        // Multiple messages only reveal part of the next message to prevent the notification area from growing with the number of events.
        var scroll = Assert.Single(VisualChildren(view).OfType<ScrollViewer>().Where(control => ReferenceEquals(control.Content, cards)));
        var firstCard = Assert.IsAssignableFrom<FrameworkElement>(cards.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Equal(Math.Min(260, firstCard.ActualHeight * 1.2), scroll.MaxHeight, 1);
        var buttons = VisualChildren(cards).OfType<Button>().Where(button => Equals(button.Content, "归档")).ToArray();
        Assert.Equal(2, buttons.Length);
        Assert.All(buttons, button => Assert.Same(vm.ArchiveNoticeCardCommand, button.Command));
        Assert.Same(vm.NoticeCards[0], buttons[0].CommandParameter);
        Assert.Equal(Visibility.Visible, buttons[0].Visibility);
        Assert.Equal(Visibility.Collapsed, buttons[1].Visibility);
        // Switching between two items with multiple tooltips does not use the scroll position of the previous item.
        vm.NoticeRow = new AccountRecordsInventoryRow { Name = "材料" };
        view.UpdateLayout();
        scroll.ScrollToBottom();
        view.UpdateLayout();
        Assert.True(scroll.VerticalOffset > 0);
        vm.NoticeRow = new AccountRecordsInventoryRow { Name = "另一材料" };
        view.UpdateLayout();
        Assert.Equal(0, scroll.VerticalOffset);
        vm.NoticeCards.RemoveAt(1);
        view.UpdateLayout();
        Assert.Equal(260, scroll.MaxHeight);
        await Task.CompletedTask;
    });

    /// <summary>If the same account contains abnormal import, unchanged file time and existing loading tasks, the complete refresh after import cannot be skipped. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Import_RefreshesSameUidWithErrorsAndConcurrentLoad(bool loading) => RunSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryViewTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var csv = Path.Combine(root, "items.csv");
            File.WriteAllText(csv, "item_name,material_type\n摩拉,货币\n");
            var catalog = new InventoryCatalog(csv);
            var store = new InventoryStore(catalog, Path.Combine(root, "records"));
            const string uid = "100000001";
            var source = new AccountRecordSource { Reference = "scan", DisplayName = "scan" };
            var time = DateTimeOffset.UtcNow.AddHours(-1);
            await store.ReportAsync(uid, source, [new() { Name = "摩拉", Quantity = 10, RecordedAt = time.ToString("O") }]);
            var inventory = new AccountRecordsInventoryViewModel(store, catalog, new InventoryIconCache());
            using var puloniaStore = new PuloniaTaskStore(Path.Combine(root, "pulonia"));
            var page = new AccountRecordsPageViewModel(store, inventory, await CreateAccountsAsync(puloniaStore, uid)) { SelectedUid = uid };
            await inventory.SelectUidAsync(uid);
            var stamp = await store.GetInventoryUpdatedAtAsync(uid);
            var package = await store.ExportInventoryAsync(uid);
            var items = (JObject)package["accounts"]![uid]!["inventory"]!;
            items["摩拉"]![0]!["quantity"] = 20;
            items["摩拉"]![0]!["recordedAt"] = time.AddMinutes(1).ToString("O");
            items["未收录名称"] = items["摩拉"]!.DeepClone();
            var result = await store.ImportInventoryAsync(package, uid, false);
            Assert.Single(result.Accepted);
            Assert.Single(result.Rejected);
            // There is no change in simulation file time, and synchronization after import cannot rely solely on timestamp checking.
            File.SetLastWriteTimeUtc(Path.Combine(root, "records", uid, "inventory.json"), stamp);
            var previous = loading ? inventory.SelectUidAsync(uid) : Task.CompletedTask;
            await page.RefreshAfterImportAsync(uid);
            await previous;
            Assert.Equal(uid, page.SelectedUid);
            Assert.False(inventory.IsLoading);
            Assert.Equal(20, inventory.Rows.Single(row => row.Name == "摩拉").Quantity);
            Assert.True(inventory.Rows.Single(row => row.Name == "未收录名称").HasError);
        }
        finally { Directory.Delete(root, true); }
    });

    /// <summary> Actual instantiation and layout of the expired editing extension that already has a pop-up window in STA, without displaying the window or starting the main program. </summary>
    [Fact]
    public Task ExpirationEditor_InstantiatesAndLaysOutExistingDialog() => RunSta(async () =>
    {
        var catalog = new InventoryCatalog();
        var row = new AccountRecordsInventoryRow
        {
            Name = "须臾树脂", Quantity = 2,
            Expirations = [new() { Quantity = 1, ExpiresAt = DateTimeOffset.UtcNow.AddDays(2).ToString("O") }]
        };
        var vm = new AccountRecordsInventoryEditViewModel(new InventoryStore(catalog), catalog, "100000001", row,
            new Dictionary<string, string> { [row.Name] = "材料" });
        Assert.True(vm.ShowExpirationEditor);
        Assert.Single(vm.ExpirationRows);
        var dialog = new AccountRecordsInventoryEditDialog(vm);
        try
        {
            var content = (FrameworkElement)dialog.Content;
            content.Measure(new Size(460, 480));
            content.Arrange(new Rect(0, 0, 460, 480));
            content.UpdateLayout();
            Assert.True(content.ActualWidth > 0);
            var batches = Assert.Single(VisualChildren(content).OfType<ItemsControl>()
                .Where(control => ReferenceEquals(control.ItemsSource, vm.ExpirationRows)));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)batches.Parent).Visibility);
            var editor = Assert.Single(VisualChildren(batches).OfType<TextBox>()
                .Where(control => control.Text == vm.ExpirationRows[0].ExpiresAtText));
            Assert.Same(vm.ExpirationRows[0], editor.DataContext);
            var remove = Assert.Single(VisualChildren(batches).OfType<Button>()
                .Where(control => Equals(control.Content, "删除")));
            Assert.Same(vm.RemoveExpirationCommand, remove.Command);
            Assert.Same(vm.ExpirationRows[0], remove.CommandParameter);
            vm.AddExpirationCommand.Execute(null);
            Assert.Equal(2, vm.ExpirationRows.Count);
            remove.Command!.Execute(remove.CommandParameter);
            Assert.Single(vm.ExpirationRows);
        }
        finally { dialog.Close(); }
        await Task.CompletedTask;
    });

    /// <summary>Measure and arrange individual controls according to the given size and complete a layout. </summary>
    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    /// <summary>Traverse the logical tree established during page construction and does not trigger template application. </summary>
    private static IEnumerable<DependencyObject> LogicalChildren(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalChildren(child)) yield return descendant;
        }
    }

    /// <summary>Traverse the controls generated by the actual template and verify the internal binding of the template instead of only verifying the outer window size. </summary>
    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in VisualChildren(child)) yield return descendant;
        }
    }

    /// <summary> Refresh and synchronize the entire row and prompt the operation target, retain the row identity and sort key; failure to load the account cannot expose other account data. </summary>
    [Fact]
    public Task Refresh_KeepsIdentityAndRejectsMismatchedError() => RunSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryViewTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var csv = Path.Combine(root, "items.csv");
            File.WriteAllText(csv, "item_name,material_type\n摩拉,货币\n");
            var catalog = new InventoryCatalog(csv);
            var store = new InventoryStore(catalog, Path.Combine(root, "records"));
            var time = DateTimeOffset.UtcNow.AddHours(-1);
            const string uid = "100000001";
            var scan = new AccountRecordSource { Reference = "scan", DisplayName = "scan" };
            await store.ReportAsync(uid, scan, [new() { Name = "摩拉", Quantity = 10, RecordedAt = time.ToString("O") }]);
            var vm = new AccountRecordsInventoryViewModel(store, catalog, new InventoryIconCache());
            using var puloniaStore = new PuloniaTaskStore(Path.Combine(root, "pulonia"));
            var page = new AccountRecordsPageViewModel(store, vm, await CreateAccountsAsync(puloniaStore, uid)) { SelectedUid = uid };
            await vm.SelectUidAsync(uid);
            var row = Assert.Single(vm.Rows);
            var keys = row.SortValues;
            var collectionChanges = 0;
            vm.Rows.CollectionChanged += (_, _) => collectionChanges++;
            await store.ReportDeltaAsync(uid, scan, [new() { Name = "摩拉", Delta = 2, RecordedAt = time.AddMinutes(1).ToString("O") }]);
            await vm.RefreshTimeWarningsCommand.ExecuteAsync(null);
            Assert.Same(row, Assert.Single(vm.Rows));
            Assert.Equal(2m, row.PendingDelta);
            Assert.Equal("Pending", row.Event?.State);
            // Simulates returning repeatedly from other main pages: rows, sorting, filtering, and bottom prompts are used, and the loading mask is not shown.
            vm.SearchText = "摩拉";
            vm.ShowStatusCommand.Execute(row);
            var notice = vm.Status;
            var replacedContent = 0;
            var rowNotifications = 0;
            var loadingTransitions = 0;
            row.PropertyChanged += (_, args) =>
            {
                rowNotifications++;
                if (string.IsNullOrEmpty(args.PropertyName)) replacedContent++;
            };
            vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(vm.IsLoading) && vm.IsLoading) loadingTransitions++; };
            await page.LoadCommand.ExecuteAsync(null);
            await page.LoadCommand.ExecuteAsync(null);
            Assert.Same(row, Assert.Single(vm.Rows));
            Assert.Same(keys, row.SortValues);
            Assert.Same(row, vm.NoticeRow);
            Assert.Equal(notice, vm.Status);
            Assert.Equal("摩拉", vm.SearchText);
            Assert.Equal(0, collectionChanges);
            Assert.Equal(0, replacedContent);
            Assert.Equal(0, rowNotifications);
            Assert.Equal(0, loadingTransitions);
            var verified = await store.ReportAsync(uid, scan, [new()
            {
                Name = "摩拉", Quantity = 12, RecordedAt = time.AddMinutes(2).ToString("O")
            }]);
            Assert.Single(verified.Accepted);
            await page.LoadCommand.ExecuteAsync(null);
            Assert.Equal(12, row.Quantity);
            Assert.Null(row.PendingDelta);
            Assert.Same(keys, row.SortValues);
            Assert.Equal(0, collectionChanges);
            Assert.Equal(1, replacedContent);
            Assert.Equal(0, loadingTransitions);

            // New Error After refreshing the card, the old card cannot be discarded, nor can the inventory be changed.
            var old = new AccountRecordSource { Reference = "old", DisplayName = "old" };
            await store.ReportAsync(uid, old, [new() { Name = "摩拉", Quantity = 8, RecordedAt = time.ToString("O") }]);
            await vm.RefreshTimeWarningsCommand.ExecuteAsync(null);
            vm.ShowStatusCommand.Execute(row);
            var previousErrorCard = Assert.Single(vm.NoticeCards.Where(card => card.State == "Error"));
            Assert.True(previousErrorCard.CanResolve);
            await store.ReportDeltaAsync(uid, scan, [new() { Name = "摩拉", Delta = -100, RecordedAt = time.AddMinutes(3).ToString("O") }]);
            await vm.RefreshTimeWarningsCommand.ExecuteAsync(null);
            Assert.Equal("Delta", row.Event?.Kind);
            var currentErrorCard = Assert.Single(vm.NoticeCards.Where(card => card.State == "Error"));
            Assert.True(currentErrorCard.CanResolve);
            Assert.Equal(2, currentErrorCard.EventIds.Length);
            await vm.ResolveNoticeCardCommand.ExecuteAsync(previousErrorCard);
            var unchanged = (await store.LoadAsync(uid)).Inventory;
            Assert.Equal(12, unchanged.Items["摩拉"][0].Quantity);
            Assert.True(unchanged.Errors.ContainsKey("摩拉"));
            Assert.All(unchanged.Events.Where(item => currentErrorCard.EventIds.Contains(item.Id)), item => Assert.False(item.Archived));
            Assert.Equal(0, collectionChanges);

            // After verifying the old errors, new errors and increments are superimposed again. The archiving reminder can only affect this card.
            await store.ReportAsync(uid, scan, [new() { Name = "摩拉", Quantity = 12, RecordedAt = time.AddMinutes(4).ToString("O") }]);
            await store.ReportDeltaAsync(uid, scan, [new() { Name = "摩拉", Delta = 1, RecordedAt = time.AddMinutes(5).ToString("O") }]);
            await store.ReportDeltaAsync(uid, scan, [new() { Name = "摩拉", Delta = -100, RecordedAt = time.AddMinutes(6).ToString("O") }]);
            await vm.RefreshTimeWarningsCommand.ExecuteAsync(null);
            var warningCard = Assert.Single(vm.NoticeCards.Where(card => card.State == "Warning"));
            Assert.Contains(vm.NoticeCards, card => card.State == "Error");
            Assert.Contains(vm.NoticeCards, card => card.State == "Pending");
            await vm.ArchiveNoticeCardCommand.ExecuteAsync(warningCard);
            var archived = (await store.LoadAsync(uid)).Inventory;
            Assert.All(archived.Events.Where(item => warningCard.EventIds.Contains(item.Id)), item => Assert.True(item.Archived));
            Assert.Contains(archived.Events, item => item.State == "Error" && !item.Archived);
            Assert.Contains(archived.Events, item => item.State == "Pending" && !item.Archived);
            var staleErrorCard = Assert.Single(vm.NoticeCards.Where(card => card.State == "Error"));
            vm.CloseNoticeCommand.Execute(null);
            Assert.Empty(vm.NoticeCards);
            await vm.ArchiveNoticeCardCommand.ExecuteAsync(staleErrorCard);
            Assert.All((await store.LoadAsync(uid)).Inventory.Events.Where(item => staleErrorCard.EventIds.Contains(item.Id)), item => Assert.False(item.Archived));

            // Request the same target again while the first switch has not yet crossed Dispatcher.Yield and let the read fail.
            var first = vm.SelectUidAsync("invalid-uid");
            var second = vm.SelectUidAsync("invalid-uid");
            await Task.WhenAll(first, second);
            Assert.Empty(vm.Rows);
            Assert.Null(vm.NoticeRow);
            Assert.False(vm.IsLoading);
            Assert.Contains("库存读取失败", vm.Status);
            await vm.SelectUidAsync(uid);
            Assert.Equal(12, Assert.Single(vm.Rows).Quantity);
        }
        finally { Directory.Delete(root, true); }
    });

    /// <summary>Create an account directory in the given temporary Pulonia storage: "My Account" plus the account with the given UID, for the Komakariya page to read the UID list. </summary>
    private static async Task<PuloniaAccountService> CreateAccountsAsync(PuloniaTaskStore store, params string[] uids)
    {
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        foreach (var uid in uids)
            settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "账户 " + uid, Uid = uid });
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        return accounts;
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
}
