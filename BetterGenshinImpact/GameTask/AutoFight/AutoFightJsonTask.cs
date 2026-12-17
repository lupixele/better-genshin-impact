using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.Common.Job;
using OpenCvSharp;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>
/// Automated combat (JSON policy implementation). Does not appear directly in the task menu, but is selected by <see cref="AutoFightEntryTask"/> or other tasks according to the strategy type.
/// </summary>
public class AutoFightJsonTask : ISoloTask<AutoFightParam, NoData>
{
    /// <summary>
    /// Reason code: The current team has no executable JSON strategy action and the battle has not been executed.
    /// </summary>
    public const string NoUsableActionReason = "no_usable_action";

    /// <summary>
    /// The combat parameters for this run are assigned at the beginning of RunAsync
    /// </summary>
    private AutoFightParam _taskParam = null!;

    /// <summary>
    /// The JSON battle strategy obtained by parsing the strategy path in the parameter is assigned at the beginning of RunAsync
    /// </summary>
    private JsonCombatStrategy _strategy = null!;
    private CancellationToken _ct;

    private DateTime _lastFightFlagTime = DateTime.Now;
    private int _skipCheckCounter;

    /// <summary>
    /// The operating environment of this battle
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    private readonly ReturnMainUiTask _returnMainUiTask;

    /// <summary>
    /// A snapshot of the material scaling taken during construction, which remains unchanged during the life cycle of the running environment.
    /// </summary>
    private readonly double _assetScale;

    /// <summary>
    /// The DPI snapshot taken during construction remains unchanged during the life cycle of the running environment.
    /// </summary>
    private readonly double _dpi;

    private static readonly object PickLock = new object();

    /// <summary>
    /// A collection of character names in the current team (used to filter action nodes)
    /// </summary>
    private HashSet<string> _teamCharacterNames = new(StringComparer.OrdinalIgnoreCase);

    // Log anti-swipe: the same action name can output the log at most once in 1 second
    private string _lastLoggedActionName = "";
    private DateTime _lastLogTime = DateTime.MinValue;

    /// <summary>
    /// The role name of the current operation (private state, does not pollute the global CurrentAvatarName)
    /// </summary>
    private string _currentAvatarName = "";

    /// <summary>
    /// Expanded priority action items
    /// Each JsonAction expands into 1+N items (1 main condition + N morePriorities)
    /// </summary>
    private class PrioritizedAction
    {
        public JsonAction Action { get; set; }
        public string Expression { get; set; }
        public int Priority { get; set; }
    }

    // battle point
    public static WaypointForTrack? FightWaypoint { get; set; } = null;

    /// <summary>
    /// The battle end detection configuration obtained by converting the parameters of this battle is assigned at the beginning of RunAsync
    /// </summary>
    private AutoFightTask.TaskFightFinishDetectConfig _finishDetectConfig = null!;

