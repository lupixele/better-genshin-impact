using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service;
using Newtonsoft.Json.Linq;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Convert the old configuration group, one-stop and d-v3 data at one time; only generate a preview and do not call the old execution engine. </summary>
public sealed class PuloniaTaskLegacyImporter
{
    /// <summary>New engine registration capabilities and parameter constraints. </summary>
    private readonly IReadOnlyList<PuloniaTaskDefinition> _definitions;
    /// <summary>Reuse the resource version range of the running system. </summary>
    private readonly PuloniaTaskResourceVersionService _versions;
    /// <summary>The old configuration uses System.Text.Json, retaining its naming, enumeration, and ignoring conventions. </summary>
    private static readonly JsonSerializerOptions LegacyOptions = new(ConfigService.JsonOptions) { PropertyNameCaseInsensitive = true };

    /// <summary>Create a standalone importer and do not subscribe to global status. </summary>
    public PuloniaTaskLegacyImporter(IReadOnlyList<PuloniaTaskDefinition> definitions, PuloniaTaskResourceCatalog catalog)
    {
        _definitions = definitions;
        _versions = new PuloniaTaskResourceVersionService(catalog);
    }

    /// <summary>Limited reading of source files and complete conversion. If a single file fails, only a difference report will be added, and half of the plan will not be generated. </summary>
    public async Task<PuloniaTaskImportResult> PrepareAsync(IReadOnlyList<string> files, AllConfig config, CancellationToken ct = default)
    {
        if (files.Count > 100) throw new InvalidOperationException("Import up to 100 files at a time.");
        var result = new PuloniaTaskImportResult();
        foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var json = await ReadSourceAsync(file, result, ct).ConfigureAwait(false);
                var data = PuloniaTaskJson.Read<JObject>(json);
                var name = Value<string>(data, "name") ?? Path.GetFileNameWithoutExtension(file);
                var plan = new PuloniaTaskPlan { Name = name, RootTask = new PuloniaTask { Name = name }, Description = "Imported from" + Path.GetFullPath(file) };
                if (Get(data, "root_task") is JObject root)
                {
                    plan.RootTask = ConvertGear(root, config, result, file + "/root_task", 0, refCount: new int[1]);
                    if (plan.RootTask.TaskType != "group" || plan.RootTask.Source is not null)
                        plan.RootTask = new PuloniaTask { Name = name, Children = [plan.RootTask] };
                    plan.RootTask.RepeatCount = null;
                    ApplyGroupConfig(Get(data, "group_config") as JObject, plan.RootTask, config, result, file);
                    if (data.Properties().Any(p => Normalize(p.Name).Contains("trigger") || Normalize(p.Name).Contains("schedule")))
                        result.Differences.Add(file + ": Quartz scheduling of d-v3 is not automatically enabled, please rebuild and check in trigger mode.");
                }
                else if (Get(data, "projects") is JArray)
                    plan.RootTask = ConvertGroup(data, config, result, file);
                else if (Get(data, "task_enabled_list") is JObject)
                    await ConvertDragonAsync(json, plan, config, result, file, ct).ConfigureAwait(false);
                else throw new InvalidOperationException("Not recognized as legacy provisioning group, one-stop or d-v3 root_task format.");
                // Name duplications are preserved and the UI adds a suffix before submission; identity is determined by the stable new ID.
                CheckNodeCount(plan.RootTask);
                await FreezeResourcesAsync(plan.RootTask, result, file, ct).ConfigureAwait(false);
                PuloniaTaskValidator.ValidatePlan(plan);
                result.Plans.Add(plan);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result.Differences.Add($"{file}: Not imported, {ex.Message}");
            }
        }
        return result;
    }

    /// <summary>Limit file size and record content fingerprints to locate import basis. </summary>
    private static async Task<string> ReadSourceAsync(string file, PuloniaTaskImportResult result, CancellationToken ct)
    {
        if (new FileInfo(file).Length > 8 * 1024 * 1024) throw new IOException("The old configuration exceeds the 8 MiB limit.");
        var json = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
        result.Sources.Add(Path.GetFullPath(file) + " · SHA256 " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant());
        return json;
    }

    /// <summary>The old configuration group is converted into an editable group, and the order of items follows the old Index sorting. </summary>
    private PuloniaTask ConvertGroup(JObject data, AllConfig config, PuloniaTaskImportResult result, string location)
    {
        var group = new PuloniaTask { Name = Value<string>(data, "name") ?? "Import configuration group" };
        ApplyGroupConfig(Get(data, "config") as JObject, group, config, result, location);
        var projects = Get(data, "projects") as JArray ?? throw new InvalidOperationException("projects are missing.");
        if (projects.Count > 10000) throw new InvalidOperationException("Configuration groups exceed 10,000 nodes.");
        if (projects.Any(p => p is not JObject)) throw new InvalidOperationException("projects contains non-object items and some tasks cannot be discarded.");
        foreach (var project in projects.OfType<JObject>().OrderBy(p => Value<int?>(p, "index") ?? 0))
        {
            var type = (Value<string>(project, "type") ?? "").ToLowerInvariant();
            var name = Value<string>(project, "name") ?? "Import tasks";
            var node = new PuloniaTask { TaskType = type, Name = name, IsEnabled = Value<string>(project, "status") != "Disabled" };
            var folder = Value<string>(project, "folder_name") ?? "";
            switch (type)
            {
                case "javascript":
                    node.Path = folder;
                    node.Parameters["settings"] = Get(project, "js_script_settings_object")?.DeepClone() ?? new JObject();
                    result.Differences.Add(location + "/" + name + "：JS HTTP / 通知许可使用新宿主规则，请核对脚本权限。");
                    break;
                case "pathing": node.Path = Path.Combine(folder, name); break;
                case "keymouse": node.Path = name; break;
                case "shell": SetShellCommand(node, name); break;
                default: Unsupported(node, project, result, location + "/" + name, "Unknown task type" + type); break;
            }
            var schedule = Value<string>(project, "schedule");
            if (!string.IsNullOrEmpty(schedule))
            {
                // Old cycles are project filtering/completion skip rules and cannot be equivalently converted into active scheduling triggers.
                node.IsEnabled = false;
                result.Differences.Add(location + "/" + name + ": old cycle" + schedule + "Already retained in the report, the node is temporarily disabled; enable it after checking the running schedule. Old success records do not count towards the new CD.");
            }
            var count = Value<int?>(project, "run_num") ?? 1;
            if (count is < 1 or > 10000) throw new InvalidOperationException("The number of executions exceeds 1-10000:" + name);
            group.Children.Add(count == 1 ? node : new PuloniaTask { Name = name + "(repeat)", RepeatCount = count, Children = [node] });
        }
        CheckNodeCount(group);
        return group;
    }

    /// <summary>Extract the expressible settings of the old group and write them into the group sharing settings, and the old scheduling fields are listed separately. </summary>
    private static void ApplyGroupConfig(JObject? data, PuloniaTask group, AllConfig global, PuloniaTaskImportResult result, string location)
    {
        if (data is null) return;
        var config = JsonSerializer.Deserialize<ScriptGroupConfig>(data.ToString(), LegacyOptions) ?? throw new InvalidOperationException("Configuration group settings cannot be resolved.");
        MergeSettings(group.Settings, ToSharedSettings(config, global, true, result, location));
        result.Differences.Add(location + ": Walking, combat, food and Shell settings have been converted to group shared settings (only items different from the default values ​​are retained); old task cycles, completion skips, execution priorities and breakpoints will not be migrated.");
    }

    /// <summary>The old configuration group settings are converted to shared settings, and the conversion instructions are written in the difference report with the location prefix. </summary>
    private static JObject ToSharedSettings(ScriptGroupConfig source, AllConfig global, bool includeShell,
        PuloniaTaskImportResult result, string location)
    {
        var notes = new List<string>();
        var settings = PuloniaLegacySettingsConverter.FromGroupConfig(source, global, includeShell, notes);
        result.Differences.AddRange(notes.Select(note => location + "：" + note));
        return settings;
    }

    /// <summary>Incorporate shared settings into the node, and existing items with the same name will be overwritten. </summary>
    private static void MergeSettings(JObject target, JObject values)
    {
        foreach (var property in values.Properties())
            target[property.Name] = property.Value.DeepClone();
    }

    /// <summary>Recursively migrate the d-v3 tree, retaining the parent-child switch and order; the expanded state belongs to the editor interface and will not be imported as planned. </summary>
    private PuloniaTask ConvertGear(JObject data, AllConfig global, PuloniaTaskImportResult result, string location, int depth, int[] refCount)
    {
        if (depth > 64 || ++refCount[0] > 10000) throw new InvalidOperationException("The d-v3 tree exceeds the level or number limit.");
        var type = (Value<string>(data, "task_type") ?? "group").ToLowerInvariant();
        var raw = Get(data, "parameters");
        JObject parameters;
        try { parameters = raw is JObject obj ? (JObject)obj.DeepClone() : string.IsNullOrWhiteSpace(raw?.Value<string>()) ? new JObject() : PuloniaTaskJson.Read<JObject>(raw!.Value<string>()!); }
        catch (Exception) { parameters = new JObject { ["raw"] = raw?.DeepClone() }; }
        var node = new PuloniaTask { Name = Value<string>(data, "name") ?? "Import tasks", TaskType = type,
            IsEnabled = Value<bool?>(data, "is_enabled") ?? true,
            Path = Value<string>(data, "path") };
        if (type is "group" or "root") node.TaskType = "group";
        else if (type == "javascript")
        {
            node.Path = Value<string>(parameters, "folder_name") ?? node.Path;
            node.Parameters["settings"] = Get(parameters, "context")?.DeepClone() ?? new JObject();
        }
        else if (type is "pathing" or "keymouse")
            node.Path = Value<string>(parameters, "path") ?? Value<string>(parameters, "file_path") ?? Value<string>(parameters, "raw") ?? node.Path;
        else if (type == "shell")
        {
            if (string.IsNullOrWhiteSpace(node.Path)) Unsupported(node, data, result, location, "Old shell does not save commands explicitly");
            else SetShellCommand(node, node.Path);
        }
        else Unsupported(node, data, result, location, "Reflected method or unknown type without explicitly registered mapping");
        if (type is "javascript" or "pathing" && Get(parameters, "pathing_party_config") is JObject party)
        {
            // Walk settings are written as node shared settings; after the directory reference is converted into a group, the settings remain on the reference group with the node.
            var config = JsonSerializer.Deserialize<PathingPartyConfig>(party.ToString(), LegacyOptions)!;
            MergeSettings(node.Settings, ToSharedSettings(new ScriptGroupConfig { PathingConfig = config }, global, false, result, location));
        }
        if (Value<bool?>(data, "is_directory") == true && type is "pathing" or "keymouse")
        {
            var definition = _definitions.First(d => d.TaskType == type);
            node.TaskType = "group";
            node.Source = new PuloniaTaskSource { Kind = "directory", TaskType = type, Path = Path.GetFullPath(node.Path!, definition.ResourceBaseDirectory!) };
            node.Parameters = new JObject(); node.Path = null;
        }
        if (Get(data, "children") is JArray children && children.Count > 0)
        {
            if (children.Any(child => child is not JObject)) throw new InvalidOperationException("children contains non-object items and cannot import only part of the tree.");
            if (node.TaskType != "group" || node.Source is not null) Unsupported(node, data, result, location, "Leaf or directory reference contains editable children");
            else foreach (var child in children.OfType<JObject>()) node.Children.Add(ConvertGear(child, global, result, location + "/" + node.Name, depth + 1, refCount));
        }
        var known = new HashSet<string>(new[] { "foldername", "context", "pathingpartyconfig", "path", "filepath", "raw" });
        if (parameters.Properties().Any(p => !known.Contains(Normalize(p.Name))))
        {
            Unsupported(node, data, result, location, "Contains parameters that cannot be mapped:" + string.Join("、", parameters.Properties().Where(p => !known.Contains(Normalize(p.Name))).Select(p => p.Name)));
        }
        return node;
    }

    /// <summary>Convert the old one-stop service into a plan; the function settings that are implicitly borrowed are written into the task parameters according to the values ​​at the time of import. </summary>
    private async Task ConvertDragonAsync(string json, PuloniaTaskPlan plan, AllConfig config, PuloniaTaskImportResult result, string location, CancellationToken ct)
    {
        var dragon = PuloniaTaskJson.Read<OneDragonFlowConfig>(json);
        var order = dragon.TaskOrder.Count > 0 ? dragon.TaskOrder : dragon.TaskEnabledList.Keys.ToList();
        if (order.Count > 10000) throw new InvalidOperationException("The old train had more than 10,000 steps.");
        var nodeCount = 1;
        foreach (var key in order)
        {
            if (!dragon.TaskEnabledList.TryGetValue(key, out var enabled)) continue;
            var name = dragon.TaskDefinitions.Count == 0 ? key : dragon.TaskDefinitions.GetValueOrDefault(key) ?? key;
            var node = new PuloniaTask { Name = name, IsEnabled = enabled };
            // Combat tasks borrow global configurations from other pages and are fixed according to the values ​​when imported; Yilong's own fields are also directly written into node parameters.
            JObject? values = null;
            switch (name)
            {
                case "Get mail": node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(ClaimMailRewardsTask.TaskId); break;
                case "Craft Resin":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(GoToCraftingBenchTask.TaskId);
                    node.Parameters = ToParameters(new CraftCondensedResinParam { Country = dragon.CraftingBenchCountry, MinResinToKeep = ResinUsageLegacyMapper.NormalizeMinResinToKeep(dragon.MinResinToKeep) });
                    result.Differences.Add(location + "/" + name + ": Keep the original resin number taken from the one-stop configuration imported this time, and no longer read the currently selected one-stop configuration during runtime.");
                    break;
                case "Get daily rewards":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(ClaimDailyRewardsTask.TaskId);
                    node.Parameters = ToParameters(new DailyRewardsParam { Country = dragon.AdventurersGuildCountry, PartyName = dragon.DailyRewardPartyName });
                    break;
                case "Receive rewards from Dust Song Pot":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(GoToSereniteaPotTask.TaskId);
                    node.Parameters = ToParameters(new SereniteaPotParam { TeleportType = dragon.SereniteaPotTpType, SecretTreasureObjects = [.. dragon.SecretTreasureObjects] });
                    result.Differences.Add(location + "/" + name + ": The method of entering the pot and the purchase list of cave treasures are taken from the one-stop configuration imported this time, and the currently selected one-stop configuration will no longer be read during runtime.");
                    break;
                case "Auto Domain":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoDomainTask.TaskId);
                    values = ToParameters(CreateDomainParam(config, dragon));
                    // The new one-stop service does not support switching configurations by week, and the old weekly secret realm configurations will not be imported.
                    if (dragon.WeeklyDomainEnabled)
                        result.Differences.Add(location + "/" + name + ": The weekly secret realm configuration is not imported, and the new dragon uses the same set of secret realm configurations every day.");
                    break;
                case "Auto Boss Hunt":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoBossTask.TaskId);
                    values = ToParameters(CreateBossParam(config, dragon));
                    if (dragon.AutoBossTotalRunCountLimit > 0)
                    {
                        values[PuloniaSoloTaskExecutor.BossTotalRunCountLimitParameter] = dragon.AutoBossTotalRunCountLimit;
                        node.IsEnabled = false;
                        result.Differences.Add(location + "/" + name + ": The cumulative upper limit has been moved in; the old completed times have no account evidence and have not been moved in. The node is temporarily disabled. Please check and enable it.");
                    }
                    break;
                case "Auto Stygian Onslaught":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoStygianOnslaughtTask.TaskId);
                    values = ToParameters(CreateStygianParam(config));
                    break;
                case "Auto Ley Line Blossom":
                    node.TaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoLeyLineOutcropTask.TaskId);
                    values = ToParameters(CreateLeyLineParam(config, dragon));
                    // The new one-stop service does not support running by week, and the old running date, type and country schedule will not be imported.
                    if (HasLeyLineWeekSettings(dragon))
                        result.Differences.Add(location + "/" + name + ": The weekly running schedule is not imported, and a new train is executed every day and uses the same set of leyline flower types and countries.");
                    break;
                default:
                    var directory = Global.Absolute("User/ScriptGroup");
                    var source = Path.GetFullPath(Path.Combine(directory, name + ".json"));
                    if (!source.StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("The configuration group name crosses the source directory.");
                    if (File.Exists(source)) { node = ConvertGroup(PuloniaTaskJson.Read<JObject>(await ReadSourceAsync(source, result, ct).ConfigureAwait(false)), config, result, source); node.IsEnabled = enabled; }
                    else Unsupported(node, new JObject { ["name"] = name }, result, location + "/" + name, "The old configuration group does not exist");
                    break;
            }
            if (values is not null)
                node.Parameters = values;
            plan.RootTask.Children.Add(node);
            nodeCount += CheckNodeCount(node);
            if (nodeCount > 10000) throw new InvalidOperationException("The old one-stop configuration group expanded to more than 10,000 nodes.");
        }
        if (!string.IsNullOrEmpty(dragon.NextTaskId)) result.Differences.Add(location + ": The old execution mark is not imported as a new historical breakpoint.");
        if (!string.IsNullOrEmpty(dragon.CompletionAction)) result.Differences.Add(location + ": Operation after completion'" + dragon.CompletionAction + "' is not executed automatically, please explicitly configure the post-processing steps.");
        result.Differences.Add(location + ": The implicit business configuration of Secret Realm, Boss, Netherworld and Leyline Flower has been written into each mission parameter according to the global configuration at the time of import. The combat strategy is saved by name and parsed at runtime; the results of the old collection process still need to be verified.");
    }

    /// <summary>Convert the strongly typed parameters into parameter JSON used by the node according to the independent task parameter contract (SoloTaskJson). </summary>
    private static JObject ToParameters<T>(T param) => PuloniaTaskJson.Read<JObject>(SoloTaskJson.Serialize(param));

    /// <summary>
    /// Automatic secret realm: the business settings come from the secret realm configuration during import, and the team, secret realm, and Sunday rewards come from one dragon;
    /// Resin settings copy the unified model after migration, the policy saves the name, and then resolves it to a path at runtime.
    /// </summary>
    private static AutoDomainParam CreateDomainParam(AllConfig config, OneDragonFlowConfig dragon)
    {
        var domain = config.AutoDomainConfig;
        var strategy = string.IsNullOrEmpty(config.AutoFightConfig.StrategyName) ? CombatStrategyResolver.AutoSelectName : config.AutoFightConfig.StrategyName;
        // The internal structure does not load global business default values, and all fields are filled in explicitly here.
        var param = new AutoDomainParam(strategy)
        {
            PartyName = dragon.PartyName,
            DomainName = dragon.DomainName,
            SundaySelectedValue = dragon.SundayEverySelectedValue,
            AutoArtifactSalvage = domain.AutoArtifactSalvage,
            MaxArtifactStar = config.AutoArtifactSalvageConfig.MaxArtifactStar,
            ResinUsage = domain.EnsureResinUsage().Clone(),
            RewardRecognitionEnabled = domain.RewardRecognitionEnabled,
            FightEndDelay = domain.FightEndDelay,
            ShortMovement = domain.ShortMovement,
            WalkToF = domain.WalkToF,
            LeftRightMoveTimes = domain.LeftRightMoveTimes,
            AutoEat = domain.AutoEat,
            ReviveRetryCount = domain.ReviveRetryCount
        };
        // The training plan settings also come from the secret realm configuration during import
        param.CopyTrainingGuideSettings(domain);
        return param;
    }

    /// <summary>
    /// Automatic boss crusade: The boss settings are all from one dragon, and the combat configuration is frozen as the global automatic combat configuration when imported.
    /// The strategy path saves the strategy name. Subsequent modifications to the strategy name or path will be resolved by the task using the CombatStrategyResolver.
    /// </summary>
    private static AutoBossParam CreateBossParam(AllConfig config, OneDragonFlowConfig dragon)
    {
        var strategy = string.IsNullOrWhiteSpace(dragon.AutoBossStrategyName) ? CombatStrategyResolver.AutoSelectName : dragon.AutoBossStrategyName;
        var param = AutoBossParam.CreateWithoutDefaultConfig(strategy);
        param.BossName = dragon.AutoBossName;
        param.StrategyName = strategy;
        param.TeamName = dragon.AutoBossTeamName;
        param.ResinUsage = ResinUsageLegacyMapper.FromBoss(dragon.AutoBossSpecifyRunCount,
            dragon.AutoBossRunCount, dragon.AutoBossUseTransientResin, dragon.AutoBossUseFragileResin);
        param.ReviveRetryCount = dragon.AutoBossReviveRetryCount;
        param.ReturnToStatueAfterEachRound = dragon.AutoBossReturnToStatueAfterEachRound;
        param.RewardRecognitionEnabled = dragon.AutoBossRewardRecognitionEnabled;
        param.Timeout = dragon.AutoBossTimeout;
        // It is serialized immediately and the referenced global object will not be saved. What you get in the task parameters is the copy when importing.
        param.FightConfig = config.AutoFightConfig;
        return param;
    }

    /// <summary>
    /// Automatic Netherland Danger War: Business settings come from the Netherworld configuration during import; the policy path is left blank and is resolved by the policy name at runtime. The imported plan can be used across machines.
    /// </summary>
    private static AutoStygianOnslaughtParam CreateStygianParam(AllConfig config)
    {
        var stygian = config.AutoStygianOnslaughtConfig;
        return new AutoStygianOnslaughtParam(stygian)
        {
            CombatScriptBagPath = string.Empty,
            StrategyName = string.IsNullOrWhiteSpace(stygian.StrategyName) ? CombatStrategyResolver.AutoSelectName : stygian.StrategyName,
            MaxArtifactStar = config.AutoArtifactSalvageConfig.MaxArtifactStar
        };
    }

    /// <summary>
    /// Automatic Leyline Flower: The business settings come from the Leyline Flower configuration at the time of import, and the times, resin exhaustion, minimum value and one-stop mode come from one-stop;
    /// If the Leyline Flower battle configuration has no strategy, it will be completed as a global automatic battle configuration. If it is still empty at the end, it will be automatically selected according to the team.
    /// </summary>
    private static AutoLeyLineOutcropParam CreateLeyLineParam(AllConfig config, OneDragonFlowConfig dragon)
    {
        var source = config.AutoLeyLineOutcropConfig;
        // Copy the combat configuration first, and you cannot overwrite the global configuration when completing the strategy.
        var fight = SoloTaskJson.Deserialize<AutoLeyLineOutcropFightConfig>(
            SoloTaskJson.Serialize(source.FightConfig ?? new AutoLeyLineOutcropFightConfig()));
        if (string.IsNullOrWhiteSpace(fight.StrategyName)) fight.CopyFromAutoFightConfig(config.AutoFightConfig);
        if (string.IsNullOrWhiteSpace(fight.StrategyName)) fight.StrategyName = CombatStrategyResolver.AutoSelectName;
        var param = new AutoLeyLineOutcropParam(source)
        {
            FightConfig = fight,
            OneDragonMode = dragon.LeyLineOneDragonMode
        };
        // One-stop saving mode and times, the supplementary switch still comes from the Leyline Flower configuration at the time of import.
        param.ResinUsage = ResinUsageLegacyMapper.FromLeyLine(dragon.LeyLineResinExhaustionMode,
            dragon.LeyLineOpenModeCountMin, dragon.LeyLineRunCount > 0 ? dragon.LeyLineRunCount : param.Count,
            source.EnsureResinUsage().Allowed.Transient, source.EnsureResinUsage().Allowed.Fragile);
        return param;
    }

    /// <summary>Whether the old Yilong has set the running date, type or country by week for Leyline Flower; used to prompt that these settings are not imported. </summary>
    private static bool HasLeyLineWeekSettings(OneDragonFlowConfig dragon)
    {
        bool[] runDays =
        [
            dragon.LeyLineRunMonday, dragon.LeyLineRunTuesday, dragon.LeyLineRunWednesday, dragon.LeyLineRunThursday,
            dragon.LeyLineRunFriday, dragon.LeyLineRunSaturday, dragon.LeyLineRunSunday
        ];
        string[] dayValues =
        [
            dragon.LeyLineMondayType, dragon.LeyLineMondayCountry, dragon.LeyLineTuesdayType, dragon.LeyLineTuesdayCountry,
            dragon.LeyLineWednesdayType, dragon.LeyLineWednesdayCountry, dragon.LeyLineThursdayType, dragon.LeyLineThursdayCountry,
            dragon.LeyLineFridayType, dragon.LeyLineFridayCountry, dragon.LeyLineSaturdayType, dragon.LeyLineSaturdayCountry,
            dragon.LeyLineSundayType, dragon.LeyLineSundayCountry
        ];
        return runDays.Any(run => run) || dayValues.Any(value => !string.IsNullOrWhiteSpace(value));
    }

    /// <summary>Read the current resource fingerprint, retain the node and parameters and disable it on failure. </summary>
    private async Task FreezeResourcesAsync(PuloniaTask node, PuloniaTaskImportResult result, string location, CancellationToken ct)
    {
        try
        {
            var version = await _versions.ReadCurrentVersionAsync(node, _definitions, ct).ConfigureAwait(false);
            if (node.Source?.Kind == "directory") node.Source.Version = version; else node.ResourceVersion = version;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            node.IsEnabled = false; result.Differences.Add(location + "/" + node.Name + ": The resource is unavailable and the node is temporarily disabled." + ex.Message);
        }
        foreach (var child in node.Children) await FreezeResourcesAsync(child, result, location + "/" + node.Name, ct).ConfigureAwait(false);
    }

    /// <summary>Retain original data that cannot be mapped and are prohibited from mistaking it for executable capabilities. </summary>
    private static void Unsupported(PuloniaTask node, JObject raw, PuloniaTaskImportResult result, string location, string reason)
    {
        node.TaskType = "legacy.unsupported"; node.IsEnabled = false; node.Source = null; node.Children.Clear();
        node.Settings = new JObject(); node.ProfileId = null;
        node.Parameters = new JObject { ["legacy_data"] = raw.DeepClone() };
        result.Differences.Add(location + "：" + reason + ";The original data is retained as a disabled step.");
    }

    /// <summary>Old shell strings are converted to explicit hidden command process arguments. </summary>
    private static void SetShellCommand(PuloniaTask node, string command) => node.Parameters = new JObject
        { ["file_name"] = "cmd.exe", ["arguments"] = new JArray("/d", "/c", command) };

    /// <summary>Limit the total number of nodes before importing and expanding to avoid constructing a huge plan and then submitting it to storage for rejection. </summary>
    private static int CheckNodeCount(PuloniaTask root)
    {
        var pending = new Stack<PuloniaTask>(); pending.Push(root); var count = 0;
        while (pending.TryPop(out var node))
        {
            if (++count > 10000) throw new InvalidOperationException("The import plan exceeds 10,000 nodes.");
            foreach (var child in node.Children) pending.Push(child);
        }
        return count;
    }

    /// <summary>Compatible with CamelCase, PascalCase and snake_case field names of old files. </summary>
    private static JToken? Get(JObject obj, string name) => obj.Properties().FirstOrDefault(p => Normalize(p.Name) == Normalize(name))?.Value;
    /// <summary>Read nullable fields from the old object, missing values ​​retain default semantics. </summary>
    private static T? Value<T>(JObject obj, string name) => Get(obj, name) is { Type: not JTokenType.Null } token ? token.ToObject<T>() : default;
    /// <summary>Field name standardization is only used for old format recognition and does not rewrite user parameter names. </summary>
    private static string Normalize(string name) => name.Replace("_", "").ToLowerInvariant();
}
