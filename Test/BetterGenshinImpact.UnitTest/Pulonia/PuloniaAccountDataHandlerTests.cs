using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Extension points for account directories and other modules that store data by UID (such as Komahaya): check UID modification before saving, and do not save if rejected;
/// After saving, the data will be renamed along with the UID and deleted along with the account. If it fails, it will only be returned as a warning and the directory will not be rolled back. Replace the real module with a double that records calls.
/// </summary>
public sealed class PuloniaAccountDataHandlerTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not have access to the user’s real account and credentials. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>When modifying the UID, check first and then save. After successful saving, the name change will be notified and completed before the "account directory has changed" event. </summary>
    [Fact] public async Task UidChangeIsCheckedThenRenamedAfterSave()
    {
        using var store = new PuloniaTaskStore(_directory);
        var handler = new RecordingHandler(store);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [handler]);
        var settings = await AddAccountAsync(accounts, "乙", "100000002");
        var renamedBeforeEvent = false;
        accounts.AccountsChanged += (_, _) => renamedBeforeEvent = handler.Renamed.Count == 1;

        settings.Accounts[1].Uid = "100000003";
        var result = await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());

        Assert.Equal([("100000002", (string?)"100000003")], handler.Checked);
        Assert.Equal([("100000002", "100000003")], handler.Renamed);
        // The directory has been saved as a new UID when renamed
        Assert.Equal(["100000003"], handler.SavedUidsAtRename);
        Assert.True(renamedBeforeEvent);
        Assert.Null(result.DataWarning);
        Assert.Empty(handler.Removed);
    }

    /// <summary>The associated data module throws out the reason with account name when rejecting UID modification. The account directory is not saved and the name change is not notified. </summary>
    [Fact] public async Task RejectedUidChangeDoesNotSave()
    {
        using var store = new PuloniaTaskStore(_directory);
        var handler = new RecordingHandler { Rejection = "UID 100000003 已有测试数据，不能改为这个 UID。" };
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [handler]);
        var settings = await AddAccountAsync(accounts, "乙", "100000002");
        var revision = settings.Revision;

        settings.Accounts[1].Uid = "100000003";
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>()));

        Assert.Contains("乙", error.Message);
        Assert.Contains("已有测试数据", error.Message);
        var saved = await accounts.LoadAccountsAsync();
        Assert.Equal(revision, saved.Revision);
        Assert.Equal("100000002", saved.Accounts[1].Uid);
        Assert.Empty(handler.Renamed);
    }

    /// <summary>After deleting an account with a UID, you will be notified to delete its data; when you only change the name or server, the UID will not be checked. </summary>
    [Fact] public async Task RemovedAccountDataIsDeletedAfterSave()
    {
        using var store = new PuloniaTaskStore(_directory);
        var handler = new RecordingHandler();
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [handler]);
        var settings = await AddAccountAsync(accounts, "乙", "100000002");
        settings.Accounts[1].Name = "丙";
        settings = (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
        Assert.Empty(handler.Checked);

        settings.Accounts.RemoveAt(1);
        var result = await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());

        Assert.Equal(["100000002"], handler.Removed);
        Assert.Null(result.DataWarning);
        Assert.Single((await accounts.LoadAccountsAsync()).Accounts);
    }

    /// <summary>If the rename fails after saving, the directory will remain saved, and the saving result will have a warning indicating which account and which type of data could not be processed. </summary>
    [Fact] public async Task RenameFailureIsReturnedAsWarning()
    {
        using var store = new PuloniaTaskStore(_directory);
        var handler = new RecordingHandler { RenameFailure = new IOException("文件被占用") };
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [handler]);
        var settings = await AddAccountAsync(accounts, "乙", "100000002");

        settings.Accounts[1].Uid = "100000003";
        var result = await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());

        Assert.Equal("100000003", (await accounts.LoadAccountsAsync()).Accounts[1].Uid);
        Assert.NotNull(result.DataWarning);
        Assert.Contains("“乙”的测试数据", result.DataWarning);
        Assert.Contains("文件被占用", result.DataWarning);
    }

    /// <summary>
    /// Before deletion, list the data that will actually be deleted (overall design 4.1): credentials, pictures that are no longer referenced (including old pictures that have been replaced), completion records,
    /// Data reported by the boss reward entries and related modules that have a number of times; items without data are not listed, and accounts that are not in the directory have no impact.
    /// </summary>
    [Fact] public async Task RemovalImpactListsActualData()
    {
        using var store = new PuloniaTaskStore(_directory) { CredentialVault = new MemoryCredentialVault() };
        var handler = new RecordingHandler();
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary), [handler]);
        var settings = await accounts.LoadAccountsAsync();
        var my = settings.Accounts[0];
        var target = new PuloniaGenshinAccountProfile { Name = "乙", Uid = "100000002" };
        await store.CreateAccountImageAsync(target.Id, [1, 2, 3]);
        target.ImagePath = await store.CreateAccountImageAsync(target.Id, [4, 5, 6]);
        settings.Accounts.Add(target);
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)> { [target.Id] = ("user", "secret") });

        // 1. Newly created account: only credentials and two pictures
        var fresh = await accounts.DescribeAccountRemovalAsync(target.Id);
        Assert.Equal((0, 0, true, 2), (fresh.RouteCompletionCount, fresh.BossRewardEntryCount, fresh.HasCredential, fresh.ImageCount));
        Assert.Equal(["保存的登录凭据（账号密码）", "账户图片 2 张"], fresh.Describe());

        // 2. Write two completion records and the number of times the leaders of the two nodes have received awards, and the association module reports that the UID has data.
        Assert.True(await accounts.RecordRouteCompletionAsync(target.Id, Completion("A")));
        Assert.True(await accounts.RecordRouteCompletionAsync(target.Id, Completion("B")));
        await accounts.IncrementBossRewardCountAsync(target.Id, "plan", "task-1", "");
        await accounts.IncrementBossRewardCountAsync(target.Id, "plan", "task-1", "");
        await accounts.IncrementBossRewardCountAsync(target.Id, "plan", "task-2", "");
        handler.DataUids.Add("100000002");
        var impact = await accounts.DescribeAccountRemovalAsync(target.Id);
        Assert.Equal((2, 2), (impact.RouteCompletionCount, impact.BossRewardEntryCount));
        Assert.Equal(["保存的登录凭据（账号密码）", "账户图片 2 张", "路线 CD 完成记录 2 条", "首领领奖次数 2 项", "测试数据"],
            impact.Describe());

        // 3. "My Account" without any data and accounts not in the directory: the list is empty
        Assert.Empty((await accounts.DescribeAccountRemovalAsync(my.Id)).Describe());
        Assert.Empty((await accounts.DescribeAccountRemovalAsync("acc_missing")).Describe());
    }

    /// <summary>Create a completion record of a route. The route file does not need to exist. </summary>
    /// <param name="routeName">Route file name (without extension)</param>
    private PuloniaRouteCompletion Completion(string routeName)
    {
        var rule = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "落落莓", routeName + ".json"), null, new JObject());
        return new PuloniaRouteCompletion
        {
            Route = rule.FileIdentity, CompletedAt = DateTimeOffset.UtcNow, RunId = PuloniaId.NewRunId(DateTimeOffset.Now),
            TaskAddress = "plan/" + routeName, Attempt = 1, Instance = PuloniaInstanceKey.Primary, Rule = PuloniaRouteCompletionRule.From(rule)
        };
    }

    /// <summary>Add an account with UID at the end of the account directory and save it, and return to the saved directory. </summary>
    private static async Task<PuloniaGenshinAccountSettings> AddAccountAsync(IPuloniaAccountService accounts, string name, string uid)
    {
        var settings = await accounts.LoadAccountsAsync();
        settings.Accounts.Add(new PuloniaGenshinAccountProfile { Name = name, Uid = uid });
        return (await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>())).Settings;
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Record the associated data module stand-in for each call; configurable rejection reasons and name change failures. </summary>
    /// <param name="store">Read the account directory on the disk when changing the name; do not read when it is empty</param>
    private sealed class RecordingHandler(PuloniaTaskStore? store = null) : IPuloniaAccountDataHandler
    {
        /// <summary>Rejection reason returned during inspection; modification is allowed when empty. </summary>
        public string? Rejection { get; init; }

        /// <summary>Exception thrown when renaming; successful when empty. </summary>
        public Exception? RenameFailure { get; init; }

        /// <summary>Inspection request received. </summary>
        public List<(string OldUid, string? NewUid)> Checked { get; } = [];

        /// <summary>Notification of name change received. </summary>
        public List<(string OldUid, string NewUid)> Renamed { get; } = [];

        /// <summary>The UID in the account directory on disk when the name change notification is received, used to confirm that the name change occurred after saving. </summary>
        public List<string> SavedUidsAtRename { get; } = [];

        /// <summary>Deletion notification received. </summary>
        public List<string> Removed { get; } = [];

        /// <inheritdoc />
        public string DataName => "测试数据";

        /// <inheritdoc />
        public Task<string?> CheckUidChangeAsync(string oldUid, string? newUid, CancellationToken ct = default)
        {
            Checked.Add((oldUid, newUid));
            return Task.FromResult(Rejection);
        }

        /// <inheritdoc />
        public async Task OnUidChangedAsync(string oldUid, string newUid, CancellationToken ct = default)
        {
            if (RenameFailure is not null)
                throw RenameFailure;
            Renamed.Add((oldUid, newUid));
            if (store is not null)
                SavedUidsAtRename.AddRange((await store.LoadAccountSettingsAsync(ct)).Accounts.Select(account => account.Uid).OfType<string>());
        }

        /// <inheritdoc />
        public Task OnAccountRemovedAsync(string uid, CancellationToken ct = default)
        {
            Removed.Add(uid);
            return Task.CompletedTask;
        }

        /// <summary>Report UIDs with data. </summary>
        public HashSet<string> DataUids { get; } = [];

        /// <inheritdoc />
        public Task<bool> HasDataAsync(string uid, CancellationToken ct = default) => Task.FromResult(DataUids.Contains(uid));
    }

    /// <summary>In-memory credential library, testing does not touch the user's real Windows credentials. </summary>
    private sealed class MemoryCredentialVault : IPuloniaCredentialVault
    {
        /// <summary>Currently saved credentials, key is target name. </summary>
        private readonly Dictionary<string, (string UserName, string Password)> _items = new(StringComparer.Ordinal);

        /// <inheritdoc />
        public void Write(string target, string userName, string password) => _items[target] = (userName, password);

        /// <inheritdoc />
        public void Delete(string target) => _items.Remove(target);
    }
}
