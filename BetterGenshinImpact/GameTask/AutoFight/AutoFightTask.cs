using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using OpenCvSharp;
using BetterGenshinImpact.Helpers;
using Vanara;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>
/// Automatic combat (txt strategy implementation). Does not appear directly in the task menu, but is selected by <see cref="AutoFightEntryTask"/> or other tasks according to the strategy type.
/// </summary>
public class AutoFightTask : ISoloTask<AutoFightParam, NoData>
{
    /// <summary>
    /// The combat parameters for this run are assigned at the beginning of RunAsync
    /// </summary>
    private AutoFightParam _taskParam = null!;

    /// <summary>
    /// A collection of combat scripts parsed according to the strategy path in the parameters, assigned at the beginning of RunAsync
    /// </summary>
    private CombatScriptBag _combatScriptBag = null!;

    private CancellationToken _ct;

    private BgiYoloPredictor? _predictor;

    private static DateTime _lastFightFlagTime = DateTime.Now; // The last time the battle symbol appeared
    private static int _skipCheckCounter;

    /// <summary>
    /// Reset the continuous skip count of "Skip end-of-combat check when enemy is visible" (called at the beginning of each battle, TXT is shared with JSON strategies)
    /// </summary>
    public static void ResetSkipCheckCounter() => _skipCheckCounter = 0;

    /// <summary>
    /// The operating environment of this battle
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The DPI snapshot taken during construction remains unchanged during the life cycle of the running environment.
    /// </summary>
    private readonly double _dpi;
    
    public static bool FightStatusFlag { get; set; } = false;
    
    private static readonly object PickLock = new object(); 
    
    /// <summary>
    /// A snapshot of the material scaling taken during construction, which remains unchanged during the life cycle of the running environment.
    /// </summary>
    private readonly double _assetScale;
    
    private readonly ReturnMainUiTask _returnMainUiTask;

    // battle point
    public static WaypointForTrack? FightWaypoint  {get; set;} = null;
    
    /// <summary>
    /// The time of the latest combat end check (TXT is shared with the JSON strategy for faster triggering of the combat end check judgment interval)
    /// </summary>
    public static DateTime LastFightFinishCheckTime { get; set; } = DateTime.Now;

    /// <summary>
    /// The start time of this battle (TXT and JSON strategies are shared, used for "blocking the end of battle check for a period of time after the start of the battle")
    /// </summary>
    public static DateTime FightStartTime { get; set; } = DateTime.Now;
    
    public class TaskFightFinishDetectConfig
    {
        public int DelayTime = 1500;
        public int DetectDelayTime = 450;
        public Dictionary<string, int> DelayTimes = new();
        public double CheckTime = 5;
        public List<string> CheckNames = new();
        public bool FastCheckEnabled;
        public bool CheckAfterSwitchAvatar = false;
        public bool RotateFindEnemyEnabled = false;
        public bool SkipFightEndCheckWhenEnemyVisible = false;
        public double BlockCheckBeforeBattleSeconds = 0;
        public bool PaimonEndCheckEnabled = true;
        public int PaimonEndCheckDelayMs = 75;
        public int RotaryFactor = 6;

        // The construction method of only passing in the end detection configuration is retained to be compatible with callers that do not hold the complete AutoFightParam.
        // This path follows the default value of RotaryFactor; when holding complete parameters, it is overridden by the constructor below to the user-configured value.
        public TaskFightFinishDetectConfig(AutoFightParam.FightFinishDetectConfig finishDetectConfig)
        {
            FastCheckEnabled = finishDetectConfig.FastCheckEnabled;
            CheckAfterSwitchAvatar = finishDetectConfig.CheckAfterSwitchAvatar;
            ParseCheckTimeString(finishDetectConfig.FastCheckParams, out CheckTime, CheckNames);
            ParseFastCheckEndDelayString(finishDetectConfig.CheckEndDelay, out DelayTime, DelayTimes);
            DetectDelayTime =
                (int)((double.TryParse(finishDetectConfig.BeforeDetectDelay, out var result) ? result : 0.45) * 1000);
            RotateFindEnemyEnabled = finishDetectConfig.RotateFindEnemyEnabled;
            SkipFightEndCheckWhenEnemyVisible = finishDetectConfig.SkipFightEndCheckWhenEnemyVisible;
            // The combat blocking time (seconds) is limited to 0-10. If it exceeds the range, it will be modified to the corresponding upper and lower limits.
            BlockCheckBeforeBattleSeconds = Math.Clamp(finishDetectConfig.BlockCheckBeforeBattleSeconds, 0, 10);
            PaimonEndCheckEnabled = finishDetectConfig.PaimonEndCheckEnabled;
            // Paimon detection delay (seconds) is limited to 0.05-0.4. When it exceeds the range, it is modified to the corresponding upper and lower limits.
            PaimonEndCheckDelayMs = (int)(Math.Clamp(finishDetectConfig.PaimonEndCheckDelay, 0.05, 0.4) * 1000);
        }

