using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// Route CD return without starting the game: refresh rules and time calculations, route identities, completion records by running account (write order, idempotent, purge, account isolation,
/// day time zone), account selection to run the preview, and failed settlements and restarts.
/// </summary>
public sealed class PuloniaRouteCooldownTests : IDisposable
{
    /// <summary>Temporary resources and status directories exclusive to this test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>Use clear rules for material catalogs and aliases so that mineral shapes are not mistaken for date updates. </summary>
    [Theory]
    [InlineData("落落莓", "rolling", 46, 0)]
    [InlineData("蒲公英", "rolling", 46, 0)]
    [InlineData("帕蒂莎兰", "rolling", 46, 0)]
    [InlineData("清水玉", "rolling", 46, 0)]
    [InlineData("甜甜花", "rolling", 12, 0)]
    [InlineData("蘑菇", "rolling", 24, 0)]
    [InlineData("晶核", "daily", 0, 0)]
    [InlineData("铁块", "calendar_days", 0, 1)]
    [InlineData("白铁块", "calendar_days", 0, 2)]
    [InlineData("水晶块", "calendar_days", 0, 3)]
    [InlineData("宝箱", "once", 0, 0)]
    [InlineData("圣遗物", "disabled", 0, 0)]
    [InlineData("未知材料", "disabled", 0, 0)]
    public void DirectoryRules_AreExplicit(string material, string mode, double hours, int days)
    {
        var rule = Resolve(material);
        Assert.Equal(mode, PuloniaRouteCooldown.FormatMode(rule.Mode));
        Assert.Equal(hours, rule.Hours);
        Assert.Equal(days, rule.Days);
    }

