using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.ViewModel.Pages.OneDragon;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Media;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Model;

public partial class OneDragonTaskItem : ObservableObject
{
    /// <summary>
    /// One-stop built-in task names, the order is the default order when creating a new configuration. Task names not included in it are considered configuration groups
    /// </summary>
    public static readonly IReadOnlyList<string> BuiltInTaskNames =
    [
        "Get mail",
        "Craft Resin",
        "Auto Domain",
        "Auto Boss Hunt",
        "Auto Stygian Onslaught",
        "Auto Ley Line Blossom",
        "Get daily rewards",
        "Receive rewards from Dust Song Pot",
    ];

    [ObservableProperty] private string _name;

    [ObservableProperty] private string _id = Guid.NewGuid().ToString();

    [ObservableProperty] private Brush _statusColor = Brushes.Gray;

    [ObservableProperty] private bool _isEnabled = true;

    [ObservableProperty] private bool _isNextTask = false;

    [ObservableProperty] private OneDragonBaseViewModel? _viewModel;

    /// <summary>
    /// Use the running environment and token of the one-stop top-level task to execute the current project.
    /// The task is constructed inside the delegate after getting the running environment.
    /// </summary>
    public Func<GameRuntime, CancellationToken, Task>? Action { get; private set; }

    public OneDragonTaskItem(string name)
    {
        Name = name;
    }

    public OneDragonTaskItem(string name, string id) : this(name)
    {
        _id = id;
    }

    /// <summary>
    /// Whether it is a one-stop built-in task; otherwise, it is a configuration group
    /// </summary>
    public bool IsBuiltIn => BuiltInTaskNames.Contains(Name);

    /// <summary>
    /// Restore the task list according to the task order, switches and definitions in the configuration, and mark the tasks as "execute from".
    /// Compatible with old format: When TaskDefinitions is empty, the key of TaskEnabledList is the task name
    /// </summary>
    /// <param name="config">One-stop configuration</param>
    /// <returns>Task items arranged in order of execution</returns>
    public static List<OneDragonTaskItem> CreateListFromConfig(OneDragonFlowConfig config)
    {
        var items = new List<OneDragonTaskItem>();
        if (config.TaskEnabledList == null)
        {
            return items;
        }

        var isOldFormat = config.TaskDefinitions == null || config.TaskDefinitions.Count == 0;

        // Use TaskOrder to restore order; if none, fall back to the key order of TaskEnabledList
        var orderedKeys = config.TaskOrder?.Count > 0
            ? config.TaskOrder
            : config.TaskEnabledList.Keys.ToList();

        foreach (var key in orderedKeys)
        {
            if (!config.TaskEnabledList.TryGetValue(key, out var enabled))
            {
                continue;
            }

            OneDragonTaskItem taskItem;
            if (isOldFormat)
            {
                taskItem = new OneDragonTaskItem(key) { IsEnabled = enabled };
            }
            else
            {
                if (!config.TaskDefinitions!.TryGetValue(key, out var name))
                {
                    continue;
                }

                taskItem = new OneDragonTaskItem(name, key) { IsEnabled = enabled };
            }

            taskItem.IsNextTask = key == config.NextTaskId;
            items.Add(taskItem);
        }

        return items;
    }

    // public OneDragonTaskItem(Type viewModelType, Func<Task> action)
    // {
    //     ViewModel = App.GetService(viewModelType) as OneDragonBaseViewModel;
    //     if (ViewModel == null)
    //     {
    //         throw new ArgumentException("Invalid view model type", nameof(viewModelType));
    //     }
    //     Name = ViewModel.Title;
    //     Action = action;
    // }

