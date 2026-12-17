using System.Globalization;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;
using BetterGenshinImpact.ViewModel.Controls;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.ServiceTests;

/// <summary>Verify inventory merges, exceptions, snapshots and restores in the temporary directory without launching the game or UI. </summary>
[Collection("AccountRecordsManualOperations")]
public sealed class InventoryStoreTests : IDisposable
{
    /// <summary>When preference modifications and retention upper limit are submitted concurrently, they are both based on the latest settings in the lock and do not overwrite another modification. </summary>
    [Fact]
    public async Task Settings_ConcurrentUpdatesPreserveBothChanges()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var preference = _store.UpdateSettingsAsync(settings =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            settings.ShowExpirationColumn = true;
        });
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            var retention = _store.SetRetentionAsync("recent", 10, 5);
            release.Set();
            await Task.WhenAll(preference, retention);
            var settings = await _store.GetSettingsAsync();
            Assert.True(settings.ShowExpirationColumn);
            Assert.Equal(10, settings.RecentLimit);
            await _store.UpdateSettingsAsync(value => value.UseImageCache = false);
            Assert.Equal(10, (await _store.GetSettingsAsync()).RecentLimit);
        }
        finally { release.Set(); }
    }

    /// <summary>After the upper limit of the confirmation period is changed, the old confirmation shall not save the settings or trigger history clipping. </summary>
    [Theory]
    [InlineData("recent", 5, 10, 1)]
    [InlineData("snapshots", 7, 20, 1)]
    [InlineData("events", 5000, 10000, 1000)]
    public async Task Retention_RejectsStaleConfirmation(string kind, int original, int raised, int lower)
    {
        await _store.SetRetentionAsync(kind, raised, original);
        var path = Path.Combine(_root, "records", "settings.json");
        var before = File.ReadAllText(path);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.SetRetentionAsync(kind, lower, original));
        Assert.Equal(before, File.ReadAllText(path));
        await _store.SetRetentionAsync(kind, lower, raised);
    }

    /// <summary>The normal preference entrance cannot bypass the confirmation basis for retaining the upper limit. </summary>
    [Fact]
    public async Task Settings_PreferenceUpdateCannotChangeRetention()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _store.UpdateSettingsAsync(settings => settings.RecentLimit = 1));
        Assert.Equal(5, (await _store.GetSettingsAsync()).RecentLimit);
    }

    /// <summary>Archive persistence only changes the affected date, and can complete the backup cleanup after the main file has been cleaned. </summary>
    [Fact]
    public async Task Archive_UnchangedDatesRemainUntouchedAndPendingCleanupResumes()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var directory = Path.Combine(_root, "records", Uid, "events");
        Directory.CreateDirectory(directory);
        var archived = new InventoryEvent { Name = "摩拉", State = "Completed", Archived = true,
            RecordedAt = _time, EndedAt = _time };
        var date = _time.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var archivePath = Path.Combine(directory, date + ".json");
        var text = JsonConvert.SerializeObject(new[] { archived });
        File.WriteAllText(archivePath, text);
        var stamp = File.GetLastWriteTimeUtc(archivePath);
        await _store.SetPriorAsync(Uid, "摩拉", true);
        Assert.Equal(text, File.ReadAllText(archivePath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(archivePath));
        Assert.False(File.Exists(archivePath + ".bak"));

        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var data = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        data.PendingArchiveCleanupDates.Add(date);
        data.EventReceipts["摩拉"] = ["Id:" + archived.Id];
        File.WriteAllText(path, JsonConvert.SerializeObject(data));
        File.WriteAllText(archivePath, "[]");
        File.WriteAllText(archivePath + ".bak", text);
        await _store.SetPriorAsync(Uid, "摩拉", false);
        Assert.False(File.Exists(archivePath + ".bak"));
        data = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        Assert.Empty(data.PendingArchiveCleanupDates);
        Assert.DoesNotContain(data.EventReceipts.SelectMany(pair => pair.Value), value => value.StartsWith("Id:"));
    }

    /// <summary>Accept the exception and immediately return the failed Task, without throwing an error synchronously and without entering the UID checksum storage initialization. </summary>
    [Fact]
    public async Task Resolve_AcceptReturnsFaultedTaskBeforeStorageAccess()
    {
        var task = _store.ResolveAsync("invalid-uid", "摩拉", "unknown", true);
        Assert.True(task.IsFaulted);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.Contains("异常记录不能直接接受", error.Message);
        Assert.False(Directory.Exists(Path.Combine(_root, "records")));
    }

    /// <summary>Repeated collection of failed merge events, retaining current error correlation and archive protection after cross-source alternation. </summary>
    [Fact]
    public async Task ReadFailure_RepeatsMergeAndPreserveErrorAssociation()
    {
        await _store.ReportFailureAsync(Uid, Source("a"), "摩拉", "识别失败");
        var first = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        await _store.ReportFailureAsync(Uid, Source("b"), "摩拉", "识别失败");
        for (var i = 0; i < 5; i++) await _store.ReportFailureAsync(Uid, Source("a"), "摩拉", "识别失败");
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(2, data.Events.Count);
        var repeated = data.Events.Single(item => item.Id == first.Id);
        Assert.Equal(6, repeated.RepeatCount);
        Assert.NotNull(repeated.LastReceivedAt);
        Assert.Equal(first.ErrorId, data.Errors["摩拉"].Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.UpdateEventAsync(Uid, repeated.Id, false, true));
        await _store.ReportFailureAsync(Uid, Source("a"), "摩拉", "另一种失败");
        Assert.Equal(3, (await _store.LoadAsync(Uid)).Inventory.Events.Count);
    }

    /// <summary>When the expired input verification fails, the dictionary must not be created in advance; the classification and inventory must be submitted together after correction. </summary>
    [Theory]
    [InlineData("bad-time", "1")]
    [InlineData("2026-10-30T12:00:00", "1")]
    [InlineData("2026-10-30T12:00:00Z", "3")]
    public async Task Editor_InvalidExpirationsDoNotWriteDefinition(string expiresAt, string batchQuantity)
    {
        const string name = "测试新增物品";
        var row = new AccountRecordsInventoryRow { Name = name, Quantity = 2,
            Expirations = [new() { Quantity = 1, ExpiresAt = "2026-10-30T12:00:00Z" }] };
        var editor = new AccountRecordsInventoryEditViewModel(_store, _catalog, Uid, row,
            new Dictionary<string, string>()) { Category = "测试分类", AddToDictionary = true };
        editor.ExpirationRows[0].QuantityText = batchQuantity;
        editor.ExpirationRows[0].ExpiresAtText = expiresAt;
        var saved = false;
        editor.Saved += () => saved = true;
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.False(saved);
        Assert.NotEmpty(editor.Message);
        Assert.False(File.Exists(Path.Combine(_root, "records", "item-overrides.json")));
        var workspace = await _store.LoadAsync(Uid);
        Assert.False(workspace.Definitions.ContainsKey(name));
        Assert.False(workspace.Inventory.Items.ContainsKey(name));
        editor.ExpirationRows[0].QuantityText = "1";
        editor.ExpirationRows[0].ExpiresAtText = "2026-10-30T12:00:00Z";
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.True(saved);
        Assert.Empty(editor.Message);
        workspace = await _store.LoadAsync(Uid);
        Assert.Equal("测试分类", workspace.Definitions[name]);
        Assert.Equal(2, workspace.Inventory.Items[name][0].Quantity);
    }

    /// <summary>Independent data root for each test. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BetterGI.InventoryTests", Guid.NewGuid().ToString("N"));
    /// <summary>Small and controllable public directory. </summary>
    private readonly InventoryCatalog _catalog;
    /// <summary>Test storage. </summary>
    private readonly InventoryStore _store;
    /// <summary>Fixed test account, has nothing to do with the actual account. </summary>
    private const string Uid = "100000001";

    /// <summary>In non-Gregorian calendar regions, the IDs of new events and old error supplementary events still use the resolvable Gregorian calendar UTC time. </summary>
    [Fact]
    public async Task EventIds_UseInvariantCalendarForNewAndRestoredEvents()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            var before = DateTimeOffset.UtcNow;
            var created = new InventoryEvent();
            var after = DateTimeOffset.UtcNow;
            var parsed = DateTimeOffset.ParseExact(created.Id[..22], "yyyyMMdd-HHmmssfffffff",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            Assert.InRange(parsed, before, after);

            // Simulate an old file with only error objects and no associated events to trigger the path reconstruction.
            await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1)]);
            var path = Path.Combine(_root, "records", Uid, "inventory.json");
            var document = JObject.Parse(File.ReadAllText(path));
            var error = document["Errors"]!["摩拉"]!.ToObject<InventoryError>()!;
            document["Events"] = new JArray();
            File.WriteAllText(path, document.ToString());

            var restored = Assert.Single((await _store.ReadAsync(Uid)).Inventory.Events);
            Assert.Equal(error.OccurredAt.UtcDateTime.ToString("yyyyMMdd-HHmmssfffffff", CultureInfo.InvariantCulture) + "-" + error.Id, restored.Id);
            Assert.Equal(error.Id, restored.ErrorId);
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    /// <summary> Manually confirm the archived backlog errors and terminate the increment to be verified, retaining evidence of previously completed verification. </summary>
    [Fact]
    public async Task ManualConfirmation_ArchivesErrorsAndAbortsPendingButPreservesPreviousVerification()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 100)]);
        await _store.ReportDeltaAsync(Uid, Source("gain"), [new()
        { Name = "摩拉", Delta = 20, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var verified = Report("摩拉", 120, 2);

        await _store.ReportAsync(Uid, Source("scan"), [verified]);
        var previous = (await _store.ReadAsync(Uid)).Inventory.Events.Single(item => item.Kind == "Delta");
        await _store.ReportAsync(Uid, Source("bad-a"), [Report("摩拉", -1, 3)]);
        await _store.ReportAsync(Uid, Source("bad-b"), [Report("摩拉", -2, 4)]);
        // The red light does not prevent subsequent valid verification records from updating the current inventory.
        var later = Report("摩拉", 122, 4);

        await _store.ReportAsync(Uid, Source("later-scan"), [later]);
        Assert.Equal(122, (await _store.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
        await _store.ReportDeltaAsync(Uid, Source("gain"), [new()
        { Name = "摩拉", Delta = 5, RecordedAt = _time.AddMinutes(5).ToString("O") }]);
        var before = (await _store.ReadAsync(Uid)).Inventory;
        var errors = before.Events.Where(item => item.State == "Error").Select(item => item.Id).ToArray();
        var pendingId = before.Events.Single(item => item.State == "Pending").Id;

        await _store.SetLocalQuantityAsync(Uid, "摩拉", 124);
        var after = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Equal(124, after.Items["摩拉"][0].Quantity);
        Assert.Equal("AccountRecords.SetLocalQuantityAsync", after.Items["摩拉"][0].Source);
        Assert.Empty(after.Errors);
        Assert.Equal(2, errors.Length);
        Assert.All(errors, id => Assert.Contains(after.Events, item => item.Id == id && item.State == "Error" && item.Archived));
        var completed = after.Events.Single(item => item.Id == pendingId);
        Assert.Equal("Aborted", completed.State);
        Assert.True(completed.Archived);
        Assert.Null(completed.VerifiedCorrect);
        Assert.Empty(completed.VerificationSource);
        Assert.Contains(completed.History, line => line.Contains("ManualConfirmation") && line.Contains("Quantity=124"));
        var oldCompleted = after.Events.Single(item => item.Id == previous.Id);
        Assert.Equal(previous.VerificationId, oldCompleted.VerificationId);
        Assert.Equal(previous.VerifiedCorrect, oldCompleted.VerifiedCorrect);
        Assert.Equal(previous.History, oldCompleted.History);
        Assert.False(oldCompleted.Archived);
        Assert.Equal("Warning", InventoryEventPolicy.SelectActive(after.Events.Where(item => item.Name == "摩拉"))!.State);
        Assert.Single(after.Events.Where(item => item.Kind == "VerifiedErrorWarning" && !item.Archived));

        // Subsequent reads cannot clear new errors just because the most recent inventory came from manual; another manual submission ends it.
        await _store.ReportFailureAsync(Uid, Source("new-failure"), "摩拉", "新的采集失败");
        Assert.Contains("摩拉", (await _store.ReadAsync(Uid)).Inventory.Errors.Keys);
        await _store.SetLocalQuantityAsync(Uid, "摩拉", 130);
        var repeated = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Equal(completed.VerificationId, repeated.Events.Single(item => item.Id == pendingId).VerificationId);
        Assert.Null(repeated.Events.Single(item => item.Id == pendingId).VerifiedCorrect);
        Assert.Equal(completed.History, repeated.Events.Single(item => item.Id == pendingId).History);
        var resolved = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Empty(resolved.Errors);
        Assert.Equal(130, resolved.Items["摩拉"][0].Quantity);
    }

    /// <summary>Revising unknown names will process all backlog errors and cover the target with the total number of workers. Subsequent reports with the same name will still be independently verified. </summary>
    [Fact]
    public async Task ManualRename_ArchivesAllOriginalNameErrorsWithoutCreatingAlias()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("未知名称", 10)]);
        await _store.ReportAsync(Uid, Source("scan-2"), [Report("未知名称", 20, 1)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "未知名称", Delta = 5, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 100)]);
        var workspace = await _store.ReadAsync(Uid);
        var error = workspace.Inventory.Errors["未知名称"];
        var originalEvents = workspace.Inventory.Events.Where(item => item.Name == "未知名称").ToDictionary(item => item.Id);
        var editor = new AccountRecordsInventoryEditViewModel(_store, _catalog, Uid,
            new AccountRecordsInventoryRow { Name = "未知名称", Error = error }, workspace.Definitions)
        { Name = "摩拉", QuantityText = "12" };
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.Empty(editor.Message);
        var after = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Equal(12, after.Items["摩拉"][0].Quantity);
        Assert.DoesNotContain("未知名称", after.Errors.Keys);
        var archived = after.Events.Where(item => item.Name == "未知名称").ToArray();
        Assert.Equal(3, archived.Length);
        Assert.All(archived, item =>
        {
            Assert.True(item.Archived);
            Assert.Equal("Error", item.State);
            var correction = Assert.Single(item.History.Where(line => line.StartsWith("ManualCorrection ", StringComparison.Ordinal)));
            Assert.Equal($"ManualCorrection OriginalName=未知名称; Name=摩拉; Source=AccountRecords.SetLocalQuantityAsync; Quantity=12; RecordedAt={after.Items["摩拉"][0].RecordedAt.ToString("O", CultureInfo.InvariantCulture)}", correction);
            Assert.Equal(originalEvents[item.Id].Message, item.Message);
            Assert.Equal(originalEvents[item.Id].History, item.History.Take(originalEvents[item.Id].History.Count));
        });
        Assert.DoesNotContain("未知名称", after.Items.Keys);
        await _store.ReportAsync(Uid, Source("new-scan"), [Report("未知名称", 30, 3)]);
        var later = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Contains("未知名称", later.Errors.Keys);
        Assert.Equal(12, later.Items["摩拉"][0].Quantity);
        // Subsequent manual confirmation only handles new anomalies and does not overwrite already archived correction evidence.
        await _store.SetLocalQuantityAsync(Uid, "摩拉", 13, originalName: "未知名称");
        var confirmed = (await _store.ReadAsync(Uid)).Inventory;
        foreach (var item in archived)
            Assert.Equal(item.History, confirmed.Events.Single(value => value.Id == item.Id).History);
    }

    /// <summary>All empty name forms are rejected before batch writing, leaving no partial writes of valid items or empty name error lines. </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task EmptyNames_RejectWholeBatchBeforeWriting(string? name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ReportAsync(Uid, Source("scan"),
            [Report("摩拉", 100), Report(name!, 10)]));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.ReportDeltaAsync(Uid, Source("delta"),
            [new() { Name = "摩拉", Delta = 1, RecordedAt = _time.ToString("O") },
             new() { Name = name!, Delta = 1, RecordedAt = _time.ToString("O") }]));
        var data = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Empty(data.Items);
        Assert.Empty(data.Errors);
        Assert.Empty(data.Events);
    }

    /// <summary>Old errors use clear manual verification guidelines in details but do not modify the original event evidence. </summary>
    [Fact]
    public void LegacyVerificationError_ExplainsTimeOrderWithoutRewritingEvidence()
    {
        const string original = "核实记录已过期，无法确认当前库存变动。";
        var entry = new InventoryEvent { Name = "摩拉", State = "Error", Message = original, History = [original] };
        var viewModel = new AccountRecordsEventsViewModel(new InventoryDocument { Events = [entry] }, entry.Id,
            (_, _) => Task.FromResult(new InventoryDocument()));
        Assert.Contains("早于待核实的库存变动", viewModel.Details);
        Assert.Contains("当前实际库存总数", viewModel.Details);
        Assert.Equal(original, entry.Message);
        Assert.Contains(original, viewModel.HistoryDetails);
    }

    /// <summary>Only event changes also update the total table file time; the lightweight check does not rely on inventory business time or read content. </summary>
    [Fact]
    public async Task SnapshotTimestamp_TracksEventOnlyChanges()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "摩拉", Delta = 1, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
        var before = await _store.ReadAsync(Uid);
        Assert.Equal(before.UpdatedAt, await _store.GetInventoryUpdatedAtAsync(Uid));
        var pending = before.Inventory.Events.Single(item => item.State == "Pending");
        await _store.UpdateEventAsync(Uid, pending.Id, true, false);
        var after = await _store.ReadAsync(Uid);
        Assert.Equal(before.Inventory.ModifiedAt, after.Inventory.ModifiedAt);
        Assert.True(after.UpdatedAt > before.UpdatedAt);
        Assert.Equal(after.UpdatedAt, await _store.GetInventoryUpdatedAtAsync(Uid));
    }

    /// <summary>Exclude newly blocked items when submitting, and do not archive newly arrived completion events or other types. </summary>
    [Fact]
    public async Task BatchArchive_RechecksBlockersAndPreservesUnselectedEvents()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10), Report("须臾树脂", 2)]);
        var data = (await _store.ReadAsync(Uid)).Inventory;
        data.Events.AddRange([
            new() { Id = "a", Name = "摩拉", Kind = "Delta", State = "Completed" },
            new() { Id = "b", Name = "须臾树脂", Kind = "Delta", State = "Completed" }
        ]);
        var ids = InventoryEventPolicy.GetCompletedArchiveCandidates(data, "Delta").Select(item => item.Id).ToArray();
        Assert.Equal(2, ids.Length);
        data.Events.AddRange([
            new() { Id = "z-block", Name = "须臾树脂", Kind = "Delta", State = "Pending" },
            new() { Id = "c", Name = "摩拉", Kind = "Delta", State = "Completed" },
            new() { Id = "0-other", Name = "摩拉", Kind = "Requirement", State = "Completed" }
        ]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        File.WriteAllText(path, JsonConvert.SerializeObject(data));
        Assert.Equal(1, await _store.ArchiveCompletedEventsAsync(Uid, "Delta", ids));
        data = (await _store.ReadAsync(Uid)).Inventory;
        Assert.True(data.Events.Single(item => item.Id == "a").Archived);
        Assert.All(data.Events.Where(item => item.Id is "b" or "c" or "0-other"), item => Assert.False(item.Archived));
        // Unsolicited requests also cannot bypass unresolved Pending.
        Assert.Equal(0, await _store.ArchiveCompletedEventsAsync(Uid, "Delta", ["b"]));
    }

    /// <summary>The display reading of new accounts only returns the default content and does not create any data files. </summary>
    [Fact]
    public async Task ReadSnapshot_DoesNotInitializeStorage()
    {
        var directory = Path.Combine(_root, "records");
        Assert.False(Directory.Exists(directory));
        var snapshot = await _store.ReadAsync(Uid);
        Assert.Empty(snapshot.Inventory.Items);
        Assert.Contains("摩拉", snapshot.Definitions.Keys);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>Expiration status is updated by explicit maintenance; reading impressions cannot overwrite inventory, snapshots, or reminders. </summary>
    [Fact]
    public async Task ReadSnapshot_SeparatesExpirationMaintenance()
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 2, ExpiresAt = _time.AddDays(3).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        var directory = Path.Combine(_root, "records");
        var path = Path.Combine(directory, Uid, "inventory.json");
        var document = JObject.Parse(File.ReadAllText(path));
        document["Items"]!["须臾树脂"]![0]!["Expirations"]![0]!["ExpiresAt"] = _time.AddMinutes(-1).ToString("O");
        File.WriteAllText(path, document.ToString());
        var files = Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => (Text: File.ReadAllText(file), Time: File.GetLastWriteTimeUtc(file)));
        var snapshot = await _store.ReadAsync(Uid);
        Assert.DoesNotContain(snapshot.Inventory.Events, item => item.Kind == "ExpirationCheck" && !item.Archived);
        Assert.Equal(files.Count, Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length);
        foreach (var (file, previous) in files)
        {
            Assert.Equal(previous.Text, File.ReadAllText(file));
            Assert.Equal(previous.Time, File.GetLastWriteTimeUtc(file));
        }
        await _store.MaintainAsync(Uid);
        Assert.Contains((await _store.ReadAsync(Uid)).Inventory.Events, item => item.Kind == "ExpirationCheck" && item.State == "Pending" && !item.Archived);
    }

    /// <summary>New associations are independent of log copy; old records can be filled in as they are read without rewriting the file. </summary>
    [Fact]
    public async Task ErrorAssociation_UsesTypedIdAndReadsLegacyHistory()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportAsync(Uid, Source("old"), [Report("摩拉", 8, -1)]);
        var data = (await _store.ReadAsync(Uid)).Inventory;
        var error = data.Errors["摩拉"];
        var item = data.Events.Single(value => value.State == "Error");
        Assert.Equal(error.Id, item.ErrorId);
        item.History.Clear();
        Assert.Equal(error.Id, item.ErrorId);
        Assert.False(error.CanAccept);

        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var document = JObject.Parse(File.ReadAllText(path));
        var oldEvent = document["Events"]!.OfType<JObject>().Single(value => (string?)value["Id"] == item.Id);
        oldEvent.Remove("ErrorId");
        var legacy = document.ToString();
        File.WriteAllText(path, legacy);
        data = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Equal(error.Id, data.Events.Single(value => value.Id == item.Id).ErrorId);
        Assert.Equal(legacy, File.ReadAllText(path));
        await _store.ResolveAsync(Uid, "摩拉", error.Id, false);
        Assert.Equal(10, (await _store.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>The editor opened first is still protected when submitting, while task reporting and inventory viewing are not affected by the lock. </summary>
    [Fact]
    public async Task ManualEditor_IsBlockedButAutomaticReportsContinue()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var workspace = await _store.LoadAsync(Uid);
        var editor = new AccountRecordsInventoryEditViewModel(_store, _catalog, Uid,
            new AccountRecordsInventoryRow { Name = "摩拉", Quantity = 80 }, workspace.Definitions)
        { QuantityText = "999" };
        using (await AccountRecordsInteractionGate.Instance.LockForTaskAsync())
        {
            await editor.SaveCommand.ExecuteAsync(null);
            Assert.Equal(AccountRecordsInteractionGate.LockedMessage, editor.Message);
            Assert.Equal(80, (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
            await _store.ReportAsync(Uid, Source("another-scan"), [Report("摩拉", 81, 1)]);
            Assert.Equal(81, (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
        }
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal("", editor.Message);
        Assert.Equal(999, (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Normal reporting retains batch evidence, repeated input does not add new events, and daily reading does not load archives. </summary>
    [Fact]
    public async Task EventHistory_RecordsSuccessWithoutChangingDuplicateHandling()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var item = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        Assert.Equal("Completed", item.State);
        Assert.True(item.Archived);
        Assert.NotEmpty(item.AttemptId);
        Assert.Empty((await _store.LoadAsync(Uid, includeHistory: false)).Inventory.Events);
        Assert.Equal(1, (await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)])).DuplicateCount);
        Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        Assert.DoesNotContain("Attempts", File.ReadAllText(Path.Combine(_root, "records", "sources.json")));
    }

    /// <summary>The old source summary is only migrated once, the old settings can be read, and subsequent saves only use the new fields. </summary>
    [Fact]
    public async Task EventHistory_MigratesLegacySourcesAndSettings()
    {
        var directory = Path.Combine(_root, "records");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "settings.json"), "{\"ArchivedEventLimit\":100}");
        File.WriteAllText(Path.Combine(directory, "sources.json"), JsonConvert.SerializeObject(new
        {
            scan = new { Reference = "scan", DisplayName = "scan", Attempts = new[]
                { new { Id = "old-attempt", Uid, CreatedAt = _time, Failed = true, Errors = new[] { "旧错误" } } } }
        }));
        var workspace = await _store.LoadAsync(Uid);
        Assert.Equal(1000, workspace.Settings.EventLimit);
        var item = Assert.Single(workspace.Inventory.Events);
        Assert.Equal("old-attempt", item.AttemptId);
        Assert.Equal("Error", item.State);
        Assert.True(item.Archived);
        Assert.DoesNotContain("Attempts", File.ReadAllText(Path.Combine(directory, "sources.json")));
        Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        await _store.ConfigureAsync(workspace.Settings);
        Assert.DoesNotContain("ArchivedEventLimit", File.ReadAllText(Path.Combine(directory, "settings.json")));
    }

    /// <summary>UIDs not supported in the old dictionary will not block the migration of legitimate accounts, and will not be migrated again after reopening. </summary>
    [Theory]
    [InlineData("1")]
    [InlineData("012345678")]
    [InlineData("12345678901234567890")]
    public async Task SourceMigration_SkipsUnsupportedUidAndPersistsCleanup(string unsupportedUid)
    {
        var directory = Path.Combine(_root, "records");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sources.json");
        File.WriteAllText(path, JsonConvert.SerializeObject(new
        {
            scan = new { Reference = "scan", DisplayName = "scan", Attempts = new[]
            {
                new { Id = "unsupported", Uid = unsupportedUid, CreatedAt = _time, Failed = false, Errors = Array.Empty<string>() },
                new { Id = "supported", Uid, CreatedAt = _time, Failed = false, Errors = Array.Empty<string>() }
            } }
        }));
        var workspace = await _store.LoadAsync(Uid);
        Assert.Equal("supported", Assert.Single(workspace.Inventory.Events).AttemptId);
        Assert.False(Directory.Exists(Path.Combine(directory, unsupportedUid)));
        Assert.DoesNotContain("Attempts", File.ReadAllText(path));
        var reopened = new InventoryStore(_catalog, directory);
        Assert.Single((await reopened.LoadAsync(Uid)).Inventory.Events);
        await reopened.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        Assert.Equal(10, (await reopened.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>The completion status only displays verification results for incremental events, and explicit null sources will not block CCB. </summary>
    [Theory]
    [InlineData("Report", null, false)]
    [InlineData("Requirement", null, false)]
    [InlineData("Delta", null, true)]
    [InlineData("Delta", "scan", true)]
    public async Task CompletedRow_OnlyDeltaShowsVerification(string kind, string? verificationSource, bool showsResult)
    {
        var workspace = await _store.ReadAsync(Uid);
        workspace.Sources["scan"] = new AccountRecordSource { Reference = "scan", DisplayName = "测试扫描" };
        workspace.Settings.PreferReadableSource = true;
        workspace.Inventory.Events.Add(JsonConvert.DeserializeObject<InventoryEvent>(JsonConvert.SerializeObject(new
        {
            Name = "摩拉", Kind = kind, State = "Completed", Source = "scan",
            VerificationSource = verificationSource, VerifiedCorrect = true
        }))!);
        var rows = await new AccountRecordsInventoryRowFactory(_catalog, new InventoryIconCache()).BuildAsync(workspace);
        var row = Assert.Single(rows);
        Assert.Equal(showsResult, row.StatusDetails.Contains("累计推算与确认库存："));
        if (showsResult) Assert.Contains("累计推算与确认库存：一致", row.StatusDetails);
        if (showsResult && verificationSource != null) Assert.Contains("核实来源：测试扫描", row.StatusDetails);
    }

    /// <summary>Soft cap protection for unresolved events, successful records can be eliminated; cleared events cannot be revived after saving. </summary>
    [Fact]
    public async Task EventRetention_ProtectsUnresolvedEventsAboveLimit()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var data = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        for (var index = 0; index < 1001; index++)
            data.Events.Add(new InventoryEvent { Name = "摩拉", State = index % 2 == 0 ? "Pending" : "Error" });
        File.WriteAllText(path, JsonConvert.SerializeObject(data));
        await _store.ConfigureAsync(new AccountRecordsSettings { EventLimit = 1000 });
        var retained = (await _store.LoadAsync(Uid)).Inventory.Events;
        Assert.Equal(1001, retained.Count);
        Assert.All(retained, item => Assert.False(item.Archived));
        Assert.DoesNotContain(retained, item => item.State == "Completed");
        Assert.Equal(5000, new AccountRecordsSettings().EventLimit);
    }

    /// <summary>Error filtering does not change the full snapshot, allowing non-error targets to be displayed when jumping from specific reminders. </summary>
    [Fact]
    public void EventDialog_DefaultFilterAndExplicitNavigation()
    {
        var error = new InventoryEvent { State = "Error" };
        var pending = new InventoryEvent { State = "Pending" };
        InventoryEvent[] events = [error, pending];
        var inventory = new InventoryDocument { Events = events.ToList() };
        var vm = new AccountRecordsEventsViewModel(inventory, null,
            (_, _) => Task.FromResult(inventory));
        Assert.Same(error, Assert.Single(vm.Events));
        vm.ErrorsOnly = false;
        Assert.Equal(2, vm.Events.Count);
        var targeted = new AccountRecordsEventsViewModel(inventory, pending.Id,
            (_, _) => Task.FromResult(inventory));
        Assert.False(targeted.ErrorsOnly);
        Assert.Same(pending, targeted.Selected);
    }

    /// <summary>After clearing the user dictionary, the supplementary items will be deleted and will not be restored even if there is an old backup; the original item directory will still be retained. </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t")]
    [InlineData("{}")]
    public async Task UserDictionary_EmptyContentDoesNotRestoreBackup(string content)
    {
        var path = Path.Combine(_root, "records", "item-overrides.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var original = JsonConvert.SerializeObject(new Dictionary<string, InventoryItemOverride>
        { ["测试补充物品"] = new() { Category = "测试分类" } });
        File.WriteAllText(path, original);
        File.WriteAllText(path + ".bak", original);
        Assert.Contains("测试补充物品", (await _store.LoadAsync(Uid)).Definitions.Keys);
        File.WriteAllText(path, content);
        var definitions = (await _store.LoadAsync(Uid)).Definitions;
        Assert.DoesNotContain("测试补充物品", definitions.Keys);
        Assert.Contains("摩拉", definitions.Keys);
        Assert.Equal(content, File.ReadAllText(path));
    }
    /// <summary>All test reports are earlier than the current time. </summary>
    private readonly DateTimeOffset _time = DateTimeOffset.UtcNow.AddHours(-2);

    /// <summary>Create a test dictionary without relying on resource packages or user directories. </summary>
    public InventoryStoreTests()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "items.csv");
        File.WriteAllText(path, "item_name,material_type\n甜甜花,\n摩拉,货币\n");
        _catalog = new InventoryCatalog(path);
        _store = new InventoryStore(_catalog, Path.Combine(_root, "records"));
    }

    /// <summary>Construct a report with clear time zone. </summary>
    private InventoryReport Report(string name, long count, int minute = 0) => new()
    { Name = name, Quantity = count, RecordedAt = _time.AddMinutes(minute).ToString("O", CultureInfo.InvariantCulture) };

    /// <summary>Source citations use the original table of contents. </summary>
    private static AccountRecordSource Source(string reference) => new() { Reference = reference, DisplayName = reference };

    /// The <summary> exchange only carries the current item, and the round trip retains the zero value, original UTC time and source. </summary>
    [Fact]
    public async Task Exchange_RoundTripPreservesCurrentRecord()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 8)]);
        await _store.ReportAsync(Uid, Source("b"), [Report("摩拉", 0, 1)]);
        var package = await _store.ExportInventoryAsync(Uid);
        var path = Path.Combine(_root, "exchange.json");
        await File.WriteAllTextAsync(path, package.ToString());
        var parsed = await InventoryStore.ReadExchangeAsync(path);
        var result = await _store.ImportInventoryAsync(parsed, "100000002", false);
        Assert.Single(result.Accepted);
        var record = Assert.Single((await _store.LoadAsync("100000002")).Inventory.Items["摩拉"]);
        Assert.Equal(0L, record.Quantity);
        Assert.Equal(_time.AddMinutes(1), record.RecordedAt);
        Assert.Equal("b", record.Source);
    }

    /// <summary>The missing historical time cannot be mistakenly written as this import time, and any structural errors should be rejected before writing. </summary>
    [Fact]
    public async Task Exchange_MissingTimeRejectedBeforeWrite()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 8)]);
        var package = await _store.ExportInventoryAsync(Uid);
        ((Newtonsoft.Json.Linq.JObject)package["accounts"]![Uid]!["inventory"]!["摩拉"]![0]!).Remove("recordedAt");
        await Assert.ThrowsAsync<InvalidDataException>(() => _store.ImportInventoryAsync(package, "100000002", false));
        Assert.DoesNotContain("100000002", await _store.ListUidsAsync());
    }

    /// <summary>Old import entry exception; the file cannot tamper with the registered source name or clear out unmentioned material. </summary>
    [Fact]
    public async Task Exchange_OldRecordKeepsCurrentAndLocalSourceName()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 8)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["sources"]!["a"]!["displayName"] = "外部改名";
        await _store.ReportAsync("100000002", Source("a"), [Report("摩拉", 9, 1), Report("甜甜花", 3, 1)]);
        var result = await _store.ImportInventoryAsync(package, "100000002", false);
        Assert.Single(result.Rejected);
        var workspace = await _store.LoadAsync("100000002");
        Assert.Equal(9L, workspace.Inventory.Items["摩拉"][0].Quantity);
        Assert.Equal(3L, workspace.Inventory.Items["甜甜花"][0].Quantity);
        Assert.Equal("a", workspace.Sources["a"].DisplayName);
        Assert.Equal("RecordConflict", workspace.Inventory.Errors["摩拉"].Code);
    }

    /// <summary>External dictionaries must be explicitly authorized; even after authorization, they cannot overwrite existing local classifications. </summary>
    [Fact]
    public async Task Exchange_DefinitionsRequireConsentAndPreserveLocalCategory()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["itemDefinitions"]!["甜甜花"] = new Newtonsoft.Json.Linq.JObject { ["category"] = "外部分类" };
        await _store.ImportInventoryAsync(package, "100000002", false);
        Assert.Equal("", (await _store.LoadAsync("100000002")).Definitions["甜甜花"]);
        await _store.DefineAsync("甜甜花", "本地分类");
        await _store.ImportInventoryAsync(package, "100000002", true);
        Assert.Equal("本地分类", (await _store.LoadAsync("100000002")).Definitions["甜甜花"]);
    }

    /// <summary>The quantity remains unchanged and is updated. Only one item from the same source is left and moved to the head of the queue. </summary>
    [Fact]
    public async Task SameQuantity_MovesSourceToFrontWithoutDuplicate()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        await _store.ReportAsync(Uid, Source("b"), [Report("甜甜花", 8, 1)]);
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8, 2)]);
        var records = (await _store.LoadAsync(Uid)).Inventory.Items["甜甜花"];
        Assert.Equal(new[] { "a", "b" }, records.Select(record => record.Source));
        Assert.Equal(_time.AddMinutes(2), records[0].RecordedAt);
    }

    /// <summary>Partial exceptions do not prevent valid items; a value of zero is a true record. </summary>
    [Fact]
    public async Task InvalidNameAndNegativeQuantity_DoNotBlockValidZero()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 0), Report("甜甜花", -1), Report("未知物品", 5)]);
        var document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(0L, document.Items["摩拉"][0].Quantity);
        Assert.False(document.Items.ContainsKey("未知物品"));
        Assert.Equal(2, document.Errors.Count);
    }

    /// <summary> If recognition fails, the existing quantity cannot be changed to zero or its time must be refreshed. </summary>
    [Fact]
    public async Task ReadFailure_PreservesLastValidRecord()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        await _store.ReportFailureAsync(Uid, Source("a"), "甜甜花", "没有识别到数量");
        var document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(8L, document.Items["甜甜花"][0].Quantity);
        Assert.Equal(_time, document.Items["甜甜花"][0].RecordedAt);
        Assert.Equal("ReadFailed", document.Errors["甜甜花"].Code);
    }

    /// <summary>Clearing the table retains the UID, while deleting the account removes the UID; both remove the inventory. </summary>
    [Fact]
    public async Task ClearAndDeleteUid_HaveDistinctSemantics()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        await _store.ClearAsync(Uid, false, false);
        Assert.Contains(Uid, await _store.ListUidsAsync());
        Assert.Empty((await _store.LoadAsync(Uid)).Inventory.Items);
        await _store.ClearAsync(Uid, true, true);
        Assert.DoesNotContain(Uid, await _store.ListUidsAsync());
    }

    /// <summary>
    /// The data directory is renamed when the account UID is modified: the UID in the main inventory file and backup is rewritten to a new value, and the original inventory and events can be read out by pressing the new UID;
    /// If the new UID already has data, it will be rejected and both sides will remain unchanged; if the old UID has no data, the directory will not be created.
    /// </summary>
    [Fact]
    public async Task RenameUid_MovesRecordsAndRejectsExistingTarget()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 8)]);
        await _store.ReportAsync(Uid, Source("a"), [Report("摩拉", 9, 1)]);
        const string renamed = "100000002";

        await _store.RenameUidAsync(Uid, renamed);

        Assert.False(await _store.HasUidDataAsync(Uid));
        Assert.True(await _store.HasUidDataAsync(renamed));
        Assert.Equal(9, (await _store.LoadAsync(renamed)).Inventory.Items["摩拉"][0].Quantity);
        var directory = Path.Combine(_root, "records", renamed);
        Assert.Equal(renamed, (string?)JObject.Parse(File.ReadAllText(Path.Combine(directory, "inventory.json")))["Uid"]);
        Assert.Equal(renamed, (string?)JObject.Parse(File.ReadAllText(Path.Combine(directory, "inventory.json.bak")))["Uid"]);

        // The target already has data: reject, do not merge the two records
        await _store.ReportAsync("100000003", Source("a"), [Report("摩拉", 3)]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.RenameUidAsync(renamed, "100000003"));
        Assert.Equal(9, (await _store.LoadAsync(renamed)).Inventory.Items["摩拉"][0].Quantity);
        Assert.Equal(3, (await _store.LoadAsync("100000003")).Inventory.Items["摩拉"][0].Quantity);

        // Old UIDs have no data: do nothing; UIDs with a leading 0 cannot have data
        await _store.RenameUidAsync("100000009", "100000010");
        Assert.False(await _store.HasUidDataAsync("100000010"));
        Assert.False(await _store.HasUidDataAsync("012345678"));
    }

    /// <summary>Conflict errors are prohibited from being accepted; discarding only clears exceptions and does not overwrite the confirmed inventory. </summary>
    [Fact]
    public async Task OlderRecord_CannotBeAccepted()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 10, 2)]);
        await _store.ReportAsync(Uid, Source("b"), [Report("甜甜花", 8)]);
        var document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(10L, document.Items["甜甜花"][0].Quantity);
        var error = document.Errors["甜甜花"];
        Assert.Equal(10L, error.Current!.Quantity);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ResolveAsync(Uid, "甜甜花", error.Id, true));
        await _store.ResolveAsync(Uid, "甜甜花", error.Id, false);
        document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(10L, document.Items["甜甜花"][0].Quantity);
        Assert.Equal(_time.AddMinutes(2), document.Items["甜甜花"][0].RecordedAt);
        Assert.Empty(document.Errors);
    }

    /// <summary>A new report occurs after opening the exception details, and the old processing request cannot overwrite the new inventory. </summary>
    [Fact]
    public async Task ConflictAcceptance_RejectsChangedCurrentRecord()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 10, 2)]);
        await _store.ReportAsync(Uid, Source("b"), [Report("甜甜花", 8)]);
        var error = (await _store.LoadAsync(Uid)).Inventory.Errors["甜甜花"];
        await _store.ReportAsync(Uid, Source("c"), [Report("甜甜花", 12, 3)]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ResolveAsync(Uid, "甜甜花", error.Id, true));
        Assert.Equal(12L, (await _store.LoadAsync(Uid)).Inventory.Items["甜甜花"][0].Quantity);
    }

    /// <summary>If the queue exceeds the configuration upper limit, only the source that has not been reported for the longest time will be eliminated. </summary>
    [Fact]
    public async Task RecentQueue_RespectsConfiguredLimit()
    {
        await _store.ConfigureAsync(new AccountRecordsSettings { RecentLimit = 2 });
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        await _store.ReportAsync(Uid, Source("b"), [Report("甜甜花", 8, 1)]);
        await _store.ReportAsync(Uid, Source("c"), [Report("甜甜花", 8, 2)]);
        Assert.Equal(new[] { "c", "b" }, (await _store.LoadAsync(Uid)).Inventory.Items["甜甜花"].Select(record => record.Source));
    }

    /// <summary>External times without time zones are explicitly rejected instead of guessing at local time. </summary>
    [Fact]
    public async Task AmbiguousTime_ProducesErrorWithoutInventory()
    {
        await _store.ReportAsync(Uid, Source("a"), [new InventoryReport { Name = "甜甜花", Quantity = 8, RecordedAt = "2026-10-26 12:00:00" }]);
        var document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Empty(document.Items);
        Assert.False(document.Errors["甜甜花"].CanAccept);
    }

    /// <summary>Preserve record retransmission without creating new errors due to current value updates or unverified increments. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptedDuplicate_PrecedesConflictAndVerification(bool withPendingDelta)
    {
        var original = Report("摩拉", 80);
        await _store.ReportAsync(Uid, Source("first"), [original]);
        await _store.ReportAsync(Uid, Source("second"), [Report("摩拉", 90, 1)]);
        if (withPendingDelta)
            await _store.ReportDeltaAsync(Uid, Source("delta"),
                [new InventoryDeltaReport { Name = "摩拉", Delta = -1, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var result = await _store.ReportAsync(Uid, Source("first"), [original]);
        Assert.Equal(1, result.DuplicateCount);
        Assert.Empty(result.Accepted);
        Assert.Empty(result.Rejected);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(90L, data.Items["摩拉"][0].Quantity);
        Assert.Empty(data.Errors);
        Assert.DoesNotContain(data.Events, item => !item.Archived && (item.State == "Error" || item.State == "Completed"));
        if (withPendingDelta) Assert.Contains(data.Events, item => item.State == "Pending" && !item.Archived);
    }

    /// <summary>Duplicate recognition cannot swallow different numbers of contradictory inputs at the same time or the same batch. </summary>
    [Fact]
    public async Task AcceptedDuplicate_DoesNotHideConflictingQuantity()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var different = await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 81)]);
        Assert.Single(different.Rejected);
        Assert.Equal(0, different.DuplicateCount);
        var conflictingBatch = await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80), Report("摩拉", 82)]);
        Assert.Single(conflictingBatch.Rejected);
        Assert.Equal(0, conflictingBatch.DuplicateCount);
        Assert.Equal(80L, (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Duplicate but conflicting materials in the same batch cannot be silently overwritten in sequence. </summary>
    [Fact]
    public async Task DuplicateConflict_RejectsOnlyConflictingItem()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 1), Report("甜甜花", 2), Report("摩拉", 3)]);
        var document = (await _store.LoadAsync(Uid)).Inventory;
        Assert.False(document.Items.ContainsKey("甜甜花"));
        Assert.Equal(3L, document.Items["摩拉"][0].Quantity);
        Assert.Contains("甜甜花", document.Errors.Keys);
    }

    /// <summary>Multiple service instances can modify the same account serially without losing local updates. </summary>
    [Fact]
    public async Task ConcurrentStores_PreserveDifferentItemsAndUidIsolation()
    {
        var other = new InventoryStore(_catalog, Path.Combine(_root, "records"));
        await Task.WhenAll(_store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]),
            other.ReportAsync(Uid, Source("b"), [Report("摩拉", 100)]),
            other.ReportAsync("100000002", Source("a"), [Report("甜甜花", 99)]));
        Assert.Equal(2, (await _store.LoadAsync(Uid)).Inventory.Items.Count);
        Assert.Equal(99L, (await _store.LoadAsync("100000002")).Inventory.Items["甜甜花"][0].Quantity);
    }

    /// <summary>There are exactly two record days around 4 a.m. Beijing time. </summary>
    [Fact]
    public void RecordDay_UsesBeijingFourAm()
    {
        Assert.Equal(new DateOnly(2026, 10, 25), InventoryStore.RecordDay(DateTimeOffset.Parse("2026-10-26T03:59:59+08:00")));
        Assert.Equal(new DateOnly(2026, 10, 26), InventoryStore.RecordDay(DateTimeOffset.Parse("2026-10-26T04:00:00+08:00")));
    }

    /// <summary>Only one known state snapshot will be generated after running for multiple days, and repeated reading will not duplicate the backup. </summary>
    [Fact]
    public async Task Snapshot_UsesLastKnownDayAndDoesNotInventGapDays()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var document = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        document.ModifiedAt = DateTimeOffset.UtcNow.AddDays(-12);
        File.WriteAllText(path, JsonConvert.SerializeObject(document));
        await _store.LoadAsync(Uid);
        await _store.LoadAsync(Uid);
        var snapshots = Directory.GetFiles(Path.Combine(_root, "records", Uid, "snapshots"), "*.json");
        Assert.Single(snapshots);
        Assert.Equal(InventoryStore.RecordDay(document.ModifiedAt.Value).ToString("yyyy-MM-dd") + ".json", Path.GetFileName(snapshots[0]));
        var snapshot = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(snapshots[0]))!;
        Assert.Equal(_time, snapshot.Items["甜甜花"][0].RecordedAt);
    }

    /// <summary>Supplementary dictionary covers built-in classifications, local new additions and cross-UID reads are consistent, and the built-in classifications are rolled back after deleting the coverage. </summary>
    [Fact]
    public async Task UserDictionary_OverridesBuiltInCategoryForLocalRecords()
    {
        // Mora's built-in test classification is Currency, and the default supplementary dictionary covers Universal Currency.
        await _store.SetLocalQuantityAsync(Uid, "摩拉", 5);
        Assert.Equal("通用货币", (await _store.LoadAsync(Uid)).Definitions["摩拉"]);
        var path = Path.Combine(_root, "records", "item-overrides.json");
        File.WriteAllText(path, """{"摩拉":{"Category":"自定义货币"}}""");
        await _store.SetLocalQuantityAsync("100000002", "摩拉", 6);
        Assert.Equal("自定义货币", (await _store.LoadAsync(Uid)).Definitions["摩拉"]);
        Assert.Equal("自定义货币", (await _store.LoadAsync("100000002")).Definitions["摩拉"]);
        Assert.Equal("货币", _catalog.Items["摩拉"]);
        File.WriteAllText(path, "{}");
        var workspace = await _store.LoadAsync(Uid);
        Assert.Equal("货币", workspace.Definitions["摩拉"]);
        Assert.Equal(5, workspace.Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>The user dictionary is added and saved independently, and the public CSV is not changed; the quantity editing entry still does not directly overwrite the built-in classification. </summary>
    [Fact]
    public async Task UserDefinition_AllowsExplicitAdditionButCannotReplaceBuiltInCategory()
    {
        await _store.DefineAsync("甜甜花", "烹饪材料");
        await _store.DefineAsync("测试新材料", "测试分类");
        await _store.SetLocalQuantityAsync(Uid, "测试新材料", 5);
        var workspace = await _store.LoadAsync(Uid);
        Assert.Equal("烹饪材料", workspace.Definitions["甜甜花"]);
        Assert.Equal("", _catalog.Items["甜甜花"]);
        Assert.Equal("AccountRecords.SetLocalQuantityAsync", workspace.Inventory.Items["测试新材料"][0].Source);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.DefineAsync("摩拉", "其他"));
    }

    /// <summary>Bad JSON Restore from the last valid backup instead of creating an empty inventory. </summary>
    [Fact]
    public async Task CorruptJson_RecoversPreviousAtomicSave()
    {
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 8)]);
        await _store.ReportAsync(Uid, Source("a"), [Report("甜甜花", 9, 1)]);
        File.WriteAllText(Path.Combine(_root, "records", Uid, "inventory.json"), "{broken");
        Assert.Equal(8L, (await _store.LoadAsync(Uid)).Inventory.Items["甜甜花"][0].Quantity);
    }

    /// <summary>Editable dictionary syntax errors retain the original text and do not silently overwrite the old backup. </summary>
    [Theory]
    [InlineData("item-overrides.json")]
    [InlineData("sources.json")]
    public async Task Dictionary_InvalidJsonPreservesEditedFile(string file)
    {
        var path = Path.Combine(_root, "records", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{broken");
        File.WriteAllText(path + ".bak", "{}");
        await Assert.ThrowsAsync<InvalidDataException>(() => _store.LoadAsync(Uid));
        Assert.Equal("{broken", File.ReadAllText(path));
        File.WriteAllText(path, "{}");
        await _store.LoadAsync(Uid);
    }

    /// <summary>Each reporting path uses the same source fallback rule and can still be read after the service is rebuilt. </summary>
    [Fact]
    public async Task Sources_EmptyDisplayNamesFallBackAcrossReportPaths()
    {
        await _store.ReportAsync(Uid, new AccountRecordSource { Reference = "scan", DisplayName = " " }, [Report("摩拉", 80)]);
        await _store.ReportDeltaAsync(Uid, new AccountRecordSource { Reference = "delta", DisplayName = "" },
            [new InventoryDeltaReport { Name = "摩拉", Delta = 1, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        await _store.ReportFailureAsync(Uid, new AccountRecordSource { Reference = "failure", DisplayName = " " }, "摩拉", "测试失败");
        var reloaded = await new InventoryStore(_catalog, Path.Combine(_root, "records")).LoadAsync(Uid);
        foreach (var name in new[] { "scan", "delta", "failure" }) Assert.Equal(name, reloaded.Sources[name].DisplayName);
        await Assert.ThrowsAsync<ArgumentException>(async () => await _store.ReportAsync(Uid,
            new AccountRecordSource { Reference = "bad", DisplayName = new string('x', 1025) }, [Report("摩拉", 81, 2)]));
        Assert.False((await _store.LoadAsync(Uid)).Sources.ContainsKey("bad"));
    }

    /// <summary>If there is no basis, the positive, negative and zero increments are retained. Repeated reports will not be accumulated, and false confirmed inventory will not be established. </summary>
    [Theory]
    [InlineData(5L, "（+5）")]
    [InlineData(-3L, "（-3）")]
    [InlineData(0L, "（±0）")]
    public async Task Delta_WithoutBaselinePreservesChangesAndDeduplicatesTimestamp(long quantity, string text)
    {
        var delta = new InventoryDeltaReport { Name = "摩拉", Delta = quantity, RecordedAt = _time.AddMinutes(1).ToString("O") };
        var result = await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        Assert.Single(result.Accepted);
        Assert.Empty(result.Rejected);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Empty(data.Items);
        var change = Assert.Single(data.Events);
        Assert.Equal("Pending", change.State);
        Assert.Null(change.Baseline);
        Assert.Equal(quantity, change.Quantity);
        var row = Assert.Single(await new AccountRecordsInventoryRowFactory(_catalog, new InventoryIconCache()).BuildAsync(await _store.LoadAsync(Uid)));
        Assert.Null(row.Quantity);
        Assert.Equal(text, row.QuantityText);
        Assert.Empty(row.AdditionalDeltaText);
        result = await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        Assert.Equal(1, result.DuplicateCount);
        Assert.Equal(0, result.DuplicateErrorCount);
        Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
    }

    /// <summary>There is no baseline change for the first total inventory coverage, and zero is not used as the old inventory for consistency comparison. </summary>
    [Theory]
    [InlineData(5L)]
    [InlineData(80L)]
    public async Task Delta_WithoutBaselineCompletesWithoutComparison(long quantity)
    {
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "摩拉", Delta = 5, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var result = await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", quantity, 2)]);
        Assert.Empty(result.Rejected);
        var workspace = await _store.LoadAsync(Uid);
        var change = Assert.Single(workspace.Inventory.Events.Where(item => item.Kind == "Delta"));
        Assert.Equal("Completed", change.State);
        Assert.Null(change.VerifiedCorrect);
        Assert.Equal(quantity, workspace.Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>JSON only exports confirmed inventory, neither exports deltas nor creates inventory items for delta-only items. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exchange_ExportOmitsPendingDeltas(bool withBaseline)
    {
        if (withBaseline) await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "摩拉", Delta = 5, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var package = await _store.ExportInventoryAsync(Uid);
        var account = package["accounts"]![Uid]!;
        Assert.Null(account["deltas"]);
        if (withBaseline) Assert.Equal(80L, account["inventory"]!["摩拉"]![0]!["quantity"]!.Value<long>());
        else Assert.Empty((JObject)account["inventory"]!);
    }

    /// <summary>Archiving does not remove duplicates; after deleting items, they can be rebuilt with the same input, and old evidence is still retained. </summary>
    [Fact]
    public async Task Delta_CanBeReimportedAfterItemDeletion()
    {
        var delta = new InventoryDeltaReport { Name = "摩拉", Delta = 3, RecordedAt = _time.AddMinutes(1).ToString("O") };
        await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        // The increment to be verified cannot be archived directly. The subsequent total inventory must be used to complete the verification first.
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80, 2)]);
        var original = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "Delta"));
        await _store.UpdateEventAsync(Uid, original.Id, false, true);
        Assert.True((await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == original.Id).Archived);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "Delta"));
        await _store.DeleteItemAsync(Uid, "摩拉");
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var result = await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        Assert.Single(result.Accepted);
        var events = (await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "Delta").ToList();
        Assert.Equal(2, events.Count);
        Assert.True(events[0].ItemDeleted);
        Assert.True(events[0].Archived);
        Assert.Equal("Pending", events[1].State);
        Assert.False(events[1].ItemDeleted);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        Assert.Equal(2, (await _store.LoadAsync(Uid)).Inventory.Events.Count(item => item.Kind == "Delta"));
    }
    /// <summary> Accumulation does not change the confirmed value, net zero still needs to be verified; repeated input is only accepted once. </summary>
    [Fact]
    public async Task Delta_PreservesConfirmedQuantityAndNetZeroRemainsPending()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var first = new InventoryDeltaReport { Name = "摩拉", Delta = 3, RecordedAt = _time.AddMinutes(1).ToString("O") };
        await _store.ReportDeltaAsync(Uid, Source("delta"), [first, first,
            new InventoryDeltaReport { Name = "摩拉", Delta = -3, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(80L, data.Items["摩拉"][0].Quantity);
        Assert.Equal(2, data.Events.Count(item => item.Kind == "Delta"));
        Assert.All(data.Events.Where(item => item.Kind == "Delta"), item => Assert.Equal("Pending", item.State));
        Assert.Equal(0L, data.Events.Where(item => item.Kind == "Delta").Sum(item => item.Quantity));
    }

    /// <summary>Reject old inventory based on recording time alone and retain the increment; new records can be verified without additional verification time. </summary>
    [Fact]
    public async Task Verification_RejectsOldScanThenArchivesOnConfirmation()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new InventoryDeltaReport
        { Name = "摩拉", Delta = -3, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var old = Report("摩拉", 80, 1);
        Assert.Single((await _store.ReportAsync(Uid, Source("scan"), [old])).Rejected);
        var pending = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(80L, pending.Items["摩拉"][0].Quantity);
        Assert.Contains(pending.Events, item => item.Kind == "Delta" && item.State == "Pending");
        var fresh = Report("摩拉", 76, 4);
        await _store.ReportAsync(Uid, Source("scan"), [fresh]);
        var workspace = await _store.LoadAsync(Uid);
        Assert.Equal("Completed", workspace.Inventory.Events.Last(item => item.Source == "scan").State);
        var verified = Assert.Single(workspace.Inventory.Events.Where(item => item.Kind == "Delta"));
        Assert.Equal("Completed", verified.State);
        Assert.False(verified.VerifiedCorrect);
        Assert.Contains(verified.History, line => line.Contains("VerifiedCorrect=False"));
        await _store.UpdateEventAsync(Uid, verified.Id, true, false);
        Assert.True((await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == verified.Id).KeepNotice);
        await _store.UpdateEventAsync(Uid, verified.Id, false, true);
        Assert.True((await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == verified.Id).Archived);
    }

    /// <summary>If the business time is missing, the receiving time cannot be used instead. The existing inventory and the increment to be verified remain unchanged. </summary>
    [Fact]
    public async Task Verification_MissingRecordedAtDoesNotVerifyPending()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "摩拉", Delta = 5, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var report = Report("摩拉", 85);
        report.RecordedAt = null;
        var result = await _store.ReportAsync(Uid, Source("scan"), [report]);
        Assert.Contains("缺少记录时间", result.Rejected["摩拉"]);
        var data = (await _store.ReadAsync(Uid)).Inventory;
        Assert.Equal(80, data.Items["摩拉"][0].Quantity);
        Assert.Equal("Pending", data.Events.Single(item => item.Kind == "Delta").State);
    }

    /// <summary>Strictly reject dual time fields, including explicit nulls, without changing inventory or deltas to be verified. </summary>
    [Fact]
    public async Task Exchange_RejectsRemovedVerificationTime()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var package = await _store.ExportInventoryAsync(Uid);
        var record = (JObject)package["accounts"]![Uid]!["inventory"]!["摩拉"]![0]!;
        record["recordedAt"] = _time.AddMinutes(3).ToString("O");
        record["verifiedAt"] = _time.AddMinutes(1).ToString("O");
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new()
        { Name = "摩拉", Delta = 5, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => _store.ImportInventoryAsync(package, Uid, false));
        Assert.Contains("不支持 verifiedAt", error.Message);
        Assert.Equal("Pending", (await _store.ReadAsync(Uid)).Inventory.Events.Single(item => item.Kind == "Delta").State);
        Assert.NotNull(record["verifiedAt"]);
        record["verifiedAt"] = JValue.CreateNull();
        await Assert.ThrowsAsync<InvalidDataException>(() => _store.ImportInventoryAsync(package, Uid, false));
        Assert.Equal(80, (await _store.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Retain the scan failure evidence and duplicate batch deduplication, but no longer generate source error reminders. </summary>
    [Fact]
    public async Task Verification_RepeatedFailuresDoNotCreateSourceWarnings()
    {
        for (var i = 0; i < 5; i++)
            await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, i)]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 4)]);
        Assert.Equal(5, (await _store.LoadAsync(Uid)).Inventory.Events.Count(item => item.Source == "scan"));
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80, 5)]);
        var workspace = await _store.LoadAsync(Uid);
        Assert.DoesNotContain(workspace.Inventory.Events, item => item.Kind == "SourceWarning");
        Assert.Equal(5, workspace.Inventory.Events.Count(item => item.Source == "scan" && item.State == "Error"));
    }

    /// <summary>The source field of the old rule file is invalid, and the new rule file only contains item rules. </summary>
    [Fact]
    public async Task WarningRules_LegacySourceFieldsAreIgnored()
    {
        var path = await _store.GetWarningRulesPathAsync();
        var preset = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
        Assert.Single(preset.Properties());
        Assert.NotNull(preset["InventoryRules"]);
        File.WriteAllText(path, """{"Enabled":true,"Source":"*","WindowSize":3,"ErrorThreshold":1,"Message":"旧来源提醒","InventoryRules":[]}""");
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1)]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80, 1)]);
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events, item => item.Kind == "SourceWarning");
    }

    /// <summary>Old source warnings are automatically archived, and item rules are still triggered independently and are not affected by the old top-level switch. </summary>
    [Fact]
    public async Task WarningRules_ArchiveLegacyWarningsAndKeepItemRules()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var inventoryPath = Path.Combine(_root, "records", Uid, "inventory.json");
        var document = JObject.Parse(File.ReadAllText(inventoryPath));
        ((JArray)document["Events"]!).Add(JObject.FromObject(new InventoryEvent
        {
            Id = "legacy-warning", Name = "摩拉", Source = "scan", Kind = "SourceWarning",
            State = "Warning", Message = "旧来源提醒", History = ["原始证据"]
        }));
        File.WriteAllText(inventoryPath, document.ToString());
        var path = await _store.GetWarningRulesPathAsync();
        File.WriteAllText(path, """{"Enabled":false,"InventoryRules":[{"Id":"low-mora","Enabled":true,"Name":"摩拉","Kind":"QuantityBelow","Threshold":100,"Message":"摩拉不足"}]}""");

        var workspace = await _store.LoadAsync(Uid);
        var legacy = Assert.Single(workspace.Inventory.Events.Where(item => item.Id == "legacy-warning"));
        Assert.True(legacy.Archived);
        Assert.Contains("原始证据", legacy.History);
        Assert.Contains(workspace.Inventory.Events, item => item.Kind == "ThresholdWarning" && !item.Archived && item.Message == "摩拉不足");
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events,
            item => item.Kind == "SourceWarning" && !item.Archived);
    }

    /// <summary>Reset all to cover custom dictionaries, sources, rules, settings and multiple UIDs, and keep independent backups of original data. </summary>
    [Fact]
    public async Task ResetToDefaults_ReplacesAllAccountsAndSharedSettings()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        await _store.AddUidAsync("100000002");
        await _store.DefineAsync("自定义物品", "自定义分类");
        await _store.ConfigureAsync(new AccountRecordsSettings { RecentLimit = 9, ShowExpirationColumn = true });
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 1)]);
        var snapshotDirectory = Path.Combine(_root, "records", Uid, "snapshots");
        Directory.CreateDirectory(snapshotDirectory);
        File.WriteAllText(Path.Combine(snapshotDirectory, "old.json"), "{}");
        var originalInventory = File.ReadAllText(Path.Combine(_root, "records", Uid, "inventory.json"));
        var rulesPath = await _store.GetWarningRulesPathAsync();
        File.WriteAllText(rulesPath, """{"InventoryRules":[]}""");
        await _store.ResetToDefaultsAsync();

        Assert.Empty(await _store.ListUidsAsync());
        var settings = await _store.GetSettingsAsync();
        Assert.Equal(5, settings.RecentLimit);
        Assert.False(settings.ShowExpirationColumn);
        var workspace = await _store.LoadAsync(Uid);
        Assert.Empty(workspace.Inventory.Items);
        Assert.Empty(workspace.Inventory.Events);
        Assert.Empty(workspace.Inventory.Errors);
        var presetSource = Assert.Single(workspace.Sources).Value;
        Assert.Equal("AccountRecords.SetLocalQuantityAsync", presetSource.Reference);
        Assert.DoesNotContain("Attempts", JsonConvert.SerializeObject(presetSource));
        Assert.DoesNotContain("自定义物品", workspace.Definitions.Keys);
        Assert.Contains("须臾树脂", workspace.Definitions.Keys);
        var rules = JsonConvert.DeserializeObject<InventoryWarningRule>(File.ReadAllText(rulesPath))!;
        Assert.False(Assert.Single(rules.InventoryRules).Enabled);
        var backup = Assert.Single(Directory.GetDirectories(_root, "records.backup-*"));
        Assert.True(File.Exists(Path.Combine(backup, Uid, "inventory.json")));
        Assert.Equal(originalInventory, File.ReadAllText(Path.Combine(backup, Uid, "inventory.json")));
        Assert.True(File.Exists(Path.Combine(backup, Uid, "snapshots", "old.json")));
        Assert.False(File.Exists(Path.Combine(_root, "records", Uid, "snapshots", "old.json")));
        Assert.True(Directory.Exists(Path.Combine(backup, "100000002")));

        // The reset data root can still receive new account reports, and custom content will not be restored from backup.
        await _store.ReportAsync("100000003", Source("new-scan"), [Report("摩拉", 12)]);
        var fresh = await _store.LoadAsync("100000003");
        Assert.Equal(12, fresh.Inventory.Items["摩拉"][0].Quantity);
        Assert.DoesNotContain("scan", fresh.Sources.Keys);
        Assert.DoesNotContain("自定义物品", fresh.Definitions.Keys);
    }
    /// <summary>Isolate by UID and save across instances. Reporting will not overwrite. Cancellation and deletion will clear the mark. </summary>
    [Fact]
    public async Task Prior_PersistsPerUidAndSurvivesReports()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        await _store.ReportAsync("100000002", Source("scan"), [Report("摩拉", 90)]);
        await _store.SetPriorAsync(Uid, "摩拉", true);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 81, 1)]);
        var reopened = new InventoryStore(_catalog, Path.Combine(_root, "records"));
        Assert.Contains("摩拉", (await reopened.LoadAsync(Uid)).Inventory.Prior);
        Assert.Empty((await reopened.LoadAsync("100000002")).Inventory.Prior);
        await reopened.SetPriorAsync(Uid, "摩拉", false);
        Assert.Empty((await reopened.LoadAsync(Uid)).Inventory.Prior);
        await reopened.SetPriorAsync(Uid, "摩拉", true);
        await reopened.DeleteItemAsync(Uid, "摩拉");
        Assert.Empty((await reopened.LoadAsync(Uid)).Inventory.Prior);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.SetPriorAsync(Uid, "摩拉", true));
    }

    /// <summary>Manual feedback modifies the original reported results and does not create new verification statistics; manual sources cannot report increments. </summary>
    [Fact]
    public async Task ManualFeedback_MarksOriginalAttemptOnly()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var attemptId = (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].AttemptId;
        await _store.SetLocalQuantityAsync(Uid, "摩拉", 79, attemptId);
        var source = (await _store.LoadAsync(Uid)).Sources["scan"];
        Assert.DoesNotContain("Attempts", JsonConvert.SerializeObject(source));
        Assert.Contains((await _store.LoadAsync(Uid)).Inventory.Events, item => item.AttemptId == attemptId && item.State == "Error");
        Assert.Throws<ArgumentException>(() => { _ = _store.ReportDeltaAsync(Uid, Source("AccountRecords.SetLocalQuantityAsync"),
            [new InventoryDeltaReport { Name = "摩拉", Delta = 1, RecordedAt = _time.ToString("O") }]); });
    }

    /// <summary>Empty name increments in hybrid imports must be rejected before saving normal inventory. </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task Exchange_EmptyDeltaNameRejectedBeforeInventoryWrite(string name)
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["accounts"]![Uid]!["deltas"] = new JArray(new JObject
        { ["name"] = name, ["delta"] = -3, ["recordedAt"] = _time.AddMinutes(1).ToString("O"), ["source"] = "scan" });

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            _store.ImportInventoryAsync(package, "100000002", false, true));

        Assert.Contains("物品名称不能为空", error.Message);
        Assert.False(File.Exists(Path.Combine(_root, "records", "100000002", "inventory.json")));
        Assert.Equal(80, (await _store.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// Old verification time fields (including null) in <summary> increments must be rejected before any inventory writes. </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("2026-10-28T12:00:00+08:00")]
    public async Task Exchange_DeltaVerificationTimeRejectedBeforeInventoryWrite(string? verifiedAt)
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["accounts"]![Uid]!["deltas"] = new JArray(new JObject
        {
            ["name"] = "摩拉", ["delta"] = -3,
            ["recordedAt"] = _time.AddMinutes(1).ToString("O"), ["source"] = "scan",
            ["verifiedAt"] = verifiedAt == null ? JValue.CreateNull() : new JValue(verifiedAt)
        });

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            _store.ImportInventoryAsync(package, "100000002", false, true));

        Assert.Contains("不支持 verifiedAt", error.Message);
        Assert.False(File.Exists(Path.Combine(_root, "records", "100000002", "inventory.json")));
        Assert.Equal(80, (await _store.ReadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Development incremental import must be confirmed first, and authorization cannot be bypassed just because the file has a baseline. </summary>
    [Fact]
    public async Task Exchange_DeveloperDeltasRequireExplicitConfirmation()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["accounts"]![Uid]!["deltas"] = new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject
        { ["name"] = "摩拉", ["delta"] = -3, ["recordedAt"] = _time.AddMinutes(1).ToString("O"), ["source"] = "scan" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ImportInventoryAsync(package, "100000002", false));
        Assert.DoesNotContain("100000002", await _store.ListUidsAsync());
        await _store.ImportInventoryAsync(package, "100000002", false, true);
        Assert.Contains((await _store.LoadAsync("100000002")).Inventory.Events, item => item.Kind == "Delta" && item.State == "Pending");
    }

    /// <summary>Delete only the directory created by this test. </summary>
    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
    /// <summary>Only one event and exception credentials are retained for the same failed input. </summary>
    [Fact]
    public async Task RepeatedFailure_PreservesEventAndErrorId()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1)]);
        var first = (await _store.LoadAsync(Uid)).Inventory;
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1)]);
        var next = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(first.Errors["摩拉"].Id, next.Errors["摩拉"].Id);
        var item = Assert.Single(next.Events);
        Assert.Equal(2L, item.RepeatCount);
        Assert.Contains("EventCreated State=Error", item.History[0]);
        Assert.Contains("Quantity must be non-negative", item.History[0]);
    }

    /// <summary>Archive saves the original instructions and moves the history out of the main inventory file. </summary>
    [Fact]
    public async Task Archive_PreservesMessageAndTrace()
    {
        // Generating an archiveable error event using an unlisted name, no baseline delta is now pending.
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new InventoryDeltaReport { Name = "未知名称", Delta = 1, RecordedAt = _time.ToString("O") }]);
        var item = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        await _store.UpdateEventAsync(Uid, item.Id, false, true);
        var archived = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        Assert.Equal(item.Message, archived.Message);
        Assert.True(archived.Archived);
        var raw = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(Path.Combine(_root, "records", Uid, "inventory.json")))!;
        Assert.Empty(raw.Events);
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "records", Uid, "events"), "*.json"));
    }

    /// <summary>Empty entries of legal JSON in the dictionary should report field errors and no null references will appear. </summary>
    [Fact]
    public async Task Dictionary_NullEntryReportsFileAndField()
    {
        var directory = Path.Combine(_root, "records");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "item-overrides.json"), "{\"测试物品\":null}");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => _store.LoadAsync(Uid));
        Assert.Contains("item-overrides.json", error.Message);
        Assert.Contains("测试物品", error.Message);
    }

    /// <summary>Increments do not scramble time by source grouping, adding first and then subtracting allows success. </summary>
    [Fact]
    public async Task Exchange_DeltasFollowTimeAcrossSources()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 0)]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["sources"]!["spend"] = Newtonsoft.Json.Linq.JObject.FromObject(new { reference = "spend", displayName = "spend" });
        package["sources"]!["gain"] = Newtonsoft.Json.Linq.JObject.FromObject(new { reference = "gain", displayName = "gain" });
        package["accounts"]![Uid]!["deltas"] = new Newtonsoft.Json.Linq.JArray(
            Newtonsoft.Json.Linq.JObject.FromObject(new { name = "摩拉", delta = -5, source = "spend", recordedAt = _time.AddMinutes(2).ToString("O") }),
            Newtonsoft.Json.Linq.JObject.FromObject(new { name = "摩拉", delta = 10, source = "gain", recordedAt = _time.AddMinutes(1).ToString("O") }));
        var result = await _store.ImportInventoryAsync(package, Uid, false, true);
        Assert.Empty(result.Rejected);
        Assert.Equal(5L, (await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "Delta").Sum(item => item.Quantity));
    }

    /// <summary>UID strictly checks the number of digits and does not retain short number exceptions. </summary>
    [Theory]
    [InlineData("123456789", true)]
    [InlineData("1800000000", true)]
    [InlineData("100000001", true)]
    [InlineData("100000002", true)]
    [InlineData("00000", false)]
    [InlineData("00001", false)]
    [InlineData("12345678", false)]
    [InlineData("12345678901", false)]
    [InlineData("012345678", false)]
    [InlineData("123456789\n", false)]
    public void Uid_ValidatesLength(string uid, bool valid) => Assert.Equal(valid, InventoryStore.IsValidUid(uid));
    /// <summary>Explicit null values ​​in the source collection cannot enter the business logic. </summary>
    [Fact]
    public async Task Dictionary_NullAttemptsReportsField()
    {
        var directory = Path.Combine(_root, "records");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "sources.json"), "{\"scan\":{\"Reference\":\"scan\",\"DisplayName\":\"scan\",\"Attempts\":null}}");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => _store.LoadAsync(Uid));
        Assert.Contains("Attempts", error.Message);
    }
    /// <summary>The upper limit of retention only cleans the archive history, and retains incremental deduplication and active events. </summary>
    [Fact]
    public async Task ArchiveRetention_PreservesPendingAndDeduplication()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var data = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        for (var index = 0; index < 1001; index++)
            data.Events.Add(new InventoryEvent { Name = "摩拉", Kind = "Delta", Source = "delta", Quantity = 1,
                State = "Completed", Archived = true, RecordedAt = _time.AddSeconds(index + 1), EndedAt = _time.AddMinutes(index + 1) });
        data.Events.Add(new InventoryEvent { Name = "甜甜花", State = "Pending", Message = "pending" });
        File.WriteAllText(path, JsonConvert.SerializeObject(data));
        await _store.ConfigureAsync(new AccountRecordsSettings { EventLimit = 1000 });
        var loaded = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(999, loaded.Events.Count(item => item.Archived));
        Assert.Single(loaded.Events.Where(item => !item.Archived));
        var result = await _store.ReportDeltaAsync(Uid, Source("delta"),
            [new InventoryDeltaReport { Name = "摩拉", Delta = 1, RecordedAt = _time.AddSeconds(1).ToString("O") }]);
        Assert.Empty(result.Accepted);
        Assert.Empty(result.Rejected);
        await _store.DeleteItemAsync(Uid, "摩拉");
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        result = await _store.ReportDeltaAsync(Uid, Source("delta"),
            [new InventoryDeltaReport { Name = "摩拉", Delta = 1, RecordedAt = _time.AddSeconds(1).ToString("O") }]);
        Assert.Single(result.Accepted);
    }
    /// <summary>Simulate disk inventory to be read directly after expiration. Even if the custom rule is damaged, Pending will be created once without deducting the quantity. </summary>
    [Fact]
    public async Task ExpirationCheck_LoadDetectsExpiredStockWithoutDuplicateEvents()
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 1, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1).ToString("O") },
            new() { Quantity = 1, ExpiresAt = DateTimeOffset.UtcNow.AddDays(3).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.DoesNotContain(data.Events, item => item.Kind == "ExpirationCheck");

        // Only change the expiration time of the persistence batch to simulate the passage of time, without reporting it again or waiting for the real clock.
        data.Items["须臾树脂"][0].Expirations![0].ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
        File.WriteAllText(Path.Combine(_root, "records", Uid, "inventory.json"), JsonConvert.SerializeObject(data));
        File.WriteAllText(await _store.GetWarningRulesPathAsync(), "{broken");
        var workspace = await _store.LoadAsync(Uid);
        Assert.NotNull(workspace.WarningRuleError);
        var pending = Assert.Single(workspace.Inventory.Events.Where(item => item.Kind == "ExpirationCheck"));
        Assert.Equal("Pending", pending.State);
        Assert.False(pending.Archived);
        Assert.Equal(2, workspace.Inventory.Items["须臾树脂"][0].Quantity);
        var repeated = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "ExpirationCheck"));
        Assert.Equal(pending.Id, repeated.Id);
        Assert.Equal(pending.History.Count, repeated.History.Count);
        await _store.UpdateEventAsync(Uid, pending.Id, false, true);
        Assert.False((await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == pending.Id).Archived);
    }

    /// <summary>The reminder will not be canceled if the expiration information is unknown; it will end after explicitly updating to unexpired inventory or manual inspection. If it expires again, a new reminder can be created. </summary>
    [Fact]
    public async Task ExpirationCheck_ResolvesAfterFreshBatchesOrManualCorrection()
    {
        var expired = Report("须臾树脂", 2);
        expired.Expirations = [new() { Quantity = 2, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [expired]);
        var first = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "ExpirationCheck"));
        await _store.ReportAsync(Uid, Source("scan"), [Report("须臾树脂", 2, 1)]);
        Assert.False((await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == first.Id).Archived);
        var fresh = Report("须臾树脂", 2, 2);
        fresh.Expirations = [new() { Quantity = 2, ExpiresAt = DateTimeOffset.UtcNow.AddDays(2).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [fresh]);
        var resolved = (await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.Id == first.Id);
        Assert.Equal("Completed", resolved.State);
        Assert.True(resolved.Archived);
        expired.RecordedAt = _time.AddMinutes(3).ToString("O");
        await _store.ReportAsync(Uid, Source("scan"), [expired]);
        var second = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.Kind == "ExpirationCheck" && !item.Archived));
        Assert.NotEqual(first.Id, second.Id);
        await _store.SetLocalQuantityAsync(Uid, "须臾树脂", 1, expirations: []);
        var final = await _store.LoadAsync(Uid);
        Assert.DoesNotContain(final.Inventory.Events, item => item.Kind == "ExpirationCheck" && !item.Archived);
        Assert.Equal("Aborted", final.Inventory.Events.Single(item => item.Id == second.Id).State);
        Assert.Equal("Completed", final.Inventory.Events.Single(item => item.Id == first.Id).State);
        Assert.Equal(1, final.Inventory.Items["须臾树脂"][0].Quantity);
    }

    /// <summary>Continuous consumption is calculated based on the order of expiration, and cross-batch deductions do not modify the confirmed inventory or the original batch. </summary>
    [Fact]
    public async Task DeltaExpirations_ConsumesEarliestFirstWithoutChangingBaseline()
    {
        var early = DateTimeOffset.UtcNow.AddHours(6).ToString("O");
        var late = DateTimeOffset.UtcNow.AddDays(3).ToString("O");
        var report = Report("须臾树脂", 4);
        report.Expirations = [new() { Quantity = 2, ExpiresAt = late }, new() { Quantity = 2, ExpiresAt = early }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        await _store.ReportDeltaAsync(Uid, Source("consume"), [new() { Name = "须臾树脂", Delta = -1, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        var estimated = InventoryStore.EstimateExpirations(data.Items["须臾树脂"][0], data.Events)!;
        Assert.Equal(new long[] { 1, 2 }, estimated.Select(item => item.Quantity));
        Assert.Equal(early, estimated[0].ExpiresAt);
        await _store.ReportDeltaAsync(Uid, Source("consume"), [new() { Name = "须臾树脂", Delta = -2, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        data = (await _store.LoadAsync(Uid)).Inventory;
        var remaining = Assert.Single(InventoryStore.EstimateExpirations(data.Items["须臾树脂"][0], data.Events)!);
        Assert.Equal(1, remaining.Quantity);
        Assert.Equal(late, remaining.ExpiresAt);
        Assert.Equal(4, data.Items["须臾树脂"][0].Quantity);
        Assert.All(data.Items["须臾树脂"][0].Expirations!, batch => Assert.Equal(2, batch.Quantity));
    }

    /// <summary>Late consumption cannot be borrowed for future storage; after rejection, the batch calculation will still be consistent with the quantity. </summary>
    [Fact]
    public async Task DeltaExpirations_RejectsHistoricalUnderflow()
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 2, ExpiresAt = _time.AddDays(3).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        await _store.ReportDeltaAsync(Uid, Source("gain"), [new()
        {
            Name = "须臾树脂", Delta = 2, RecordedAt = _time.AddMinutes(2).ToString("O"),
            Expirations = [new() { Quantity = 2, ExpiresAt = _time.AddDays(4).ToString("O") }]
        }]);
        var invalid = await _store.ReportDeltaAsync(Uid, Source("late-consume"), [new()
        { Name = "须臾树脂", Delta = -3, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        Assert.Contains("有效库存范围", invalid.Rejected["须臾树脂"]);
        var valid = await _store.ReportDeltaAsync(Uid, Source("valid-late-consume"), [new()
        { Name = "须臾树脂", Delta = -1, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        Assert.Single(valid.Accepted);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(3, InventoryStore.EstimateExpirations(data.Items["须臾树脂"][0], data.Events)!.Sum(item => item.Quantity));
        Assert.Equal(3, 2 + data.Events.Where(item => item.Kind == "Delta" && item.State == "Pending").Sum(item => item.Quantity));
    }

    /// <summary>History overflows are also rejected, even if the final quantity returns to the legal range due to subsequent consumption. </summary>
    [Fact]
    public async Task Delta_RejectsHistoricalOverflow()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", long.MaxValue - 1)]);
        await _store.ReportDeltaAsync(Uid, Source("consume"), [new()
        { Name = "摩拉", Delta = -2, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var invalid = await _store.ReportDeltaAsync(Uid, Source("late-gain"), [new()
        { Name = "摩拉", Delta = 2, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        Assert.Contains("有效库存范围", invalid.Rejected["摩拉"]);
    }

    /// <summary>Switching display preferences or raising the limit does not overwrite account inventory, events, and date snapshots. </summary>
    [Fact]
    public async Task DisplayPreferences_DoNotRewriteAccountFiles()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var files = Directory.GetFiles(Path.Combine(_root, "records", Uid), "*", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var stamp = DateTime.UtcNow.AddDays(-10);
        foreach (var file in files) File.SetLastWriteTimeUtc(file, stamp);
        var previous = files.ToDictionary(file => file, File.GetLastWriteTimeUtc);
        var settings = await _store.GetSettingsAsync();
        settings.ShowExpirationColumn = !settings.ShowExpirationColumn;
        await _store.ConfigureAsync(settings);
        settings.EventLimit = 50000;
        await _store.ConfigureAsync(settings);
        foreach (var file in files) Assert.Equal(previous[file], File.GetLastWriteTimeUtc(file));
    }

    /// <summary>New errors appear after the bottom bar is displayed, and old inventory cannot be accepted; the old interface is discarded and only handles associated inventory errors. </summary>
    [Fact]
    public async Task Resolve_RejectsAcceptAndDiscardsOnlyAssociatedError()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportAsync(Uid, Source("old"), [Report("摩拉", 8, -1)]);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        var error = data.Errors["摩拉"];
        Assert.False(error.CanAccept);
        await _store.ReportDeltaAsync(Uid, Source("bad-delta"), [new()
        { Name = "摩拉", Delta = -100, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ResolveAsync(Uid, "摩拉", error.Id, true));
        Assert.Equal(10, (await _store.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
        await _store.ResolveAsync(Uid, "摩拉", error.Id, false);
        var remaining = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.State == "Error" && !item.Archived));
        Assert.Equal("Delta", remaining.Kind);
    }

    /// <summary>New inventory with expiration information will be rejected and missing or incomplete batches will be imported and valid batches will be imported to participate in the calculation. </summary>
    [Fact]
    public async Task DeltaExpirations_RequiresMatchingBatchesAndImportsThem()
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 2, ExpiresAt = DateTimeOffset.UtcNow.AddDays(3).ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        var missing = await _store.ReportDeltaAsync(Uid, Source("gain"), [new() { Name = "须臾树脂", Delta = 1, RecordedAt = _time.AddMinutes(1).ToString("O") }]);
        Assert.Contains("到期时间", missing.Rejected["须臾树脂"]);
        var incomplete = await _store.ReportDeltaAsync(Uid, Source("gain"), [new()
        {
            Name = "须臾树脂", Delta = 2, RecordedAt = _time.AddMinutes(2).ToString("O"),
            Expirations = [new() { Quantity = 1, ExpiresAt = DateTimeOffset.UtcNow.AddDays(5).ToString("O") }]
        }]);
        Assert.Contains("数量合计与本次增加数量不一致", incomplete.Rejected["须臾树脂"]);
        var package = await _store.ExportInventoryAsync(Uid);
        package["accounts"]![Uid]!["inventory"] = new JObject();
        package["itemDefinitions"] = new JObject();
        package["accounts"]![Uid]!["deltas"] = new JArray(new JObject
        {
            ["name"] = "须臾树脂", ["delta"] = 1, ["source"] = "scan", ["recordedAt"] = _time.AddMinutes(3).ToString("O"),
            ["expirations"] = new JArray(new JObject { ["quantity"] = 1, ["expiresAt"] = DateTimeOffset.UtcNow.AddHours(6).ToString("O") })
        });
        Assert.Contains("须臾树脂", (await _store.ImportInventoryAsync(package, Uid, false, true)).Accepted);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(3, InventoryStore.EstimateExpirations(data.Items["须臾树脂"][0], data.Events)!.Sum(item => item.Quantity));
        Assert.Equal(2, data.Items["须臾树脂"][0].Quantity);
    }

    /// <summary>Abandon the card and only process the display range. New incremental errors in the background remain unprocessed. </summary>
    [Fact]
    public async Task NoticeDiscard_PreservesErrorsAddedAfterDisplay()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 1)]);
        var card = Assert.Single(AccountRecordsNoticeCard.Build(await _store.LoadAsync(Uid), "摩拉"));
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new() { Name = "摩拉", Delta = -100, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        await _store.ResolveAsync(Uid, card.Name, card.ErrorId!, false, eventVersions: card.EventVersions);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Empty(data.Errors);
        Assert.All(data.Events.Where(item => card.EventIds.Contains(item.Id)), item => Assert.True(item.Archived));
        Assert.Equal("Delta", Assert.Single(data.Events.Where(item => item.State == "Error" && !item.Archived)).Kind);
    }

    /// <summary>After the same ID reminder is updated, the entire old card will be rejected, including other reminders that have not changed. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoticeArchive_RejectsUpdatedWarningWithoutPartialWrites(bool categoryChanged)
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1)]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10, 1)]);
        await _store.ReportAsync(Uid, Source("category"), [new() { Name = "摩拉", Quantity = 10,
            RecordedAt = _time.AddMinutes(2).ToString("O"), Category = "错误分类" }]);
        var card = Assert.Single(AccountRecordsNoticeCard.Build(await _store.LoadAsync(Uid), "摩拉"));
        Assert.Equal(2, card.EventIds.Length);
        if (categoryChanged)
            await _store.ReportAsync(Uid, Source("category"), [new() { Name = "摩拉", Quantity = 10,
                RecordedAt = _time.AddMinutes(3).ToString("O"), Category = "另一错误分类" }]);
        else
        {
            await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 3)]);
            await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 20, 4)]);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.ArchiveNoticeEventsAsync(Uid, card.Name, card.EventVersions));
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.All(data.Events.Where(item => card.EventIds.Contains(item.Id)), item => Assert.False(item.Archived));
        var refreshed = Assert.Single(AccountRecordsNoticeCard.Build(await _store.LoadAsync(Uid), "摩拉"));
        await _store.ArchiveNoticeEventsAsync(Uid, refreshed.Name, refreshed.EventVersions);
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events, item => item.State == "Warning" && !item.Archived);
    }

    /// <summary>Legitimate later increment errors will not be verified by earlier or concurrent inventory, and can only be lifted by strictly later inventory. </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Verification_PreservesLaterDeltaErrors(int minute)
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new() { Name = "摩拉", Delta = -100, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 20, minute)]);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Single(data.Events.Where(item => item.State == "Error" && !item.Archived));
        Assert.DoesNotContain(data.Events, item => item.Kind == "VerifiedErrorWarning");
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 30, 3)]);
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events, item => item.State == "Error" && !item.Archived);
    }

    /// <summary>Illegal or advanced delta times do not permanently prevent valid inventory release errors. </summary>
    [Theory]
    [InlineData("")]
    [InlineData("bad-time")]
    [InlineData("2999-01-01T00:00:00Z")]
    public async Task Verification_CanResolveInvalidDeltaTimes(string recordedAt)
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new() { Name = "摩拉", Delta = 1, RecordedAt = recordedAt }]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 20, 1)]);
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events, item => item.State == "Error" && !item.Archived);
    }

    /// <summary>The effective total inventory summarizes multiple historical errors into one orange light, retains error evidence and allows archiving. </summary>
    [Fact]
    public async Task VerifiedInventory_ConvertsPreviousErrorsToOneWarning()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 10)]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 1)]);
        await _store.ReportDeltaAsync(Uid, Source("delta"), [new() { Name = "摩拉", Delta = -100, RecordedAt = _time.AddMinutes(2).ToString("O") }]);
        var previous = (await _store.LoadAsync(Uid)).Inventory.Events.Where(item => item.State == "Error").ToArray();
        Assert.Equal(2, previous.Length);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 20, 3)]);
        var workspace = await _store.LoadAsync(Uid);
        Assert.Empty(workspace.Inventory.Errors);
        var warning = Assert.Single(workspace.Inventory.Events.Where(item => !item.Archived && item.State == "Warning"));
        Assert.Equal("VerifiedErrorWarning", warning.Kind);
        Assert.Contains("当前库存数量已核实", warning.Message);
        foreach (var original in previous)
        {
            var archived = workspace.Inventory.Events.Single(item => item.Id == original.Id);
            Assert.True(archived.Archived);
            Assert.Equal("Error", archived.State);
            Assert.Equal(original.Message, archived.Message);
        }
        var row = Assert.Single(await new AccountRecordsInventoryRowFactory(_catalog, new InventoryIconCache()).BuildAsync(workspace));
        Assert.Equal(1, row.StateRank);
        Assert.Equal(20, row.Quantity);
        // New errors will re-display the red light; valid reports will be merged into existing reminders again without stacking orange lights.
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 4)]);
        Assert.NotEmpty((await _store.LoadAsync(Uid)).Inventory.Errors);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 25, 5)]);
        workspace = await _store.LoadAsync(Uid);
        Assert.Equal(warning.Id, Assert.Single(workspace.Inventory.Events.Where(item => !item.Archived && item.Kind == "VerifiedErrorWarning")).Id);
        await _store.UpdateEventAsync(Uid, warning.Id, false, true);
        Assert.DoesNotContain((await _store.LoadAsync(Uid)).Inventory.Events, item => !item.Archived && item.Kind == "VerifiedErrorWarning");
    }

    /// <summary>Duplication of old inventory does not serve as evidence to verify new errors. </summary>
    [Fact]
    public async Task DuplicateInventory_DoesNotDowngradeNewErrors()
    {
        var report = Report("摩拉", 10);
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", -1, 1)]);
        Assert.Equal(1, (await _store.ReportAsync(Uid, Source("scan"), [report])).DuplicateCount);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.NotEmpty(data.Errors);
        Assert.DoesNotContain(data.Events, item => item.Kind == "VerifiedErrorWarning");
    }

    /// <summary>Failed incremental correction can be retried; content changes in received increments must report conflicts. </summary>
    [Fact]
    public async Task Delta_FailedInputCanBeCorrectedWithoutChangingTimestamp()
    {
        var report = new InventoryDeltaReport { Name = "须臾树脂", Delta = 2, RecordedAt = _time.ToString("O"),
            Expirations = [new() { Quantity = 1, ExpiresAt = _time.AddDays(2).ToString("O") }] };
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Rejected);
        Assert.Equal(1, (await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).DuplicateErrorCount);
        report.Expirations[0].Quantity = 2;
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Accepted);
        var events = (await _store.LoadAsync(Uid)).Inventory.Events;
        Assert.Single(events.Where(item => item.State == "Pending"));
        var correctedError = Assert.Single(events.Where(item => item.State == "Error"));
        Assert.True(correctedError.Archived);
        Assert.Contains(correctedError.History, line => line.Contains("EventUpdated State=Error; Archived=True"));
        Assert.Equal(1, (await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).DuplicateCount);
        report.Delta = 3;
        report.Expirations[0].Quantity = 3;
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Rejected);
        Assert.Equal(2, (await _store.LoadAsync(Uid)).Inventory.Events.Single(item => item.State == "Pending").Quantity);
    }

    /// <summary>The same failed input is re-verified after supplementing the dictionary and is not blocked by old errors. </summary>
    [Fact]
    public async Task Delta_RetryAfterDefinitionChangeIsAccepted()
    {
        var report = new InventoryDeltaReport { Name = "新测试材料", Delta = 5, RecordedAt = _time.ToString("O") };
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Rejected);
        await _store.DefineAsync(report.Name, "材料");
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Accepted);
    }

    /// <summary>The total inventory and the increment at the same time will prompt ambiguity regardless of the order in which they arrive, and will not be automatically merged. </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delta_EqualInventoryTimeIsAmbiguous(bool inventoryFirst)
    {
        var delta = new InventoryDeltaReport { Name = "摩拉", Delta = 5, RecordedAt = _time.ToString("O") };
        InventoryReportResult result;
        if (inventoryFirst)
        {
            await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 100)]);
            result = await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
        }
        else
        {
            await _store.ReportDeltaAsync(Uid, Source("delta"), [delta]);
            result = await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 100)]);
        }
        Assert.Contains("时间相同", Assert.Single(result.Rejected).Value);
        Assert.Empty(result.Accepted);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        if (inventoryFirst)
        {
            Assert.Equal(100, data.Items["摩拉"][0].Quantity);
            Assert.DoesNotContain(data.Events, item => item.Kind == "Delta" && item.State == "Pending");
        }
        else
        {
            Assert.Empty(data.Items);
            Assert.Equal(5, Assert.Single(data.Events.Where(item => item.Kind == "Delta" && item.State == "Pending")).Quantity);
        }
    }

    /// <summary>Manually confirm that expired items must clearly provide the batch, and keep a reminder that they are still expired. </summary>
    [Fact]
    public async Task ManualInventory_ValidatesAndPreservesExpirationBatches()
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 1, ExpiresAt = _time.ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SetLocalQuantityAsync(Uid, report.Name, 2));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SetLocalQuantityAsync(Uid, report.Name, 0, expirations: report.Expirations));
        var unchanged = (await _store.LoadAsync(Uid)).Inventory.Items[report.Name][0];
        Assert.Equal(2, unchanged.Quantity);
        Assert.Equal("scan", unchanged.Source);
        await _store.SetLocalQuantityAsync(Uid, report.Name, 2, expirations: report.Expirations);
        var data = (await _store.LoadAsync(Uid)).Inventory;
        var batch = Assert.Single(data.Items[report.Name][0].Expirations!);
        Assert.Equal(1, batch.Quantity);
        Assert.Equal(_time, batch.Time);
        Assert.Contains(data.Events, item => item.Kind == "ExpirationCheck" && !item.Archived);
        await _store.SetLocalQuantityAsync(Uid, report.Name, 2, expirations: []);
        Assert.Empty((await _store.LoadAsync(Uid)).Inventory.Items[report.Name][0].Expirations!);
    }

    /// <summary>When the manual batch input is invalid, you cannot rewrite the confirmation inventory or end the original expiration reminder silently. </summary>
    [Theory]
    [InlineData(0L, "2026-11-02T00:00:00+00:00")]
    [InlineData(-1L, "2026-11-02T00:00:00+00:00")]
    [InlineData(3L, "2026-11-02T00:00:00+00:00")]
    [InlineData(1L, "2026-11-02T00:00:00")]
    [InlineData(1L, "invalid-time")]
    public async Task ManualInventory_InvalidBatchesDoNotChangeState(long quantity, string expiresAt)
    {
        var report = Report("须臾树脂", 2);
        report.Expirations = [new() { Quantity = 2, ExpiresAt = _time.ToString("O") }];
        await _store.ReportAsync(Uid, Source("scan"), [report]);
        var before = (await _store.LoadAsync(Uid)).Inventory;
        var pendingId = Assert.Single(before.Events.Where(item => item.Kind == "ExpirationCheck" && !item.Archived)).Id;
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SetLocalQuantityAsync(Uid, report.Name, 2,
            expirations: [new() { Quantity = quantity, ExpiresAt = expiresAt }]));
        var after = (await _store.LoadAsync(Uid)).Inventory;
        Assert.Equal(JsonConvert.SerializeObject(before.Items), JsonConvert.SerializeObject(after.Items));
        Assert.Contains(after.Events, item => item.Id == pendingId && !item.Archived && item.State == "Pending");
    }

    /// <summary>Historical clipping releases tombstones and incremental credentials after overwriting are cleaned up; unredacted credentials still prevent duplicates and content conflicts. </summary>
    [Fact]
    public async Task ArchiveRetention_CompactsCoveredReceiptsAndKeepsContentIdentity()
    {
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 80)]);
        var path = Path.Combine(_root, "records", Uid, "inventory.json");
        var data = JsonConvert.DeserializeObject<InventoryDocument>(File.ReadAllText(path))!;
        for (var index = 0; index < 1001; index++)
            data.Events.Add(new InventoryEvent { Name = "摩拉", Kind = "Delta", Source = "delta", Quantity = 1,
                State = "Completed", Archived = true, RecordedAt = _time.AddSeconds(index + 1), EndedAt = _time.AddSeconds(index + 1) });
        File.WriteAllText(path, JsonConvert.SerializeObject(data));
        await _store.ConfigureAsync(new AccountRecordsSettings { EventLimit = 1000 });
        data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.DoesNotContain(data.EventReceipts.SelectMany(pair => pair.Value), value => value.StartsWith("Id:"));
        Assert.Contains(data.EventReceipts.SelectMany(pair => pair.Value), value => value.StartsWith("DeltaV2:"));
        Assert.DoesNotContain(data.Events, item => item.Kind == "Delta" && item.RecordedAt == _time.AddSeconds(1));
        // Proof of duplication using a new instance relies on already placed credentials rather than still retained events or intra-instance state.
        var reloaded = new InventoryStore(_catalog, Path.Combine(_root, "records"));
        var report = new InventoryDeltaReport { Name = "摩拉", Delta = 1, RecordedAt = _time.AddSeconds(1).ToString("O") };
        Assert.Equal(1, (await reloaded.ReportDeltaAsync(Uid, Source("delta"), [report])).DuplicateCount);
        report.Delta = 2;
        Assert.Single((await _store.ReportDeltaAsync(Uid, Source("delta"), [report])).Rejected);
        await _store.ReportAsync(Uid, Source("scan"), [Report("摩拉", 100, 30)]);
        data = (await _store.LoadAsync(Uid)).Inventory;
        Assert.DoesNotContain(data.EventReceipts.SelectMany(pair => pair.Value), value => value.StartsWith("DeltaV2:"));
        report.Delta = 1;
        var replay = await reloaded.ReportDeltaAsync(Uid, Source("delta"), [report]);
        Assert.Empty(replay.Accepted);
        Assert.Contains("早于", Assert.Single(replay.Rejected).Value);
        Assert.Equal(100, (await reloaded.LoadAsync(Uid)).Inventory.Items["摩拉"][0].Quantity);
    }

    /// <summary>Repeated errors will not be counted as new; repeated errors after archiving will no longer prompt unhandled exceptions. </summary>
    [Fact]
    public async Task DuplicateDeltaError_ReportsExistingAndArchivedSeparately()
    {
        var report = new InventoryDeltaReport { Name = "未知名称", Delta = 1, RecordedAt = _time.ToString("O") };
        await _store.ReportDeltaAsync(Uid, Source("delta"), [report]);
        var repeated = await _store.ReportDeltaAsync(Uid, Source("delta"), [report]);
        Assert.Empty(repeated.Rejected);
        Assert.Equal(1, repeated.DuplicateCount);
        Assert.Equal(1, repeated.DuplicateErrorCount);
        var item = Assert.Single((await _store.LoadAsync(Uid)).Inventory.Events);
        await _store.UpdateEventAsync(Uid, item.Id, false, true);
        repeated = await _store.ReportDeltaAsync(Uid, Source("delta"), [report]);
        Assert.Equal(1, repeated.DuplicateCount);
        Assert.Equal(0, repeated.DuplicateErrorCount);
        Assert.Empty(repeated.Rejected);
    }
}
