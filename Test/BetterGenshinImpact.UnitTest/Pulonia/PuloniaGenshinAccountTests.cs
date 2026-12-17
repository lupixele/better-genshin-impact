using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Instance;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>The account directory, instance key, and instance current account, snapshot, and account progress are isolated and returned, and no program or game is started. </summary>
public sealed class PuloniaGenshinAccountTests : IDisposable
{
    /// <summary>This test is an exclusive directory and does not have access to the user’s real account and credentials. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>When reading for the first time, create and place a directory containing only "My Account", and read it again to get the same account. </summary>
    [Fact] public async Task FirstLoadCreatesMyAccount()
    {
        using var store = new PuloniaTaskStore(_directory);
        var first = await store.LoadAccountSettingsAsync();
        var account = Assert.Single(first.Accounts);
        Assert.Equal(PuloniaGenshinAccountProfile.MyAccountName, account.Name);
        Assert.Null(account.Uid);
        Assert.Equal(0, first.Revision);
        Assert.Equal(PuloniaGenshinAccountSettings.CurrentSchemaVersion, first.SchemaVersion);
        Assert.True(File.Exists(Path.Combine(_directory, "accounts.json")));
        Assert.Equal(account.Id, Assert.Single((await store.LoadAccountSettingsAsync()).Accounts).Id);
    }