    /// <summary>
    /// The actual directory structure of the official script repository (sampled by d775a4b submitted on 2026-10-28): Monsters and hoeing routes are listed by category directory at 04:00 daily,
    /// The material directory still takes priority; the aliases and mixed categories of the warehouse directory name are identified according to the rule table and do not access the network.
    /// </summary>
    [Theory]
    [InlineData("pathing/敌人与魔物/丘丘人射手/丘丘人射手@曦/01.json", "daily", "敌人与魔物", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/敌人与魔物/盗宝团/盗宝团@作者/01.json", "daily", "盗宝团", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/锄地专区/精英400@汐/1-精英/01.json", "daily", "锄地专区", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/矿物/魔晶矿/01.json", "calendar_days", "魔晶矿", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/其他/提瓦特钓鱼指南/蒙德/01.json", "rolling", "提瓦特钓鱼指南", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/其他/木材伐木点/01.json", "disabled", "木材伐木点", PuloniaRouteRefreshRuleSource.Mixed)]
    [InlineData("pathing/地方特产/蒙德/落落莓/01.json", "rolling", "落落莓", PuloniaRouteRefreshRuleSource.Directory)]
    [InlineData("pathing/食材与炼金/松茸/01.json", "disabled", null, PuloniaRouteRefreshRuleSource.Unmatched)]
    public void RepositoryDirectories_AreRecognized(string relativePath, string mode, string? material,
        PuloniaRouteRefreshRuleSource source)
    {
        var rule = PuloniaRouteCooldown.Resolve(null,
            new ScriptResourceReference { RepositoryId = "rep_aaaaaaaaaaaaaaaa", RelativePath = relativePath }, new JObject());
        Assert.Equal(mode, PuloniaRouteCooldown.FormatMode(rule.Mode));
        Assert.Equal(material, rule.MaterialName);
        Assert.Equal(source, rule.Source);
        // Re-identification of lowercase route from completion record to same rule, directory reference count consistent with runtime determination
        Assert.Equal(rule.Description,
            PuloniaRouteCooldown.ResolveFromFileIdentity(rule.FileIdentity, null).Description);
    }

    /// <summary>Status judgment: No record, CD in progress, exactly due, one-time completion, unrecognized and closed restrictions each get different status. </summary>
    [Fact]
    public void Status_DistinguishesStates()
    {
        var success = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        var rule = Resolve("落落莓");
        var completion = Completion(rule, success);
        Assert.Equal(PuloniaRouteCooldownState.Ready, PuloniaRouteCooldown.GetStatus(rule, null, success, 480).State);
        var cooling = PuloniaRouteCooldown.GetStatus(rule, completion, success.AddHours(1), 480);
        Assert.Equal(PuloniaRouteCooldownState.CoolingDown, cooling.State);
        Assert.Same(completion, cooling.Completion);
        Assert.Equal(PuloniaRouteCooldown.ReasonCooldownActive, PuloniaRouteCooldown.GetReasonCode(cooling));
        Assert.Equal(PuloniaRouteCooldownState.Ready, PuloniaRouteCooldown.GetStatus(rule, completion, success.AddHours(46), 480).State);
        var once = PuloniaRouteCooldown.GetStatus(Resolve("宝箱"), completion, success.AddYears(1), 480);
        Assert.Equal(PuloniaRouteCooldownState.Completed, once.State);
        Assert.Equal(PuloniaRouteCooldown.ReasonCooldownCompleted, PuloniaRouteCooldown.GetReasonCode(once));
        Assert.Equal(PuloniaRouteCooldownState.Unmatched, PuloniaRouteCooldown.GetStatus(Resolve("未知材料"), completion, success, 480).State);
        Assert.Equal(PuloniaRouteCooldownState.NotChecked,
            PuloniaRouteCooldown.GetStatus(Resolve("落落莓", new JObject { ["mode"] = "disabled" }), completion, success, 480).State);
        Assert.Equal("不检查", PuloniaRouteCooldown.DescribeSettings(new JObject { ["mode"] = "disabled" }));
        Assert.Equal("每日 04:00", PuloniaRouteCooldown.DescribeSettings(new JObject { ["mode"] = "daily" }));
        Assert.Equal("自动识别", PuloniaRouteCooldown.DescribeSettings(PuloniaRouteCooldown.CreateDefaults()));
    }

    /// <summary>Warehouse materials are identified from the original path, version changes and different cache locations do not change the route identity. </summary>
    [Fact]
    public void RepositoryIdentity_UsesOriginalPathAndIgnoresRevision()
    {
        var reference = new ScriptResourceReference { RepositoryId = "rep_aaaaaaaaaaaaaaaa", RelativePath = "pathing/落落莓/蒙德/A.json", ApprovedRevision = new string('1', 40) };
        var first = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "cache", "A.json"), reference, new JObject());
        var second = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "other", "A.json"), reference.WithRevision(new string('2', 40)), new JObject());
        Assert.Equal("落落莓", first.MaterialName);
        Assert.Equal(first.FileIdentity, second.FileIdentity);
        // The route identity is directly written into the completion record, and you can see which file it is from.
        Assert.Equal("repository:rep_aaaaaaaaaaaaaaaa/pathing/落落莓/蒙德/a.json", first.FileIdentity);
        var other = PuloniaRouteCooldown.Resolve(null, new ScriptResourceReference { RepositoryId = "rep_bbbbbbbbbbbbbbbb", RelativePath = reference.RelativePath }, new JObject());
        Assert.NotEqual(first.FileIdentity, other.FileIdentity);
    }

    /// <summary>The most recent matching directory shall prevail; non-exact material names will not be included in the matching. </summary>
    [Fact]
    public void NearestDirectory_WinsWithoutFuzzyMatching()
    {
        var rule = PuloniaRouteCooldown.Resolve(Path.Combine(_directory, "落落莓", "薄荷", "A.json"), null, new JObject());
        Assert.Equal("薄荷", rule.MaterialName);
        Assert.Equal(12, rule.Hours);
        Assert.Null(Resolve("落落莓备份").MaterialName);
    }

    /// <summary>Server four o'clock, midnight conservative estimates and Monday boundaries are converted to UTC, and the boundaries themselves belong to the new cycle. </summary>
    [Fact]
    public void CalendarRules_RespectServerBoundaries()
    {
        var success = new DateTimeOffset(2026, 10, 10, 18, 0, 0, TimeSpan.FromHours(8));
        Assert.Equal(success.AddHours(46).ToUniversalTime(), PuloniaRouteCooldown.GetNextEligibleAt(Resolve("落落莓"), success, 480));
        Assert.Equal(new DateTimeOffset(2026, 10, 13, 0, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
            PuloniaRouteCooldown.GetNextEligibleAt(Resolve("水晶块"), success, 480));
        var beforeReset = new DateTimeOffset(2026, 10, 10, 3, 59, 59, TimeSpan.FromHours(8));
        var boundary = beforeReset.AddSeconds(1);
        Assert.Equal(boundary.ToUniversalTime(), PuloniaRouteCooldown.GetNextEligibleAt(Resolve("晶核"), beforeReset, 480));
        Assert.Equal(boundary.AddDays(1).ToUniversalTime(), PuloniaRouteCooldown.GetNextEligibleAt(Resolve("晶核"), boundary, 480));
        var weekly = Resolve("未知", new JObject { ["mode"] = "weekly", ["reset_weekday"] = 1, ["reset_hour"] = 4 });
        var monday = new DateTimeOffset(2026, 10, 12, 4, 0, 0, TimeSpan.FromHours(-5));
        Assert.Equal(monday.AddDays(7).ToUniversalTime(), PuloniaRouteCooldown.GetNextEligibleAt(weekly, monday, -300));
    }

    /// <summary> Comparison of account server time zone and minute offset: UtcPlus8 480, Europe 60, America -300, so the day is different. </summary>
    [Fact]
    public void AccountServerTimeZone_ChangesDailyBoundary()
    {
        Assert.Equal(480, PuloniaServerTime.GetUtcOffsetMinutes(PuloniaTaskServerTimeZone.UtcPlus8));
        Assert.Equal(60, PuloniaServerTime.GetUtcOffsetMinutes(PuloniaTaskServerTimeZone.Europe));
        Assert.Equal(-300, PuloniaServerTime.GetUtcOffsetMinutes(PuloniaTaskServerTimeZone.America));
        // The same completion time: the next time 04:00 (UTC+8) for the Chinese server and the next 04:00 (UTC-5) for the US server are different times
        var success = new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero);
        var daily = Resolve("晶核");
        Assert.Equal(new DateTimeOffset(2026, 10, 11, 4, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime(),
            PuloniaRouteCooldown.GetNextEligibleAt(daily, success, 480));
        Assert.Equal(new DateTimeOffset(2026, 10, 11, 4, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime(),
            PuloniaRouteCooldown.GetNextEligibleAt(daily, success, -300));
    }

    /// <summary>Time range, missing relative duration and illegal reset option rejected before preparation. </summary>
    [Theory]
    [InlineData("{\"mode\":\"rolling\",\"hours\":0}")]
    [InlineData("{\"mode\":\"rolling\"}")]
    [InlineData("{\"mode\":\"calendar_days\",\"days\":0}")]
    [InlineData("{\"mode\":\"daily\",\"reset_hour\":24}")]
    [InlineData("{\"mode\":\"weekly\",\"reset_weekday\":0}")]
    public void InvalidSettings_AreRejected(string json)
        => Assert.Throws<PuloniaTaskValidationException>(() => PuloniaRouteCooldown.ValidateSettings(JObject.Parse(json), "测试"));

    /// <summary>Rule changes only recalculate execution qualifications and do not rewrite completion records; execution is allowed at the exact expiration date; rules can be restored to explanatory text when recording. </summary>
    [Fact]
    public void Eligibility_RecalculatesRuleAndAllowsExactBoundary()
    {
        var success = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        var original = Resolve("落落莓");
        var completion = Completion(original, success);
        var shortened = Resolve("落落莓", new JObject { ["mode"] = "rolling", ["hours"] = 12 });
        var status = PuloniaRouteCooldown.GetStatus(shortened, completion, success.AddHours(12), 480);
        Assert.False(status.IsSkipped);
        var data = PuloniaRouteCooldown.Describe(shortened, status.LastSuccessAt, status.NextEligibleAt);
        Assert.Equal(success.AddHours(12).ToString("O"), data.Value<string>("route_next_eligible_at"));
        Assert.True(PuloniaRouteCooldown.GetStatus(original, completion, success.AddHours(12), 480).IsSkipped);
        var once = Resolve("落落莓", new JObject { ["mode"] = "once" });
        Assert.True(PuloniaRouteCooldown.GetStatus(once, completion, success.AddYears(10), 480).IsSkipped);
        // When recording, the rules only save the fields used in the current mode, and the description text will be consistent after restoration.
        Assert.Equal(original.Description, completion.Rule.ToRefreshRule(completion.Route).Description);
        var json = JObject.Parse(PuloniaTaskJson.Write(completion.Rule));
        Assert.Equal(new[] { "mode", "hours", "material", "source" }, json.Properties().Select(item => item.Name));
    }

    /// <summary>
    /// Only the latest record of each route for each account is completed; the same operation, node, and repeated writing attempts are idempotent; different accounts do not affect each other;
    /// Clear deletes only the specified route for the specified account and publishes the account progress changes.
    /// </summary>
    [Fact]
    public async Task Completions_KeepLatestPerRouteAreIdempotentAndIsolatedByAccount()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var my = (await accounts.LoadAccountsAsync()).Accounts[0].Id;
        const string other = "acc_bbbbbbbbbbbbbbbb";
        var changes = new List<string>();
        accounts.AccountProgressChanged += (_, e) => changes.Add(e.AccountId);
        var rule = Resolve("落落莓");
        var t0 = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        var first = Completion(rule, t0);
        // 1. First write; write the same (run, node, try) again without changing the record
        Assert.True(await accounts.RecordRouteCompletionAsync(my, first));
        Assert.False(await accounts.RecordRouteCompletionAsync(my, Completion(rule, t0.AddHours(1), first.RunId)));
        Assert.Equal(t0, Assert.Single(await accounts.ListRouteCompletionsAsync(my)).CompletedAt);
        // 2. The new record of the same route successfully replaces the old record, and only the latest one is retained.
        var second = Completion(rule, t0.AddDays(2));
        Assert.True(await accounts.RecordRouteCompletionAsync(my, second));
        Assert.Equal(second.RunId, Assert.Single(await accounts.ListRouteCompletionsAsync(my)).RunId);
        // 3. Another account does not affect each other.
        Assert.Empty(await accounts.ListRouteCompletionsAsync(other));
        Assert.True(await accounts.RecordRouteCompletionAsync(other, Completion(Resolve("宝箱"), t0)));
        Assert.Single(await accounts.ListRouteCompletionsAsync(my));
        Assert.Single(await accounts.ListRouteCompletionsAsync(other));
        // 4. Clear: Delete only the specified routes for the specified account
        Assert.Equal(1, await accounts.ClearRouteCompletionsAsync(my, [rule.FileIdentity]));
        Assert.Equal(0, await accounts.ClearRouteCompletionsAsync(my, [rule.FileIdentity]));
        Assert.Empty(await accounts.ListRouteCompletionsAsync(my));
        Assert.Single(await accounts.ListRouteCompletionsAsync(other));
        Assert.Equal(new[] { my, my, other, my }, changes);
        // File format: schema_version 1 and completions list, each only has fields in the design
        var file = JObject.Parse(await File.ReadAllTextAsync(Path.Combine(_directory, "state", "accounts", other, "route-completions.json")));
        Assert.Equal(1, file.Value<int>("schema_version"));
        Assert.Equal(new[] { "route", "completed_at", "run_id", "task_address", "attempt", "instance", "rule" },
            ((JObject)((JArray)file["completions"]!)[0]).Properties().Select(item => item.Name));
    }

    /// <summary>Cache by file modification time: After other instances (another account service and storage object) write, the next read finds the changes and reads again. </summary>
    [Fact]
    public async Task Completions_AreReloadedWhenAnotherInstanceWrites()
    {
        var directory = Path.Combine(_directory, "state");
        using var storeA = new PuloniaTaskStore(directory);
        using var storeB = new PuloniaTaskStore(directory);
        var accountsA = new PuloniaAccountService(storeA, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var accountsB = new PuloniaAccountService(storeB, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.ChildSession));
        var my = (await accountsA.LoadAccountsAsync()).Accounts[0].Id;
        Assert.Empty(await accountsA.ListRouteCompletionsAsync(my));
        var unchanged = await accountsA.GetRouteCompletionIndexAsync(my);
        Assert.Same(unchanged, await accountsA.GetRouteCompletionIndexAsync(my));
        await accountsB.RecordRouteCompletionAsync(my, Completion(Resolve("落落莓"), DateTimeOffset.UtcNow));
        Assert.Single(await accountsA.ListRouteCompletionsAsync(my));
        await accountsB.RecordRouteCompletionAsync(my, Completion(Resolve("薄荷"), DateTimeOffset.UtcNow));
        Assert.Equal(2, (await accountsA.ListRouteCompletionsAsync(my)).Count);
    }

    /// <summary>Different files are independent, and the same file is shared across plans and duplicate nodes to complete records, and will still be skipped after restarting; the snapshot field is refresh_rule. </summary>
    [Fact]
    public async Task Success_IsSharedAcrossPlansAndSurvivesRestart()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor();
        var a = CreateTask("落落莓", "A.json");
        var b = CreateTask("落落莓", "B.json");
        var plan = await store.SavePlanAsync(Plan(a, new PuloniaTask { Name = "重复 A", TaskType = "pathing", Path = a.Path }, b));
        var other = await store.SavePlanAsync(Plan(new PuloniaTask { Name = "跨计划 A", TaskType = "pathing", Path = a.Path }));
        await using (var service = Service(store, executor))
        {
            var run = await Run(service, plan);
            Assert.Equal(new[] { PuloniaTaskNodeStatus.Succeeded, PuloniaTaskNodeStatus.Skipped, PuloniaTaskNodeStatus.Succeeded }, run.NodeResults.Select(result => result.Status));
            Assert.Equal(2, executor.Executions);
            Assert.Equal(2, (await CompletionsAsync(store)).Count);
            var snapshot = PuloniaTaskJson.ReadSnapshot(run.SnapshotJson);
            Assert.Equal(PuloniaRouteRefreshMode.Rolling, snapshot.RootTask.Children[0].RefreshRule!.Mode);
            Assert.Equal(46, snapshot.RootTask.Children[0].RefreshRule!.Hours);
            // The mode and source of the rule object are still written to the refresh_rule of the snapshot according to the original string.
            Assert.Contains("\"refresh_rule\": {", run.SnapshotJson);
            Assert.Contains("\"mode\": \"rolling\"", run.SnapshotJson);
            Assert.Contains("\"source\": \"目录自动识别\"", run.SnapshotJson);
            Assert.Contains("\"route_cd\"", run.SnapshotJson);
            Assert.DoesNotContain("collection", run.SnapshotJson);
            // When the same file appears for the second time, it is skipped due to CD. The reason code can distinguish other skips. The result data is route_*
            Assert.Equal(PuloniaRouteCooldown.ReasonCooldownActive, run.NodeResults[1].ReasonCode);
            Assert.True(PuloniaRouteCooldown.IsCooldownSkip(run.NodeResults[1]));
            Assert.Equal("落落莓", run.NodeResults[1].Data.Value<string>("route_material"));
        }
        await using (var restarted = Service(store, executor))
        {
            var run = await Run(restarted, other);
            Assert.Equal(PuloniaTaskNodeStatus.Skipped, Assert.Single(run.NodeResults).Status);
            Assert.Contains("CD", run.NodeResults[0].Message);
            Assert.Equal(2, executor.Executions);
        }
    }

    /// <summary>Failure, early abandonment and old end mark will not write the completion record, and subsequent complete success can still be re-executed. </summary>
    [Theory]
    [InlineData(PuloniaTaskOutcomeKind.Failed)]
    [InlineData(PuloniaTaskOutcomeKind.ExecutedUnverified)]
    public async Task IncompleteFile_DoesNotWriteCompletion(PuloniaTaskOutcomeKind kind)
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor { Execute = (_, _) => Task.FromResult(new PuloniaTaskOutcome(kind, "提前放弃")) };
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        await using var service = Service(store, executor);
        Assert.Equal(PuloniaTaskRunStatus.Failed, (await Run(service, plan)).Status);
        Assert.Empty(await CompletionsAsync(store));
        executor.Execute = null;
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await Run(service, plan)).Status);
        Assert.Single(await CompletionsAsync(store));
    }

    /// <summary>Failed objects that end early cannot write completion records; subsequent successful objects can still be settled normally. </summary>
    [Fact]
    public async Task IncompleteReturn_DoesNotWriteCompletion()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor { Execute = (_, _) => Task.FromResult(PuloniaPathingTaskExecutor.CreateOutcome(new PathingResult(false, errorMessage: "提前放弃"), null)) };
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        await using var service = Service(store, executor);
        var failedRun = await Run(service, plan);
        Assert.Equal(PuloniaTaskRunStatus.Failed, failedRun.Status);
        Assert.Equal("提前放弃", failedRun.NodeResults[0].Data.Value<string>("error_message"));
        Assert.Empty(await CompletionsAsync(store));
        executor.Execute = null;
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await Run(service, plan)).Status);
        Assert.Single(await CompletionsAsync(store));
    }

    /// <summary>When the restriction is turned off, the completion record is still written (the rule is not checked when recording). When the rule is restored or the duration is changed, it will be recalculated from this record. </summary>
    [Fact]
    public async Task RuleChanges_RecalculateExistingSuccess()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor();
        var task = CreateTask("未知材料", "A.json", new JObject { ["mode"] = "disabled" });
        var plan = await store.SavePlanAsync(Plan(task));
        await using var service = Service(store, executor);
        await Run(service, plan);
        Assert.Equal(PuloniaRouteRefreshMode.Disabled, Assert.Single(await CompletionsAsync(store)).Rule.Mode);
        plan.RootTask.Children[0].Settings[PuloniaSettingCatalog.RouteCooldownKey] = new JObject { ["mode"] = "rolling", ["hours"] = 24 };
        plan = await store.SavePlanAsync(plan);
        Assert.Equal(PuloniaTaskNodeStatus.Skipped, Assert.Single((await Run(service, plan)).NodeResults).Status);
        plan.RootTask.Children[0].Settings[PuloniaSettingCatalog.RouteCooldownKey] = new JObject { ["mode"] = "disabled" };
        plan = await store.SavePlanAsync(plan);
        Assert.Equal(PuloniaTaskNodeStatus.Succeeded, Assert.Single((await Run(service, plan)).NodeResults).Status);
        Assert.Equal(2, executor.Executions);
    }

    /// <summary>Unknown directories are not restricted from running, but completion records will still be written after success for later use when changing to manual rules. </summary>
    [Fact]
    public async Task UnknownMaterial_RecordsSuccessWithoutLimitingExecution()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor();
        var plan = await store.SavePlanAsync(Plan(CreateTask("未知材料", "A.json")));
        await using var service = Service(store, executor);
        await Run(service, plan);
        var second = await Run(service, plan);
        Assert.Equal(2, executor.Executions);
        Assert.Contains("未识别刷新规则", second.NodeResults[0].Data.Value<string>("route_rule"));
        Assert.Equal(PuloniaRouteRefreshRuleSource.Unmatched, Assert.Single(await CompletionsAsync(store)).Rule.Source);
    }

    /// <summary>The entire file’s one-time rule is saved persistently and repeated execution is skipped. </summary>
    [Fact]
    public async Task OneTimeFile_IsSkippedAfterSuccess()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor();
        var plan = await store.SavePlanAsync(Plan(CreateTask("宝箱", "A.json")));
        await using var service = Service(store, executor);
        await Run(service, plan);
        var second = await Run(service, plan);
        Assert.Equal(1, executor.Executions);
        Assert.Equal(PuloniaTaskNodeStatus.Skipped, second.NodeResults[0].Status);
        Assert.Contains("一次性", second.NodeResults[0].Message);
    }

    /// <summary>
    /// The running preview is consistent with the actual running: the second occurrence of the same file is predicted to be a repetition; after success, it is previewed again as being in the CD, and the execution resumes after clearing the record.
    /// Preview does not write completion records, clears account services and publishes account progress changes.
    /// </summary>
    [Fact]
    public async Task Preview_MatchesRunAndClearRestoresExecution()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var executor = new FileExecutor();
        var a = CreateTask("落落莓", "A.json");
        var plan = await store.SavePlanAsync(Plan(a, new PuloniaTask { Name = "重复 A", TaskType = "pathing", Path = a.Path },
            CreateTask("未知材料", "B.json")));
        await using var service = Service(store, executor, accounts);
        var request = new PuloniaTaskRequest { PlanId = plan.Id };
        var my = (await accounts.LoadAccountsAsync()).Accounts[0];

        var preview = await service.PreviewAsync(request);
        Assert.Equal(new[] { PuloniaTaskPreviewOutcome.Execute, PuloniaTaskPreviewOutcome.RepeatedInRun, PuloniaTaskPreviewOutcome.Execute },
            preview.Items.Select(item => item.Outcome));
        Assert.Equal(1, preview.UnmatchedCount);
        Assert.Equal((my.Id, my.Name, (string?)null), (preview.AccountId, preview.AccountName, preview.AccountNotice));
        Assert.Empty(await CompletionsAsync(store));

        await Run(service, plan);
        var after = await service.PreviewAsync(request);
        Assert.Equal(PuloniaTaskPreviewOutcome.CoolingDown, after.Items[0].Outcome);
        Assert.Equal(2, after.CooldownSkipCount);
        Assert.NotNull(after.Items[0].Cooldown!.Completion);

        var changed = 0;
        accounts.AccountProgressChanged += (_, _) => changed++;
        Assert.Equal(1, await accounts.ClearRouteCompletionsAsync(my.Id, [after.Items[0].Rule!.FileIdentity]));
        Assert.Equal(1, changed);
        Assert.Single(await CompletionsAsync(store));
        Assert.Equal(PuloniaTaskPreviewOutcome.Execute, (await service.PreviewAsync(request)).Items[0].Outcome);
    }

    /// <summary>
    /// Account for running the preview (Coordinated Design 5.6): The current account is the current account of this instance, the account specified in the plan is this account, and the caller can temporarily specify other accounts;
    /// In this example, when the current account is not determined, return the first one in the account list and explain. The suncut offset takes the server time zone of the selected account.
    /// </summary>
    [Fact]
    public async Task Preview_SelectsAccountBySettings()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        var my = settings.Accounts[0];
        var alt = new PuloniaGenshinAccountProfile { Name = "欧服号", Uid = "100000002", ServerTimeZone = PuloniaTaskServerTimeZone.Europe };
        settings.Accounts.Add(alt);
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        var follow = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        var specified = Plan(CreateTask("落落莓", "B.json"));
        specified.AccountId = alt.Id;
        specified = await store.SavePlanAsync(specified);
        await using var service = Service(store, new FileExecutor(), accounts);

        var current = await service.PreviewAsync(new PuloniaTaskRequest { PlanId = follow.Id });
        Assert.Equal((my.Id, PuloniaServerTime.GetUtcOffsetMinutes(my.ServerTimeZone)), (current.AccountId, current.ServerUtcOffsetMinutes));
        var viewed = await service.PreviewAsync(new PuloniaTaskRequest { PlanId = follow.Id }, alt.Id);
        Assert.Equal((alt.Id, "欧服号", 60), (viewed.AccountId, viewed.AccountName, viewed.ServerUtcOffsetMinutes));
        Assert.Equal(alt.Id, (await service.PreviewAsync(new PuloniaTaskRequest { PlanId = specified.Id })).AccountId);

        await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, null);
        var undetermined = await service.PreviewAsync(new PuloniaTaskRequest { PlanId = follow.Id });
        Assert.Equal(my.Id, undetermined.AccountId);
        Assert.Contains("未确定", undetermined.AccountNotice);
    }

    /// <summary>
    /// Completed records are stored according to the running account: After the current account of this instance is changed to another account, the same route will not be affected by the records of the previous account; after the change, it will still be skipped according to the original record.
    /// </summary>
    [Fact]
    public async Task Runs_UseInstanceCurrentAccountProgress()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        var my = settings.Accounts[0];
        var alt = new PuloniaGenshinAccountProfile { Name = "小号", Uid = "100000002" };
        settings.Accounts.Add(alt);
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        var executor = new FileExecutor();
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        await using var service = Service(store, executor, accounts);

        var first = await Run(service, plan);
        Assert.Equal(my.Id, first.AccountId);
        var completion = Assert.Single(await accounts.ListRouteCompletionsAsync(my.Id));
        Assert.Equal((first.RunId, PuloniaInstanceKey.Primary, 1), (completion.RunId, completion.Instance, completion.Attempt));
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await Run(service, plan)).Status);
        Assert.Equal(1, executor.Executions);

        await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, alt.Id);
        Assert.Equal(PuloniaTaskNodeStatus.Succeeded, Assert.Single((await Run(service, plan)).NodeResults).Status);
        Assert.Equal(2, executor.Executions);
        Assert.Single(await accounts.ListRouteCompletionsAsync(alt.Id));

        await accounts.SetCurrentAccountAsync(PuloniaInstanceKey.Primary, my.Id);
        Assert.Equal(PuloniaTaskNodeStatus.Skipped, Assert.Single((await Run(service, plan)).NodeResults).Status);
        Assert.Equal(2, executor.Executions);
    }

    /// <summary>
    /// The Riqie time zone is based on the running account: After the running account is determined at the start of the run, the requested server offset is changed to the server time zone of the account, and the next executable time of the node result is calculated according to it;
    /// Runs without game nodes and without a run account retain the offset of the common configuration.
    /// </summary>
    [Fact]
    public async Task ServerOffset_FollowsRunAccount()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var accounts = new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        var settings = await accounts.LoadAccountsAsync();
        settings.Accounts[0].ServerTimeZone = PuloniaTaskServerTimeZone.America;
        await accounts.SaveAccountsAsync(settings, new Dictionary<string, (string, string)>());
        var plan = await store.SavePlanAsync(Plan(CreateTask("晶核", "A.json")));
        var pure = await store.SavePlanAsync(Plan(new PuloniaTask { Name = "计算", TaskType = "csharp",
            Parameters = new JObject { ["operation"] = "sample.sum", ["values"] = new JArray(1, 2) } }));
        await using var service = new PuloniaTaskService(store, new PuloniaTaskBuilder(store),
            [new FileExecutor(), new PuloniaCSharpTaskExecutor(new PuloniaCSharpTaskRegistry())], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts)
        {
            GameLeaseFactory = _ => Task.FromResult(new PuloniaGameTaskLease(null!, () => { }))
        };

        var run = await Run(service, plan);
        Assert.Equal(-300, run.Request.ServerUtcOffsetMinutes);
        var result = Assert.Single(run.NodeResults);
        Assert.Equal(PuloniaRouteCooldown.GetNextEligibleAt(Resolve("晶核"), result.FinishedAt, -300)!.Value.ToString("O"),
            result.Data.Value<string>("route_next_eligible_at"));
        // Requests in history also record the offset of the account, which will be used in continued runs.
        Assert.Equal(-300, (await store.LoadHistoryRecordAsync(plan.Id, run.RunId))!.Request.ServerUtcOffsetMinutes);
        Assert.Equal(-300, (await service.PreviewAsync(new PuloniaTaskRequest { PlanId = plan.Id })).ServerUtcOffsetMinutes);

        var pureRun = await Run(service, pure);
        Assert.Null(pureRun.AccountId);
        Assert.Equal(PuloniaServerTime.GetUtcOffsetMinutes(), pureRun.Request.ServerUtcOffsetMinutes);
    }

    /// <summary>Complete records and node results have been placed on disk before the next node is executed. Subsequent cancellation will not revoke the successful file. </summary>
    [Fact]
    public async Task SuccessAndCompletion_ArePersistedBeforeAdvancing()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var enteredSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new FileExecutor { Execute = async (task, ct) =>
        {
            if (Path.GetFileName(task.Path) == "B.json")
            {
                enteredSecond.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            return Completed();
        } };
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json"), CreateTask("落落莓", "B.json")));
        await using var service = Service(store, executor);
        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        await enteredSecond.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var state = (await store.LoadStateAsync(PuloniaInstanceKey.Primary)).State;
        var result = Assert.Single(state.ActiveRun!.NodeResults);
        var completion = Assert.Single(await CompletionsAsync(store));
        Assert.Equal(PuloniaTaskNodeStatus.Succeeded, result.Status);
        Assert.Equal(result.FinishedAt, completion.CompletedAt);
        Assert.Equal(completion.Route, Assert.Single(state.ActiveRun.RouteCompletions).Route);
        Assert.DoesNotContain("ledger", await File.ReadAllTextAsync(store.GetStatePath(PuloniaInstanceKey.Primary)));
        await service.CancelAsync(id);
        await service.WaitForCompletionAsync(id);
        Assert.Single(await CompletionsAsync(store));
    }

    /// <summary>The route completed this time is archived with the history and can still be viewed after restarting; the history file has no BOM; the execution record page displays "Route completed this time". </summary>
    [Fact]
    public async Task RouteCompletion_IsArchivedAndSurvivesRestart()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        string runId;
        await using (var service = Service(store, new FileExecutor()))
        {
            var run = await Run(service, plan);
            runId = run.RunId;
            Assert.Equal(PuloniaTaskRunStatus.Succeeded, run.Status);
            Assert.True(run.IsHistorical);
            var completion = Assert.Single(run.RouteCompletions);
            Assert.Equal(1, completion.Attempt);
            Assert.Equal(run.NodeResults[0].TaskAddress, completion.TaskAddress);
            Assert.Equal(runId, completion.RunId);
            Assert.Single(await CompletionsAsync(store));
        }
        await using var restarted = Service(store, new FileExecutor());
        var restored = await restarted.GetRunAsync(runId);
        Assert.Single(restored.RouteCompletions);
        var history = Assert.Single(await store.ListHistoryAsync());
        Assert.Single(history.RouteCompletions);
        var path = Path.Combine(_directory, "state", "history", plan.Id, history.RunId + ".json");
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.False(bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Contains("\"route_completions\"", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Contains(new PuloniaTaskRunItemViewModel(restored).RouteCompletionFields,
            field => field.Label.StartsWith("本次完成的路线") && field.Value.Contains("路线：local:"));
    }

    /// <summary>Modifying the plan after submission will not change the fixed refresh rules, and the unsuccessful queued files will not be occupied in advance. </summary>
    [Fact]
    public async Task QueuedSnapshot_KeepsOriginalRule()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new FileExecutor { Execute = async (task, ct) =>
        {
            if (Path.GetFileName(task.Path) == "block.json") { blocking.SetResult(); await release.Task.WaitAsync(ct); }
            return Completed();
        } };
        var first = await store.SavePlanAsync(Plan(CreateTask("落落莓", "block.json")));
        var second = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json", new JObject { ["mode"] = "rolling", ["hours"] = 5 })));
        await using var service = Service(store, executor);
        var firstId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = first.Id });
        await blocking.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var secondId = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = second.Id });
        Assert.Empty(await CompletionsAsync(store));
        second.RootTask.Children[0].Settings[PuloniaSettingCatalog.RouteCooldownKey] = new JObject { ["mode"] = "disabled" };
        await store.SavePlanAsync(second);
        release.SetResult();
        await service.WaitForCompletionAsync(firstId);
        var run = await service.WaitForCompletionAsync(secondId);
        var rule = Assert.Single(run.RouteCompletions).Rule;
        Assert.Equal((PuloniaRouteRefreshMode.Rolling, (double?)5), (rule.Mode, rule.Hours));
    }

    /// <summary>Each route only retains the latest completion record, and the details of each success are still in the "This Completed Route" in the respective running history. </summary>
    [Fact]
    public async Task Completions_KeepOnlyLatestSuccessPerRoute()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor();
        // There is no restriction on execution of unknown materials, and the same file can be successfully executed multiple times in a row.
        var plan = await store.SavePlanAsync(Plan(CreateTask("未知材料", "A.json"), CreateTask("未知材料", "B.json")));
        await using var service = Service(store, executor);
        var runs = new List<PuloniaTaskRunView>();
        for (var i = 0; i < 3; i++)
            runs.Add(await Run(service, plan));

        Assert.Equal(6, executor.Executions);
        var completions = await CompletionsAsync(store);
        Assert.Equal(2, completions.Count);
        Assert.All(completions, completion => Assert.Equal(runs[^1].RunId, completion.RunId));
        Assert.All(runs, run => Assert.Equal(2, run.RouteCompletions.Count));
        Assert.All(await store.ListHistoryAsync(), record => Assert.Equal(2, record.RouteCompletions.Count));
    }

    /// After the <summary> timeout, the old executor cannot write a completion record or success result even if it returns a complete success. </summary>
    [Fact]
    public async Task Timeout_RejectsLateSuccess()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var executor = new FileExecutor { Execute = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => { }); return Completed(); } };
        var task = CreateTask("落落莓", "A.json");
        task.Policy.TimeoutSeconds = 0.1;
        var plan = await store.SavePlanAsync(Plan(task));
        await using var service = Service(store, executor);
        var run = await Run(service, plan);
        Assert.Equal(PuloniaTaskNodeStatus.TimedOut, Assert.Single(run.NodeResults).Status);
        Assert.Empty(await CompletionsAsync(store));
        Assert.Empty(run.RouteCompletions);
    }

    /// <summary>Cancellation will not leave acquisition occupation; the entire file can be re-run from the beginning next time. </summary>
    [Fact]
    public async Task Cancellation_DoesNotReserveFile()
    {
        using var store = new PuloniaTaskStore(Path.Combine(_directory, "state"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new FileExecutor { Execute = async (_, ct) => { started.SetResult(); await Task.Delay(Timeout.Infinite, ct); return Completed(); } };
        var plan = await store.SavePlanAsync(Plan(CreateTask("落落莓", "A.json")));
        await using var service = Service(store, executor);
        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await service.CancelAsync(id);
        Assert.Equal(PuloniaTaskRunStatus.Cancelled, (await service.WaitForCompletionAsync(id)).Status);
        Assert.Empty(await CompletionsAsync(store));
        executor.Execute = null;
        Assert.Equal(PuloniaTaskRunStatus.Succeeded, (await Run(service, plan)).Status);
    }

    /// <summary>
    /// Writing order: write completion records first, then write node results. Step 2 (state.json) If the disk writing fails, the circuit will be blown and will not be retried. Success will not appear in the memory result;
    /// However, the completion record already exists. After restarting, press CD next time to skip this route and it will not be repeated.
    /// </summary>
    [Fact]
    public async Task StateWriteFailure_KeepsCompletionAndNextRunSkips()
    {
        var stateDirectory = Path.Combine(_directory, "state");
        using var store = new PuloniaTaskStore(stateDirectory);
        var stateFile = store.GetStatePath(PuloniaInstanceKey.Primary);
        var executor = new FileExecutor { Execute = (_, _) =>
        {
            File.Move(stateFile, stateFile + ".saved");
            Directory.CreateDirectory(stateFile);
            return Task.FromResult(Completed());
        } };
        var task = CreateTask("落落莓", "A.json");
        task.Policy.MaxRetries = 2;
        var plan = await store.SavePlanAsync(Plan(task));
        await using (var service = Service(store, executor))
        {
            try
            {
                var run = await Run(service, plan);
                // state.json is still not writable, and the state saving at the end also fails, and the message is a persistence failure description.
                Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, run.Status);
                Assert.Equal(1, executor.Executions);
                Assert.DoesNotContain(run.NodeResults, result => result.Status == PuloniaTaskNodeStatus.Succeeded);
                Assert.Empty(run.RouteCompletions);
                // Step 1 Completed: Completed Record in Account Directory
                Assert.Single(await CompletionsAsync(store));
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id }));
            }
            finally
            {
                Directory.Delete(stateFile);
                File.Move(stateFile + ".saved", stateFile);
            }
        }
        // Restart: The last active run will be interrupted, and the next run will be skipped as completed.
        executor.Execute = null;
        await using var restarted = Service(store, executor);
        var next = await Run(restarted, plan);
        var skipped = Assert.Single(next.NodeResults);
        Assert.Equal(PuloniaTaskNodeStatus.Skipped, skipped.Status);
        Assert.Equal(PuloniaRouteCooldown.ReasonCooldownActive, skipped.ReasonCode);
        Assert.Equal(1, executor.Executions);
    }

    /// <summary>Step 1 (Complete Recording) If the disk writing fails, the circuit fuse will be blown, the node success result will not be written, and the node will not be retried. </summary>
    [Fact]
    public async Task CompletionWriteFailure_StopsAutomationWithoutSuccess()
    {
        var stateDirectory = Path.Combine(_directory, "state");
        using var store = new PuloniaTaskStore(stateDirectory);
        var my = (await store.LoadAccountSettingsAsync()).Accounts[0].Id;
        var completionsPath = Path.Combine(stateDirectory, "accounts", my, "route-completions.json");
        var executor = new FileExecutor { Execute = (_, _) =>
        {
            // The location of the completion record is occupied by the directory, and the atomic replacement failed.
            Directory.CreateDirectory(completionsPath);
            return Task.FromResult(Completed());
        } };
        var task = CreateTask("落落莓", "A.json");
        task.Policy.MaxRetries = 2;
        var plan = await store.SavePlanAsync(Plan(task));
        await using var service = Service(store, executor);
        var run = await Run(service, plan);
        Assert.Equal(PuloniaTaskRunStatus.NeedsAttention, run.Status);
        Assert.Contains("路线完成记录写盘失败", run.Message);
        Assert.Equal(1, executor.Executions);
        Assert.DoesNotContain(run.NodeResults, result => result.Status == PuloniaTaskNodeStatus.Succeeded);
        Assert.Empty(run.RouteCompletions);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id }));
    }

    /// <summary>Generate exclusive files for this test and do not run real map tracking. </summary>
    private PuloniaTask CreateTask(string material, string file, JObject? config = null)
    {
        var path = Path.Combine(_directory, "routes", material, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
        return new PuloniaTask { Name = file, TaskType = "pathing", Path = path,
            Settings = config is null ? new JObject() : new JObject { [PuloniaSettingCatalog.RouteCooldownKey] = config } };
    }

    /// <summary>Establish material catalog parsing input. </summary>
    private PuloniaRouteRefreshRule Resolve(string material, JObject? settings = null)
        => PuloniaRouteCooldown.Resolve(Path.Combine(_directory, material, "A.json"), null,
            settings is null ? new JObject() : new JObject { [PuloniaRouteCooldown.ParameterName] = settings });

    /// <summary>Create a completion record for a route; create a new one if no run ID is given. </summary>
    private static PuloniaRouteCompletion Completion(PuloniaRouteRefreshRule rule, DateTimeOffset completedAt, string? runId = null) => new()
    {
        Route = rule.FileIdentity, CompletedAt = completedAt.ToUniversalTime(),
        RunId = runId ?? PuloniaId.NewRunId(DateTimeOffset.Now) + BetterGenshinImpact.Helpers.ShortId.Create(null, 4),
        TaskAddress = "plan/task", Attempt = 1, Instance = PuloniaInstanceKey.Primary, Rule = PuloniaRouteCompletionRule.From(rule)
    };

    /// <summary>Read the completion record of "My Account" (the initial only account). </summary>
    private static async Task<IReadOnlyList<PuloniaRouteCompletion>> CompletionsAsync(PuloniaTaskStore store)
        => await store.ReadRouteCompletionsAsync((await store.LoadAccountSettingsAsync()).Accounts[0].Id);

    /// <summary>Establish a serial service without touching the game: the map tracking node requires a game session, the lease is replaced with an empty lease, and the running account is the current account of this instance. </summary>
    private static PuloniaTaskService Service(PuloniaTaskStore store, FileExecutor executor, IPuloniaAccountService? accounts = null)
        => new(store, new PuloniaTaskBuilder(store), [executor], new PuloniaGameTaskCoordinator(null!),
            new TaskStopService(NullLogger<TaskStopService>.Instance), accountService: accounts)
        {
            GameLeaseFactory = _ => Task.FromResult(new PuloniaGameTaskLease(null!, () => { }))
        };

    /// <summary>Put the real resource reference nodes into the standard root group. </summary>
    private static PuloniaTaskPlan Plan(params PuloniaTask[] tasks) => new() { Name = "路线 CD 测试", RootTask = new PuloniaTask { Children = tasks.ToList() } };

    /// <summary>Wait for a controlled run to complete to avoid infinite waiting. </summary>
    private static async Task<PuloniaTaskRunView> Run(PuloniaTaskService service, PuloniaTaskPlan plan)
    {
        var id = await service.EnqueueAsync(new PuloniaTaskRequest { PlanId = plan.Id });
        return await service.WaitForCompletionAsync(id).WaitAsync(TimeSpan.FromSeconds(20));
    }

    /// <summary>Use the same result object conversion as the actual executor. The success fields and statistics are all from this return value. </summary>
    private static PuloniaTaskOutcome Completed() => PuloniaPathingTaskExecutor.CreateOutcome(new PathingResult(true), null);

    /// <summary>Only clean up the temporary directory generated by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    /// <summary>Controlled file executor, reuses real build and settlement paths, does not access the game; requires a game session like real map tracking. </summary>
    private sealed class FileExecutor : IPuloniaTaskExecutor
    {
        /// <summary>The actual number of executions, skipped tasks will not increase. </summary>
        public int Executions { get; private set; }
        /// <summary>Replaceable simulation of failure, cancellation or disk write exception. </summary>
        public Func<PuloniaTaskPreparedTask, CancellationToken, Task<PuloniaTaskOutcome>>? Execute { get; set; }
        /// <inheritdoc />
        public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; } = [new() { TaskType = "pathing", RequiresGameSession = true,
            DefaultParameters = new JObject { [PuloniaRouteCooldown.ParameterName] = PuloniaRouteCooldown.CreateDefaults() },
            SettingBindings = new Dictionary<string, string> { [PuloniaSettingCatalog.RouteCooldownKey] = PuloniaRouteCooldown.ParameterName },
            ParameterSchema = new JObject { ["type"] = "object", ["additionalProperties"] = true } }];
        /// <inheritdoc />
        public Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task, PuloniaTaskExecutionContext context, CancellationToken ct)
        {
            Executions++;
            return Execute?.Invoke(task, ct) ?? Task.FromResult(Completed());
        }
    }
}
