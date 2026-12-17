using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.GameTask.Model.Area;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoPathing.Suspend;
using BetterGenshinImpact.GameTask.Common;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using static BetterGenshinImpact.GameTask.SystemControl;
using ActionEnum = BetterGenshinImpact.GameTask.AutoPathing.Model.Enum.ActionEnum;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Exceptions;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing;

public partial class PathExecutor
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Waypoint action processor factory, the processor is bound to this running environment and created with this instance
    /// </summary>
    private readonly ActionFactory _actionFactory;

    private readonly CameraRotateTask _rotateTask;
    private readonly TrapEscaper _trapEscaper;
    private readonly BlessingOfTheWelkinMoonTask _blessingOfTheWelkinMoonTask;
    private AutoSkipTrigger? _autoSkipTrigger;
    /// <summary>The number of battles that the current route has confirmed to be successful. It is cleared when execution starts and copied to the return result. </summary>
    private int _successFightCount;
    //The identification of the end of all paths after path tracing is completed is returned through this PathingResult.IsSuccess.
    private PathingPartyConfig? _partyConfig;
    private CancellationToken ct;
    private PathExecutorSuspend pathExecutorSuspend;

    /// <summary>
    /// Create path executor
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="ct">Cancel token</param>
    public PathExecutor(GameRuntime runtime, AllConfig config, CancellationToken ct)
    {
        _runtime = runtime;
        _config = config;
        _actionFactory = new ActionFactory(runtime, config);
        _blessingOfTheWelkinMoonTask = new BlessingOfTheWelkinMoonTask(runtime);
        _trapEscaper = new(runtime, ct);
        _rotateTask = new(runtime, ct);
        this.ct = ct;
        pathExecutorSuspend = new PathExecutorSuspend(this);
    }

    public PathingPartyConfig PartyConfig
    {
        get => _partyConfig ??= PathingPartyConfig.BuildDefault();
        set => _partyConfig = value;
    }

    /// <summary>
    /// Conditions for determining whether to terminate map tracking
    /// </summary>
    public Func<ImageRegion, bool>? EndAction { get; set; }

    private CombatScenes? _combatScenes;
    // private readonly Dictionary<string, string> _actionAvatarIndexMap = new();

    private DateTime _elementalSkillLastUseTime = DateTime.MinValue;
    private DateTime _useGadgetLastUseTime = DateTime.MinValue;

    private const int RetryTimes = 2;
    private int _inTrap = 0;


    //Record the current relevant point array
    public (int, List<WaypointForTrack>) CurWaypoints { get; set; }

    //Record current point
    public (int, WaypointForTrack) CurWaypoint { get; set; }

    //Record recovery point array
    private (int, List<WaypointForTrack>) RecordWaypoints { get; set; }

    //Record recovery point
    private (int, WaypointForTrack) RecordWaypoint { get; set; }

    //Skip operations other than walking the path
    private bool _skipOtherOperations = false;

    // The most recent time to receive dispatch rewards
    private DateTime _lastGetExpeditionRewardsTime = DateTime.MinValue;

    private static RecognitionObject GetAutoSkipRecognitionObject(string objectName, ImageRegion region)
    {
        return RecognitionAssets.Get("AutoSkip", objectName, region.Width, region.Height);
    }


    //When reaching the recovery point
    public void TryCloseSkipOtherOperations()
    {
        // Logger.LogWarning("Determine whether to skip map tracking:" + (CurWaypoint.Item1 < RecordWaypoint.Item1));
        if (RecordWaypoints == CurWaypoints && CurWaypoint.Item1 < RecordWaypoint.Item1)
        {
            return;
        }

        if (_skipOtherOperations)
        {
            Logger.LogWarning("The last point has been reached and the map tracking function has been restored.");
        }

        _skipOtherOperations = false;
    }

    //Record points for easy recovery later
    public void StartSkipOtherOperations()
    {
        Logger.LogWarning("Record the recovery point, and the map tracking will skip operations other than walking before reaching the last point.");
        _skipOtherOperations = true;
        RecordWaypoints = CurWaypoints;
        RecordWaypoint = CurWaypoint;
    }

    /// <summary>Execute the route and return the success status, statistics and known failure information; early abandonment and abnormal end are not considered successes. </summary>
    /// <returns>The independent result object of this route; IsSuccess is false when any path segment is not completed. Unhandled exceptions are still propagated to the caller. </returns>
    public async Task<PathingResult> Pathing(PathingTask task)
    {
        // This execution independently accumulates completion status and statistics, and the failure information only retains the reason for the first unfinished path segment.
        _successFightCount = 0;
        var allSegmentsCompleted = true;
        string? firstFailure = null;
        // SuspendableDictionary;
        const string sdKey = "PathExecutor";
        var sd = RunnerContext.Instance.SuspendableDictionary;
        sd.Remove(sdKey);

        RunnerContext.Instance.SuspendableDictionary.TryAdd(sdKey, pathExecutorSuspend);

        if (!task.Positions.Any())
        {
            Logger.LogWarning("No waypoints, pathfinding ends");
            return new PathingResult(false, _successFightCount, "Route has no waypoint and is not executed.");
        }


        // Switch Party
        if (!await SwitchPartyBefore(task))
        {
            return new PathingResult(false, _successFightCount, "Failed to switch teams and cannot execute the route.");
        }

        // Verify whether the path is executable
        if (!await ValidateGameWithTask(task))
        {
            return new PathingResult(false, _successFightCount, "The required team verification for the game environment or route failed.");
        }

        InitializePathing(task);
        // Transform, split path by transfer point
        var waypointsList = ConvertWaypointsForTrack(task.Positions, task);

        await _runtime.Delay(100, ct);
        Navigation.WarmUp(task.Info.MapMatchMethod); // Load map feature points in advance

        foreach (var waypoints in waypointsList) // Path split by teleport point
        {
            var segmentCompleted = false;
            string? segmentError = null;
            CurWaypoints = (waypointsList.FindIndex(wps => wps == waypoints), waypoints);
            for (var i = 0; i < RetryTimes; i++)
            {
                try
                {
                    await ResolveAnomalies(); // Exception scene handling

                    // If the first point is a non-TP point, it is forced to give priority to local matching near this point.
                    if (waypoints[0].Type != WaypointType.Teleport.Code)
                    {
                        Navigation.SetPrevPosition((float)waypoints[0].X, (float)waypoints[0].Y);
                    }

                    foreach (var waypoint in waypoints) // a path
                    {
                        CurWaypoint = (waypoints.FindIndex(wps => wps == waypoint), waypoint);
                        TryCloseSkipOtherOperations();
                        await RecoverWhenLowHp(waypoint); // low blood volume recovery

                        if (waypoint.Type == WaypointType.Teleport.Code)
                        {
                            if (CurWaypoints.Item1 > 0)
                            {
                                var prevWaypoints = waypointsList[CurWaypoints.Item1 - 1];
                                var prevWaypoint = prevWaypoints[prevWaypoints.Count - 1];
                                if (prevWaypoint.Type == WaypointType.Teleport.Code
                                    || prevWaypoint.Action == ActionEnum.Fight.Code
                                    || prevWaypoint.Action == ActionEnum.NahidaCollect.Code
                                    || prevWaypoint.Action == ActionEnum.PickAround.Code)
                                {
                                    // No delay
                                }
                                else
                                {
                                    await _runtime.Delay(1000, ct);
                                }
                            }
                            await HandleTeleportWaypoint(waypoint);
                        }
                        else
                        {
                            await BeforeMoveToTarget(waypoint);
                            // Path does not need to be very close, Target needs to be close, but both need to move to the corresponding position first
                            if (waypoint.Type == WaypointType.Orientation.Code)
                            {
                                // Azimuth point, only the direction is required
                                // Considering that the orientation point is most likely to be the last point to execute the action, it is processed here instead of being processed separately like the teleportation point.
                                await FaceTo(waypoint);
                            }
                            else if (waypoint.Action != ActionEnum.UpDownGrabLeaf.Code)
                            {
                                await MoveTo(waypoint);
                            }

                            await BeforeMoveCloseToTarget(waypoint);

                            if (IsTargetPoint(waypoint))
                            {
                                await MoveCloseTo(waypoint);
                            }

                            //skipOtherOperations If retrying, skip related operations,
                            if ((!string.IsNullOrEmpty(waypoint.Action) && !_skipOtherOperations) ||
                                waypoint.Action == ActionEnum.CombatScript.Code)
                            {
                                //Node record before the battle, used for swimming detection to return to the battle node
                                AutoFightTask.FightWaypoint = waypoint.Action == ActionEnum.Fight.Code ? waypoint : null;

                                // Execute action
                                await AfterMoveToTarget(waypoint);
                            }
                        }
                    }

                    segmentCompleted = true;
                    break;
                }
                catch (HandledException handledException)
                {
                    segmentError = handledException.Message;
                    break;
                }
                catch (NormalEndException normalEndException)
                {
                    segmentError = normalEndException.Message;
                    if (!ct.IsCancellationRequested)
                    {
                        Logger.LogInformation(normalEndException.Message);
                    }

                    if (!RunnerContext.Instance.isAutoFetchDispatch && RunnerContext.Instance.IsContinuousRunGroup)
                    {
                        throw;
                    }
                    else
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    segmentError = "Map tracking is cancelled.";
                    if (!RunnerContext.Instance.isAutoFetchDispatch && RunnerContext.Instance.IsContinuousRunGroup)
                    {
                        throw;
                    }
                    else
                    {
                        break;
                    }
                }
                catch (RetryException retryException)
                {
                    segmentError = retryException.Message;
                    StartSkipOtherOperations();
                    Logger.LogWarning(retryException.Message);
                }
                catch (RetryNoCountException retryException)
                {
                    //Under special circumstances, retries do not consume the number of times
                    i--;
                    segmentError = retryException.Message;
                    StartSkipOtherOperations();
                    Logger.LogWarning(retryException.Message);
                }
                finally
                {
                    // No matter what, release all the buttons
                    InputHub.Foreground.Keyboard.KeyUp(User32.VK.VK_W);
                    InputHub.Foreground.Mouse.RightButtonUp();
                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyUp);
                }
            }

            // After a certain path segment is abandoned or exhausted and retried, the entire file cannot be recorded as successful even if subsequent segments are completed.
            allSegmentsCompleted &= segmentCompleted;
            if (!segmentCompleted)
                firstFailure ??= segmentError ?? "Retries exhausted, current path segment was not fully executed.";
        }
        var isSuccess = allSegmentsCompleted && waypointsList.Count > 0 && !ct.IsCancellationRequested;
        return new PathingResult(isSuccess, _successFightCount, isSuccess ? null
            : firstFailure ?? (ct.IsCancellationRequested ? "Map tracking is cancelled." : "The map tracking route was not fully executed."));
    }

    private bool IsTargetPoint(WaypointForTrack waypoint)
    {
        // The bearing points do not need to be close
        if (waypoint.Type == WaypointType.Orientation.Code || waypoint.Action == ActionEnum.UpDownGrabLeaf.Code)
        {
            return false;
        }


        var action = ActionEnum.GetEnumByCode(waypoint.Action);
        if (action is not null && action.UseWaypointTypeEnum != ActionUseWaypointTypeEnum.Custom)
        {
            // Force point type action, subject to action
            return action.UseWaypointTypeEnum == ActionUseWaypointTypeEnum.Target;
        }

        // In other cases and cases without action, the point type shall prevail.
        return waypoint.Type == WaypointType.Target.Code;
    }

    private async Task<bool> SwitchPartyBefore(PathingTask task)
    {
        using var ra = _runtime.CaptureToRectArea();

        // Determine whether the entire team is dead before switching teams // Possible deaths caused by team switching failure
        if (Bv.ClickIfInReviveModal(ra))
        {
            await Bv.WaitForMainUi(_runtime, ct); // Wait for the main interface to load
            Logger.LogInformation("Resuscitation completed");
            await _runtime.Delay(4000, ct);
            // The blood volume is definitely not enough, so go directly to the Seven Heavens Statue to restore blood.
            await TpStatueOfTheSeven();
        }

        if (PartyConfig.SkipPartySwitch)
        {
            return true;
        }

        var pRaList = ra.FindMulti(RecognitionAssets.Get("AutoFight", "P", ra)); // Determine whether online
        if (pRaList.Count > 0)
        {
            Logger.LogInformation("While online, do not switch teams");
        }
        else
        {
            if (PartyConfig is { Enabled: false } || PartyConfig.PartyByCondition)
            {
                // When the scheduler is not configured or the shared settings are selected to select teams by conditions, the teams are switched based on the map tracking condition configuration.
                var partyName = FilterPartyNameByConditionConfig(task);
                if (!await SwitchParty(partyName, false))
                {
                    Logger.LogError("Failed to switch teams and cannot execute this path! Please check map tracking settings!");
                    return false;
                }
            }
            else if (!string.IsNullOrEmpty(PartyConfig.PartyName))
            {
                if (!await SwitchParty(PartyConfig.PartyName, PartyConfig.IsVisitStatueBeforeSwitchParty))
                {
                    Logger.LogError("Failed to switch teams and cannot execute this path! Please check the map tracking configuration in the configuration group!");
                    return false;
                }
            }
        }

        return true;
    }

    private void InitializePathing(PathingTask task)
    {
        LogScreenResolution();
        InitHurryOnConfig();
        WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(this,
            "UpdateCurrentPathing", new object(), task));
    }

    private void LogScreenResolution()
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(_runtime.Window.Handle);
        if (gameScreenSize.Width * 9 != gameScreenSize.Height * 16)
        {
            Logger.LogError("The game window resolution is not 16:9! The current resolution is {Width}x{Height} , and games with non-16:9 resolution cannot use the map tracking function properly!",
                gameScreenSize.Width, gameScreenSize.Height);
            throw new Exception("The game window resolution is not 16:9! Unable to use map tracking function!");
        }

        if (gameScreenSize.Width < 1920 || gameScreenSize.Height < 1080)
        {
            Logger.LogError("The game window resolution is smaller than 1920x1080! The current resolution is {Width}x{Height} , and the tracking effect of game maps with a resolution smaller than 1920x1080 is very poor!",
                gameScreenSize.Width, gameScreenSize.Height);
            throw new Exception("The game window resolution is smaller than 1920x1080! Unable to use map tracking function!");
        }
    }

    /// <summary>
    /// Switch Party
    /// </summary>
    /// <param name="partyName"></param>
    /// <param name="forceTp">Whether to go to the Seven Heavens Statue before switching</param>
    /// <returns></returns>
    private async Task<bool> SwitchParty(string? partyName, bool forceTp)
    {
        bool success = true;
        if (!string.IsNullOrEmpty(partyName))
        {
            if (RunnerContext.Instance.PartyName == partyName)
            {
                return success;
            }

            if (forceTp) // forced transfer mode
            {
                await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct).TpToStatueOfTheSeven(); // fix typos
                success = await new SwitchPartyTask(_runtime).Start(partyName, ct);
            }
            else // Prioritize switching modes in place
            {
                try
                {
                    success = await new SwitchPartyTask(_runtime).Start(partyName, ct);
                }
                catch (PartySetupFailedException)
                {
                    await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct).TpToStatueOfTheSeven();
                    success = await new SwitchPartyTask(_runtime).Start(partyName, ct);
                }
            }

            if (success)
            {
                RunnerContext.Instance.PartyName = partyName;
                RunnerContext.Instance.ClearCombatScenes();
            }
        }

        return success;
    }


    private string? FilterPartyNameByConditionConfig(PathingTask task)
    {
        var pathingConditionConfig = _config.PathingConditionConfig;
        var materialName = task.GetMaterialName();
        var specialActions = task.Positions
            .Select(p => p.Action)
            .Where(action => !string.IsNullOrEmpty(action))
            .Distinct()
            .ToList();
        var partyName = pathingConditionConfig.FilterPartyName(materialName, specialActions);
        return partyName;
    }

    /// <summary>
    /// check
    /// </summary>
    /// <param name="task"></param>
    /// <returns></returns>
    private async Task<bool> ValidateGameWithTask(PathingTask task)
    {
        _combatScenes = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, ct);
        if (_combatScenes == null)
        {
            return false;
        }

        // If there is no mandatory configuration, use the conditional configuration within map tracking.
        // It must be placed here because the final result is obtained through team identification.
        var pathingConditionConfig = _config.PathingConditionConfig;
        var skipPartySwitch = PartyConfig.SkipPartySwitch;
        if (PartyConfig is { Enabled: false })
        {
            PartyConfig = pathingConditionConfig.BuildPartyConfigByCondition(_combatScenes);
            PartyConfig.SkipPartySwitch = skipPartySwitch;
        }
        else if (PartyConfig.PartyByCondition)
        {
            // The conditional team selection of the shared settings only replaces the walking position and the survival position. The settings such as combat, rushing, and picking up remain unchanged; each of the four routes is recalculated.
            var byCondition = pathingConditionConfig.BuildPartyConfigByCondition(_combatScenes);
            PartyConfig.MainAvatarIndex = byCondition.MainAvatarIndex;
            PartyConfig.GuardianAvatarIndex = byCondition.GuardianAvatarIndex;
            PartyConfig.GuardianElementalSkillSecondInterval = byCondition.GuardianElementalSkillSecondInterval;
            PartyConfig.GuardianElementalSkillLongPress = byCondition.GuardianElementalSkillLongPress;
        }

        // Verify whether the role exists
        if (task.HasAction(ActionEnum.NahidaCollect.Code))
        {
            var avatar = _combatScenes.SelectAvatar("Nasida");
            if (avatar == null)
            {
                Logger.LogError("There is a collection action by Nacida on this path. If there is no Nacida character in the team, this path cannot be executed!");
                return false;
            }

            // _actionAvatarIndexMap.Add("nahida_collect", avatar.Index.ToString());
        }

        // Record all the character numbers that need to be switched.
        Dictionary<string, ElementalType> map = new()
        {
            { ActionEnum.HydroCollect.Code, ElementalType.Hydro },
            { ActionEnum.ElectroCollect.Code, ElementalType.Electro },
            { ActionEnum.AnemoCollect.Code, ElementalType.Anemo },
            { ActionEnum.PyroCollect.Code, ElementalType.Pyro }
        };

        foreach (var (action, el) in map)
        {
            if (!ValidateElementalActionAvatarIndex(task, action, el, _combatScenes))
            {
                return false;
            }
        }

        return true;
    }

    private bool ValidateElementalActionAvatarIndex(PathingTask task, string action, ElementalType el,
        CombatScenes combatScenes)
    {
        if (task.HasAction(action))
        {
            foreach (var avatar in combatScenes.GetAvatars())
            {
                if (ElementalCollectAvatarConfigs.Get(avatar.Name, el) != null)
                {
                    return true;
                }
            }

            Logger.LogError("There is an action of {El}Element Collection in this path. There is no corresponding elemental character in the team: {Names}. This path cannot be executed!", el.ToChinese(),
                string.Join(",", ElementalCollectAvatarConfigs.GetAvatarNameList(el)));
            return false;
        }
        else
        {
            return true;
        }
    }

    private List<List<WaypointForTrack>> ConvertWaypointsForTrack(List<Waypoint> positions, PathingTask task)
    {
        // Convert X Y to MatX MatY
        var allList = positions.Select(waypoint =>
        {
            WaypointForTrack wft = new WaypointForTrack(waypoint, task.Info.MapName, task.Info.MapMatchMethod);
            wft.Misidentification=waypoint.PointExtParams.Misidentification;
            wft.MonsterTag = waypoint.PointExtParams.MonsterTag;
            wft.EnableMonsterLootSplit = waypoint.PointExtParams.EnableMonsterLootSplit;
            return wft;
        }).ToList();

        // Cut the array according to WaypointType.Teleport.Code
        var result = new List<List<WaypointForTrack>>();
        var tempList = new List<WaypointForTrack>();
        foreach (var waypoint in allList)
        {
            if (waypoint.Type == WaypointType.Teleport.Code)
            {
                if (tempList.Count > 0)
                {
                    result.Add(tempList);
                    tempList = new List<WaypointForTrack>();
                }
            }

            tempList.Add(waypoint);
        }

        result.Add(tempList);

        return result;
    }

    /// <summary>
    /// Try to restore health as a team. If a single player restores health, it will be treated as a walking position since it is recorded who has remaining health during the check.
    /// </summary>
    private async Task<bool> TryPartyHealing()
    {
        if (_combatScenes is null) return false;
        foreach (var avatar in _combatScenes.GetAvatars())
        {
            if (avatar.Name == "Atractylodes")
            {
                if (avatar.TrySwitch())
                {
                    //1 life white magic can be used twice
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                    await _runtime.Delay(800, ct);
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                    await _runtime.Delay(800, ct);
                    await SwitchAvatar(PartyConfig.MainAvatarIndex);
                    await _runtime.Delay(4000, ct);
                    return true;
                }

                break;
            }
            else if (avatar.Name == "Higwen")
            {
                if (avatar.TrySwitch())
                {
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                    await _runtime.Delay(11000, ct);
                    await SwitchAvatar(PartyConfig.MainAvatarIndex);
                    return true;
                }

                break;
            }
            else if (avatar.Name == "coral palace heart sea")
            {
                if (avatar.TrySwitch())
                {
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                    await _runtime.Delay(500, ct);
                    //Try Q to restore blood to the whole team
                    InputHub.Foreground.SimulateAction(GIActions.ElementalBurst);
                    //Single blood only adds blood to the walking position
                    await SwitchAvatar(PartyConfig.MainAvatarIndex);
                    await _runtime.Delay(5000, ct);
                    return true;
                }
            }
        }

        return false;
    }

    private async Task RecoverWhenLowHp(WaypointForTrack waypoint)
    {
        var timing = PartyConfig.RecoverTiming;
        if (timing == RecoverTiming.Never)
        {
            return;
        }

        if (timing == RecoverTiming.OnlyTeleport && waypoint.Type != WaypointType.Teleport.Code)
        {
            return;
        }

        using var region = _runtime.CaptureToRectArea();
        if (Bv.CurrentAvatarIsLowHp(region) && !(await TryPartyHealing() && Bv.CurrentAvatarIsLowHp(region)))
        {
            Logger.LogInformation("The current character's blood volume is too low. Go to the Seven-Sky Statue to recover.");
            await TpStatueOfTheSeven();
            throw new RetryException("Retry the route after blood recovery is completed");
        }
        else if (Bv.ClickIfInReviveModal(region))
        {
            await Bv.WaitForMainUi(_runtime, ct); // Wait for the main interface to load
            Logger.LogInformation("Resuscitation completed");
            await _runtime.Delay(4000, ct);
            // The blood volume is definitely not enough, so go directly to the Seven Heavens Statue to restore blood.
            await TpStatueOfTheSeven();
            throw new RetryException("Retry the route after blood recovery is completed");
        }
    }

    private async Task TpStatueOfTheSeven()
    {
        // tp to restore blood to the Seven Heavens Statue
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
        await RunnerContext.Instance.StopAutoPickRunTask(async () => await tpTask.TpToStatueOfTheSeven(), 5);
        Logger.LogInformation("Blood volume recovery is completed. [Settings]-[Seven-Heaven Statue Settings] can modify the configuration related to blood regeneration.");
    }

    /// <summary>
    /// Try to automatically receive dispatch rewards,
    /// </summary>
    /// <returns>Can I receive dispatch rewards</returns>
    private async Task<bool> TryGetExpeditionRewardsDispatch(ITpTask? tpTask = null)
    {
        if (tpTask == null)
        {
            tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
        }
        
        // Minimum 5 minute interval
        if ( _combatScenes?.CurrentMultiGameStatus?.IsInMultiGame == true || (DateTime.UtcNow - _lastGetExpeditionRewardsTime).TotalMinutes < 5)
        {
            return false;
        }

        //Open large map operation
        await tpTask.OpenBigMapUi();
        bool changeBigMap = false;
        string adventurersGuildCountry =
            _config.OtherConfig.AutoFetchDispatchAdventurersGuildCountry;
        if (!RunnerContext.Instance.isAutoFetchDispatch && adventurersGuildCountry != "none" && !string.IsNullOrEmpty(adventurersGuildCountry))
        {
            using var ra1 = _runtime.CaptureToRectArea();
            var textRect = new Rect(60, 20, 160, 260);
            using var textMat = new Mat(ra1.SrcMat, textRect);
            string text = OcrFactory.Paddle.Ocr(textMat);
            if (text.Contains("Explore Dispatch Rewards"))
            {
                changeBigMap = true;
                Logger.LogInformation("Start automatically receiving dispatch tasks!");
                try
                {
                    RunnerContext.Instance.isAutoFetchDispatch = true;
                    await RunnerContext.Instance.StopAutoPickRunTask(
                        async () => await new GoToAdventurersGuildTask(_runtime, _config).Start(adventurersGuildCountry, ct, null, true),
                        5);
                    Logger.LogInformation("Automatically receive the dispatch and return to the original mission!");
                }
                catch (Exception e)
                {
                    Logger.LogInformation("An exception occurred for unknown reasons. Try to continue the task!");
                }
                finally
                {
                    RunnerContext.Instance.isAutoFetchDispatch = false;
                    _lastGetExpeditionRewardsTime = DateTime.UtcNow; // Update time regardless of success or failure
                }
            }
        }

        return changeBigMap;
    }

    private async Task HandleTeleportWaypoint(WaypointForTrack waypoint)
    {
        var forceTp = waypoint.Action == ActionEnum.ForceTp.Code;
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
        await TryGetExpeditionRewardsDispatch(tpTask);
        var (tpX, tpY) = await tpTask.Tp(waypoint.GameX, waypoint.GameY, waypoint.MapName, forceTp);
        var (tprX, tprY) = MapManager.GetMap(waypoint.MapName, waypoint.MapMatchMethod)
            .ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f((float)tpX, (float)tpY));
        Navigation.SetPrevPosition(tprX, tprY); // Directly perform local feature matching through the previous position
        await _runtime.Delay(500, ct); // wait a little longer
    }

    public async Task FaceTo(WaypointForTrack waypoint)
    {
        Point2f position;
        using (var screen = _runtime.CaptureToRectArea())
        {
            position = await GetPosition(screen, waypoint);
        }
        var targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
        Logger.LogDebug("Orientation point, position ({x2},{y2})", $"{waypoint.GameX:F1}", $"{waypoint.GameY:F1}");
        await WaitUntilRotatedTo(targetOrientation, 2);
        await _runtime.Delay(500, ct);
    }

    public DateTime moveToStartTime;

    public async Task MoveTo(WaypointForTrack waypoint)
    {
        // Cut people
        await SwitchAvatar(PartyConfig.MainAvatarIndex);
        // Completion time of killing people: There is about 1 second CD after killing people, during which you cannot switch to other characters (used for survival position)
        var switchAvatarTime = DateTime.UtcNow;

        Point2f position;
        int additionalTimeInMs;
        using (var initialScreen = _runtime.CaptureToRectArea())
        {
            (position, additionalTimeInMs) = await GetPositionAndTime(initialScreen, waypoint);
        }
        var targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
        Logger.LogDebug("Roughly approaching the passing point, position ({x2},{y2})", $"{waypoint.GameX:F1}", $"{waypoint.GameY:F1}");
        await WaitUntilRotatedTo(targetOrientation, 5);
        moveToStartTime = DateTime.UtcNow;
        var lastPositionRecord = DateTime.UtcNow;
        var fastMode = false;
        var prevPositions = new List<Point2f>();
        var fastModeColdTime = DateTime.MinValue;
        var prevNotTooFarPosition = position;
        int num = 0, distanceTooFarRetryCount = 0, consecutiveRotationCountBeyondAngle = 0;
        // The starting time of continuous declination angle > 5° (used in conjunction with the lower limit of the frame number, replacing the original pure frame count)
        DateTime beyondAngleStartTime = DateTime.MinValue;
        var hurryOnState = new HurryOnState();

        // Press w and keep going
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        // Rush frame interval: always use the configured value (5-150 clamp), regardless of whether the rush role is configured (empty selection is also available)
        // The upper limit is 50ms when choosing Varesa: Night Soul Rush's E window detection relies on high-frequency frames, and it will not take effect no matter how large the interval is.
        var hurryFrameIntervalUpper = _hurryOnAvatar == "Varesa" ? 50 : 150;
        var hurryFrameInterval = Math.Clamp(PartyConfig.HurryOnFrameInterval, 5, hurryFrameIntervalUpper);
        while (!ct.IsCancellationRequested)
        {
            if (!InputHub.Foreground.IsKeyDown(GIActions.MoveForward.ToActionKey().ToVK()))
            {
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
            }

            num++;
            if ((DateTime.UtcNow - moveToStartTime).TotalSeconds > 240)
            {
                Logger.LogWarning("The execution times out and the tracking is abandoned.");
                throw new RetryException("Waypoint execution times out, abandoning entire path");
            }

            using var screen = _runtime.CaptureToRectArea();

            EndJudgment(screen);

            // position = await GetPosition(screen, waypoint);
             (position, additionalTimeInMs) = await GetPositionAndTime(screen, waypoint);
             if (additionalTimeInMs>0)
             {
                 if (!InputHub.Foreground.IsKeyDown(GIActions.MoveForward.ToActionKey().ToVK()))
                 {
                     InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                 }

                 additionalTimeInMs = additionalTimeInMs + 1000;//as starting compensation
             }
            var distance = Navigation.GetDistance(waypoint, position);
            Debug.WriteLine($"When approaching the target point, the distance is {distance}");
            if (distance < 4)
            {
                Logger.LogDebug("Arrive near waypoint");
                break;
            }

            if (distance > 500)
            {
                if (pathExecutorSuspend.CheckAndResetSuspendPoint())
                {
                    throw new RetryNoCountException("The pause may cause the path to be too far, please try this route again!");
                }
                else
                {
                    distanceTooFarRetryCount++;
                    if (distanceTooFarRetryCount > 50)
                    {
                        if (position == new Point2f())
                        {
                            throw new HandledException("After retrying multiple times, the current point cannot be identified and the path is abandoned!");
                        }
                        else
                        {
                            Logger.LogWarning($"The distance is too far ({position.X},{position.Y})->({waypoint.X},{waypoint.Y})={distance}. It still fails after retrying multiple times. Give up this waypoint!");
                            throw new HandledException("The target is too far away. The current point may not be recognized. Abandon this path!");
                        }
                    }
                    else
                    {
                        // Reduce log output frequency by taking remainder
                        if (distanceTooFarRetryCount % 5 == 0)
                        {
                            Logger.LogWarning($"The distance is too far ({position.X},{position.Y})->({waypoint.X},{waypoint.Y})={distance}, try again");
                        }
                        // Remainder reduces judgment frequency
                        if (distanceTooFarRetryCount % 10 == 0)
                        {
                            await ResolveAnomalies(screen);
                            Logger.LogInformation($"Reset to the last correctly recognized coordinates ({prevNotTooFarPosition.X},{prevNotTooFarPosition.Y})");
                            Navigation.SetPrevPosition(prevNotTooFarPosition.X, prevNotTooFarPosition.Y);
                            // Fade in and out effects
                            await _runtime.Delay(500, ct);
                        }
                        await _runtime.Delay(50, ct);
                        continue;
                    }
                }
            } else
            {
                prevNotTooFarPosition = position;
            }

            // In the non-climbing state, detect whether it is stuck (escape trigger)
            if (waypoint.MoveMode != MoveModeEnum.Climb.Code)
            {
                if ((DateTime.UtcNow - lastPositionRecord).TotalMilliseconds > 1000 + additionalTimeInMs)
                {
                    lastPositionRecord = DateTime.UtcNow;
                    prevPositions.Add(position);
                    if (prevPositions.Count > 8)
                    {
                        var delta = prevPositions[^1] - prevPositions[^8];
                        if (Math.Abs(delta.X) + Math.Abs(delta.Y) < 3)
                        {
                            _inTrap++;
                            if (_inTrap > 2)
                            {
                                throw new RetryException("This route has been stuck 3 times. Try the route again or give up this route!");
                            }

                            Logger.LogWarning("Suspected to be stuck, try to get out...");

                            //The escape code is called and TrapEscaper takes over the movement
                            await _trapEscaper.RotateAndMove();
                            await _trapEscaper.MoveTo(waypoint);
                            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                            Logger.LogInformation("End of stuck breakout");
                            continue;
                        }
                    }
                }
            }

            // Rotate view
            targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
            //perform rotation
            var diff = _rotateTask.RotateToApproach(targetOrientation, screen);
            // Enable rotation correction after entering MoveTo for more than 2 seconds and at least 5 frames (bypassing the jitter in the initial stage)
            if ((DateTime.UtcNow - moveToStartTime).TotalSeconds > 2 && num >= 5)
            {
                if (Math.Abs(diff) > 5)
                {
                    consecutiveRotationCountBeyondAngle++;
                    if (beyondAngleStartTime == DateTime.MinValue)
                    {
                        beyondAngleStartTime = DateTime.UtcNow;
                    }
                }
                else
                {
                    consecutiveRotationCountBeyondAngle = 0;
                    beyondAngleStartTime = DateTime.MinValue;
                }

                // When the continuous deflection angle is >5° for more than 2 seconds (and at least 3 frames), it means that you cannot turn while walking. Release W and stand still to turn.
                if (consecutiveRotationCountBeyondAngle >= 3
                    && (DateTime.UtcNow - beyondAngleStartTime).TotalSeconds > 2)
                {
                    // Release the W key, stand still and turn, and then press W again to continue walking.
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    await WaitUntilRotatedTo(targetOrientation, 2);
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                }
            }

            // Logic of rushing (use character skills to speed up the journey)
            var hurryOnResult = await TryHurryOnAsync(diff, waypoint, distance, screen, num, hurryOnState);
            if (hurryOnResult)
            {
                // continue will skip the bottom await Delay(...),
                // As a result, MoveNext() of the async state machine never returns, and the call stack stacks up until it overflows.
                // Explicitly wait here to unwind the stack.
                await _runtime.Delay(hurryFrameInterval, ct);
                continue;
            }

            // Move according to specified method
            if (waypoint.MoveMode == MoveModeEnum.Fly.Code)
            {
                var isFlying = Bv.GetMotionStatus(screen) == MotionStatus.Fly;
                if (!isFlying)
                {
                    Debug.WriteLine("Not in flight mode, press space");
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(200, ct);
                }

                await _runtime.Delay(100, ct);
                continue;
            }

            if (waypoint.MoveMode == MoveModeEnum.Jump.Code)
            {
                InputHub.Foreground.SimulateAction(GIActions.Jump);
                await _runtime.Delay(200, ct);
                continue;
            }

            // Only if it is set to run will it keep running.
            if (waypoint.MoveMode == MoveModeEnum.Run.Code)
            {
                if (distance > 20 != fastMode) // Sprint/freestyle can be used when the distance is greater than 20
                {
                    if (fastMode)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyUp);
                    }
                    else
                    {
                        InputHub.Foreground.SimulateAction(GIActions.SprintMouse, KeyType.KeyDown);
                    }

                    fastMode = !fastMode;
                }
            }
            else if (waypoint.MoveMode == MoveModeEnum.Dash.Code)
            {
                if (distance > 20) // You can use sprint when the distance is greater than 25
                {
                    if (Math.Abs((fastModeColdTime - DateTime.UtcNow).TotalMilliseconds) > 1000) //cool for a while
                    {
                        fastModeColdTime = DateTime.UtcNow;
                        InputHub.Foreground.SimulateAction(GIActions.SprintMouse);
                    }
                }
            }
            else if (waypoint.MoveMode != MoveModeEnum.Climb.Code) //Otherwise, automatic sprint
            {
                // Use E skill
                if (distance > 10 && !string.IsNullOrEmpty(PartyConfig.GuardianAvatarIndex) &&
                    double.TryParse(PartyConfig.GuardianElementalSkillSecondInterval, out var s))
                {
                    if (s < 1)
                    {
                        Logger.LogWarning("The cooling time of elemental combat skills is set too short and will not be executed!");
                        return;
                    }

                    var ms = s * 1000;
                    if ((DateTime.UtcNow - _elementalSkillLastUseTime).TotalMilliseconds > ms)
                    {
                        // Maybe you just cut someone during the cooling time
                        if ((DateTime.UtcNow - switchAvatarTime).TotalSeconds < 1 &&
                            (!string.IsNullOrEmpty(PartyConfig.MainAvatarIndex) &&
                             PartyConfig.GuardianAvatarIndex != PartyConfig.MainAvatarIndex))
                        {
                            await _runtime.Delay(800, ct); // Total 1s
                        }

                        await UseElementalSkill();
                        _elementalSkillLastUseTime = DateTime.UtcNow;
                    }
                }

                // Auto sprint
                if (distance > 20 && PartyConfig.AutoRunEnabled)
                {
                    if (Math.Abs((fastModeColdTime - DateTime.UtcNow).TotalMilliseconds) > 2500) //Cooling time 2.5s, used to restore physical strength
                    {
                        fastModeColdTime = DateTime.UtcNow;
                        InputHub.Foreground.SimulateAction(GIActions.SprintMouse);
                    }
                }
            }

            // Use props
            if (PartyConfig.UseGadgetIntervalMs > 0)
            {
                if ((DateTime.UtcNow - _useGadgetLastUseTime).TotalMilliseconds > PartyConfig.UseGadgetIntervalMs)
                {
                    InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                    _useGadgetLastUseTime = DateTime.UtcNow;
                }
            }

            await _runtime.Delay(hurryFrameInterval, ct);
        }

        // lift w key
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
    }

    private async Task UseElementalSkill()
    {
        if (string.IsNullOrEmpty(PartyConfig.GuardianAvatarIndex))
        {
            return;
        }

        await _runtime.Delay(200, ct);

        // Cut people
        Logger.LogInformation("Switch shields, recover characters, and use elemental combat skills");
        var avatar = await SwitchAvatar(PartyConfig.GuardianAvatarIndex, true);
        if (avatar == null)
        {
            return;
        }

        // Zhongli placed the pillar behind him
        if (avatar.Name == "Zhongli")
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            await _runtime.Delay(50, ct);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
            await _runtime.Delay(200, ct);
        }

        avatar.UseSkill(PartyConfig.GuardianElementalSkillLongPress);

        // Zhongli placed the pillar behind him and continued walking.
        if (avatar.Name == "Zhongli")
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        }
    }

    private async Task MoveCloseTo(WaypointForTrack waypoint)
    {
        Point2f position;
        int targetOrientation;
        Logger.LogDebug("Accurately approach the target point, position ({x2},{y2})", $"{waypoint.GameX:F1}", $"{waypoint.GameY:F1}");

        var stepsTaken = 0;
        while (!ct.IsCancellationRequested)
        {
            stepsTaken++;
            if (stepsTaken > 25)
            {
                Logger.LogWarning("Exactly close to timeout");
                break;
            }

            using var screen = _runtime.CaptureToRectArea();

            EndJudgment(screen);

            position = await GetPosition(screen, waypoint);
            if (Navigation.GetDistance(waypoint, position) < 2)
            {
                Logger.LogDebug("Waypoint reached");
                break;
            }

            targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
            await WaitUntilRotatedTo(targetOrientation, 2);
            // Approaching in small steps
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
            Thread.Sleep(60);
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            // InputHub.Foreground.Keyboard.KeyDown(User32.VK.VK_W).Sleep(60).KeyUp(User32.VK.VK_W);
            await _runtime.Delay(20, ct);
        }

        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

        // Pause for one second after reaching the destination
        await _runtime.Delay(1000, ct);
    }

    private async Task BeforeMoveCloseToTarget(WaypointForTrack waypoint)
    {
        if (waypoint.MoveMode == MoveModeEnum.Fly.Code && waypoint.Action == ActionEnum.StopFlying.Code)
        {
            await _actionFactory.GetBeforeHandler(ActionEnum.StopFlying.Code).RunAsync(ct, waypoint);
        }
    }

    private async Task BeforeMoveToTarget(WaypointForTrack waypoint)
    {
        if (waypoint.Action == ActionEnum.UpDownGrabLeaf.Code)
        {
            InputHub.Foreground.Mouse.MiddleButtonClick();
            await _runtime.Delay(300, ct);
            using var screen = _runtime.CaptureToRectArea();
            var position = await GetPosition(screen, waypoint);
            var targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
            await WaitUntilRotatedTo(targetOrientation, 10);
            var handler = _actionFactory.GetBeforeHandler(waypoint.Action);
            await handler.RunAsync(ct, waypoint);
        }
        else if (waypoint.Action == ActionEnum.LogOutput.Code)
        {
            Logger.LogInformation(waypoint.LogInfo);
        }
    }

    private async Task AfterMoveToTarget(WaypointForTrack waypoint)
    {
        if (waypoint.Action == ActionEnum.NahidaCollect.Code
            || waypoint.Action == ActionEnum.PickAround.Code
            || waypoint.Action == ActionEnum.Fight.Code
            || waypoint.Action == ActionEnum.HydroCollect.Code
            || waypoint.Action == ActionEnum.ElectroCollect.Code
            || waypoint.Action == ActionEnum.AnemoCollect.Code
            || waypoint.Action == ActionEnum.PyroCollect.Code
            || waypoint.Action == ActionEnum.CombatScript.Code
            || waypoint.Action == ActionEnum.Mining.Code
            || waypoint.Action == ActionEnum.LinneaMining.Code
            || waypoint.Action == ActionEnum.Fishing.Code
            || waypoint.Action == ActionEnum.ExitAndRelogin.Code
            || waypoint.Action == ActionEnum.EnterAndExitWonderland.Code
            || waypoint.Action == ActionEnum.SetTime.Code
            || waypoint.Action == ActionEnum.UseGadget.Code
            || waypoint.Action == ActionEnum.PickUpCollect.Code)
        {
            var handler = _actionFactory.GetAfterHandler(waypoint.Action);
            //,PartyConfig
            await handler.RunAsync(ct, waypoint, PartyConfig);
            //Count the number of times the battle ended
            if (waypoint.Action == ActionEnum.Fight.Code)
            {
                _successFightCount++;
            }
            await _runtime.Delay(1000, ct);
        }
    }

    private async Task<Avatar?> SwitchAvatar(string index, bool needSkill = false)
    {
        if (string.IsNullOrEmpty(index))
        {
            return null;
        }

        var avatar = _combatScenes?.SelectAvatar(int.Parse(index));
        if (avatar == null) return null;
        if (needSkill && !avatar.IsSkillReady())
        {
            Logger.LogInformation("Character{Name}skill has not been cooled down, so it will be skipped.", avatar.Name);
            return null;
        }

        var success = avatar.TrySwitch(5);//Switch one more time, otherwise if you cut people and correct it, you have to wait for the next cycle.
        if (success)
        {
            await _runtime.Delay(100, ct);
            return avatar;
        }

        Logger.LogInformation("Attempt to switch roles {Name} failed!", avatar.Name);
        return null;
    }
    
    /// <summary>
    /// Interpolate between two points based on time.
    /// </summary>
    /// <param name="startPoint">Starting point coordinate</param>
    /// <param name="endPoint">End point coordinate</param>
    /// <param name="startTime">Start time</param>
    /// <param name="midTime">Intermediate time</param>
    /// <param name="endTime">End time</param>
    /// <returns>Intermediate point coordinates</returns>
    public static Point2f InterpolatePointByTime(
        Point2f startPoint,
        Point2f endPoint,
        DateTime startTime,
        DateTime midTime,
        DateTime endTime)
    {
        // Calculate time difference
        double totalMillis = (endTime - startTime).TotalMilliseconds;
        double midMillis = (midTime - startTime).TotalMilliseconds;

        // Prevent division by 0
        if (totalMillis == 0)
            return startPoint;

        // Calculate proportion
        float t = (float)(midMillis / totalMillis);
        if (t>1.0f)
        {
            t = 1.0f;
        }
        // Interpolation calculation
        float x = startPoint.X + (endPoint.X - startPoint.X) * t;
        float y = startPoint.Y + (endPoint.Y - startPoint.Y) * t;

        return new Point2f(x, y);
    }
    
    private  Point2f prePosition;
    private  DateTime preTime;
    //Maximum time for automatic point construction
    private int maxAutoPositionTime=10000; 
    private async Task WaitForCloseMap(int maxAttempts, int delayMs)
    {
        await _runtime.Delay(delayMs, ct);
        for (var i = 0; i < maxAttempts; i++)
        {
            using var capture = _runtime.CaptureToRectArea();
            if (Bv.IsInMainUi(capture))
            {
                return;
            }

            await _runtime.Delay(delayMs, ct);
        }
        
    }

    private async Task<Point2f> GetPosition(ImageRegion imageRegion, WaypointForTrack waypoint)
    {
        return (await GetPositionAndTime(imageRegion, waypoint)).point;
    }
    //
    public bool GetPositionAndTimeSuspendFlag = false;
    private async Task<(Point2f point,int additionalTimeInMs)> GetPositionAndTime(ImageRegion imageRegion, WaypointForTrack waypoint)
    {
        
        var position = Navigation.GetPosition(imageRegion, waypoint.MapName, waypoint.MapMatchMethod);
        int time = 0;
        if (position == new Point2f())
        {
            if (!Bv.IsInMainUi(imageRegion))
            {
                Logger.LogDebug("The minimap location failed, and it is not the main interface. Enter exception handling.");
                await ResolveAnomalies(imageRegion);
            }
        }

        var distance = Navigation.GetDistance(waypoint, position);
        //Paused midway and was not recognized by the map
        if (position is {X:0,Y:0} && GetPositionAndTimeSuspendFlag)
        {
            GetPositionAndTimeSuspendFlag = false;
            throw new RetryNoCountException("The pause may cause the path to be too far, please try this route again!");
        }
        //When to handle pathTooFar when the path is too far unrecognized
        if ((position is {X:0,Y:0} && waypoint.Misidentification.Type.Contains("unrecognized")) || (distance>500 && waypoint.Misidentification.Type.Contains("pathTooFar")))
        {
            if (waypoint.Misidentification.HandlingMode == "previousDetectedPoint")
            {
                if (prePosition != default)
                {
                    position = prePosition;
                    Logger.LogInformation(@$"If the specific path is not identified, the last point is taken.");
                }
            }else if (waypoint.Misidentification.HandlingMode == "mapRecognition"){
                //Large map identification coordinates
                DateTime start = DateTime.Now;
                var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
                await tpTask.OpenBigMapUi(mapName: waypoint.MapName);
                try
                {
                    position =MapManager.GetMap(waypoint.MapName, waypoint.MapMatchMethod).ConvertGenshinMapCoordinatesToImageCoordinates(tpTask.GetPositionFromBigMap(waypoint.MapName));
                }
                catch (Exception e)
                {
                    Logger.LogInformation(@$"Map center point identification failed!");
                }
               
                InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                //Bv.IsInMainUi(imageRegion);
                await WaitForCloseMap(10,200);
                DateTime end = DateTime.Now;
                time=(int)(end - start).TotalMilliseconds;
                Logger.LogInformation(@$"The specific path is not recognized, open the map to calculate the center point ({position.X},{position.Y})");
            }
            
            /*if (prePosition!=default)
            {*/
                //position = InterpolatePointByTime(prePosition,new Point2f((float)waypoint.GameX,(float)waypoint.GameY),preTime,DateTime.Now,preTime.AddMilliseconds(maxAutoPositionTime));
                //Logger.LogInformation(@$"No specific path was identified, the path is predicted to be ({position.X},{position.Y}), and the start and end points are: ({prePosition.X},{prePosition.Y}) ({waypoint.GameX},{waypoint.GameY})");
                //Point2f GetBigMapCenterPoint(string mapName)

               // Logger.LogInformation(@$"No specific path is recognized, open the map to calculate the center point ({position.X},{position.Y})");
                //position =prePosition;
           // }

        }
        else
        {
            prePosition = position;
            preTime = DateTime.Now;
        }

        //Logger.LogDebug("Path recognized: "+position.X+","+position.Y);
        return (position,time);
    }

    private async Task WaitUntilRotatedTo(int targetOrientation, int maxDiff)
    {
        if (await _rotateTask.WaitUntilRotatedTo(targetOrientation, maxDiff))
        {
            return;
        }
        await ResolveAnomalies();
        await _rotateTask.WaitUntilRotatedTo(targetOrientation, maxDiff);
    }

    /**
     * Handle various abnormal scenarios
     * It is necessary to ensure that the time consumption is not too high
     */
    private async Task ResolveAnomalies(ImageRegion? imageRegion = null)
    {
        using var ownedImageRegion = imageRegion == null ? _runtime.CaptureToRectArea() : null;
        imageRegion ??= ownedImageRegion!;

        // Some exception interface handling
        var cookRa = imageRegion.Find(GetAutoSkipRecognitionObject("Cook", imageRegion));
        var closeRa = imageRegion.Find(GetAutoSkipRecognitionObject("PageCloseMain", imageRegion));
        var closeRa2 = imageRegion.Find(ElementRecognition.Get("PageCloseWhite", imageRegion));
        var closeRa3 = imageRegion.Find(GetAutoSkipRecognitionObject("PageClose", imageRegion));
        if (cookRa.IsExist() || closeRa.IsExist() || closeRa2.IsExist() || closeRa3.IsExist())
        {
            // Exclude large maps
            if (Bv.IsInBigMapUi(imageRegion))
            {
                return;
            }

            Logger.LogInformation("Other interfaces are detected, use ESC to close the interface");
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            await _runtime.Delay(1000, ct); // Wait for the interface to close
        }


        // Process monthly cards
        await _blessingOfTheWelkinMoonTask.Start(ct);

        if (PartyConfig.AutoSkipEnabled)
        {
            // Determine whether to enter the plot
            await AutoSkip();
        }
    }

    private async Task AutoSkip()
    {
        using var ra = _runtime.CaptureToRectArea();
        var disabledUiButtonRa = ra.Find(GetAutoSkipRecognitionObject("DisabledUiButton", ra));
        if (disabledUiButtonRa.IsExist())
        {
            Logger.LogWarning("Enter the plot and automatically click on the plot until the end");

            if (_autoSkipTrigger == null)
            {
                _autoSkipTrigger = new AutoSkipTrigger(_runtime, _config, new AutoSkipConfig
                {
                    Enabled = true,
                    QuicklySkipConversationsEnabled = true, // Click through the plot quickly
                    ClosePopupPagedEnabled = true,
                    ClickChatOption = "Prioritize the last option",
                });
                // This instance is driven by path tracking itself and does not go through the scheduler. It needs to be manually entered into the enabled state.
                _autoSkipTrigger.OnEnabled(null);
            }

            int noDisabledUiButtonTimes = 0;

            while (true)
            {
                using var captureContent = new CaptureContent(_runtime.CaptureToRectArea());
                var currentCapture = captureContent.CaptureRectArea;
                disabledUiButtonRa = currentCapture.Find(GetAutoSkipRecognitionObject("DisabledUiButton", currentCapture));
                if (disabledUiButtonRa.IsExist())
                {
                    _autoSkipTrigger.OnCapture(captureContent);
                    noDisabledUiButtonTimes = 0;
                }
                else
                {
                    noDisabledUiButtonTimes++;
                    if (noDisabledUiButtonTimes > 10)
                    {
                        Logger.LogInformation("Automatic plot end");
                        break;
                    }
                }

                await _runtime.Delay(210, ct);
            }
        }
    }

    private void EndJudgment(ImageRegion ra)
    {
        if (EndAction != null && EndAction(ra))
        {
            throw new HandledException("The end conditions are met and map tracking ends.");
        }
    }
}
