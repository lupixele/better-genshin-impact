using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>Verify the snapshot parameters of the new one-stop and the conversion of old data without creating a window or starting the game. </summary>
public sealed class PuloniaOneDragonImportTests : IDisposable
{
    /// <summary>The temporary source directory exclusive to this test. </summary>
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "bgi-" + BetterGenshinImpact.Helpers.ShortId.Create(null, 8));

    /// <summary>
    /// The order, duplicate name and closed status of the old dragon are retained; the dragon's own fields are written to independent task nodes according to the new parameter names.
    /// The parameter base class of combat tasks depends on the running application, and the preset freeze can only be verified within the application.
    /// </summary>
    [Theory]
    [InlineData(40, 40)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    public async Task DragonImport_PreservesOrderAndWritesSoloParameters(int retainedResin, int expectedRetainedResin)
    {
        var dragon = new OneDragonFlowConfig { Name = "测试龙", CompletionAction = "关机", NextTaskId = "second" };
        dragon.TaskOrder = ["first", "second", "third", "fourth", "fifth"];
        dragon.TaskDefinitions = new()
        {
            ["first"] = "领取邮件", ["second"] = "合成树脂", ["third"] = "领取邮件",
            ["fourth"] = "领取每日奖励", ["fifth"] = "领取尘歌壶奖励"
        };
        dragon.TaskEnabledList = new() { ["first"] = true, ["second"] = false, ["third"] = true, ["fourth"] = true, ["fifth"] = true };
        dragon.CraftingBenchCountry = "稻妻"; dragon.MinResinToKeep = retainedResin;
        dragon.AdventurersGuildCountry = "璃月"; dragon.DailyRewardPartyName = "好感队";
        dragon.SereniteaPotTpType = "尘歌壶道具"; dragon.SecretTreasureObjects = ["每天重复", "精锻用魔矿"];
        var json = PuloniaTaskJson.Write(dragon);
        var file = await WriteAsync("dragon.json", json);
        var result = await Importer().PrepareAsync([file], new AllConfig());
        var plan = Assert.Single(result.Plans);
        var nodes = plan.RootTask.Children;
        Assert.Equal(new[] { "领取邮件", "合成树脂", "领取邮件", "领取每日奖励", "领取尘歌壶奖励" }, nodes.Select(n => n.Name));
        Assert.Equal(new[]
        {
            PuloniaSoloTaskExecutor.ToTaskType(ClaimMailRewardsTask.TaskId), PuloniaSoloTaskExecutor.ToTaskType(GoToCraftingBenchTask.TaskId),
            PuloniaSoloTaskExecutor.ToTaskType(ClaimMailRewardsTask.TaskId), PuloniaSoloTaskExecutor.ToTaskType(ClaimDailyRewardsTask.TaskId),
            PuloniaSoloTaskExecutor.ToTaskType(GoToSereniteaPotTask.TaskId)
        }, nodes.Select(n => n.TaskType));
        Assert.False(nodes[1].IsEnabled);
        Assert.Equal(5, nodes.Select(n => n.Id).Distinct().Count());
        Assert.Empty(nodes[0].Parameters);
        Assert.Equal("稻妻", nodes[1].Parameters.Value<string>("country"));
        Assert.Equal(expectedRetainedResin, nodes[1].Parameters.Value<int>("min_resin_to_keep"));
        Assert.Equal("璃月", nodes[3].Parameters.Value<string>("country"));
        Assert.Equal("好感队", nodes[3].Parameters.Value<string>("party_name"));
        Assert.Equal("尘歌壶道具", nodes[4].Parameters.Value<string>("teleport_type"));
        Assert.Equal(new[] { "每天重复", "精锻用魔矿" }, nodes[4].Parameters["secret_treasure_objects"]!.Values<string>());
        // One-stop's own fields are directly written into node task parameters
        Assert.Contains(result.Differences, d => d.Contains("关机"));
        Assert.Contains(result.Differences, d => d.Contains("断点"));
        Assert.Contains(result.Differences, d => d.Contains("保留原粹树脂数"));
        Assert.Equal(json, await File.ReadAllTextAsync(file));
    }

    /// <summary>The cycle of the configured group cannot be mistaken for active triggering, and the number of repetitions and JS Boolean settings remain the original type. </summary>
    [Fact]
    public async Task GroupImport_ReportsScheduleAndKeepsTypedSettings()
    {
        var json = new JObject
        {
            ["name"] = "旧配置组", ["projects"] = new JArray(
                new JObject { ["index"] = 2, ["name"] = "缺失脚本", ["folderName"] = Guid.NewGuid().ToString("N"), ["type"] = "Javascript", ["status"] = "Enabled", ["schedule"] = "Daily", ["runNum"] = 2,
                    ["jsScriptSettingsObject"] = new JObject { ["flag"] = false, ["items"] = new JArray("甲", "乙") } },
                new JObject { ["index"] = 1, ["name"] = "echo import", ["type"] = "Shell", ["status"] = "Disabled", ["runNum"] = 1 })
        }.ToString();
        var result = await Importer().PrepareAsync([await WriteAsync("group.json", json)], new AllConfig());
        var plan = Assert.Single(result.Plans);
        Assert.Equal("shell", plan.RootTask.Children[0].TaskType);
        Assert.False(plan.RootTask.Children[0].IsEnabled);
        var repeat = plan.RootTask.Children[1];
        Assert.Equal(2, repeat.RepeatCount);
        var node = Assert.Single(repeat.Children);
        Assert.False(node.IsEnabled);
        Assert.Equal(JTokenType.Boolean, node.Parameters["settings"]!["flag"]!.Type);
        Assert.Equal(JTokenType.Array, node.Parameters["settings"]!["items"]!.Type);
        Assert.Empty(plan.Triggers);
        Assert.Contains(result.Differences, d => d.Contains("Daily"));
    }

    /// <summary>d-v3 The unregistered reflection method retains the original parameters and is disabled, and does not become an arbitrary reflection execution entry. </summary>
    [Fact]
    public async Task GearImport_PreservesUnsupportedReflectionAsDisabledData()
    {
        var source = new JObject { ["name"] = "d-v3 计划", ["root_task"] = new JObject
        {
            ["name"] = "根", ["task_type"] = "group", ["is_enabled"] = true, ["children"] = new JArray(new JObject
            {
                ["name"] = "旧反射", ["task_type"] = "csharpreflection", ["parameters"] = "{\"MethodPath\":\"Legacy.Run\",\"Args\":[false,0]}"
            })
        } };
        var result = await Importer().PrepareAsync([await WriteAsync("gear.json", source.ToString())], new AllConfig());
        var node = Assert.Single(Assert.Single(result.Plans).RootTask.Children);
        Assert.False(node.IsEnabled);
        Assert.Equal("legacy.unsupported", node.TaskType);
        Assert.Equal(source["root_task"]!["children"]![0]!.ToString(), node.Parameters["legacy_data"]!.ToString());
        Assert.Contains(result.Differences, d => d.Contains("反射"));
    }

    /// <summary>The old configuration group settings are imported as group sharing settings, and only the items that are different from the default values ​​are retained, and can be used directly for run preparation. </summary>
    [Fact]
    public async Task GroupImport_ConvertsGroupConfigToSharedSettings()
    {
        var json = new JObject
        {
            ["name"] = "带设置的配置组",
            ["config"] = new JObject { ["pathingConfig"] = new JObject { ["partyName"] = "采集队", ["autoPickEnabled"] = false } },
            ["projects"] = new JArray(new JObject { ["index"] = 1, ["name"] = "echo import", ["type"] = "Shell", ["status"] = "Enabled", ["runNum"] = 1 })
        }.ToString();
        var result = await Importer().PrepareAsync([await WriteAsync("group-settings.json", json)], new AllConfig());
        var plan = Assert.Single(result.Plans);
        Assert.Equal("采集队", plan.RootTask.Settings.Value<string>("party.party_name"));
        Assert.False(plan.RootTask.Settings.Value<bool>("pickup.auto_pick"));
        Assert.Equal(2, plan.RootTask.Settings.Count);
        PuloniaTaskValidator.ValidatePlan(plan);
    }

    /// <summary>
    /// Real capability definitions using resource class executors are converted to independent task definitions for testing, and resource failure paths are also formally fingerprinted.
    /// Standalone tasks have no external resources and their definitions are not read when imported.
    /// </summary>
    private static PuloniaTaskLegacyImporter Importer() => new(
        [.. PuloniaSoloTestDefinitions.OneDragonCandidates(),
            .. new PuloniaJavaScriptTaskExecutor().Definitions, .. new PuloniaPathingTaskExecutor(new AllConfig()).Definitions,
            .. new PuloniaKeyMouseTaskExecutor().Definitions, .. new PuloniaShellTaskExecutor().Definitions], new PuloniaTaskResourceCatalog());

    /// <summary>Write only the exclusive source files for this test. </summary>
    private async Task<string> WriteAsync(string name, string json)
    {
        Directory.CreateDirectory(_directory); var file = Path.Combine(_directory, name);
        await File.WriteAllTextAsync(file, json); return file;
    }

    /// <summary>Clean up test resources after verifying the absolute location of the temporary directory. </summary>
    public void Dispose()
    {
        var target = Path.GetFullPath(_directory);
        if (Path.GetDirectoryName(target) == Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))
            && Path.GetFileName(target).StartsWith("bgi-", StringComparison.Ordinal) && Directory.Exists(target))
            Directory.Delete(target, recursive: true);
    }
}