    /// <summary>
    /// Create automated combat missions (JSON policy)
    /// </summary>
    /// <param name="runtime">The operating environment where this battle is located</param>
    /// <param name="config">Configure root </param>
    public AutoFightJsonTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
        _assetScale = runtime.SystemInfo.AssetScale;
        _dpi = runtime.SystemInfo.DpiScale;
    }

    /// <summary>
    /// Depends on the initialization of the parameters of this battle: saving parameters, reading and parsing JSON strategy files, converting the battle end detection configuration
    /// </summary>
    /// <param name="param">This battle parameter</param>
    private void Initialize(AutoFightParam param)
    {
        _taskParam = param;
        _strategy = JsonCombatStrategyParser.ParseFile(_taskParam.CombatStrategyPath);

        _finishDetectConfig = new AutoFightTask.TaskFightFinishDetectConfig(_taskParam);
    }

    /// <summary>
    /// Run automatic combat (JSON strategy mode): loop evaluation and execution of actions according to priority until the end of the battle or timeout is detected, and then perform post-battle pickup according to parameters.
    /// There is no way to confirm whether the battle is truly cleared. Unverified is returned when it ends normally; Skipped is returned when the current team has no executable actions; OperationCanceledException is thrown when cancelled.
    /// </summary>
    /// <param name="param">This battle parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoFightParam param, CancellationToken ct)
    {
        // Initialization of dependent parameters must be completed before reading _taskParam
        Initialize(param);

        _ct = ct;
        AvatarRecognition.SetCurrentAutoFightParam(_taskParam);
        AvatarRecognition.ClearLegendaryBarTracker();
        CancellationTokenSource? cts2 = null;
        CancellationTokenRegistration cts2Registration = default;
        ExperienceDetector? expDetector = null;

        async Task StopExperienceDetectorAsync()
        {
            var detector = expDetector;
            if (detector == null) return;

            expDetector = null;
            try
            {
                await detector.StopAsync();
            }
            finally
            {
                detector.Dispose();
            }
        }

        try
        {
            LogScreenResolution();
            var combatScenes = CombatScenes.GetCombatScenesWithRetry(_runtime, _config);
    
            // Collect current team character names
            foreach (var avatar in combatScenes.GetAvatars())
            {
                _teamCharacterNames.Add(avatar.Name);
            }
            Logger.LogInformation("JSON Strategy: Current team role: {Names}", string.Join(", ", _teamCharacterNames));
    
            // Filter available actions: Character is empty (universal) or in the current team
            var filteredActions = _strategy.Actions
                .Where(a => string.IsNullOrEmpty(a.Character) || _teamCharacterNames.Contains(a.Character))
                .ToList();
    
            // Expand into priority entries: each action produces 1 main entry + N morePriorities entries
            var validActions = new List<PrioritizedAction>();
            foreach (var action in filteredActions)
            {
                validActions.Add(new PrioritizedAction
                {
                    Action = action,
                    Expression = action.Condition.Expression,
                    Priority = action.Index
                });
    
                foreach (var morePriority in action.MorePriorities)
                {
                    validActions.Add(new PrioritizedAction
                    {
                        Action = action,
                        Expression = morePriority.Expression,
                        Priority = morePriority.Priority
                    });
                }
            }
    
            // Sort by priority (LINQ OrderBy is stable sorting): items with the same priority maintain the order of appearance in the policy,
            // That is, the order of action declaration (the main condition entry of each action comes first, morePriorities follows, and the order of addition is the order of appearance)
            validActions = validActions
                .OrderBy(p => p.Priority)
                .ToList();
    
            Logger.LogInformation("JSON policy: {Total} actions in total, expanded into {Expanded} priority entries",
                _strategy.Actions.Count, validActions.Count);
    
            if (validActions.Count == 0)
            {
                Logger.LogWarning("JSON Strategy: No action nodes available, skip combat");
                // The current team does not match the strategy and the battle is not executed.
                return SoloTaskResult.Skipped(NoUsableActionReason, "JSON Strategy: No action nodes available, skip combat");
            }
    
            // New cancellation token
            cts2 = new CancellationTokenSource();
            cts2Registration = ct.Register(cts2.Cancel);
    
            combatScenes.BeforeTask(cts2.Token);
            // Set the initial current character name (for generic action fallback without Character field)
            _currentAvatarName = combatScenes.GetAvatars().FirstOrDefault()?.Name ?? _currentAvatarName;
            TimeSpan fightTimeout = TimeSpan.FromSeconds(_taskParam.Timeout);
            Stopwatch timeoutStopwatch = Stopwatch.StartNew();
    
            AutoFightSeek.RotationCount = 0;
            AutoFightTask.FightStatusFlag = true;
    
            var fightEndFlag = false;
            var timeOutFlag = false;
            string lastFightName = "";
    
            // Initialize the conditional evaluator (pass in the policy action name, and provide the conditional lexicon to combine hyphens by name)
            var evaluator = new ConditionEvaluator(combatScenes, () => _runtime.CaptureToRectArea(),
                _strategy.Actions.Where(a => !string.IsNullOrEmpty(a.Name)).Select(a => a.Name));
    
            // Experience based post-battle pickup detection
            if (_taskParam.KazuhaPickupEnabled && _taskParam.ExpBasedPickupEnabled)
            {
                using var gameCaptureRegion = _runtime.CaptureToRectArea();
                var expRos = AutoFightAssets.Get(gameCaptureRegion).ExperienceRecognitionObjects;
                expDetector = new ExperienceDetector(_runtime, expRos, cts2.Token);
                expDetector.Start();
            }

            // Pre-battle actions
            await RunPreActions(combatScenes, evaluator);
    
            // combat operations
            var fightTask = Task.Run(async () =>
            {
                try
                {
                    JsonAction? lastExecutedAction = null;
                    // The latest check time is reset when the battle starts, so that the check judgment interval at the end of the battle can be triggered more quickly.
                    AutoFightTask.LastFightFinishCheckTime = DateTime.Now;
                    // Record the start time of the war for use by "blocking the end of battle check for a period of time after the start of the war"
                    AutoFightTask.FightStartTime = DateTime.Now;
                    // Each new battle resets the continuous skip count for "Skip end of battle check when enemy is visible"
                    AutoFightTask.ResetSkipCheckCounter();
                    TimeSpan checkFightFinishTime = TimeSpan.FromSeconds(_finishDetectConfig.CheckTime); //Check the timeout for the end of the battle

                    // Trigger the end-of-combat check faster (refer to txt logic): trigger a check when the time/name conditions are met, regardless of whether a substitution occurs;
                    // When no substitution occurs, there is no cutting action to provide back-swing waiting, so forward-swing waiting still needs to be applied.
                    // Returns whether the end of the battle is detected
                    async Task<bool> FastCheckFightFinishAsync(string prevName, string actionName, bool afterSwitch = false)
                    {
                        if (_taskParam is not { FightFinishDetectEnabled: true } || !_finishDetectConfig.FastCheckEnabled)
                            return false;

                        // The actual character after this action is executed (if there is no Character, the current character will be used)
                        var checkAvatarName = string.IsNullOrEmpty(actionName) ? _currentAvatarName : actionName;

                        if ((_finishDetectConfig.CheckTime > 0 &&
                             (DateTime.Now - AutoFightTask.LastFightFinishCheckTime) > checkFightFinishTime)
                            || _finishDetectConfig.CheckNames.Contains(prevName))
                        {
                            // LastFightFinishCheckTime is updated internally by CheckFightFinish (check instructions in actions are also updated)
                            // Check after cutting: the cutting action already includes the wait for the previous action to shake, the pre-delay is shortened to 50ms, and only the DetectDelayTime after the detection interface is opened is retained;
                            // If no substitution occurs in this action, there is no cutting action to provide back-rocking waiting, and forward-rocking waiting still needs to be applied.
                            int delayTime = _finishDetectConfig.DelayTime;
                            if (afterSwitch && checkAvatarName != prevName)
                            {
                                delayTime = 50;
                            }
                            else if (_finishDetectConfig.DelayTimes.TryGetValue(prevName, out var characterDelayTime))
                            {
                                delayTime = characterDelayTime;
                            }

                            var endFlag = await AutoFightTask.CheckFightFinish(_runtime, _finishDetectConfig, _ct,
                                delayTime, _finishDetectConfig.DetectDelayTime);
                            if (endFlag)
                            {
                                Logger.LogInformation("{Name} End of battle detected", actionName);
                                return true;
                            }
                        }
                        return false;
                    }

                    while (!cts2.Token.IsCancellationRequested)
                    {
                        if (timeoutStopwatch.Elapsed > fightTimeout)
                        {
                            Logger.LogInformation("The battle ends after timeout");
                            fightEndFlag = true;
                            timeOutFlag = true;
                            break;
                        }
    
                        // At the beginning of each cycle: screenshot once for reuse for all condition evaluations
                        using var capture = _runtime.CaptureToRectArea();
                        evaluator.SetCachedCapture(capture);

                        var anyExecuted = false;

                        // Record the role at the beginning of this cycle, used to detect whether substitutions have occurred
                        var prevAvatarName = _currentAvatarName;

                        foreach (var prioritizedAction in validActions)
                            {
                                if (cts2.Token.IsCancellationRequested) break;
    
                                var action = prioritizedAction.Action;
    
                                // Evaluation condition expression: The current action sequence number (used for since/last-exec/count refers to this action by default) is passed as the real Index,
                                // The Priority used for sorting cannot be passed (the Priority of the MorePriority entry is different from the action Index, which will cause the default query to not find the record)
                                var conditionMet = evaluator.Evaluate(
                                    prioritizedAction.Expression,
                                    action.Index,
                                    action.Character,
                                    action.Name);
    
                                if (!conditionMet)
                                {
                                    continue;
                                }

                                // Trigger the end-of-combat check faster (default is triggered before killing people; when "Execute end-of-combat check after killing people" is turned on, it will be triggered after killing people)
                                var fightEndDetected = false;

                                // Check before cutting (default timing)
                                if (!_finishDetectConfig.CheckAfterSwitchAvatar)
                                {
                                    fightEndDetected = await FastCheckFightFinishAsync(prevAvatarName, action.Character);
                                }

                                // Specify the character's actions: Make sure to switch to that character before executing (skip killing when the battle is over)
                                if (!fightEndDetected && !string.IsNullOrEmpty(action.Character))
                                {
                                    var avatar = combatScenes.SelectAvatar(action.Character);
                                    if (avatar == null) continue;

                                    avatar.Switch();
                                    _currentAvatarName = action.Character;
                                }

                                // After cutting people, perform the end-of-combat check: reuse the time it took to wait for the last action after cutting people, and there is no need to wait any longer for the check.
                                if (_finishDetectConfig.CheckAfterSwitchAvatar)
                                {
                                    fightEndDetected = await FastCheckFightFinishAsync(prevAvatarName, action.Character, afterSwitch: true);
                                }

                                if (fightEndDetected)
                                {
                                    _fightEndFlag = true;
                                    // When the battle ends, the current action will be skipped (neither cutting nor executing will be performed)
                                    break;
                                }
    
                                // perform action
                                await ExecuteAction(combatScenes, action);
    
                                // Make sure the E skill is released successfully
                                if (action.EnsureCast)
                                {
                                    var characterName = string.IsNullOrEmpty(action.Character)
                                        ? _currentAvatarName
                                        : action.Character;
                                    var avatar = combatScenes.SelectAvatar(characterName);
                                    if (avatar != null)
                                    {
                                        var imageAfterAction = _runtime.CaptureToRectArea();
                                        try
                                        {
                                            var retry = 5;
                                            while (!(await AutoFightSkill.AvatarSkillAsync(_runtime, Logger, avatar, false, 1, _ct, imageAfterAction)) && retry > 0)
                                            {
                                                Logger.LogWarning("{Name} No skill cooldown detected, re-execute", action.Name);
                                                // Prevent flying or wall climbing in Nata
                                                InputHub.ReleaseAll();
                                                InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                                                InputHub.Foreground.SimulateAction(GIActions.Drop);
                                                await _runtime.Delay(200, _ct);
                                                // Re-execute the entire action
                                                await ExecuteAction(combatScenes, action);
                                                var previousImage = imageAfterAction;
                                                imageAfterAction = _runtime.CaptureToRectArea();
                                                previousImage.Dispose();
                                                await Task.Delay(30, _ct);
                                                retry--;
                                            }
                                        }
                                        finally
                                        {
                                            imageAfterAction.Dispose();
                                        }
                                    }
                                }
    
                                evaluator.UpdateLastExecTime(action.Index, action.Name);
                                lastExecutedAction = action;
                                anyExecuted = true;
                                lastFightName = action.Character ?? "";
    
                                if (_fightEndFlag) break;

                                // Re-judge after executing the first action that satisfies the condition
                                break;
                            }
    
                        if (fightEndFlag || _fightEndFlag) break;
    
                        if (!anyExecuted)
                        {
                            await _runtime.Delay(200, _ct);
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.WriteLine(e.Message);
                    Debug.WriteLine(e.StackTrace);
                    throw;
                }
                finally
                {
                    InputHub.ReleaseAll();
                    AutoFightTask.FightStatusFlag = false;
                }
            }, cts2.Token);
    
            // Mark the battle in progress before starting the continuous enemy tracking loop to prevent the enemy tracking loop from exiting immediately because FightStatusFlag is still false
            AutoFightTask.FightStatusFlag = true;
    
            // Start a continuous enemy-searching loop (runs asynchronously in the background, concurrently with combat tasks)
            // Use an independent CancellationTokenSource to independently cancel the enemy detection loop after the battle, without affecting other components associated with cts2 (such as expDetector)
            using var targetingCts = CancellationTokenSource.CreateLinkedTokenSource(cts2.Token);
            Task? targetingTask = null;
            if (_taskParam.EnableCombatTargeting)
            {
                targetingTask = Task.Run(async () =>
                {
                    try
                    {
                        await AvatarRecognition.ContinuousTargetingLoopAsync(_runtime, targetingCts.Token, () => !AutoFightTask.FightStatusFlag);
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception e)
                    {
                        Logger.LogError(e, "Continuous enemy tracking loop abnormality");
                    }
                }, targetingCts.Token);
            }
    
            try
            {
                await fightTask;
            }
            finally
            {
                // After the battle ends (regardless of normal/abnormal), stop and wait for the enemy tracking loop to complete cleaning (ReleaseAllKey/MiddleButtonClick),
                // Prevent it from finally releasing the button during the process of picking up/cutting people, interfering with operations such as Wanyo E sucking monsters.
                if (targetingTask != null)
                {
                    await targetingCts.CancelAsync();
                    try { await targetingTask; } catch (OperationCanceledException) { }
                }
                AutoFightTask.FightStatusFlag = false;
            }
    
            try
            {
                // Picking judgment based on empirical value detection results
                if (_taskParam.KazuhaPickupEnabled && _taskParam.ExpBasedPickupEnabled && expDetector != null)
                {
                    if (!expDetector.HasDetectedExperience)
                    {
                        Logger.LogInformation("Judgment based on experience value: waiting for experience value detection results");
                        var waitMs = 1100;
                        while (!expDetector.HasDetectedExperience && waitMs > 0)
                        {
                            await _runtime.Delay(100, _ct);
                            waitMs -= 100;
                        }
                    }
    
                    var shouldPickup = expDetector.HasDetectedExperience;
                    Logger.LogInformation("Judgment based on experience value: {Result} Pick up after battle", shouldPickup ? "implement" : "Not executed");
    
                    if (!shouldPickup)
                    {
                        if (_taskParam is { PickDropsAfterFightEnabled: true })
                        {
                            await new ScanPickTask(_runtime, _config).Start(_ct, _taskParam.PickDropsAfterFightSeconds);
                        }
                        return SoloTaskResult.Unverified("The battle is over. No experience points are detected. Skip the Wanye pick-up.");
                    }
                }
            }
            finally
            {
                await StopExperienceDetectorAsync();
            }
    
            // Post-battle pickup (completely based on AutoFightTask)
            // The post-war pickup reuses common logic and retains the behavior of ending directly when the JSON reading team fails.
            await new FightPickupHelper(_runtime, _config, _taskParam)
                .RunAsync(combatScenes, timeOutFlag, lastFightName, _ct, stopOnPartyReadFailure: true);

            // The battle and post-war pickup process is completed normally; there is no way to confirm whether the site has been cleared.
            return SoloTaskResult.Unverified("The battle is over");
        }
        finally
        {
            // The battle may exit due to resurrection/recovery exception before creating the fightTask, and the battle status will be cleared uniformly.
            AutoFightTask.FightStatusFlag = false;
            AvatarRecognition.ClearCurrentAutoFightParam();
            try
            {
                await StopExperienceDetectorAsync();
            }
            catch (Exception e)
            {
                Logger.LogWarning(e, "Exception while stopping JSON combat experience detection");
            }
            try
            {
                cts2?.Cancel();
            }
            catch (Exception e)
            {
                Logger.LogWarning(e, "Exception while canceling JSON battle token");
            }
            finally
            {
                cts2Registration.Dispose();
                cts2?.Dispose();
            }
        }
    }

    private bool _fightEndFlag;

    /// <summary>Execute a single JSON action node </summary>
    private async Task ExecuteAction(CombatScenes combatScenes, JsonAction action)
    {
        try
        {
            var character = string.IsNullOrEmpty(action.Character)
                ? _currentAvatarName
                : action.Character;

            var commands = CombatScriptParser.ParseLinePart(action.Action, character);

            // Output log before execution
            LogActionOnce(action.Name);

            CombatCommand? lastSubCmd = null;
            foreach (var cmd in commands)
            {
                if (_ct.IsCancellationRequested) break;

                cmd.Execute(combatScenes, lastSubCmd);
                lastSubCmd = cmd;

                if (_fightEndFlag) break;

                // End-of-combat detection is only triggered by the check command
                if (cmd.Method == Method.Check && _taskParam.FightFinishDetectEnabled)
                {
                    _fightEndFlag = await AutoFightTask.CheckFightFinish(_runtime, _finishDetectConfig, _ct,
                        _finishDetectConfig.DelayTime, _finishDetectConfig.DetectDelayTime);
                    if (_fightEndFlag)
                    {
                        Logger.LogInformation("{Name} End of battle detected", action.Name);
                        break;
                    }
                }
            }

            // Update the current character name for subsequent actions without a specified character.
            _currentAvatarName = character;
        }
        catch (RetryException)
        {
            // The revive/resume signal must be passed to the PathExecutor in order to rerun the current path segment.
            throw;
        }
        catch (Exception e)
        {
            Logger.LogError("Auto-battle: {Name} Execution failure: {Msg}", action.Name, e.Message);
        }
        finally
        {
            InputHub.ReleaseAll();
        }
    }

    /// <summary>Log anti-brushing: The same action name can output log </summary> at most once in 1 second
    private void LogActionOnce(string actionName)
    {
        if (actionName == _lastLoggedActionName && (DateTime.Now - _lastLogTime).TotalSeconds < 1)
        {
            return;
        }
        _lastLoggedActionName = actionName;
        _lastLogTime = DateTime.Now;
        Logger.LogInformation("Auto-battle: {Name}", actionName);
    }

    /// <summary>Perform pre-combat actions</summary>
    private async Task RunPreActions(CombatScenes combatScenes, ConditionEvaluator evaluator)
    {
        if (_strategy.Info.PreActions == null || _strategy.Info.PreActions.Count == 0)
            return;

        Logger.LogInformation("JSON Strategy: Perform pre-combat actions");
        using var capture = _runtime.CaptureToRectArea();
        evaluator.SetCachedCapture(capture);

        foreach (var preAction in _strategy.Info.PreActions)
        {
            if (_ct.IsCancellationRequested) break;

            var firstSpaceIndex = preAction.IndexOf(' ');
            var character = _currentAvatarName;
            var commands = preAction;
            if (firstSpaceIndex > 0)
            {
                character = preAction[..firstSpaceIndex];
                commands = preAction[(firstSpaceIndex + 1)..];
            }

            var cmdList = CombatScriptParser.ParseLineCommands(commands, character);
            var combatScript = new CombatScript([character], cmdList);

            try
            {
                await CombatScriptExecutor.ExecuteAsync(_runtime, combatScript, _ct, Logger, combatScenes);
            }
            catch (RetryException e)
            {
                Logger.LogWarning("Pre-combat action requires interrupting the current battle: {Msg}", e.Message);
                throw;
            }
            Logger.LogInformation("Pre-battle actions: {Action}", preAction);
            await _runtime.Delay(300, _ct);
        }
    }

    /// <summary>
    /// Check and record screen resolution
    /// </summary>
    private void LogScreenResolution()
    {
        AssertUtils.CheckGameResolution(_runtime, "Auto Combat");
    }
}