    /// <summary>
    /// Generate execution delegation based on task name
    /// </summary>
    /// <param name="allConfig">Configuration root, passed in by the creator (one-stop page), and handed over to the task </param> constructed in the delegate
    /// <param name="config">Current one-stop configuration</param>
    public void InitAction(AllConfig allConfig, OneDragonFlowConfig config)
    {
        if (config.TaskEnabledList.ContainsKey(Id))
        {
            config.TaskEnabledList[Id] = IsEnabled;
        }
        else
        {
            config.TaskEnabledList.Add(Id, IsEnabled);
            config.TaskDefinitions[Id] = Name;
        }

        switch (Name)
        {
            case "Get mail":
                Action = async (runtime, ct) =>
                {
                    try
                    {
                        LogIfFailed(Name, await new ClaimMailRewardsTask(runtime).RunAsync(NoParam.Instance, ct));
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        TaskControl.Logger.LogError("Exception in receiving mail execution:" + e.Message);
                    }
                };
                break;
            case "Craft Resin":
                Action = async (runtime, ct) =>
                {
                    try
                    {
                        var param = new CraftCondensedResinParam
                        {
                            Country = config.CraftingBenchCountry,
                            MinResinToKeep = config.MinResinToKeep
                        };
                        LogIfFailed(Name, await new GoToCraftingBenchTask(runtime, allConfig).RunAsync(param, ct));
                    }
                    catch (Exception e)
                    {
                        TaskControl.Logger.LogError("Synthetic resin execution exception:" + e.Message);
                    }
                };
                break;
            case "Auto Domain":
                Action = async (runtime, ct) =>
                {
                    if (string.IsNullOrEmpty(allConfig.AutoFightConfig.StrategyName))
                    {
                        allConfig.AutoFightConfig.StrategyName = "Automatic selection based on team";
                    }

                    // The policy name is based on the configuration root passed in this run: when running in a child instance, it is the latest configuration read from disk at startup.
                    var taskSettingsPageViewModel = App.GetService<TaskSettingsPageViewModel>();
                    if (taskSettingsPageViewModel!.GetFightStrategy(allConfig.AutoFightConfig.StrategyName, out var path))
                    {
                        TaskControl.Logger.LogError("Automatic secret realm combat strategy {Msg}, skip", "Not configured");
                        return;
                    }

                    var (partyName, domainName, sundaySelectedValue) = config.GetDomainConfig();
                    if (string.IsNullOrEmpty(domainName))
                    {
                        TaskControl.Logger.LogError("There are {Msg}secret realms that need to be cleared in the one-stop configuration, skip it", "Not selected");
                        return;
                    }
                    else
                    {
                        TaskControl.Logger.LogInformation("Automatic secret mission: Execute");
                    }

                    var autoDomainParam = new AutoDomainParam(0, path)
                    {
                        PartyName = partyName,
                        DomainName = domainName,
                        SundaySelectedValue = sundaySelectedValue,
                        // The material target is an exclusive setting for the independent mission page. The secret realm of a dragon on that day may be different and cannot be used.
                        TargetItems = []
                    };
                    LogIfFailed(Name, await new AutoDomainTask(runtime, allConfig).RunAsync(autoDomainParam, ct));
                };
                break;
            case "Auto Boss Hunt":
                Action = async (runtime, ct) =>
                {
                    var totalRunCountLimited = config.AutoBossSpecifyRunCount && config.AutoBossTotalRunCountLimit > 0;
                    var remainingTotalRunCount = config.AutoBossTotalRunCountLimit - config.AutoBossCompletedRunCount;
                    if (totalRunCountLimited && remainingTotalRunCount <= 0)
                    {
                        TaskControl.Logger.LogInformation(
                            "Automatic boss subjugation: The cumulative number of successes has reached the upper limit {Limit}, skip",
                            config.AutoBossTotalRunCountLimit);
                        return;
                    }

                    if (string.IsNullOrEmpty(config.AutoBossStrategyName))
                    {
                        config.AutoBossStrategyName = "Automatic selection based on team";
                    }

                    var taskSettingsPageViewModel = App.GetService<TaskSettingsPageViewModel>();
                    if (taskSettingsPageViewModel!.GetFightStrategy(config.AutoBossStrategyName, out var path))
                    {
                        TaskControl.Logger.LogError("Automatic boss subjugation combat strategy {Msg}, skip", "Not configured");
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(config.AutoBossName))
                    {
                        TaskControl.Logger.LogError("There are {Msg} leaders in the dragon configuration that need to be defeated, skip it", "Not selected");
                        return;
                    }

                    AutoBossParam param = AutoBossParam.CreateWithoutDefaultConfig(path);
                    param.BossName = config.AutoBossName;
                    param.StrategyName = config.AutoBossStrategyName;
                    param.TeamName = config.AutoBossTeamName;
                    param.SpecifyRunCount = config.AutoBossSpecifyRunCount;
                    param.RunCount = totalRunCountLimited
                        ? config.AutoBossSpecifyRunCount
                            ? Math.Min(config.AutoBossRunCount, remainingTotalRunCount)
                            : remainingTotalRunCount
                        : config.AutoBossRunCount;
                    param.UseTransientResin = config.AutoBossUseTransientResin;
                    param.UseFragileResin = config.AutoBossUseFragileResin;
                    param.ReviveRetryCount = config.AutoBossReviveRetryCount;
                    param.ReturnToStatueAfterEachRound = config.AutoBossReturnToStatueAfterEachRound;
                    param.RewardRecognitionEnabled = config.AutoBossRewardRecognitionEnabled;
                    param.Timeout = config.AutoBossTimeout;
                    if (totalRunCountLimited)
                    {
                        param.RewardClaimedCallback = () => config.AutoBossCompletedRunCount++;
                    }
                    LogIfFailed(Name, await new AutoBossTask(runtime, allConfig).RunAsync(param, ct));
                };
                break;
            case "Auto Stygian Onslaught":
                Action = async (runtime, ct) =>
                {
                    if (string.IsNullOrEmpty(allConfig.AutoStygianOnslaughtConfig.StrategyName))
                    {
                        allConfig.AutoStygianOnslaughtConfig.StrategyName = "Automatic selection based on team";
                    }

                    var taskSettingsPageViewModel = App.GetService<TaskSettingsPageViewModel>();
                    if (taskSettingsPageViewModel!.GetFightStrategy(allConfig.AutoStygianOnslaughtConfig.StrategyName, out var path))
                    {
                        TaskControl.Logger.LogError("Automatic Underworld Battle Strategy {Msg}, skip", "Not configured");
                        return;
                    }

                    AutoStygianOnslaughtParam param = new AutoStygianOnslaughtParam();
                    param.SetAutoStygianOnslaughtConfig(allConfig.AutoStygianOnslaughtConfig);
                    param.CombatScriptBagPath = path;
                    LogIfFailed(Name, await new AutoStygianOnslaughtTask(runtime, allConfig).RunAsync(param, ct));
                };
                break;
            case "Get daily rewards":
                Action = async (runtime, ct) =>
                {
                    await new GoToAdventurersGuildTask(runtime, allConfig).Start(config.AdventurersGuildCountry,
                        ct, config.DailyRewardPartyName);
                    try
                    {
                        LogIfFailed("Receive travel rewards",
                            await new ClaimBattlePassRewardsTask(runtime, allConfig).RunAsync(NoParam.Instance, ct));
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        TaskControl.Logger.LogError("Exception in the execution of receiving trip rewards:" + e.Message);
                    }
                };
                break;
            case "Receive rewards from Dust Song Pot":
                Action = async (runtime, ct) =>
                {
                    try
                    {
                        var param = new SereniteaPotParam
                        {
                            TeleportType = config.SereniteaPotTpType,
                            // Make a copy to avoid sharing the same list with the one-stop configuration when the task is running
                            SecretTreasureObjects = [.. config.SecretTreasureObjects]
                        };
                        LogIfFailed(Name, await new GoToSereniteaPotTask(runtime, allConfig).RunAsync(param, ct));
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested)
                    {
                        TaskControl.Logger.LogError("Exception in the execution of receiving the Dust Song Pot reward:" + e.Message);
                    }
                };
                break;
            case "Auto Ley Line Blossom":
                Action = async (runtime, ct) =>
                {
                    if (!config.ShouldRunLeyLineToday())
                    {
                        TaskControl.Logger.LogInformation("Automatic Leyline Flower is not within the run date, skipped");
                        return;
                    }

                    // First generate parameters from the global leyline flower configuration, and then use one-stop configuration to cover the type, region and other fields of the day; do not modify the global configuration
                    var taskConfig = allConfig.AutoLeyLineOutcropConfig;
                    var (type, country) = config.GetLeyLineConfigForToday(taskConfig);
                    var param = new AutoLeyLineOutcropParam();
                    param.SetAutoLeyLineOutcropConfig(taskConfig);
                    // The material target is an exclusive setting for the independent task page. The type of leyline flower on the same day may be different and cannot be used.
                    param.TargetItems = [];
                    param.LeyLineOutcropType = type;
                    param.Country = country;
                    param.IsResinExhaustionMode = config.LeyLineResinExhaustionMode;
                    param.OpenModeCountMin = config.LeyLineOpenModeCountMin;
                    if (config.LeyLineRunCount > 0)
                    {
                        param.Count = config.LeyLineRunCount;
                    }

                    param.OneDragonMode = config.LeyLineOneDragonMode;
                    LogIfFailed(Name, await new AutoLeyLineOutcropTask(runtime, allConfig).RunAsync(param, ct));
                };
                break;
            default:
                Action = (_, _) => Task.CompletedTask;
                break;
        }
    }

    /// <summary>
    /// When a task returns a failure result, an error log is output; when a single task fails, a dragon continues to execute subsequent tasks.
    /// </summary>
    /// <param name="taskName">The task name shown in the log</param>
    /// <param name="result">Task Result</param>
    private static void LogIfFailed(string taskName, ISoloTaskResult result)
    {
        if (result.Kind == SoloTaskResultKind.Failed)
        {
            TaskControl.Logger.LogError("{Name}Failed: {Message}", taskName, result.Message);
        }
    }
}