    /// <summary>Catalog save checks for revision conflicts, retains saved data on failure and uses BOM-free encoding. </summary>
    [Fact] public async Task AccountDirectoryRejectsStaleRevisionAndKeepsSavedData()
    {
        using var store = new PuloniaTaskStore(_directory);
        var old = await store.LoadAccountSettingsAsync();
        var current = await store.LoadAccountSettingsAsync();
        current.Accounts.Add(new() { Name = "账户甲", Uid = "100000001" });
        var saved = await store.SaveAccountSettingsAsync(current);
        Assert.Equal(1, saved.Revision);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAccountSettingsAsync(old));
        Assert.Equal(2, (await store.LoadAccountSettingsAsync()).Accounts.Count);
        Assert.False((await File.ReadAllBytesAsync(Path.Combine(_directory, "accounts.json"))).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }));
        await File.WriteAllTextAsync(Path.Combine(_directory, "accounts.json"), "broken");
        await Assert.ThrowsAnyAsync<Exception>(() => store.LoadAccountSettingsAsync());
    }

    /// <summary>The old format (without schema_version, with multi_account_enabled) is no longer officially read and released. </summary>
    [Fact] public async Task LegacyAccountDirectoryIsRejectedByStrictRead()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "accounts.json"),
            """{"revision":1,"multi_account_enabled":false,"accounts":[{"id":"default","name":"默认账号","uid":null,"login_mode":0,"image_path":null,"list_text":"","credential_reference":null}]}""");
        using var store = new PuloniaTaskStore(_directory);
        await Assert.ThrowsAnyAsync<Exception>(() => store.LoadAccountSettingsAsync());
    }

    /// <summary>Account directory rules: Name is required and not repeated, UID is not repeated and complete, at most one account has no UID, at least one account. </summary>
    [Fact] public void AccountDirectoryRulesAreEnforced()
    {
        // Legal: A "My Account" without a UID plus an account with a UID
        var valid = PuloniaGenshinAccountSettings.CreateInitial(PuloniaTaskServerTimeZone.UtcPlus8);
        valid.Accounts.Add(new() { Name = "小号", Uid = "100000001", ServerTimeZone = PuloniaTaskServerTimeZone.Europe });
        PuloniaTaskStore.ValidateAccountSettings(valid);

        // Duplicate names (ignoring leading and trailing spaces)
        var duplicateName = PuloniaGenshinAccountSettings.CreateInitial(PuloniaTaskServerTimeZone.UtcPlus8);
        duplicateName.Accounts.Add(new() { Name = " 我的账户 ", Uid = "100000001" });
        Assert.Contains("重复", Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(duplicateName)).Message);

        // Duplicate UID
        var duplicateUid = PuloniaGenshinAccountSettings.CreateInitial(PuloniaTaskServerTimeZone.UtcPlus8);
        duplicateUid.Accounts.Add(new() { Name = "甲", Uid = "100000001" });
        duplicateUid.Accounts.Add(new() { Name = "乙", Uid = "100000001" });
        Assert.Contains("100000001", Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(duplicateUid)).Message);

        // Neither account has a UID
        var twoWithoutUid = PuloniaGenshinAccountSettings.CreateInitial(PuloniaTaskServerTimeZone.UtcPlus8);
        twoWithoutUid.Accounts.Add(new() { Name = "新账户" });
        Assert.Contains("最多一个账户", Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(twoWithoutUid)).Message);

        // Incomplete UID, empty name, empty directory
        var shortUid = PuloniaGenshinAccountSettings.CreateInitial(PuloniaTaskServerTimeZone.UtcPlus8);
        shortUid.Accounts.Add(new() { Name = "甲", Uid = "123" });
        Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(shortUid));
        var emptyName = new PuloniaGenshinAccountSettings { Accounts = [new() { Name = " ", Uid = "100000001" }] };
        Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(emptyName));
        Assert.Throws<InvalidOperationException>(() => PuloniaTaskStore.ValidateAccountSettings(new PuloniaGenshinAccountSettings()));
    }

    /// <summary>The default server time zone of the newly added account is mapped according to the general configuration: +8, +1, and -5 respectively correspond to the three servers, and other offsets are based on UTC+8. </summary>
    [Theory]
    [InlineData(8, PuloniaTaskServerTimeZone.UtcPlus8)]
    [InlineData(1, PuloniaTaskServerTimeZone.Europe)]
    [InlineData(-5, PuloniaTaskServerTimeZone.America)]
    [InlineData(9, PuloniaTaskServerTimeZone.UtcPlus8)]
    public void ServerTimeZoneFollowsGeneralConfig(int hours, PuloniaTaskServerTimeZone expected)
        => Assert.Equal(expected, PuloniaServerTime.ToServerTimeZone(TimeSpan.FromHours(hours)));

    /// <summary>Instance key and instance directory name: main instance, desktop clone, Yuanyuanshen (lowercase instance name), replace the colon with a dash in the directory name. </summary>
    [Fact] public void InstanceKeysMapToDirectories()
    {
        Assert.Equal("primary", PuloniaInstanceKeyProvider.GetInstanceKey(BetterGiInstanceType.Primary, null));
        Assert.Equal("child_session", PuloniaInstanceKeyProvider.GetInstanceKey(BetterGiInstanceType.ChildSession, null));
        Assert.Equal("webview:小号a", PuloniaInstanceKeyProvider.GetInstanceKey(BetterGiInstanceType.WebView, "小号A"));
        Assert.Equal("primary", PuloniaInstanceKey.ToDirectoryName("primary"));
        Assert.Equal("child_session", PuloniaInstanceKey.ToDirectoryName("child_session"));
        Assert.Equal("webview-小号a", PuloniaInstanceKey.ToDirectoryName("webview:小号a"));
        Assert.Equal("云原神 · 小号a", PuloniaInstanceKey.DescribeDirectory("webview-小号a"));
        // Execution instances of run records are displayed by instance key
        Assert.Equal("主实例", PuloniaInstanceKey.Describe("primary"));
        Assert.Equal("桌面分身", PuloniaInstanceKey.Describe("child_session"));
        Assert.Equal("云原神 · 小号a", PuloniaInstanceKey.Describe("webview:小号a"));
        foreach (var invalid in new[] { "", "webview:", "webview:A", "webview:a/b", "child_session:3", "other" })
            Assert.Throws<PuloniaTaskValidationException>(() => PuloniaInstanceKey.Validate(invalid));
    }

    /// <summary>When the instance is used for the first time, the current account is the first account in the list and is written immediately; it can be changed to "Undetermined", but cannot be changed to a non-existent account. </summary>
    [Fact] public async Task InstanceCurrentAccountDefaultsToFirstAccount()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider("webview:小号a"));
        var my = Assert.Single((await accounts.LoadAccountsAsync()).Accounts);
        Assert.Equal(my.Id, await accounts.GetCurrentAccountIdAsync(accounts.CurrentInstanceKey));
        var path = Path.Combine(_directory, "instances", "webview-小号a", "settings.json");
        Assert.True(File.Exists(path));
        Assert.Equal(1, JObject.Parse(await File.ReadAllTextAsync(path)).Value<int>("schema_version"));

        PuloniaCurrentAccountChangedEventArgs? changed = null;
        accounts.CurrentAccountChanged += (_, e) => changed = e;
        await accounts.SetCurrentAccountAsync(accounts.CurrentInstanceKey, null);
        Assert.Null(await accounts.GetCurrentAccountAsync(accounts.CurrentInstanceKey));
        Assert.Equal(JTokenType.Null, JObject.Parse(await File.ReadAllTextAsync(path))["current_account_id"]!.Type);
        Assert.Equal("webview:小号a", changed!.InstanceKey);
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.SetCurrentAccountAsync("primary", "acc_missing"));
    }

    /// <summary>Check the reference before deleting the account: it is rejected when it is specified by the plan or the current account of an instance; it is also rejected when clearing the UID of the specified account. </summary>
    [Fact] public async Task AccountRemovalChecksPlansAndInstances()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider("primary"));
        var settings = await accounts.LoadAccountsAsync();
        var my = settings.Accounts[0];
        var alt = new PuloniaGenshinAccountProfile { Name = "小号", Uid = "100000002" };
        settings.Accounts.Add(alt);
        settings = (await accounts.SaveAccountsAsync(settings, Credentials())).Settings;
        // The current account of the master instance is "My Account", and the plan is to specify "Small Account"
        Assert.Equal(my.Id, await accounts.GetCurrentAccountIdAsync("primary"));
        await store.SavePlanAsync(new PuloniaTaskPlan { Name = "指定小号", AccountId = alt.Id });

        Assert.Contains("指定小号", await accounts.CheckAccountRemovalAsync(alt.Id));
        Assert.Contains("主实例", await accounts.CheckAccountRemovalAsync(my.Id));
        var withoutAlt = PuloniaTaskJson.Read<PuloniaGenshinAccountSettings>(PuloniaTaskJson.Write(settings));
        withoutAlt.Accounts.RemoveAll(account => account.Id == alt.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.SaveAccountsAsync(withoutAlt, Credentials()));
        var withoutMy = PuloniaTaskJson.Read<PuloniaGenshinAccountSettings>(PuloniaTaskJson.Write(settings));
        withoutMy.Accounts.RemoveAll(account => account.Id == my.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.SaveAccountsAsync(withoutMy, Credentials()));
        // Clear the UID of the designated account: first fill in the UID for "My Account" to avoid triggering "At most one account does not have a UID"
        var clearUid = PuloniaTaskJson.Read<PuloniaGenshinAccountSettings>(PuloniaTaskJson.Write(settings));
        clearUid.Accounts[0].Uid = "100000001";
        clearUid.Accounts.Single(account => account.Id == alt.Id).Uid = null;
        Assert.Contains("指定小号", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => accounts.SaveAccountsAsync(clearUid, Credentials()))).Message);

        // You can delete "My Account" after changing the instance to another account.
        await accounts.SetCurrentAccountAsync("primary", alt.Id);
        Assert.Null(await accounts.CheckAccountRemovalAsync(my.Id));
        var changes = 0;
        accounts.AccountsChanged += (_, _) => changes++;
        var saved = await accounts.SaveAccountsAsync(withoutMy, Credentials());
        Assert.Equal(alt.Id, Assert.Single(saved.Settings.Accounts).Id);
        Assert.Equal(1, changes);
    }

    /// <summary>
    /// Completion records and number of leader prizes are stored by account: the records of one account do not affect another account; when deleting an account, delete its progress directory after saving the directory.
    /// The progress of other accounts is retained.
    /// </summary>
    [Fact] public async Task AccountProgressIsIsolatedAndDeletedWithAccount()
    {
        using var store = new PuloniaTaskStore(_directory);
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        var my = settings.Accounts[0];
        var alt = new PuloniaGenshinAccountProfile { Name = "小号", Uid = "100000002" };
        settings.Accounts.Add(alt);
        settings = (await accounts.SaveAccountsAsync(settings, Credentials())).Settings;
        var rule = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "落落莓", "A.json"), null, new JObject());
        var now = DateTimeOffset.UtcNow;
        var completion = new PuloniaRouteCompletion
        {
            Route = rule.FileIdentity, CompletedAt = now, RunId = PuloniaId.NewRunId(DateTimeOffset.Now), TaskAddress = "plan/task",
            Attempt = 1, Instance = PuloniaInstanceKey.Primary, Rule = PuloniaRouteCompletionRule.From(rule)
        };
        Assert.True(await accounts.RecordRouteCompletionAsync(alt.Id, completion));
        await accounts.IncrementBossRewardCountAsync(alt.Id, "plan", "task", "");

        // 1. Only the account written to is skipped by pressing CD; the other account has no record
        Assert.True(Status(alt.Id).IsSkipped);
        Assert.False(Status(my.Id).IsSkipped);
        Assert.Equal(0, await accounts.GetBossRewardCountAsync(my.Id, "plan", "task", ""));
        Assert.True(Directory.Exists(Path.Combine(_directory, "accounts", alt.Id)));

        // 2. Delete the account: the progress directory is deleted along with the account
        settings.Accounts.RemoveAll(account => account.Id == alt.Id);
        await accounts.SaveAccountsAsync(settings, Credentials());
        Assert.False(Directory.Exists(Path.Combine(_directory, "accounts", alt.Id)));
        Assert.Empty(await accounts.ListRouteCompletionsAsync(alt.Id));

        PuloniaRouteCooldownStatus Status(string accountId) => PuloniaRouteCooldown.GetStatus(rule,
            accounts.GetRouteCompletionIndexAsync(accountId).GetAwaiter().GetResult().Find(rule.FileIdentity),
            now.AddHours(1), PuloniaServerTime.GetUtcOffsetMinutes(PuloniaTaskServerTimeZone.UtcPlus8));
    }

    /// <summary>
    /// When the plan specifies an account, the snapshot will fix the account information during preparation (also applicable to the normal plan), and subsequent editing will not pollute the snapshot;
    /// Pure computing runs without sure running account and doesn't touch the game. Reject preparation when the specified account does not exist or has a UID.
    /// </summary>
    [Fact] public async Task PurePlanFreezesAccountWithoutTouchingGame()
    {
        using var store = new PuloniaTaskStore(_directory);
        var settings = await store.LoadAccountSettingsAsync();
        var account = new PuloniaGenshinAccountProfile { Name = "账户甲", Uid = "100000001" };
        settings.Accounts.Add(account); settings = await store.SaveAccountSettingsAsync(settings);
        var registry = new PuloniaCSharpTaskRegistry();
        registry.Register("test.identity", (_, _, _) => Task.FromResult(PuloniaTaskOutcome.Success("纯计算完成")));
        var switcher = new UnexpectedGameSwitcher();
        await using var service = new PuloniaTaskService(store, new(store), [new PuloniaCSharpTaskExecutor(registry)],
            new PuloniaGameTaskCoordinator(null!), new TaskStopService(NullLogger<TaskStopService>.Instance), accountSwitcher: switcher);
        var plan = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "纯计算",
            AccountId = account.Id, RootTask = new() { Children = [new() { Name = "计算", TaskType = "csharp",
                Parameters = new JObject { ["operation"] = "test.identity" } }] } });
        var requestId = await service.EnqueueAsync(new() { PlanId = plan.Id });
        settings.Accounts.Single(a => a.Id == account.Id).Uid = "100000002";
        settings = await store.SaveAccountSettingsAsync(settings);
        var run = await service.WaitForCompletionAsync(requestId).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status); Assert.Null(run.VerifiedUid);
        var snapshot = PuloniaTaskJson.ReadSnapshot(run.SnapshotJson);
        Assert.Equal(account.Id, snapshot.AccountId);
        Assert.Equal("100000001", PuloniaTaskJson.Read<PuloniaGenshinAccountProfile>(snapshot.GenshinAccountJson!).Uid);
        // Uncertain running account without game node
        Assert.Null(run.AccountId); Assert.Null(run.AccountSource); Assert.Equal(0, switcher.Calls);

        // When the specified account does not have a UID or does not exist, the preparation phase will be directly rejected.
        var my = settings.Accounts[0];
        var noUid = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "指定无 UID", AccountId = my.Id });
        Assert.Contains("UID", (await Assert.ThrowsAsync<PuloniaTaskValidationException>(
            () => service.EnqueueAsync(new() { PlanId = noUid.Id }))).Message);
        var missing = await store.SavePlanAsync(new PuloniaTaskPlan { Name = "指定不存在", AccountId = "acc_missing" });
        await Assert.ThrowsAsync<PuloniaTaskValidationException>(() => service.EnqueueAsync(new() { PlanId = missing.Id }));
    }

    /// <summary>A new readable file name is created for the account picture each time, the old picture is not overwritten, and the content referenced by the old snapshot remains unchanged. </summary>
    [Fact] public async Task AccountImagesAreNeverOverwritten()
    {
        using var store = new PuloniaTaskStore(_directory);
        var account = new PuloniaGenshinAccountProfile { Uid = "100000001" };
        var first = await store.CreateAccountImageAsync(account.Id, [1, 2, 3]);
        var second = await store.CreateAccountImageAsync(account.Id, [4, 5, 6]);
        Assert.NotEqual(first, second);
        Assert.Matches("^account-images\\\\" + account.Id + "-\\d{8}-\\d{6}(-\\d+)?\\.png$", first);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(store.GetAccountImagePath(first)));
        Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(store.GetAccountImagePath(second)));
        Assert.Throws<InvalidOperationException>(() => store.GetAccountImagePath("../outside.png"));
    }

    /// <summary>The credentials are written after the account directory is successfully saved. The same account always uses a fixed target name, and is overwritten without creating another entry when changing the password. </summary>
    [Fact] public async Task CredentialsAreCommittedAfterDirectoryWithStableTarget()
    {
        var vault = new MemoryCredentialVault();
        using var store = new PuloniaTaskStore(_directory) { CredentialVault = vault };
        var settings = await store.LoadAccountSettingsAsync();
        var account = new PuloniaGenshinAccountProfile { Name = "账户甲", Uid = "100000001" };
        settings.Accounts.Add(account);
        var target = PuloniaTaskStore.GetCredentialTarget(account.Id);
        // The account directory must already reference the target name when writing the credentials, which proves saving the directory before submitting the credentials.
        vault.BeforeWrite = written => Assert.Contains(written, File.ReadAllText(Path.Combine(_directory, "accounts.json")));
        var first = await store.SaveAccountSettingsAsync(settings, Credentials(account.Id, "user", "secret-1"));
        Assert.Null(first.CredentialError);
        Assert.Equal(target, first.Settings.Accounts.Single(a => a.Id == account.Id).CredentialReference);
        Assert.Null(account.CredentialReference);
        var second = await store.SaveAccountSettingsAsync(first.Settings, Credentials(account.Id, "user", "secret-2"));
        Assert.Null(second.CredentialError);
        Assert.Equal(("user", "secret-2"), Assert.Single(vault.Items).Value);
        Assert.Equal(target, Assert.Single(vault.Items).Key);
        Assert.Equal(2, vault.Writes); Assert.Empty(vault.Deletes);
        // A normal save without credentials preserves the saved credentials.
        var third = await store.SaveAccountSettingsAsync(second.Settings);
        Assert.Equal(target, third.Accounts.Single(a => a.Id == account.Id).CredentialReference);
        Assert.Single(vault.Items); Assert.Empty(vault.Deletes);
    }

    /// <summary>When saving the account directory fails (revision conflict or invalid data), no credentials will be written and no orphan entries will be left. </summary>
    [Fact] public async Task FailedDirectorySaveWritesNoCredential()
    {
        var vault = new MemoryCredentialVault();
        using var store = new PuloniaTaskStore(_directory) { CredentialVault = vault };
        var stale = await store.LoadAccountSettingsAsync();
        await store.SaveAccountSettingsAsync(await store.LoadAccountSettingsAsync());
        var account = new PuloniaGenshinAccountProfile { Name = "账户甲", Uid = "100000001" };
        stale.Accounts.Add(account);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAccountSettingsAsync(stale, Credentials(account.Id, "user", "secret")));
        var current = await store.LoadAccountSettingsAsync();
        current.Accounts.Add(new PuloniaGenshinAccountProfile { Name = "账户乙", Uid = "123" });
        var invalid = current.Accounts[^1];
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAccountSettingsAsync(current, Credentials(invalid.Id, "user", "secret")));
        current.Accounts.RemoveAt(current.Accounts.Count - 1);
        var imageOnly = new PuloniaGenshinAccountProfile { Name = "图片账户", Uid = "100000002", LoginMode = PuloniaGenshinAccountLoginMode.Image };
        current.Accounts.Add(imageOnly);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAccountSettingsAsync(current, Credentials(imageOnly.Id, "user", "secret")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAccountSettingsAsync(current, Credentials("acc_missing", "user", "secret")));
        Assert.Equal(0, vault.Writes); Assert.Empty(vault.Items);
        Assert.Single((await store.LoadAccountSettingsAsync()).Accounts);
    }

    /// <summary>After the account is removed or switched to a login method that does not use a password, delete the old credentials and clear the references when the save is successful. </summary>
    [Fact] public async Task RemovedOrPasswordlessAccountDeletesCredential()
    {
        var vault = new MemoryCredentialVault();
        using var store = new PuloniaTaskStore(_directory) { CredentialVault = vault };
        var settings = await store.LoadAccountSettingsAsync();
        var removed = new PuloniaGenshinAccountProfile { Name = "将移除", Uid = "100000001" };
        var passwordless = new PuloniaGenshinAccountProfile { Name = "改用图片", Uid = "100000002", LoginMode = PuloniaGenshinAccountLoginMode.Password };
        var kept = new PuloniaGenshinAccountProfile { Name = "保留", Uid = "100000003" };
        settings.Accounts.AddRange([removed, passwordless, kept]);
        var credentials = new Dictionary<string, (string UserName, string Password)>
        {
            [removed.Id] = ("a", "1"), [passwordless.Id] = ("b", "2"), [kept.Id] = ("c", "3")
        };
        settings = (await store.SaveAccountSettingsAsync(settings, credentials)).Settings;
        Assert.Equal(3, vault.Items.Count);
        settings.Accounts.RemoveAll(a => a.Id == removed.Id);
        settings.Accounts.Single(a => a.Id == passwordless.Id).LoginMode = PuloniaGenshinAccountLoginMode.Image;
        var saved = await store.SaveAccountSettingsAsync(settings);
        Assert.Null(saved.Accounts.Single(a => a.Id == passwordless.Id).CredentialReference);
        Assert.Equal(PuloniaTaskStore.GetCredentialTarget(kept.Id), saved.Accounts.Single(a => a.Id == kept.Id).CredentialReference);
        Assert.Equal(new[] { PuloniaTaskStore.GetCredentialTarget(removed.Id), PuloniaTaskStore.GetCredentialTarget(passwordless.Id) }
            .Order(StringComparer.Ordinal), vault.Deletes.Order(StringComparer.Ordinal));
        Assert.Equal(PuloniaTaskStore.GetCredentialTarget(kept.Id), Assert.Single(vault.Items).Key);
    }

    /// <summary>If the credential writing fails, the saved directory will not be rolled back, and the new revision and failure description will be returned. The caller can try again directly. </summary>
    [Fact] public async Task CredentialWriteFailureKeepsSavedDirectory()
    {
        var vault = new MemoryCredentialVault { BeforeWrite = _ => throw new InvalidOperationException("凭据管理器不可用") };
        using var store = new PuloniaTaskStore(_directory) { CredentialVault = vault };
        var settings = await store.LoadAccountSettingsAsync();
        var account = new PuloniaGenshinAccountProfile { Name = "账户甲", Uid = "100000001" };
        settings.Accounts.Add(account);
        var result = await store.SaveAccountSettingsAsync(settings, Credentials(account.Id, "user", "secret"));
        Assert.Contains("凭据管理器不可用", result.CredentialError);
        Assert.Equal(1, result.Settings.Revision);
        Assert.Equal(2, (await store.LoadAccountSettingsAsync()).Accounts.Count);
        vault.BeforeWrite = null;
        var retry = await store.SaveAccountSettingsAsync(result.Settings, Credentials(account.Id, "user", "secret"));
        Assert.Null(retry.CredentialError); Assert.Single(vault.Items);
    }

    /// <summary>OCR chooses to normalize only whitespace and masks, and does not pass any similar text. </summary>
    [Theory]
    [InlineData("123******45", "123******45", true)]
    [InlineData(" 123＊＊＊45 ", "123***45", true)]
    [InlineData("123******46", "123******45", false)]
    [InlineData("abc@mail.com", "abcd@mail.com", false)]
    public void AccountListRequiresFullIdentifier(string actual, string target, bool expected)
        => Assert.Equal(expected, PuloniaGenshinAccountSwitcher.MatchesListText(actual, target));

    /// <summary>Create a draft credential containing only one account. </summary>
    private static Dictionary<string, (string UserName, string Password)> Credentials(string accountId, string userName, string password)
        => new() { [accountId] = (userName, password) };

    /// <summary>An empty draft without filling in any credentials. </summary>
    private static Dictionary<string, (string UserName, string Password)> Credentials() => new();

    /// <summary>In-memory credential database, records writing and deletion, and the test does not touch the user's real Windows credentials. </summary>
    private sealed class MemoryCredentialVault : IPuloniaCredentialVault
    {
        /// <summary>Currently saved credentials, key is target name. </summary>
        public Dictionary<string, (string UserName, string Password)> Items { get; } = new(StringComparer.Ordinal);
        /// <summary>Deleted target names, recorded in the order of calling. </summary>
        public List<string> Deletes { get; } = [];
        /// <summary>The number of successful writes. </summary>
        public int Writes { get; private set; }
        /// <summary>Check or fault injection before writing, the parameter is the target name. </summary>
        public Action<string>? BeforeWrite { get; set; }
        /// <inheritdoc />
        public void Write(string target, string userName, string password)
        {
            BeforeWrite?.Invoke(target);
            Items[target] = (userName, password); Writes++;
        }
        /// <inheritdoc />
        public void Delete(string target) { Deletes.Add(target); Items.Remove(target); }
    }

    /// <summary>Pure Mission Fails the test if an error enters any game preparation. </summary>
    private sealed class UnexpectedGameSwitcher : IPuloniaGenshinAccountSwitcher
    {
        /// <summary>Detect the number of game calls. </summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        public Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted, CancellationToken ct)
        { Calls++; throw new InvalidOperationException("纯任务不能准备游戏"); }
        /// <inheritdoc />
        public Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
        { Calls++; throw new InvalidOperationException("纯任务不能核验游戏"); }
        /// <inheritdoc />
        public Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct)
        { Calls++; throw new InvalidOperationException("纯任务不能读取 UID"); }
        /// <inheritdoc />
        public Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId, CancellationToken ct)
        { Calls++; throw new InvalidOperationException("纯任务不能采集账户"); }
    }

    /// <summary>Only clean up the exclusive directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
