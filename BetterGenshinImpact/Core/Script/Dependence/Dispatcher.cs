using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Dependence.Model;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoEat;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.AutoCook;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoWood;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.ClearScript;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service;
using SoloTask = BetterGenshinImpact.Core.Script.Dependence.Model.SoloTask;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class Dispatcher
{
    private readonly ILogger<Dispatcher> _logger = App.GetLogger<Dispatcher>();

    private readonly object? _config;

    /// <summary>
    /// Cancellation token for the current script execution.
    /// </summary>
    private readonly CancellationToken _ct;

    /// <summary>
    /// The running environment used to run this script, and the independent tasks created are bound to it.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in when creating an independent task (different from the team configuration _config passed in by the script)
    /// </summary>
    private readonly AllConfig _allConfig;

    /// <summary>
    /// Screenshot saving service, only required when keyframe screenshots are enabled for automatic fishing; if not provided, the fishing task will skip saving.
    /// </summary>
    private readonly GameScreenshotService? _screenshots;

    /// <summary>
    /// Create a script task scheduling host.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="allConfig">Configure root </param>
    /// <param name="config">The team configuration (PathingPartyConfig) used by the script, can be empty</param>
    /// <param name="ct">Cancellation token for the current script execution</param>
    /// <param name="screenshots">Screenshot saving service (process level, passed in by InitHost), can be empty</param>
    public Dispatcher(GameRuntime runtime, AllConfig allConfig, object? config, CancellationToken ct,
        GameScreenshotService? screenshots = null)
    {
        _runtime = runtime;
        _allConfig = allConfig;
        _config = config;
        _ct = ct;
        _screenshots = screenshots;
    }

    public void RunTask()
    {
    }

    /// <summary>
    /// Adding a real-time task will clear all previous tasks
    /// </summary>
    /// <param name="timer">Real-time task trigger</param>
    /// <exception cref="ArgumentNullException"></exception>
    public void AddTimer(RealtimeTimer timer)
    {
        ClearAllTriggers();
        try
        {
            AddTrigger(timer);
        }
        catch (ArgumentException e)
        {
            if (e is ArgumentNullException)
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Clean up all real-time tasks (clear the enabled list during the task, do not destroy trigger instances)
    /// </summary>
    public void ClearAllTriggers()
    {
        TaskTriggerDispatcher.Instance().ClearTriggers();
    }

    /// <summary>
    /// Adding real-time tasks will not clean up previous tasks
    /// </summary>
    /// <param name="timer"></param>
    /// <exception cref="ArgumentNullException"></exception>
    /// <exception cref="ArgumentException"></exception>
    public void AddTrigger(RealtimeTimer timer)
    {
        var realtimeTimer = timer;
        if (realtimeTimer == null)
        {
            throw new ArgumentNullException(nameof(realtimeTimer), "Real-time task object cannot be empty");
        }

        if (string.IsNullOrEmpty(realtimeTimer.Name))
        {
            throw new ArgumentNullException(nameof(realtimeTimer.Name), "Real-time task name cannot be empty");
        }

        // Join the active list for the duration of the mission. The script does not need to be canceled midway, and the list will be cleared entirely at the next clearAllTriggers, project switch, or task end.
        if (TaskTriggerDispatcher.Instance().AddTrigger(realtimeTimer.Name, realtimeTimer.Config) is null)
        {
            throw new ArgumentException($"Failed to add real-time task: {realtimeTimer.Name}", nameof(realtimeTimer.Name));
        }
    }

    public async Task RunTask(SoloTask soloTask, CancellationTokenSource customCts)
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        await RunTask(soloTask, customCts.Token);
    }


    /// <summary>
    /// Run independent tasks
    /// </summary>
    /// <param name="soloTask">
    /// Supported task names:
    /// - AutoGeniusInvokation: Start the automatic Seven Saints summoning task
    /// - AutoWood: Start automatic logging task
    /// - AutoFight: Start automatic combat missions
    /// - AutoDomain: Start automatic secret missions
    /// </param>
    /// <param name="customCt"> Custom cancellation token to allow cancellation of tasks from JS control </param>
    /// <exception cref="ArgumentNullException"></exception>
    /// <exception cref="ArgumentException"></exception>
    public async Task<object?> RunTask(SoloTask soloTask, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (soloTask == null)
        {
            throw new ArgumentNullException(nameof(soloTask), "Independent task objects cannot be empty");
        }

        var taskSettingsPageViewModel = App.GetService<TaskSettingsPageViewModel>();
        if (taskSettingsPageViewModel == null)
        {
            throw new ArgumentNullException(nameof(taskSettingsPageViewModel), "Internal view model object is empty");
        }


        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        var cancellationToken = linkedCts?.Token ?? _ct;

        // Execute task based on name
        switch (soloTask.Name)
        {
            case "AutoGeniusInvokation":
                string content;
                // Check if there is custom policy content  
                if (soloTask.Config != null)
                {
                    var jsObject = (ScriptObject)soloTask.Config;
                    content = ScriptObjectConverter.GetValue(jsObject, "strategy", "");
                    if (string.IsNullOrEmpty(content))
                    {
                        // Fall back to original logic  
                        if (taskSettingsPageViewModel.GetTcgStrategy(out content))
                        {
                            return null;
                        }
                    }
                }
                else
                {
                    // Fall back to original logic  
                    if (taskSettingsPageViewModel.GetTcgStrategy(out content))
                    {
                        return null;
                    }
                }

                LogIfFailed(await new AutoGeniusInvokationTask(_runtime, _allConfig)
                    .RunAsync(new GeniusInvokationTaskParam(content), cancellationToken));
                return null;

            case "AutoWood":
                LogIfFailed(await new AutoWoodTask(_runtime, _allConfig).RunAsync(new WoodTaskParam(
                    taskSettingsPageViewModel.AutoWoodRoundNum, taskSettingsPageViewModel.AutoWoodDailyMaxCount), cancellationToken));
                return null;

            case "AutoFight":
                await new AutoFightHandler(_runtime, _allConfig).RunAsyncByScript(cancellationToken, null, _config);
                return null;

            case "AutoDomain":
                if (taskSettingsPageViewModel.GetFightStrategy(out var path))
                {
                    return null;
                }

                return ToRewardDictionary(await new AutoDomainTask(_runtime, _allConfig)
                    .RunAsync(new AutoDomainParam(0, path), cancellationToken));

            case "AutoBoss":
                var autoBossConfig = _allConfig.AutoBossConfig;
                if (taskSettingsPageViewModel.GetFightStrategy(autoBossConfig.StrategyName, out var autoBossPath))
                {
                    return null;
                }

                return ToRewardDictionary(await new AutoBossTask(_runtime, _allConfig)
                    .RunAsync(new AutoBossParam(autoBossPath), cancellationToken));

            case "AutoFishing":
                LogIfFailed(await new AutoFishingTask(_runtime, _allConfig, _screenshots)
                    .RunAsync(AutoFishingTaskParam.BuildFromSoloTaskConfig(soloTask.Config), cancellationToken));
                return null;
            case "AutoCook":
                LogIfFailed(await new AutoCookTask(_runtime, _allConfig).RunAsync(NoParam.Instance, cancellationToken));
                return null;
            case "AutoEat":
                {
                    string? foodName = soloTask.Config == null ? null : ScriptObjectConverter.GetValue((ScriptObject)soloTask.Config, "foodName", (string?)null);
                    FoodEffectType? foodEffectType = soloTask.Config == null ? null : (FoodEffectType?)ScriptObjectConverter.GetValue((ScriptObject)soloTask.Config, "foodEffectType", (int?)null);

                    if (foodName != null && foodEffectType != null)
                    {
                        throw new NotSupportedException("foodName and foodEffectType cannot be specified at the same time");
                    }

                    if (foodName == null)
                    {
                        if (foodEffectType != null)
                        {
                            PathingPartyConfig? pathingPartyConfig = _config as PathingPartyConfig;
                            if (pathingPartyConfig == null)
                            {
                                throw new NotSupportedException("The foodEffectType parameter requires scheduler configuration, please use it under the scheduler");
                            }
                            else
                            {
                                switch (foodEffectType)
                                {
                                    case FoodEffectType.ATKBoostingDish:
                                        foodName = pathingPartyConfig.AutoEatConfig.DefaultAtkBoostingDishName;
                                        if (foodName == null)
                                        {
                                            _logger.LogInformation("Lack of {Text} configuration, skip eating Buff", "Default attack type cuisine");
                                            return null;
                                        }
                                        break;
                                    case FoodEffectType.AdventurersDish:
                                        foodName = pathingPartyConfig.AutoEatConfig.DefaultAdventurersDishName;
                                        if (foodName == null)
                                        {
                                            _logger.LogInformation("Lack of {Text} configuration, skip eating Buff", "Default adventure cuisine");
                                            return null;
                                        }
                                        break;
                                    case FoodEffectType.DEFBoostingDish:
                                        foodName = pathingPartyConfig.AutoEatConfig.DefaultDefBoostingDishName;
                                        if (foodName == null)
                                        {
                                            _logger.LogInformation("Lack of {Text} configuration, skip eating Buff", "Default defensive cuisine");
                                            return null;
                                        }
                                        break;
                                    default:
                                        throw new NotSupportedException("JS script input parameter error: wrong foodEffectType");
                                }
                            }
                        }
                    }

                    var autoEatConfig = _allConfig.AutoEatConfig;
                    var eatResult = await new AutoEatTask(_runtime, _allConfig).RunAsync(new AutoEatParam()
                    {
                        CheckInterval = autoEatConfig.CheckInterval,
                        EatInterval = autoEatConfig.EatInterval,
                        ShowNotification = autoEatConfig.ShowNotification,
                        FoodName = foodName
                    }, cancellationToken);
                    LogIfFailed(eatResult);
                    return eatResult.Data?.Count;
                }
            case "CountInventoryItem":
                {
                    if (soloTask.Config == null)
                    {
                        throw new NullReferenceException($"{nameof(soloTask.Config)}is empty");
                    }
                    GridScreenName? gridScreenName = ScriptObjectConverter.GetValue((ScriptObject)soloTask.Config, "gridScreenName", (GridScreenName?)null);
                    bool stopByItemSort = ScriptObjectConverter.GetValue((ScriptObject)soloTask.Config, "stopByItemSort", false);
                    IEnumerable<string>? itemNames = ScriptObjectConverter.GetValue<string>((ScriptObject)soloTask.Config, "itemNames");
                    CountInventoryItemParam param = new()
                    {
                        GridScreenName = gridScreenName,
                        StopByItemSort = stopByItemSort,
                        ItemNames = itemNames?.ToList() ?? []
                    };

                    var result = await new CountInventoryItem(_runtime).RunAsync(param, cancellationToken);
                    return ToScriptObject(result.Data?.Counts);
                }
            default:
                throw new ArgumentException($"Unknown task name: {soloTask.Name}", nameof(soloTask.Name));
        }
    }

    public CancellationTokenSource GetLinkedCancellationTokenSource()
    {
        // Returns a new token source that can be actively canceled by JS and is subject to host stop control.
        return CancellationTokenSource.CreateLinkedTokenSource(_ct);
    }


    public CancellationToken GetLinkedCancellationToken()
    {
        return _ct;
    }

    /// <summary>
    /// Associate the script custom token with the host token; no additional CTS is created when no custom token is provided.
    /// </summary>
    private CancellationTokenSource? CreateLinkedCancellationTokenSource(CancellationToken? customCt)
    {
        return customCt.HasValue
            ? CancellationTokenSource.CreateLinkedTokenSource(_ct, customCt.Value)
            : null;
    }
    
    /// <summary>  
    /// Run automatic secret missions
    /// </summary>  
    /// <param name="param">Secret Mission Parameters</param>  
    /// <param name="customCt">Custom cancellation token</param>  
    /// <returns></returns>  
    public async Task<Dictionary<string, int>> RunAutoDomainTask(AutoDomainParam param, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)  
        {  
            throw new ArgumentNullException(nameof(param), "Secret mission parameters cannot be empty");  
        }  
  
        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        return ToRewardDictionary(await new AutoDomainTask(_runtime, _allConfig).RunAsync(param, cancellationToken));
    }  

    /// <summary>
    /// Run automatic boss quests
    /// </summary>
    /// <param name="param">Automatic boss defeat mission parameters</param>
    /// <param name="customCt">Custom cancellation token</param>
    /// <returns></returns>
    public async Task<Dictionary<string, int>> RunAutoBossTask(AutoBossParam param, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)
        {
            throw new ArgumentNullException(nameof(param), "The parameters of the automatic boss subjugation mission cannot be empty.");
        }

        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        return ToRewardDictionary(await new AutoBossTask(_runtime, _allConfig).RunAsync(param, cancellationToken));
    }

    /// <summary>  
    /// Run automated combat missions
    /// </summary>  
    /// <param name="param">Combat mission parameters</param>  
    /// <param name="customCt">Custom cancellation token</param>  
    /// <returns></returns>  
    public async Task RunAutoFightTask(AutoFightParam param, CancellationToken? customCt = null)  
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)  
        {  
            throw new ArgumentNullException(nameof(param), "Combat mission parameters cannot be empty");  
        }  
  
        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        var result = await new AutoFightEntryTask(_runtime, _allConfig).RunAsync(param, cancellationToken);
        if (result.ReasonCode == SoloTaskReasons.StrategyNotFound)
            throw new System.IO.FileNotFoundException(result.Message, param.CombatStrategyPath);
        LogIfFailed(result);
    }
    
    /// <summary>
    /// Run a simple combat strategy script.
    /// Use the strategy language to directly control the character to perform actions (such as e, q, attack, etc.), which is suitable for quick operations.
    /// </summary>
    /// <param name="script">Policy string, supports comma/newline/semicolon separated commands, optional role name prefix </param>
    /// <param name="avatarName">Specify the role name of the operation (optional, if not specified, the current role will be operated) </param>
    /// <param name="customCt">Custom cancellation token</param>
    public async Task RunCombatScript(string script, string? avatarName = null, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (string.IsNullOrWhiteSpace(script))
        {
            throw new ArgumentException("Policy string cannot be empty", nameof(script));
        }

        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;

        // 1. Parse the policy string (ParseContext has processed full-width symbols, comments, semicolon/comma separation)
        var combatScript = CombatScriptParser.ParseContext(script, validate: false, defaultAvatarName: avatarName);
        if (combatScript.CombatCommands.Count == 0) return;

        _logger.LogInformation("Execute {Text}", "Simple strategy script");

        await CombatScriptExecutor.ExecuteAsync(_runtime, combatScript, cancellationToken, _logger);
    }
    
    /// <summary>  
    /// Run the automated Leyline Flower task
    /// </summary>  
    /// <param name="param">Automatic Leyline Flower mission parameters</param>  
    /// <param name="customCt">Custom cancellation token</param>  
    /// <returns></returns>  
    public async Task RunAutoLeyLineOutcropTask(AutoLeyLineOutcropParam param, CancellationToken? customCt = null)  
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)  
        {  
            throw new ArgumentNullException(nameof(param), "Automatic Leyline Flower task parameters cannot be empty");  
        }  
  
        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        LogIfFailed(await new AutoLeyLineOutcropTask(_runtime, _allConfig).RunAsync(param, cancellationToken));
    }


    /// <summary>  
    /// Run automated Rift missions
    /// </summary>  
    /// <param name="param">Automatic Netherland Danger Mission Parameters</param>  
    /// <param name="customCt">Custom cancellation token</param>  
    /// <returns></returns>  
    public async Task RunAutoStygianOnslaughtTask(AutoStygianOnslaughtParam param, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)
        {
            throw new ArgumentNullException(nameof(param), "The parameters of the automatic Rift mission cannot be empty.");
        }

        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        LogIfFailed(await new AutoStygianOnslaughtTask(_runtime, _allConfig).RunAsync(param, cancellationToken));
    }
    
    /// <summary>
    /// Run the backpack item counting task.
    /// </summary>
    /// <param name="param">Backpack item count parameter. </param>
    /// <param name="customCt">Custom cancellation token. </param>
    /// <returns> Returns the name to the number of script objects. </returns>
    public async Task<object?> RunCountInventoryItemTask(CountInventoryItemParam param, CancellationToken? customCt = null)
    {
        using var scriptOperation = ScriptHostOperations.Enter();
        if (param == null)
        {
            throw new ArgumentNullException(nameof(param), "The backpack item count parameter cannot be empty");
        }

        using var linkedCts = CreateLinkedCancellationTokenSource(customCt);
        CancellationToken cancellationToken = linkedCts?.Token ?? _ct;
        var result = await new CountInventoryItem(_runtime).RunAsync(param, cancellationToken);
        return ToScriptObject(result.Data?.Counts);
    }

    /// <summary>
    /// The reason is recorded when the task returns a failed result. The JS interface maintains the original return shape and does not throw exceptions due to failure results.
    /// </summary>
    /// <param name="result">Task result. </param>
    private void LogIfFailed(ISoloTaskResult result)
    {
        if (result.Kind == SoloTaskResultKind.Failed)
        {
            _logger.LogError("Independent mission failed: {Message} ({Reason})", result.Message, result.ReasonCode);
        }
    }

    /// <summary>
    /// Convert the reward results into a dictionary of names originally used by JS; if there is no data, an empty dictionary is returned.
    /// </summary>
    /// <param name="result">The result of a secret realm or boss mission. </param>
    /// <returns>Dictionary of names to quantities. </returns>
    private Dictionary<string, int> ToRewardDictionary(SoloTaskResult<ResinClaimData> result)
    {
        LogIfFailed(result);
        return result.Data?.Rewards.ToDictionary() ?? [];
    }

    /// <summary>
    /// Convert a dictionary of names to quantities into a JS object with directly accessible properties.
    /// </summary>
    /// <param name="counts">Dictionary from name to quantity, can be empty. </param>
    /// <returns>Script object in the form of ExpandoObject. </returns>
    private static IDictionary<string, object> ToScriptObject(Dictionary<string, int>? counts)
    {
        dynamic expando = new ExpandoObject();
        var expandoDict = (IDictionary<string, object>)expando;
        foreach (var kvp in counts ?? [])
        {
            expandoDict[kvp.Key] = kvp.Value;
        }

        return expandoDict;
    }
}