        public TaskFightFinishDetectConfig(AutoFightParam taskParam)
            : this(taskParam.FinishDetectConfig)
        {
            RotaryFactor = Math.Clamp(taskParam.RotaryFactor, 1, 13);
        }

        public static void ParseCheckTimeString(
            string input,
            out double checkTime,
            List<string> names)
        {
            checkTime = 5;
            if (string.IsNullOrEmpty(input))
            {
                return; // Return directly
            }

            var uniqueNames = new HashSet<string>(); // Collection used for temporary deduplication

            // Split string by semicolon
            var segments = input.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var segment in segments)
            {
                var trimmedSegment = segment.Trim();

                // If it is a purely digital part
                if (double.TryParse(trimmedSegment, NumberStyles.Float, CultureInfo.InvariantCulture,
                        out double number))
                {
                    checkTime = number; // Update CheckTime
                }
                else if (!uniqueNames.Contains(trimmedSegment)) // If it is non-numeric and does not repeat
                {
                    uniqueNames.Add(trimmedSegment); // add to collection
                }
            }

            names.AddRange(uniqueNames); // Convert collection to list
        }

        public static void ParseFastCheckEndDelayString(
            string input,
            out int delayTime,
            Dictionary<string, int> nameDelayMap)
        {
            delayTime = 1500;

            if (string.IsNullOrEmpty(input))
            {
                return; // Return directly
            }

            // Split string using semicolon as separator
            var segments = input.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var segment in segments)
            {
                var parts = segment.Split(',');

                // If it is a purely digital part
                if (parts.Length == 1)
                {
                    if (double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                            out double number))
                    {
                        delayTime = (int)(number * 1000); // update delayTime
                    }
                }
                // If it is a name, number format
                else if (parts.Length == 2)
                {
                    string name = parts[0].Trim();
                    if (double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                            out double value))
                    {
                        nameDelayMap[name] = (int)(value * 1000); // Update the dictionary and take the last value
                    }
                }
                // Other formats will be skipped and not processed.
            }
        }
    }

    /// <summary>
    /// The battle end detection configuration obtained by converting the parameters of this battle is assigned at the beginning of RunAsync
    /// </summary>
    private TaskFightFinishDetectConfig _finishDetectConfig = null!;

    /// <summary>
    /// Create automated combat missions (txt strategy)
    /// </summary>
    /// <param name="runtime">The operating environment where this battle is located</param>
    /// <param name="config">Configure root </param>
    public AutoFightTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _dpi = runtime.SystemInfo.DpiScale;
        _assetScale = runtime.SystemInfo.AssetScale;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    /// <summary>
    /// Depends on the initialization of parameters for this battle: saving parameters, reading and parsing strategy scripts, and converting end-of-battle detection configurations
    /// </summary>
    /// <param name="param">This battle parameter</param>
    private void Initialize(AutoFightParam param)
    {
        _taskParam = param;
        _combatScriptBag = CombatScriptParser.ReadAndParse(_taskParam.CombatStrategyPath);

        _finishDetectConfig = new TaskFightFinishDetectConfig(_taskParam);
    }
    // Method 1: Determine whether it is a single number

    /*public int delayTime=1500;
    public Dictionary<string, int> delayTimes = new();
    public double checkTime = 5;
    public List<string> checkNames = new();*/

    /// <summary>
    /// Run the txt strategy for automatic combat: cycle the moves according to the strategy until the end of the battle or timeout is detected, and then perform post-battle pickup according to the parameters.
    /// There is no way to confirm whether the battle is truly cleared. Unverified is returned when it ends normally; OperationCanceledException is thrown when canceled.
    /// </summary>
    /// <param name="param">This battle parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoFightParam param, CancellationToken ct)
    {
        // Initialization of dependent parameters must be completed before reading _taskParam
        Initialize(param);

        using var predictor = _taskParam.FightFinishDetectEnabled
            ? App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiWorld)
            : null;
        _predictor = predictor;
        _ct = ct;
        AvatarRecognition.SetCurrentAutoFightParam(_taskParam);
        AvatarRecognition.ClearLegendaryBarTracker();
        // The continuous skip count of "Skip end-of-combat check when enemy is visible" is reset with each new battle, ensuring a full number of skips
        ResetSkipCheckCounter();
        try
        {
            LogScreenResolution();
        var combatScenes = CombatScenes.GetCombatScenesWithRetry(_runtime, _config);
        /*var combatScenes = new CombatScenes().InitializeTeam(CaptureToRectArea());
        if (!combatScenes.CheckTeamInitialized())
        {
            throw new Exception("Failed to identify team role");
        }*/


        // var actionSchedulerByCd = ParseStringToDictionary(_taskParam.ActionSchedulerByCd);
        var combatCommands = _combatScriptBag.FindCombatScript(combatScenes.GetAvatars());
        // The role name used in the command to filter the intersection
        var commandAvatarNames = combatCommands.Select(c => c.Name).Distinct()
            .Select(n => combatScenes.SelectAvatar(n)?.Name)
            .WhereNotNull().ToList();
        // To filter non-executable scripts, "current role" is not supported in Task.
        combatCommands = combatCommands
            .Where(c => commandAvatarNames.Contains(c.Name))
            .ToList();
        if (commandAvatarNames.Count <= 0)
        {
            throw new Exception("No battle script available");
        }

        // New cancellation token
        var cts2 = new CancellationTokenSource();
        ct.Register(cts2.Cancel);

        combatScenes.BeforeTask(cts2.Token);
        TimeSpan fightTimeout = TimeSpan.FromSeconds(_taskParam.Timeout); // Combat timeout
        Stopwatch timeoutStopwatch = Stopwatch.StartNew();

        // Record the start time of the war for use by "blocking the end of battle check some time before the start of the war"
        FightStartTime = DateTime.Now;

        Stopwatch checkFightFinishStopwatch = Stopwatch.StartNew();
        TimeSpan checkFightFinishTime = TimeSpan.FromSeconds(_finishDetectConfig.CheckTime); //Check the timeout for combat timeout


        //Check before battle, can be configured
        // if (await CheckFightFinish()) {
        //     return;
        // }
        var fightEndFlag = false;
        var timeOutFlag = false;
        string lastFightName = "";

        //Count the number of fights between switched people
        var countFight = 0;
        
        // The character names that can be skipped are interchangeable with those in the configuration and the commands.
        var canBeSkippedAvatarNames = combatScenes.UpdateActionSchedulerByCd(_taskParam.ActionSchedulerByCd)
            .Where(s => commandAvatarNames.Contains(s)).WhereNotNull().ToList();
        
        //Whether all characters can be skipped
        var allCanBeSkipped = commandAvatarNames.All(a => canBeSkippedAvatarNames.Contains(a));
        
        var delayTime = _finishDetectConfig.DelayTime;
        var detectDelayTime = _finishDetectConfig.DetectDelayTime;
        
        //Shield milk priority function role preprocessing
        var guardianAvatar = string.IsNullOrWhiteSpace(_taskParam.GuardianAvatar) ? null : combatScenes.SelectAvatar(int.Parse(_taskParam.GuardianAvatar));
        
        AutoFightSeek.RotationCount= 0; // Reset spin count
        
        // Experience-based post-battle pickup detection: asynchronously detect elite monster experience icons during combat
        // Experience value detection is only started when the Wanyo pickup master switch is turned on.
        ExperienceDetector? expDetector = null;
        if (_taskParam.KazuhaPickupEnabled && _taskParam.ExpBasedPickupEnabled)
        {
            using var gameCaptureRegion = _runtime.CaptureToRectArea();
            var expRos = AutoFightAssets.Get(gameCaptureRegion).ExperienceRecognitionObjects;
            expDetector = new ExperienceDetector(_runtime, expRos, cts2.Token);
            expDetector.Start();
        }

        // combat operations
        var fightTask = Task.Run(async () =>
        {
            try
            {
                FightStatusFlag = true;
                
                while (!cts2.Token.IsCancellationRequested)
                {
                    // All combat roles can be canceled

                    #region 本次战斗的跳过战斗判定

                    //If all characters can be skipped, and no one has a CD greater than 0 (the skills are not good yet)
                    //Then you are forced to wait, because if you don’t wait, you can’t do anything, and it will cause the screen to refresh.
                    if (allCanBeSkipped)
                    {
                        //Get the lowest cd
                        var minCoolDown = commandAvatarNames.Select(a => combatScenes.SelectAvatar(a)).WhereNotNull()
                            .Select(a => a.GetSkillCdSeconds()).Min();
                        if (minCoolDown > 0)
                        {
                            Logger.LogInformation("The skills of all characters in the team are in cooling, please wait {MinCoolDown} seconds before continuing.", Math.Round(minCoolDown, 2));
                            await _runtime.Delay((int)Math.Ceiling(minCoolDown * 1000), ct);
                        }
                    }

                    var skipFightName = "";

                    #endregion
                    
                    for (var i = 0; i < combatCommands.Count; i++)
                    {
                        var command = combatCommands[i];
                        var lastCommand = i == 0 ? command : combatCommands[i - 1];
                        
                        #region 盾奶位技能优先功能
                        
                        var skipModel = guardianAvatar != null && lastFightName != command.Name;
                        if (skipModel) await AutoFightSkill.EnsureGuardianSkill(_runtime, guardianAvatar,lastCommand,lastFightName,
                            _taskParam.GuardianAvatar,_taskParam.GuardianAvatarHold,5,ct,_taskParam.GuardianCombatSkip,_taskParam.BurstEnabled);
                        var avatar = combatScenes.SelectAvatar(command.Name);
                        
                        #endregion
                        
                        #region 初始寻敌处理
                        
                        if ( _finishDetectConfig.RotateFindEnemyEnabled && i == 0 && _taskParam.IsFirstCheck)
                        {
                            using (AvatarRecognition.BeginExclusiveOperation())
                            {
                                await AutoFightSeek.SeekAndFightAsync(_runtime, Logger, detectDelayTime, delayTime, ct, true, _finishDetectConfig.RotaryFactor);
                            }
                        }
                        
                        #endregion
                        
                        if (avatar is null || (avatar.Name == guardianAvatar?.Name && (_taskParam.GuardianCombatSkip || _taskParam.BurstEnabled)))
                        {
                            continue;
                        }

                        #region 每个命令的跳过战斗判定

                        // Determine whether the skip condition is met:
                        // 1. The last execution role of the last successfully executed command is not the execution role this time.
                        // 2. The role executed this time is included in the skippable role list
                        if (!
                                //The execution role of the last command is the same as this time
                                (lastFightName == command.Name &&
                                 // and has not been skipped (successfully executed), no skip judgment will be made.
                                 skipFightName == "")
                            &&
                            // And the role executed this time is included in the skippable role list
                            (allCanBeSkipped || canBeSkippedAvatarNames.Contains(command.Name))
                           )
                        {
                            var cd = avatar.GetSkillCdSeconds();
                            if (cd > 0)
                            {
                                // If the character has been skipped last time, no log output will be performed to avoid refreshing the screen.
                                if (skipFightName != command.Name)
                                {
                                    var manualSkillCd = avatar.ManualSkillCd;
                                    if (manualSkillCd > 0)
                                    {
                                        Logger.LogInformation("The cooldown of {commandName}cd is {skillCd}s, leaving {Cd}s, skip this action",
                                            command.Name,
                                            manualSkillCd, Math.Round(cd, 2));
                                    }
                                    else
                                    {
                                        Logger.LogInformation("{CommandName}cd cooldown remaining {Cd} seconds, skip this action", command.Name,
                                            Math.Round(cd, 2));
                                    }
                                }

                                // Avoid repeated log prompts
                                skipFightName = command.Name;
                                continue;
                            }

                            // Indicates that the execution of the command is not skipped this time
                            skipFightName = "";
                        }

                        #endregion

                        if (timeoutStopwatch.Elapsed > fightTimeout || AutoFightSeek.RotationCount >= 6)
                        {
                            Logger.LogInformation(AutoFightSeek.RotationCount >= 6 ? "When the number of spins reaches the upper limit, the battle ends" : "The battle ends after timeout");
                            fightEndFlag = true;
                            timeOutFlag = true;
                            break;
                        }

                        #region Q前寻敌处理
                        if (_finishDetectConfig.RotateFindEnemyEnabled && _taskParam.CheckBeforeBurst && (command.Method == Method.Burst || command.Args.Contains("q") || command.Args.Contains("Q")))
                        {
                            fightEndFlag = await CheckFightFinish(delayTime, detectDelayTime);
                        }
                        #endregion

                        command.Execute(combatScenes, lastCommand);
                        //Statistics of battles
                        if (i == combatCommands.Count - 1 || command.Name != combatCommands[i + 1].Name)
                        {
                            countFight++;
                        }

                        #region check动作触发战斗结束检测
                        if (command.Method == Method.Check && _taskParam.FightFinishDetectEnabled)
                        {
                            fightEndFlag = await CheckFightFinish(delayTime, detectDelayTime);
                        }
                        #endregion

                        lastFightName = command.Name;
                        if (!fightEndFlag && _taskParam is { FightFinishDetectEnabled: true })
                        {
                            //In the last position, or when the name of the current executor and the next person are different, certain conditions are met (quick check is turned on, and the check time is greater than 0 or the name of the person is configured) to check the battle
                            if (i == combatCommands.Count - 1
                                || (
                                    _finishDetectConfig.FastCheckEnabled &&
                                    command.Name != combatCommands[i + 1].Name &&
                                    ((_finishDetectConfig.CheckTime > 0 &&
                                      checkFightFinishStopwatch.Elapsed > checkFightFinishTime)
                                     || _finishDetectConfig.CheckNames.Contains(command.Name))
                                ))
                            {
                                checkFightFinishStopwatch.Restart();

                                if (_finishDetectConfig.DelayTimes.TryGetValue(command.Name, out var time))
                                {
                                    delayTime = time;
                                    // Logger.LogInformation($"After {command.Name} ends, the delay check is {delayTime}ms");
                                }
                                else
                                {
                                    // Logger.LogInformation($"The delay check is{delayTime}ms");
                                }
                                
                                fightEndFlag = await CheckFightFinish(delayTime, detectDelayTime);
                            }
                        }

                        if (fightEndFlag)
                        {
                            break;
                        }
                    }


                    if (fightEndFlag)
                    {
                        break;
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
                FightStatusFlag = false;
            }
        }, cts2.Token);

        // Mark the battle in progress before starting the continuous enemy tracking loop to prevent the enemy tracking loop from exiting immediately because FightStatusFlag is still false
        FightStatusFlag = true;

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
            FightStatusFlag = false;
        }

        try
        {
            // Picking judgment based on empirical value detection results
            if (_taskParam.KazuhaPickupEnabled && _taskParam.ExpBasedPickupEnabled && expDetector != null)
            {
                // The end of the battle and the death of the monster may occur almost simultaneously, and the detector may not have time to capture the experience value icon.
                // Keep the detector running, polling for results every 100ms, waiting up to 1.1 seconds
                if (!expDetector.HasDetectedExperience)
                {
                    Logger.LogInformation("Judgment based on experience value: waiting for experience value detection results");
                    var waitMs = 1100;
                    while (!expDetector.HasDetectedExperience && waitMs > 0)
                    {
                        await _runtime.Delay(100, ct);
                        waitMs -= 100;
                    }
                }

                await expDetector.StopAsync();
                var shouldPickup = expDetector.HasDetectedExperience;
                Logger.LogInformation("Judgment based on experience value: {Result} Pick up after battle", shouldPickup ? "implement" : "Not executed");

                if (!shouldPickup)
                {
                    // The experience value detection failed and picking was skipped (but the scanning picking logic was still executed)
                    if (_taskParam is { PickDropsAfterFightEnabled: true })
                    {
                        await new ScanPickTask(_runtime, _config).Start(ct, _taskParam.PickDropsAfterFightSeconds);
                    }
                    return SoloTaskResult.Unverified("The battle is over. No experience points are detected. Skip the Wanye pick-up.");
                }
            }
        }
        finally
        {
            // Make sure detectors are stopped and released on any path (exception/cancellation/normal)
            if (expDetector != null)
            {
                await expDetector.StopAsync();
                expDetector.Dispose();
            }
        }

        if (_taskParam.BattleThresholdForLoot>=2 && countFight < _taskParam.BattleThresholdForLoot)
        {
            Logger.LogInformation($"The number of combat participants ({countFight}) is lower than the configured number of participants ({_taskParam.BattleThresholdForLoot}). Skip this pickup!");
            return SoloTaskResult.Unverified("The battle is over. The number of battle participants is lower than the configured number of participants. Picking up is skipped.");
        }
        
        await new FightPickupHelper(_runtime, _config, _taskParam)
            .RunAsync(combatScenes, timeOutFlag, lastFightName, ct);

        // The battle and post-war pickup process is completed normally; there is no way to confirm whether the site has been cleared.
        return SoloTaskResult.Unverified("The battle is over");
    }
        finally
        {
            AvatarRecognition.ClearCurrentAutoFightParam();
        }
    }

    private void LogScreenResolution()
    {
        AssertUtils.CheckGameResolution(_runtime, "Auto Combat");
    }

    public async Task<bool> CheckFightFinish(int delayTime = 1500, int detectDelayTime = 450)
    {
        return await CheckFightFinish(_runtime, _finishDetectConfig, _ct, delayTime, detectDelayTime);
    }

    /// <summary>
    /// End of battle detection (unified implementation, TXT and JSON strategies are shared)
    /// </summary>
    /// <param name="runtime">Screenshot and wait for the operating environment used</param>
    /// <param name="finishDetectConfig">End of battle detection configuration</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="delayTime">Delay before opening the formation interface (milliseconds) </param>
    /// <param name="detectDelayTime">Delay between opening the formation interface and detection (milliseconds) </param>
    public static async Task<bool> CheckFightFinish(GameRuntime runtime, TaskFightFinishDetectConfig finishDetectConfig,
        CancellationToken ct, int delayTime = 1500, int detectDelayTime = 450)
    {
        // Block the battle end check for a period of time after the start of the battle: when the time until the start of the battle is less than the configured value, it will return early and the battle will be deemed not to be over.
        if (finishDetectConfig.BlockCheckBeforeBattleSeconds > 0 &&
            (DateTime.Now - FightStartTime).TotalSeconds < finishDetectConfig.BlockCheckBeforeBattleSeconds)
        {
            // The latest check time is also refreshed during the blocking period: otherwise when CheckTime is less than the blocking period, the check interval condition
            // (DateTime.Now - LastFightFinishCheckTime) > CheckTime will be established repeatedly and enter this path repeatedly,
            // LastFightFinishCheckTime will not be refreshed until the end of the blocking period.
            LastFightFinishCheckTime = DateTime.Now;
            return false;
        }

        // Record the time of the latest combat end check (for faster triggering of the combat end check judgment interval)
        LastFightFinishCheckTime = DateTime.Now;
        using (AvatarRecognition.BeginExclusiveOperation())
        {
            // Skip combat-end check when the enemy is visible
            if (finishDetectConfig.SkipFightEndCheckWhenEnemyVisible)
            {
                if (_skipCheckCounter < 5)
                {
                    using var quickCapture = runtime.CaptureToRectArea();
                    var bars = AvatarRecognition.FindBloodBars(runtime, quickCapture);
                    // No injury number identification is performed. Legendary health bars (y<96 or y96-200 health bars appearing in the vertical coordinate for 5 consecutive frames) will also be returned normally by FindBloodBars
                    // Filter the left UI area (x <= 200) to prevent red elements such as team portraits from being misjudged as enemy health bars
                    if (bars.Any(b => b.x > (int)(200 * runtime.SystemInfo.AssetScale)))
                    {
                        _skipCheckCounter++;
                        Logger.LogInformation("The enemy is visible and the combat end check is skipped (has been skipped {Count} times in a row)", _skipCheckCounter);
                        return false;
                    }
                }
                _skipCheckCounter = 0;
            }
            else
            {
                _skipCheckCounter = 0;
            }

            if (finishDetectConfig.RotateFindEnemyEnabled)
            {
                bool? result = null;
                try
                {
                    result = await AutoFightSeek.SeekAndFightAsync(runtime, Logger, detectDelayTime, delayTime, ct,
                        rotaryFactor: finishDetectConfig.RotaryFactor);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "An exception occurred in the SeekAndFightAsync method");
                    result = false;
                }
                
                AutoFightSeek.RotationCount = (result == null) ? 
                    AutoFightSeek.RotationCount + 1 :  0;
                
                if (result != null)
                {
                    return result.Value;
                }
            }

            if (!finishDetectConfig.RotateFindEnemyEnabled)await runtime.Delay(delayTime, ct);
            
            // Logger.LogInformation("Open the formation interface to check whether the battle is over, delay {detectDelayTime} milliseconds to check", detectDelayTime);
            Logger.LogInformation("Open the formation interface to check whether the battle is over");
            // The final plan confirms the end of the battle
            InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);

            if (finishDetectConfig.PaimonEndCheckEnabled)
            {
                // Paimon auxiliary detection: press L and wait for PaimonEndCheckDelayMs to check whether the Paimon avatar in the upper left corner is visible.
                await runtime.Delay(finishDetectConfig.PaimonEndCheckDelayMs, ct);
                using var paimonRa = runtime.CaptureToRectArea();
                // Reuse Bv's Paimon avatar detection: template matching PaimonMenu (Paimon avatar) within the upper left quarter ROI,
                // A hit is considered visible to Paimon → Pressing L does not take effect, the formation interface does not open, and the battle does not end.
                var paimonVisible = Bv.IsInMainUi(paimonRa);
                if (paimonVisible)
                {
                    // Paimon's avatar is visible → The formation interface is not opened (pressing L does not take effect), the battle is not over, press X to cancel and jump out of the battle end check in advance
                    Logger.LogInformation("Paimon's avatar is visible and the battle end check is skipped early.");
                    // Press X to cancel the formation interface (use unified key configuration, default
                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                    return false;
                }

                // Paimon's avatar has disappeared → the battle may be over, wait for the remaining time and check the yellow bar
                await runtime.Delay(Math.Max(0, detectDelayTime - finishDetectConfig.PaimonEndCheckDelayMs), ct);
            }
            else
            {
                await runtime.Delay(detectDelayTime, ct);
            }

            using var ra = runtime.CaptureToRectArea();
            //Determine whether there is a red color block in the entire interface. If so, the battle continues, otherwise the battle ends.
            // Extract only orange
            
            var b3 = ra.SrcMat.At<Vec3b>(50, 790); //progress bar color
            var whiteTile = ra.SrcMat.At<Vec3b>(50, 768); //White block
            InputHub.Foreground.SimulateAction(GIActions.Drop);
            if (IsWhite(whiteTile.Item2, whiteTile.Item1, whiteTile.Item0) &&
                IsYellow(b3.Item2, b3.Item1, b3.Item0))
            {
                Logger.LogInformation("Recognize the end of the battle");
                //Cancel an ongoing team change
                InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);
                return true;
            }

            // Logger.LogInformation($"The end of the battle yellow{b3.Item0},{b3.Item1},{b3.Item2}" is not recognized);
            // Logger.LogInformation($"The end of the battle is not recognized white{whiteTile.Item0},{whiteTile.Item1},{whiteTile.Item2}");
            Logger.LogInformation($"Not recognized until the end of the battle: yellow{b3.Item0},{b3.Item1},{b3.Item2};white{whiteTile.Item0},{whiteTile.Item1},{whiteTile.Item2}");

            if (finishDetectConfig.RotateFindEnemyEnabled)
            {
                Task.Run(() =>
                {
                    Scalar bloodLower = new Scalar(255, 90, 90);
                    MoveForwardTask.MoveForwardAsync(runtime, bloodLower, bloodLower, Logger, ct);
                } ,ct);
            }
            
            _lastFightFlagTime = DateTime.Now;
            return false;
        }
    }

    static bool IsYellow(int r, int g, int b)
    {
        //Logger.LogInformation($"IsYellow({r},{g},{b})");
        // Yellow range: R high, G high, B low
        return (r >= 200 && r <= 255) &&
               (g >= 200 && g <= 255) &&
               (b >= 0 && b <= 100);
    }

    static bool IsWhite(int r, int g, int b)
    {
        //Logger.LogInformation($"IsWhite({r},{g},{b})");
        // White range: R high, G high, B low
        return (r >= 240 && r <= 255) &&
               (g >= 240 && g <= 255) &&
               (b >= 240 && b <= 255);
    }

    static double FindMax(double[] numbers)
    {
        if (numbers == null || numbers.Length == 0)
        {
            throw new ArgumentException("The array is empty or null.");
        }

        double max = numbers[0] > 10000 ? 0 : numbers[0];
        foreach (var num in numbers)
        {
            var cpnum = numbers[0] > 10000 ? 0 : num;
            max = Math.Max(max, num);
        }

        return max;
    }

    [Obsolete]
    private static Dictionary<string, double> ParseStringToDictionary(string input, double defaultValue = -1)
    {
        var dictionary = new Dictionary<string, double>();

        if (string.IsNullOrEmpty(input))
        {
            return dictionary; // Returns an empty dictionary
        }

        string[] pairs = input.Split(';', StringSplitOptions.RemoveEmptyEntries);

        foreach (var pair in pairs)
        {
            var parts = pair.Split(',', StringSplitOptions.TrimEntries);

            if (parts.Length > 0)
            {
                string name = parts[0];
                double value = defaultValue;

                if (parts.Length > 1 && double.TryParse(parts[1], out var parsedValue))
                {
                    value = parsedValue;
                }

                dictionary[name] = value;
            }
        }

        return dictionary;
    }

    private bool HasFightFlagByYolo(ImageRegion imageRegion)
    {
        // if (RuntimeHelper.IsDebug)
        // {
        //     imageRegion.SrcMat.SaveImage(Global.Absolute(@"log\fight\" + $"{DateTime.Now:yyyyMMdd_HHmmss_ffff}.png"));
        // }
        var dict = _predictor!.Detect(imageRegion);
        return dict.ContainsKey("health_bar") || dict.ContainsKey("enemy_identify");
    }

    // useless
    // [Obsolete]
    // private bool HasFightFlagByGadget(ImageRegion imageRegion)
    // {
    //     // Props location 1920-133,800,60,50
    //     var gadgetMat = imageRegion.DeriveCrop(AutoFightAssets.Get(imageRegion).GadgetRect).SrcMat;
    //     var list = ContoursHelper.FindSpecifyColorRects(gadgetMat, new Scalar(225, 220, 225), new Scalar(255, 255, 255));
    //     // Be larger than 1/2 of gadgetMat
    //     return list.Any(r => r.Width > gadgetMat.Width / 2 && r.Height > gadgetMat.Height / 2);
    // }
}
