using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.AutoTrackPath.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Exceptions;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using Fischless.GameCapture;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

/// <summary>
/// The transfer task is a built-in implementation of <see cref="ITpTask"/>. The caller is created through <see cref="ITpTaskFactory"/>, not new directly
/// </summary>
public class TpTask : ITpTask
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    private readonly QuickTeleportAssets _assets;
    private readonly Rect _captureRect;
    private readonly double _zoomOutMax1080PRatio;
    private readonly TpConfig _tpConfig;
    private readonly string _mapMatchingMethod;
    private readonly BlessingOfTheWelkinMoonTask _blessingOfTheWelkinMoonTask;

    private readonly CancellationToken ct;
    /// <summary>
    /// Game language, used to get the in-game text of the region name
    /// </summary>
    private readonly string _gameLanguage;

    /// <summary>
    /// Chinese name of the region (country, Chensong Pot, etc. in teleport point data) → game text key
    /// </summary>
    private static readonly FrozenDictionary<string, string> AreaNameGameTextKeys = new Dictionary<string, string>
    {
        ["Mond"] = GameTextKeys.Map.Area.Mondstadt,
        ["Liyue"] = GameTextKeys.Map.Area.Liyue,
        ["rice wife"] = GameTextKeys.Map.Area.Inazuma,
        ["Sumeru"] = GameTextKeys.Map.Area.Sumeru,
        ["Fontaine"] = GameTextKeys.Map.Area.Fontaine,
        ["Nata"] = GameTextKeys.Map.Area.Natlan,
        ["nordekale"] = GameTextKeys.Map.Area.NodKrai,
        ["winter"] = GameTextKeys.Map.Area.Snezhnaya,
        ["Dustsong Pot"] = GameTextKeys.Map.Area.SereniteaPot,
    }.ToFrozenDictionary();

    private const double DefaultDisplayTpPointZoomLevel = 4.4; // Default map scale when teleport points are displayed
    private const double MoonCanonDisplayTpPointZoomLevel = 3.0;
    private const double TeleportMaxZoomLevel = 6.0;
    private const double TeleportFinalZoomDistanceFactor = 36d;
    private const double MinTeleportZoomLevel = 1.0;
    private const int MaxMapZoomWheelBatchNotches = 16;
    private const int MapZoomWheelSignForZoomLevelIncrease = -1;
    private const int MapZoomWheelBurstIntervalMs = 15;
    private const int MapZoomWheelMeasureMinDelayMs = 120;
    private const double DefaultMapZoomLevelPerWheelNotch = 0.085;
    private const double MapDragPixelsPerStep = 48d;
    private const double MapDragFastStepRatio = 0.42d;
    private const double MapDragFastDistanceRatio = 0.85d;
    private const double MapClickSafeMargin = 35d;
    private const double MapUiForbiddenAreaWidth = 360d;
    private const double MapUiForbiddenAreaHeight = 430d;
    private const double MapLayerPanelWidth = 140d;
    private const double MapLayerPanelTop = 250d;
    private const double MapLayerPanelHeight = 570d;
    private const double NearbyMapIconPatternMinSearchRadius = 120d;
    private const double NearbyMapIconPatternMaxSearchRadius = 260d;
    private const double NearbyMapIconPatternNeighborDistanceRatio = 1.3d;
    private const double AbsoluteMapIconMaxCorrection = 60d;
    private const double AbsoluteMapIconInlierRadius = 14d;
    private const double AbsoluteMapIconOffsetBucketSize = 4d;
    private const int AbsoluteMapIconMaxTranslationHypotheses = 64;
    private const int AbsoluteMapIconCostScale = 1000;
    private const int AbsoluteMapIconDummyCost = 1_000_000;
    private const int AbsoluteMapIconInvalidCost = 10_000_000;
    private const double AbsoluteMapClickBaseUncertainty = 16d;
    private const double AbsoluteMapClickNeighborErrorRatio = 0.25d;
    private const double NearbyMapIconTemplateThreshold = 0.65d;
    private const int MapChooseCandidateClickRetryCount = 2;
    private const double TeleportFinalZoomMinNeighborScreenDistance = 96d;
    private const int TeleportClickableAreaRetryCount = 5;
    private const int TeleportClickableAreaRetryDelayMs = 80;
    private const int BigMapRectRetryIntervalMs = 150;
    private const int TeleportTimeoutMs = 60_000;
    private const double MapPositionRecognitionRecoveryZoomStep = 1.0;
    private static string? s_lastSuccessfulTeleportMapName;
    private double _mapZoomLevelPerWheelNotch = DefaultMapZoomLevelPerWheelNotch;
    private Point2f? _lastAreaSwitchCenterPoint;
    private string? _lastAreaSwitchCenterMapName;

    private sealed class MapChooseCandidate
    {
        public int Index { get; set; }
        public required string IconFileName { get; init; }
        public required string IconType { get; init; }
        public required string Text { get; init; }
        public required Rect IconRect { get; init; }
        public required Rect TextRect { get; init; }
        public required Rect ClickRect { get; init; }
    }

    private sealed class NearbyMapIcon
    {
        public required HashSet<string> IconTypes { get; init; }
        public required Rect Rect { get; init; }
        public required double CenterX { get; init; }
        public required double CenterY { get; init; }
        public required double DistanceToTarget { get; init; }
    }

    private sealed class ExpectedVisibleMapIcon
    {
        public required GiTpPosition Tp { get; init; }
        public required double ScreenX { get; init; }
        public required double ScreenY { get; init; }
        public required HashSet<string> IconTypes { get; init; }
    }

    private sealed class AbsoluteMapIconPair
    {
        public required ExpectedVisibleMapIcon Expected { get; init; }
        public required NearbyMapIcon Observed { get; init; }
        public required double Error { get; init; }
    }

    private readonly record struct MapProjectionTransform(
        double ScaleX,
        double ScaleY,
        double OffsetX,
        double OffsetY)
    {
        public static MapProjectionTransform Identity => new(1d, 1d, 0d, 0d);

        public (double X, double Y) Apply(double x, double y)
        {
            return (x * ScaleX + OffsetX, y * ScaleY + OffsetY);
        }
    }

    private sealed class AbsoluteMapIconAlignment
    {
        public required MapProjectionTransform Transform { get; init; }
        public required List<AbsoluteMapIconPair> Pairs { get; init; }
        public required double MeanError { get; init; }
    }

    private readonly record struct AbsoluteMapClickCandidate(double ClickX, double ClickY);

    private enum AbsoluteMapClickFailure
    {
        None,
        OutsideClickableArea,
        InsufficientPrecision,
        NeighborSafetyDistance,
    }

    private sealed class TeleportPanelNotOpenedException(string message) : TpPointNotActivate(message)
    {
    }

    private sealed class TeleportTargetContext
    {
        public required string MapName { get; init; }
        public bool Force { get; init; }
        public double RequestX { get; init; }
        public double RequestY { get; init; }
        public required GiTpPosition TargetTp { get; init; }
        public required GiTpPosition NearTp { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public string? Country { get; init; }
        public double DistanceToNear { get; init; }
        public double FinalClickZoomLevel { get; init; }
    }

    private sealed class TeleportClickView
    {
        public required string MapName { get; init; }
        public required Rect BigMapInAllMapRect { get; init; }
        public double TargetX { get; init; }
        public double TargetY { get; init; }
        public double ClickX { get; init; }
        public double ClickY { get; init; }
        public double ZoomLevel { get; init; }
        public double NearestNeighborScreenDistance { get; init; }
        public double SearchRadius { get; init; }
        public double RequiredVisibleRadius { get; init; }
    }

    private sealed class TeleportClickViewEvaluation
    {
        public TeleportClickView? View { get; init; }
        public double RequiredVisibleRadius { get; init; }
        public double ZoomLevel { get; init; }
        public double ClickX { get; init; }
        public double ClickY { get; init; }
        public string FailureReason { get; init; } = "";

        public bool IsReady => View != null;
    }

    private enum TeleportPanelResult
    {
        Waiting,    // There is no send button and no matching candidates: continue to wait.
        Confirmed,  // Teleport confirmed or left the map
        RetryPoint  // Inactive/Punctuation/Invalid Candidate: Need to click on the map again
    }

    private readonly record struct MapMoveState(
        Point2f CenterPoint,
        double XOffset,
        double YOffset,
        double MouseDeltaX,
        double MouseDeltaY,
        double MouseDistance)
    {
        public MapMoveState ScaleMouseDelta(double scale)
        {
            return this with
            {
                MouseDeltaX = MouseDeltaX * scale,
                MouseDeltaY = MouseDeltaY * scale,
                MouseDistance = MouseDistance * scale
            };
        }
    }

    /// <summary>
    /// Create transfer task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="ct">Cancel token</param>
    internal TpTask(GameRuntime runtime, AllConfig config, CancellationToken ct)
    {
        _runtime = runtime;
        _config = config;
        // Construction period snapshot: The instance life cycle is within the running environment, and the snapshot will not expire
        _captureRect = runtime.SystemInfo.ScaleMax1080PCaptureRect;
        _zoomOutMax1080PRatio = runtime.SystemInfo.ZoomOutMax1080PRatio;
        _tpConfig = config.TpConfig;
        _mapMatchingMethod = config.PathingConditionConfig.MapMatchingMethod;
        _blessingOfTheWelkinMoonTask = new BlessingOfTheWelkinMoonTask(runtime);
        this.ct = ct;
        _assets = QuickTeleportAssets.Get(_captureRect.Width, _captureRect.Height);
        _gameLanguage = config.OtherConfig.GameCultureInfoName;
    }

    private RecognitionObject GetQuickTeleportRecognitionObject(string objectName)
    {
        return RecognitionAssets.Get("QuickTeleport", objectName, _runtime.SystemInfo);
    }

    private static RecognitionObject GetQuickTeleportRecognitionObject(string objectName, Region region)
    {
        return RecognitionAssets.Get("QuickTeleport", objectName, region);
    }

    /// <summary>
    /// Teleport to the Seven Heavens Statue
    /// </summary>
    public async Task TpToStatueOfTheSeven()
    {
        await CheckInBigMapUi();

        string? country = _tpConfig.ReviveStatueOfTheSevenCountry;
        string? area = _tpConfig.ReviveStatueOfTheSevenArea;
        double x = _tpConfig.ReviveStatueOfTheSevenPointX;
        double y = _tpConfig.ReviveStatueOfTheSevenPointY;
        GiTpPosition revivePoint = _tpConfig.ReviveStatueOfTheSeven ?? GetNearestGoddess(x, y);
        if (_tpConfig.IsReviveInNearestStatueOfTheSeven)
        {
            var center = GetBigMapCenterPoint(MapTypes.Teyvat.ToString());
            var giTpPoint = GetNearestGoddess(center.X, center.Y);
            country = giTpPoint.Country;
            area = giTpPoint.Level1Area;
            x = giTpPoint.X;
            y = giTpPoint.Y;
            revivePoint = giTpPoint;
        }

        Logger.LogInformation("Will be teleported to {country} {area} Seven Heavens Statue", country, area);
        await Tp(x, y, MapTypes.Teyvat.ToString(), false);
        if (_tpConfig.ShouldMove || _tpConfig.IsReviveInNearestStatueOfTheSeven)
        {
            (x, y) = GetClosestPoint(revivePoint.TranX, revivePoint.TranY, x, y, 5);
            var waypoint = new Waypoint
            {
                X = x,
                Y = y,
                Type = WaypointType.Path.Code,
                MoveMode = MoveModeEnum.Walk.Code
            };
            var waypointForTrack = new WaypointForTrack(waypoint, nameof(MapTypes.Teyvat), _mapMatchingMethod);
            await new PathExecutor(_runtime, _config, ct).MoveTo(waypointForTrack);
            InputHub.Foreground.SimulateAction(GIActions.Drop);
        }

        await _runtime.Delay((int)(_tpConfig.HpRestoreDuration * 1000), ct);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tranX"> X coordinate of the point actually reached after teleportation </param>
    /// <param name="tranY"> Y coordinate of the point actually reached after teleportation </param>
    /// <param name="x"> Transfer point X coordinate </param>
    /// <param name="y"> Transfer point Y coordinate </param>
    /// <param name="d"> Expected final distance from the transfer point </param>
    /// <returns>  </returns>
    private static (double X, double Y) GetClosestPoint(double tranX, double tranY, double x, double y, double d)
    {
        double dx = x - tranX;
        double dy = y - tranY;
        double distanceSquared = dx * dx + dy * dy;
        double distance = Math.Sqrt(distanceSquared);
        d = d > 0 ? d : 0;
        if (distance < d)
        {
            return (tranX, tranY);
        }

        double ratio = d / distance;
        double px = (x - dx * ratio);
        double py = (y - dy * ratio);
        return (px, py);
    }

    /// <summary>
    /// Get the seven-day statue closest to x, y
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    private GiTpPosition GetNearestGoddess(double x, double y)
    {
        GiTpPosition? nearestGiTpPosition = null;
        double minDistance = double.MaxValue;
        foreach (var (_, goddessPosition) in MapLazyAssets.Get().GoddessPositions)
        {
            var distance = Math.Sqrt(Math.Pow(goddessPosition.X - x, 2) + Math.Pow(goddessPosition.Y - y, 2));
            if (distance < minDistance)
            {
                minDistance = distance;
                nearestGiTpPosition = goddessPosition;
            }
        }

        // Get the nearest idol location
        return nearestGiTpPosition ?? throw new InvalidOperationException("The nearest Seven Heavens Statue was not found");
    }

    /// <summary>
    ///Release all keys and open the big map interface
    /// </summary>
    /// <param name="retryCount">Number of retries</param>
    public async Task OpenBigMapUi(int retryCount = 3, string? mapName = null)
    {
        for (var i = 0; i < retryCount; i++)
        {
            try
            {
                // Release all keys before opening the map
                InputHub.ReleaseAll();
                await _runtime.Delay(GetTeleportOperationDelay(20), ct);
                await CheckInBigMapUi(mapName);
                return;
            }
            catch (Exception e) when (IsTaskStopException(e))
            {
                throw;
            }
            catch (Exception)
            {
                if (retryCount > 1)
                {
                    await _blessingOfTheWelkinMoonTask.Start(ct);
                }

                if (i + 1 >= retryCount)
                {
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// Teleport to the nearest teleport point at the specified coordinates through the big map, and then move to the specified coordinates
    /// </summary>
    /// <param name="tpX"></param>
    /// <param name="tpY"></param>
    /// <param name="mapName">Independent map name</param>
    /// <param name="force">Force automatic transmission based on the current tpX, tpY coordinates </param>
    private async Task<(double, double)> TpOnce(
        double tpX,
        double tpY,
        string mapName = "Teyvat",
        bool force = false)
    {
        ClearRememberedAreaSwitchCenterPoint();

        // 1. Confirm in the map interface and switch back to the surface layer at the teleportation entrance
        await OpenBigMapUi(1, mapName);
        await SwitchToGroundMapLayerIfNeeded();

        var target = ResolveTeleportTarget(tpX, tpY, mapName, force);
        LogTeleportTarget(target);
        await SwitchToTeleportTargetMap(target);

        var clickView = await PrepareTeleportClickView(target);
        var fallbackCandidate = ClickTeleportTargetMapPoint(target, clickView);
        await ClickTpPointAfterMapPointSelected(target, fallbackCandidate);
        await WaitForTeleportCompletion();

        s_lastSuccessfulTeleportMapName = target.MapName;
        return (target.X, target.Y);
    }

    private TeleportTargetContext ResolveTeleportTarget(double tpX, double tpY, string mapName, bool force)
    {
        var nTpPoints = GetNearestNTpPoints(tpX, tpY, mapName, 2);
        var targetTp = nTpPoints[0];
        var nearTp = nTpPoints[1];
        var (x, y, country) = force ? (tpX, tpY, null) : (targetTp.X, targetTp.Y, targetTp.Country);
        var distanceToNear = Math.Sqrt(Math.Pow(targetTp.X - nearTp.X, 2) + Math.Pow(targetTp.Y - nearTp.Y, 2));

        return new TeleportTargetContext
        {
            MapName = mapName,
            Force = force,
            RequestX = tpX,
            RequestY = tpY,
            TargetTp = targetTp,
            NearTp = nearTp,
            X = x,
            Y = y,
            Country = country,
            DistanceToNear = distanceToNear,
            FinalClickZoomLevel = GetTeleportFinalClickZoomLevel(distanceToNear, mapName),
        };
    }

    private static void LogTeleportTarget(TeleportTargetContext target)
    {
        Logger.LogInformation(
            "Start transmission: {Target}",
            GetTeleportTargetLogText(target));
    }

    private static string GetTeleportTargetLogText(TeleportTargetContext target)
    {
        var tp = target.TargetTp;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(tp.Country))
        {
            parts.Add(tp.Country);
        }

        parts.AddRange(tp.Areas.Where(area => !string.IsNullOrWhiteSpace(area)));
        var location = parts.Count > 0
            ? string.Join(" / ", parts.Distinct())
            : GetMapDisplayName(target.MapName);
        var pointName = GetTeleportPointDisplayName(tp);
        var text = $"{location} - {pointName}";
        return text;
    }

    private static string GetTeleportPointDisplayName(GiTpPosition tp)
    {
        var typeName = GetTeleportTypeDisplayName(tp.Type);
        var name = tp.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, typeName, StringComparison.Ordinal))
        {
            return typeName;
        }

        return $"{typeName}「{name}」";
    }

    private static string GetTeleportTypeDisplayName(string? type)
    {
        return type switch
        {
            "TeleportWaypoint" => "teleport anchor",
            "Goddess" => "Seven Heavenly Gods Statue",
            "OneTimeDomain" => "One-time secret realm",
            "BlessDomain" => "Consecrated Mystery",
            "ForgeryDomain" => "Martial Arts Secret Realm",
            "MasteryDomain" => "Master the Secret Realm",
            "TrounceDomain" => "field of conquest",
            "NatlanObsidianTotemPole" => "Obsidian Totem Pole",
            "NodKraiMeetingPoint" => "nodkalai assembly hall",
            "SnezhnayaMeetingPoint" => "winter gathering place",
            "Novokitezhgrad" => "new city",
            "Train" => "train",
            "TheCatsTail" => "Cat Tail Tavern",
            "StygianOnslaught" => "Danger in the Underworld",
            "Other" => "Special point",
            null or "" => "Teleport point",
            _ => type
        };
    }

    private static string GetMapDisplayName(string mapName)
    {
        return MapTypesExtensions.ParseFromName(mapName).GetDescription();
    }

    private async Task SwitchToTeleportTargetMap(TeleportTargetContext target)
    {
        if (target.MapName == MapTypes.Teyvat.ToString())
        {
            if (!string.IsNullOrWhiteSpace(target.Country) && ShouldForceSwitchFromIndependentMapToTeyvat())
            {
                await SwitchArea(target.Country);
                return;
            }

            await SwitchRecentlyCountryMap(target.X, target.Y, target.Country);
        }
        else
        {
            var areaName = MapTypesExtensions.ParseFromName(target.MapName).GetDescription();
            // Independent maps (ancient holy mountains, layer rocks, etc.): The last successful transfer has been skipped on this map to avoid repeatedly opening the area list for continuous transfers on the same map.
            if (string.Equals(s_lastSuccessfulTeleportMapName, target.MapName, StringComparison.Ordinal))
            {
                return;
            }

            await SwitchArea(areaName);
        }
    }

    private static bool ShouldForceSwitchFromIndependentMapToTeyvat()
    {
        return !string.IsNullOrEmpty(s_lastSuccessfulTeleportMapName) &&
               !string.Equals(s_lastSuccessfulTeleportMapName, MapTypes.Teyvat.ToString(), StringComparison.Ordinal);
    }

    private async Task<TeleportClickView> PrepareTeleportClickView(TeleportTargetContext target)
    {
        return await PrepareTeleportClickView(
            target.MapName,
            target.TargetTp,
            target.X,
            target.Y,
            target.FinalClickZoomLevel);
    }

    private async Task<TeleportClickView> PrepareTeleportClickView(
        string mapName,
        GiTpPosition? targetTp,
        double targetX,
        double targetY,
        double finalZoomLevel)
    {
        var moveZoomAdjusted = false;
        var stopAtDisplayZoomLevel = false;
        TeleportClickViewEvaluation? lastEvaluation = null;
        for (var retryCount = 0; retryCount <= TeleportClickableAreaRetryCount; retryCount++)
        {
            var evaluation = EvaluateTeleportClickView(mapName, targetTp, targetX, targetY);
            lastEvaluation = evaluation;
            if (evaluation.View != null)
            {
                var targetFinalZoomLevel = ClampTeleportFinalZoomLevel(finalZoomLevel, mapName);
                if (stopAtDisplayZoomLevel || !ShouldAdjustTeleportFinalZoom(evaluation.View, targetFinalZoomLevel))
                {
                    return evaluation.View;
                }

                if (!IsTeleportClickViewSafeAfterZoom(evaluation.View, targetFinalZoomLevel))
                {
                    await MoveTeleportTargetTowardZoomCenter(evaluation.View);
                    await _runtime.Delay(TeleportClickableAreaRetryDelayMs, ct);
                    continue;
                }

                var adjustedZoomLevel = await AdjustTeleportZoomLevelTo(targetFinalZoomLevel);
                if (!IsZoomCloseEnough(adjustedZoomLevel, targetFinalZoomLevel))
                {
                    if (!IsTeleportPointDisplayZoomLevelReached(adjustedZoomLevel, mapName))
                    {
                        var displayTpPointZoomLevel = GetDisplayTpPointZoomLevel(mapName);
                        Logger.LogWarning(
                            "The map zoom has not reached the teleport point display level, and the click has been skipped: zoom={ZoomLevel:0.00} required<={RequiredZoomLevel:0.00}",
                            adjustedZoomLevel,
                            displayTpPointZoomLevel);
                        throw new TpPointNotActivate("The map zoom does not reach the teleport point display level");
                    }

                    stopAtDisplayZoomLevel = true;
                }

                continue;
            }


            if (retryCount >= TeleportClickableAreaRetryCount)
            {
                Logger.LogWarning(
                    "The target teleportation point has not moved to the clickable area and the transmission failed: click=({ClickX:0.0},{ClickY:0.0}) radius={Radius:0.0} zoom={ZoomLevel:0.00} reason={Reason}",
                    lastEvaluation?.ClickX ?? 0,
                    lastEvaluation?.ClickY ?? 0,
                    lastEvaluation?.RequiredVisibleRadius ?? 0,
                    lastEvaluation?.ZoomLevel ?? GetCurrentBigMapZoomLevel(),
                    lastEvaluation?.FailureReason ?? "unknown");
                throw new Exception("The target transfer point is located in an unclickable area and the transfer failed.");
            }

            if (!moveZoomAdjusted)
            {
                moveZoomAdjusted = true;
                if (await AdjustInitialTeleportMoveZoomLevel(mapName, targetX, targetY))
                {
                    continue;
                }
            }

            await MoveMapToTeleportClickArea(targetX, targetY, mapName, evaluation.RequiredVisibleRadius);
            await _runtime.Delay(TeleportClickableAreaRetryDelayMs, ct);
        }

        throw new Exception("The target transfer point is located in an unclickable area and the transfer failed.");
    }

    private TeleportClickViewEvaluation EvaluateTeleportClickView(
        string mapName,
        GiTpPosition? targetTp,
        double targetX,
        double targetY)
    {
        var zoomLevel = GetCurrentBigMapZoomLevel();
        Rect bigMapInAllMapRect;
        try
        {
            bigMapInAllMapRect = GetBigMapRect(mapName);
        }
        catch
        {
            return new TeleportClickViewEvaluation
            {
                ZoomLevel = zoomLevel,
                FailureReason = "Large map range recognition failed"
            };
        }

        var (clickX, clickY) = ConvertToGameRegionPosition(mapName, bigMapInAllMapRect, targetX, targetY);
        var nearestNeighborScreenDistance = GetNearestNeighborScreenDistance(
            mapName,
            bigMapInAllMapRect,
            targetTp,
            targetX,
            targetY,
            clickX,
            clickY);
        var searchRadius = GetNearbyMapIconPatternSearchRadius(nearestNeighborScreenDistance);
        var requiredVisibleRadius = GetTeleportClickRequiredVisibleRadius(nearestNeighborScreenDistance, searchRadius);
        if (!bigMapInAllMapRect.Contains(targetX, targetY))
        {
            return new TeleportClickViewEvaluation
            {
                RequiredVisibleRadius = requiredVisibleRadius,
                ZoomLevel = zoomLevel,
                ClickX = clickX,
                ClickY = clickY,
                FailureReason = "The target is not in the current map field of view"
            };
        }

        if (!IsGameRegionPointInClickableArea(clickX, clickY, requiredVisibleRadius))
        {
            return new TeleportClickViewEvaluation
            {
                RequiredVisibleRadius = requiredVisibleRadius,
                ZoomLevel = zoomLevel,
                ClickX = clickX,
                ClickY = clickY,
                FailureReason = "The target is in a non-clickable area"
            };
        }

        return new TeleportClickViewEvaluation
        {
            View = new TeleportClickView
            {
                MapName = mapName,
                BigMapInAllMapRect = bigMapInAllMapRect,
                TargetX = targetX,
                TargetY = targetY,
                ClickX = clickX,
                ClickY = clickY,
                ZoomLevel = zoomLevel,
                NearestNeighborScreenDistance = nearestNeighborScreenDistance,
                SearchRadius = searchRadius,
                RequiredVisibleRadius = requiredVisibleRadius,
            },
            RequiredVisibleRadius = requiredVisibleRadius,
            ZoomLevel = zoomLevel,
            ClickX = clickX,
            ClickY = clickY,
        };
    }

    private bool ShouldAdjustTeleportFinalZoom(TeleportClickView clickView, double targetZoomLevel)
    {
        if (!_tpConfig.MapZoomEnabled)
        {
            return false;
        }

        if (!IsTeleportPointDisplayZoomLevelReached(clickView.ZoomLevel, clickView.MapName))
        {
            return true;
        }

        if (!IsFinite(clickView.NearestNeighborScreenDistance) || clickView.NearestNeighborScreenDistance <= 0)
        {
            return false;
        }

        var minNeighborScreenDistance = TeleportFinalZoomMinNeighborScreenDistance * _zoomOutMax1080PRatio;
        if (clickView.NearestNeighborScreenDistance >= minNeighborScreenDistance)
        {
            return false;
        }

        if (clickView.ZoomLevel <= targetZoomLevel + _tpConfig.PrecisionThreshold)
        {
            return false;
        }

        return !IsZoomCloseEnough(clickView.ZoomLevel, targetZoomLevel);
    }

    private bool IsTeleportPointDisplayZoomLevelReached(double zoomLevel, string mapName)
    {
        return IsFinite(zoomLevel) &&
               zoomLevel <= GetDisplayTpPointZoomLevel(mapName) + _tpConfig.PrecisionThreshold;
    }

    private bool IsTeleportClickViewSafeAfterZoom(TeleportClickView clickView, double targetZoomLevel)
    {
        var (predictedClickX, predictedClickY) = PredictTeleportClickPositionAfterZoom(clickView, targetZoomLevel);
        var predictedRequiredVisibleRadius = GetTeleportRequiredVisibleRadiusAfterZoom(clickView, targetZoomLevel);
        return IsGameRegionPointInClickableArea(predictedClickX, predictedClickY, predictedRequiredVisibleRadius);
    }

    private (double ClickX, double ClickY) PredictTeleportClickPositionAfterZoom(TeleportClickView clickView, double targetZoomLevel)
    {
        if (!IsFinite(clickView.ZoomLevel) || !IsFinite(targetZoomLevel) || targetZoomLevel <= 0)
        {
            return (clickView.ClickX, clickView.ClickY);
        }

        var scale = clickView.ZoomLevel / targetZoomLevel;
        var centerX = _captureRect.Width / 2d;
        var centerY = _captureRect.Height / 2d;
        return (
            centerX + (clickView.ClickX - centerX) * scale,
            centerY + (clickView.ClickY - centerY) * scale);
    }

    private double GetTeleportRequiredVisibleRadiusAfterZoom(TeleportClickView clickView, double targetZoomLevel)
    {
        if (!IsFinite(clickView.ZoomLevel) ||
            !IsFinite(targetZoomLevel) ||
            targetZoomLevel <= 0 ||
            !IsFinite(clickView.NearestNeighborScreenDistance) ||
            clickView.NearestNeighborScreenDistance <= 0)
        {
            return clickView.RequiredVisibleRadius;
        }

        var scale = clickView.ZoomLevel / targetZoomLevel;
        var predictedNeighborScreenDistance = clickView.NearestNeighborScreenDistance * scale;
        var predictedSearchRadius = GetNearbyMapIconPatternSearchRadius(predictedNeighborScreenDistance);
        return GetTeleportClickRequiredVisibleRadius(predictedNeighborScreenDistance, predictedSearchRadius);
    }

    private async Task MoveTeleportTargetTowardZoomCenter(TeleportClickView clickView)
    {
        var centerX = _captureRect.Width / 2d;
        var centerY = _captureRect.Height / 2d;
        var moveMouseX = (int)Math.Round(centerX - clickView.ClickX);
        var moveMouseY = (int)Math.Round(centerY - clickView.ClickY);
        if (Math.Abs(moveMouseX) < 3 && Math.Abs(moveMouseY) < 3)
        {
            return;
        }

        await MouseMoveMap(
            GetDisplayScaleAdjustedMouseDelta(moveMouseX),
            GetDisplayScaleAdjustedMouseDelta(moveMouseY));
    }

    private async Task<bool> AdjustInitialTeleportMoveZoomLevel(string mapName, double targetX, double targetY)
    {
        if (!_tpConfig.MapZoomEnabled)
        {
            return false;
        }

        var currentZoomLevel = GetCurrentBigMapZoomLevel();
        MapMoveState moveState;
        if (TryGetRememberedAreaSwitchCenterPoint(mapName, out var rememberedCenterPoint))
        {
            moveState = GetMoveMapState(rememberedCenterPoint, targetX, targetY, currentZoomLevel);
        }
        else if (!TryGetRecognizedMoveMapState(
                     mapName,
                     targetX,
                     targetY,
                     currentZoomLevel,
                     out moveState))
        {
            return false;
        }

        var targetZoomLevel = GetInitialTeleportMoveZoomLevel(currentZoomLevel, moveState.MouseDistance);
        if (IsZoomCloseEnough(currentZoomLevel, targetZoomLevel))
        {
            return false;
        }

        await AdjustMapZoomLevel(currentZoomLevel, targetZoomLevel);
        return true;
    }

    private double GetInitialTeleportMoveZoomLevel(double currentZoomLevel, double moveMouseDistance)
    {
        if (!IsFinite(moveMouseDistance) || moveMouseDistance <= _tpConfig.MapZoomOutDistance)
        {
            return currentZoomLevel;
        }

        var targetZoomLevel = currentZoomLevel * moveMouseDistance / _tpConfig.MapZoomOutDistance;
        return ClampTeleportZoomLevel(targetZoomLevel);
    }

    private async Task<double> AdjustTeleportZoomLevelTo(double targetZoomLevel)
    {
        var currentZoomLevel = GetCurrentBigMapZoomLevel();
        if (!_tpConfig.MapZoomEnabled)
        {
            return currentZoomLevel;
        }

        await AdjustMapZoomLevel(currentZoomLevel, targetZoomLevel);
        return GetCurrentBigMapZoomLevel();
    }

    private AbsoluteMapClickCandidate? ClickTeleportTargetMapPoint(
        TeleportTargetContext target,
        TeleportClickView clickView)
    {

        using var clickCapture = _runtime.CaptureToRectArea();
        if (TryGetAbsoluteTeleportClickPosition(
                clickCapture,
                target,
                clickView,
                out var clickX,
                out var clickY,
                out var failureReason,
                out var failure))
        {
            clickCapture.ClickTo(clickX, clickY);
            return null;
        }

        // When the distance between the correction point and the adjacent teleport point is not sufficient to safely distinguish it, the uncorrected original point is tried first.
        // If the panel does not appear, the caller will fall back to the calculated candidate correction points without moving the map.
        if (failure == AbsoluteMapClickFailure.NeighborSafetyDistance)
        {
            clickCapture.ClickTo(clickView.ClickX, clickView.ClickY);
            return new AbsoluteMapClickCandidate(clickX, clickY);
        }

        Logger.LogWarning("Absolute coordinate positioning of target teleport point failed: {Reason}", failureReason);
        throw new TpPointNotActivate(failureReason);
    }

    private double GetTeleportFinalClickZoomLevel(double nearestTpDistance, string mapName)
    {
        var targetZoomLevel = Math.Max(nearestTpDistance / TeleportFinalZoomDistanceFactor, MinTeleportZoomLevel);
        return ClampTeleportFinalZoomLevel(targetZoomLevel, mapName);
    }

    private double GetTeleportTravelZoomLevel()
    {
        return GetTeleportMaxZoomLevel();
    }

    private static double GetTeleportMaxZoomLevel()
    {
        return TeleportMaxZoomLevel;
    }

    private double ClampTeleportZoomLevel(double zoomLevel)
    {
        return Math.Clamp(zoomLevel, MinTeleportZoomLevel, GetTeleportMaxZoomLevel());
    }

    private static double ClampTeleportFinalZoomLevel(double zoomLevel, string mapName)
    {
        return Math.Clamp(zoomLevel, MinTeleportZoomLevel, GetDisplayTpPointZoomLevel(mapName));
    }

    private double GetCurrentBigMapZoomLevel()
    {
        using var capture = _runtime.CaptureToRectArea();
        return GetBigMapZoomLevel(capture);
    }

    private async Task ClickTpPointAfterMapPointSelected(
        TeleportTargetContext target,
        AbsoluteMapClickCandidate? fallbackCandidate)
    {
        // After clicking on the map, wait for the right panel: transfer button, candidate list, or inactive point/punctuation details.
        if (await WaitForTeleportPanelAndConfirm(target.TargetTp))
        {
            return;
        }

        if (fallbackCandidate is { } candidate)
        {
            // If the original point and the candidate point are different, you are allowed to go back once; there is no need to recalculate and click the same point repeatedly.
            ClickAbsoluteMapCandidate(candidate);
            if (await WaitForTeleportPanelAndConfirm(target.TargetTp))
            {
                return;
            }

        }

        // The panel never appears: click empty, or click on an inactive point/punctuation point and no interactive panel pops up.
        throw new TeleportPanelNotOpenedException("The interactive panel does not appear after clicking the teleport point. It may be that the teleport point is not activated.");
    }

    private async Task<bool> WaitForTeleportPanelAndConfirm(GiTpPosition? targetTp)
    {
        var configuredDelay = _config.QuickTeleportConfig.WaitTeleportPanelDelay;
        var configuredWait = Math.Clamp(configuredDelay <= 0 ? 50 : configuredDelay, 50, 300);
        var maxAttemptCount = (int)Math.Ceiling(Math.Max(900, configuredWait * 18) / 80d);

        // After clicking on the map, give the teleport panel on the right some time to pop up before starting to check the teleport button/candidate list.
        var initialDelayMs = Math.Max(200, Math.Clamp(configuredDelay, 0, 500));
        if (initialDelayMs > 0)
        {
            await _runtime.Delay(initialDelayMs, ct);
        }

        for (var attempt = 0; attempt < maxAttemptCount; attempt++)
        {
            using var teleportCapture = _runtime.CaptureToRectArea();
            var result = await HandleTeleportPanel(teleportCapture, targetTp);
            switch (result)
            {
                case TeleportPanelResult.Confirmed:
                    return true;
                case TeleportPanelResult.RetryPoint:
                    // If the click reaches an inactive point/punctuation point, or the candidate click does not take effect, it is left to the caller to change the point.
                    return false;
                case TeleportPanelResult.Waiting:
                    // There is neither a transmit button nor a valid candidate in this frame, so polling continues.
                    break;
            }

            if (attempt + 1 < maxAttemptCount)
            {
                await _runtime.Delay(80, ct);
            }
        }

        return false;
    }

    private void ClickAbsoluteMapCandidate(AbsoluteMapClickCandidate candidate)
    {
        using var clickCapture = _runtime.CaptureToRectArea();
        clickCapture.ClickTo(candidate.ClickX, candidate.ClickY);
    }

    private double GetNearestNeighborScreenDistance(
        string mapName,
        Rect bigMapInAllMapRect,
        GiTpPosition? targetTp,
        double targetX,
        double targetY,
        double targetClickX,
        double targetClickY)
    {
        if (targetTp == null || !MapLazyAssets.Get().ScenesDic.TryGetValue(mapName, out var scene))
        {
            return double.NaN;
        }

        var nearestNeighbor = scene.Points
            .Where(tp => !string.Equals(tp.Id, targetTp.Id, StringComparison.Ordinal))
            .OrderBy(tp => Math.Pow(tp.X - targetX, 2) + Math.Pow(tp.Y - targetY, 2))
            .FirstOrDefault();
        if (nearestNeighbor == null)
        {
            return double.NaN;
        }

        var (nearClickX, nearClickY) = ConvertToGameRegionPosition(mapName, bigMapInAllMapRect, nearestNeighbor.X, nearestNeighbor.Y);
        return GetDistance(targetClickX, targetClickY, nearClickX, nearClickY);
    }

    /// <summary>
    ///     Check whether the transfer is completed, wait if it is not completed
    /// </summary>
    private async Task WaitForTeleportCompletion()
    {
        var observedLoadingState = false;
        var consecutiveNonUiChecks = 0;
        var consecutiveMainUiChecks = 0;
        var blessingCheckCountdown = 10;
        for (var attempt = 0; attempt < 600; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var capture = _runtime.CaptureToRectArea();
            using var ownedCapture = capture;
            var isInMainUi = Bv.IsInMainUi(capture);

            if (isInMainUi)
            {
                consecutiveNonUiChecks = 0;
                if (observedLoadingState &&
                    attempt >= 10 &&
                    ++consecutiveMainUiChecks >= 1)
                {
                    Logger.LogInformation("Transmission completed");
                    return;
                }
            }
            else
            {
                consecutiveMainUiChecks = 0;
                if (!observedLoadingState)
                {
                    var isInBigMapUi = Bv.IsInBigMapUi(capture);

                    // The black screen, white screen or loading interface that appears after the map is closed does not belong to the big map and the main interface.
                    // This intermediate state must be observed first to avoid mistaking the main interface that appears briefly before the transfer is complete.
                    consecutiveNonUiChecks = isInBigMapUi ? 0 : consecutiveNonUiChecks + 1;
                    observedLoadingState = consecutiveNonUiChecks >= 1;
                }
            }
            if (attempt + 1 >= 600)
            {
                break;
            }

            await _runtime.Delay(100, ct);
            if (blessingCheckCountdown > 0)
            {
                blessingCheckCountdown--;
            }

            // The monthly card pushed while the big map is open will be displayed directly after the transfer, resulting in the completion of the transfer not being detected.
            if (observedLoadingState && !isInMainUi && blessingCheckCountdown == 0)
            {
                await _blessingOfTheWelkinMoonTask.Start(ct);
                ct.ThrowIfCancellationRequested();
                blessingCheckCountdown = 10;
            }
        }

        Logger.LogWarning("The transmission wait timed out, please change the computer.");
    }

    private bool IsGameRegionPointInClickableArea(double clickX, double clickY, double requiredVisibleRadius = 0)
    {
        var safeMargin = MapClickSafeMargin * _zoomOutMax1080PRatio;
        var requiredRadius = Math.Max(0, requiredVisibleRadius);
        var edgeMargin = safeMargin + requiredRadius;

        // Mask the UI occlusion area in the upper left corner; if you need to identify surrounding icons, make sure the visible radius around the target point is also released.
        if (clickX < MapUiForbiddenAreaWidth * _zoomOutMax1080PRatio + requiredRadius
            && clickY < MapUiForbiddenAreaHeight * _zoomOutMax1080PRatio + requiredRadius)
        {
            return false;
        }

        if (clickX < edgeMargin
            || clickY < edgeMargin
            || clickX > _captureRect.Width - edgeMargin
            || clickY > _captureRect.Height - edgeMargin)
        {
            return false;
        }

        return true;
    }

    private static double GetTeleportClickRequiredVisibleRadius(double nearestNeighborScreenDistance, double searchRadius)
    {
        if (!IsFinite(nearestNeighborScreenDistance) || nearestNeighborScreenDistance <= 0)
        {
            return 0;
        }

        return Math.Max(0, searchRadius);
    }

    private bool TryGetClickableTargetPosition(
        string mapName,
        double x,
        double y,
        double requiredVisibleRadius,
        out Rect bigMapInAllMapRect,
        out double clickX,
        out double clickY)
    {
        bigMapInAllMapRect = default;
        clickX = 0;
        clickY = 0;

        try
        {
            bigMapInAllMapRect = GetBigMapRect(mapName);
            if (!bigMapInAllMapRect.Contains(x, y))
            {
                return false;
            }

            (clickX, clickY) = ConvertToGameRegionPosition(mapName, bigMapInAllMapRect, x, y);
            if (!IsGameRegionPointInClickableArea(clickX, clickY, requiredVisibleRadius))
            {
                return false;
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Convert the coordinates of the teleport point to the coordinates that need to be clicked in the form
    /// </summary>
    /// <param name="mapName"></param>
    /// <param name="bigMapInAllMapRect">The rectangular position of the large map in the entire game map (Genshin Impact coordinate system) </param>
    /// <param name="x">Transfer point x coordinate (Genshin Impact coordinate system) </param>
    /// <param name="y">Transfer point y coordinate (Genshin Impact coordinate system) </param>
    /// <returns></returns>
    private (double clickX, double clickY) ConvertToGameRegionPosition(string mapName, Rect bigMapInAllMapRect, double x, double y)
    {
        var map = MapManager.GetMap(mapName, _mapMatchingMethod);
        var (picX, picY) = map.ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f((float)x, (float)y));
        var picRect = map.ConvertGenshinMapCoordinatesToImageCoordinates(bigMapInAllMapRect);
        var clickX = (picX - picRect.X) / picRect.Width * _captureRect.Width;
        var clickY = (picY - picRect.Y) / picRect.Height * _captureRect.Height;
        return (clickX, clickY);
    }

    public async Task CheckInBigMapUi(string? mapName = null)
    {
        // If the attempt to open the map fails, return to the main interface and try to open the map again.
        if (!await TryToOpenBigMapUi(mapName))
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
            await _runtime.Delay(500, ct);
            if (!await TryToOpenBigMapUi(mapName))
            {
                throw new RetryException("Failed to open the big map. Please check whether the 'Open Map' key setting in the key binding is consistent with the one in the Genshin Impact game!");
            }
        }
    }

    /// <summary>
    /// Try to open the map interface
    /// </summary>
    private async Task<bool> TryToOpenBigMapUi(string? mapName)
    {
        if (IsInBigMapUi())
        {
            return true;
        }

        InputHub.Foreground.SimulateAction(GIActions.OpenMap);
        await _runtime.Delay(100, ct);
        var opened = await WaitForBigMapUiAppear(
            string.Equals(mapName, MapTypes.MoonCanon.ToString(), StringComparison.Ordinal) ? 100 : 63);
        return opened;
    }

    private bool IsInBigMapUi()
    {
        using var capture = _runtime.CaptureToRectArea();
        return Bv.IsInBigMapUi(capture);
    }

    private async Task<bool> WaitForBigMapUiAppear(int maxAttemptCount)
    {
        for (var attempt = 0; attempt < maxAttemptCount; attempt++)
        {
            if (IsInBigMapUi())
            {
                return true;
            }

            if (attempt + 1 < maxAttemptCount)
            {
                await _runtime.Delay(80, ct);
            }
        }

        return false;
    }


    public async Task<(double, double)> Tp(double tpX, double tpY, string mapName = "Teyvat", bool force = false)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TeleportTimeoutMs);
        try
        {
            return await new TpTask(_runtime, _config, timeoutCts.Token).TpWithRetries(tpX, tpY, mapName, force);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"A single transmission exceeds{TeleportTimeoutMs / 1000}Second", e);
        }
    }

    private async Task<(double, double)> TpWithRetries(double tpX, double tpY, string mapName, bool force)
    {
        for (var i = 0; i < 3; i++)
        {
            try
            {
                return await TpOnce(tpX, tpY, mapName, force);
            }
            catch (TeleportPanelNotOpenedException e)
            {
                // No panel appears after clicking within the same field of view, and retrying will only result in clicking the same location repeatedly.
                
                // If an exception is thrown, press ESC to exit the big map to avoid affecting subsequent path tracking tasks.
                InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                await _runtime.Delay(300, ct);
                
                throw;
            }
            catch (TpPointNotActivate e)
            {
                // The details panel of an inactive point will block subsequent map operations, so close it before trying again.
                // The last failure also needs to be cleaned up to avoid affecting the next task in the script group.
                InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                await _runtime.Delay(300, ct);
                // throw; // Do not throw an exception, continue to try again
                Logger.LogWarning(e.Message + "Try again");
            }
            catch (Exception e) when (IsTaskStopException(e))
            {
                throw;
            }
            catch (Exception e)
            {
                Logger.LogDebug(e, e.Message);
                Logger.LogWarning("Transmission exception" + e.Message);
                await _runtime.Delay(300, ct);
            }
        }

        throw new InvalidOperationException("Transmission failed");
    }

    /// <summary>
    /// Move the map to the specified teleport point location
    /// The movement may not be correct, so you can try this method again.
    /// </summary>
    /// <param name="x">Target x coordinate</param>
    /// <param name="y">Target y coordinate</param>
    /// <param name="mapName">Map name</param>
    /// <param name="finalZoomLevel">The minimum zoom level to reach the target point, only takes effect when MapZoomEnabled is True</param>
    public async Task MoveMapTo(double x, double y, string mapName, double finalZoomLevel = 2)
    {
        await MoveMapToCore(x, y, mapName, finalZoomLevel, true, 0);
    }

    /// <summary>
    /// Click on the specified coordinates on the large map.
    /// </summary>
    /// <remarks>
    /// First move the target to a clickable safe area,
    /// Then convert the Genshin Impact map coordinates to the game screenshot area coordinates and click.
    /// </remarks>
    /// <param name="x">Target x-coordinate. </param>
    /// <param name="y">Target y coordinate. </param>
    /// <param name="mapName">Large map name. </param>
    public async Task ClickMapPoint(double x, double y, string mapName)
    {
        await MoveMapTo(x, y, mapName);
        if (!TryGetClickableTargetPosition(mapName, x, y, 0, out _, out var clickX, out var clickY))
        {
            throw new Exception($"The target point has not moved to the clickable area: map={mapName}, target=({x:0.##},{y:0.##})");
        }

        using var clickCapture = _runtime.CaptureToRectArea();
        clickCapture.ClickTo(clickX, clickY);
    }

    private async Task MoveMapToTeleportClickArea(double x, double y, string mapName, double requiredVisibleRadius)
    {
        await MoveMapToCore(x, y, mapName, MinTeleportZoomLevel, false, requiredVisibleRadius);
    }

    private async Task MoveMapToCore(
        double x,
        double y,
        string mapName,
        double finalZoomLevel,
        bool allowZoom,
        double requiredVisibleRadius)
    {
        // Parameter initialization
        double minZoomLevel = ClampTeleportZoomLevel(finalZoomLevel);
        double maxZoomLevel = GetTeleportTravelZoomLevel();
        double currentZoomLevel = GetCurrentBigMapZoomLevel();
        int exceptionTimes = 0;
        var initialMoveState = await GetInitialMoveMapState(x, y, mapName, currentZoomLevel);
        var moveState = initialMoveState.MoveState;
        currentZoomLevel = initialMoveState.ZoomLevel;
        // Zoom out of the map to the appropriate zoom
        if (allowZoom && _tpConfig.MapZoomEnabled)
        {
            if (moveState.MouseDistance > _tpConfig.MapZoomOutDistance)
            {
                double targetZoomLevel = currentZoomLevel * moveState.MouseDistance / _tpConfig.MapZoomOutDistance;
                targetZoomLevel = Math.Min(targetZoomLevel, maxZoomLevel);
                await AdjustMapZoomLevel(currentZoomLevel, targetZoomLevel);
                double nextZoomLevel = GetCurrentBigMapZoomLevel();
                moveState = moveState.ScaleMouseDelta(currentZoomLevel / nextZoomLevel);
                currentZoomLevel = nextZoomLevel;
            }
        }

        // Start moving and zooming in on the map
        for (var iteration = 0; iteration < _tpConfig.MaxIterations; iteration++)
        {
            var targetClickable = TryGetClickableTargetPosition(mapName, x, y, requiredVisibleRadius, out var targetBigMapRect, out _, out _);
            if (targetClickable)
            {
                if (allowZoom && _tpConfig.MapZoomEnabled && currentZoomLevel > minZoomLevel + _tpConfig.PrecisionThreshold)
                {
                    await AdjustMapZoomLevel(currentZoomLevel, minZoomLevel);
                    currentZoomLevel = GetCurrentBigMapZoomLevel();
                    if (TryGetRecognizedMoveMapState(mapName, x, y, currentZoomLevel, out var recognizedState))
                    {
                        moveState = recognizedState;
                        exceptionTimes = 0;
                    }

                    if (!TryGetClickableTargetPosition(mapName, x, y, requiredVisibleRadius, out _, out _, out _))
                    {
                        continue;
                    }
                }

                break;
            }

            if (allowZoom && _tpConfig.MapZoomEnabled)
            {
                if (moveState.MouseDistance < _tpConfig.MapZoomInDistance)
                {
                    double targetZoomLevel = currentZoomLevel * moveState.MouseDistance / _tpConfig.MapZoomInDistance;
                    targetZoomLevel = Math.Max(targetZoomLevel, minZoomLevel);
                    if (currentZoomLevel > minZoomLevel + _tpConfig.PrecisionThreshold)
                    {
                        await AdjustMapZoomLevel(currentZoomLevel, targetZoomLevel);
                        double nextZoomLevel = GetCurrentBigMapZoomLevel();
                        moveState = moveState.ScaleMouseDelta(currentZoomLevel / nextZoomLevel);
                        currentZoomLevel = nextZoomLevel;
                    }
                }
            }

            // Very close to target point, no further adjustments
            if (moveState.MouseDistance < _tpConfig.Tolerance)
            {
                if (requiredVisibleRadius <= 0 ||
                    !TryGetMoveStateForTargetScreenPosition(
                        mapName,
                        targetBigMapRect,
                        x,
                        y,
                        _captureRect.Width / 2d,
                        _captureRect.Height / 2d,
                        currentZoomLevel,
                        out moveState) ||
                    moveState.MouseDistance < 3)
                {
                    break;
                }
            }

            int moveMouseX = (int)Math.Round(moveState.MouseDeltaX) * Math.Sign(moveState.XOffset);
            int moveMouseY = (int)Math.Round(moveState.MouseDeltaY) * Math.Sign(moveState.YOffset);
            // DpiScale is the Windows display scaling factor, actual dragging and prediction must use the same caliber.
            int effectiveMoveMouseX = GetDisplayScaleAdjustedMouseDelta(moveMouseX);
            int effectiveMoveMouseY = GetDisplayScaleAdjustedMouseDelta(moveMouseY);

            var mouseMoveResult = await MouseMoveMap(effectiveMoveMouseX, effectiveMoveMouseY);
            await _runtime.Delay(30, ct);

            // Calculate the theoretical coordinates after movement (inertial prediction)
            Point2f predictedPoint = moveState.CenterPoint + new Point2f(
                (float)(mouseMoveResult.SentDeltaX * currentZoomLevel / _tpConfig.MapScaleFactor),
                (float)(mouseMoveResult.SentDeltaY * currentZoomLevel / _tpConfig.MapScaleFactor));

            try
            {
                var newCenterPoint = GetPositionFromBigMap(mapName, predictedPoint); // Map center updated with loop

                // Calculate the deviation between the recognized coordinates and the predicted coordinates
                double jumpDistance = Math.Sqrt(Math.Pow(newCenterPoint.X - predictedPoint.X, 2) + Math.Pow(newCenterPoint.Y - predictedPoint.Y, 2));
                double expectedMoveLen = Math.Sqrt(mouseMoveResult.SentDeltaX * mouseMoveResult.SentDeltaX + mouseMoveResult.SentDeltaY * mouseMoveResult.SentDeltaY) * currentZoomLevel / _tpConfig.MapScaleFactor;
                double predictedDeltaX = predictedPoint.X - moveState.CenterPoint.X;
                double predictedDeltaY = predictedPoint.Y - moveState.CenterPoint.Y;
                double actualDeltaX = newCenterPoint.X - moveState.CenterPoint.X;
                double actualDeltaY = newCenterPoint.Y - moveState.CenterPoint.Y;
                double actualMoveLen = Math.Sqrt(actualDeltaX * actualDeltaX + actualDeltaY * actualDeltaY);
                double moveRatio = expectedMoveLen > 0 ? actualMoveLen / expectedMoveLen : 0;
                double moveDirectionCos = GetMoveDirectionCos(predictedDeltaX, predictedDeltaY, actualDeltaX, actualDeltaY);
                // If the recognition result is obviously inconsistent with the distance/direction of this drag, it will be judged as a misrecognition of a low-feature area and blind calculation will be entered.
                if (IsMapMoveRecognitionAnomaly(expectedMoveLen, actualMoveLen, moveRatio, moveDirectionCos, jumpDistance))
                {
                    throw new MapPositionNotRecognizedException("Center point identification coordinates jump abnormally");
                }

                moveState = GetMoveMapState(newCenterPoint, x, y, currentZoomLevel);
                exceptionTimes = 0;
            }
            catch (MapPositionNotRecognizedException)
            {
                exceptionTimes++;
                if (exceptionTimes > 5)
                {
                    throw new Exception("Multiple center point identification failures or abnormalities, inertial estimation failure, retransmission");
                }

                moveState = GetMoveMapState(predictedPoint, x, y, currentZoomLevel);
            }
        }
    }

    private MapMoveState GetMoveMapState(
        Point2f mapCenterPoint,
        double x,
        double y,
        double currentZoomLevel)
    {
        var xOffset = x - mapCenterPoint.X;
        var yOffset = y - mapCenterPoint.Y;
        double totalMoveMouseX = _tpConfig.MapScaleFactor * Math.Abs(xOffset) / currentZoomLevel;
        double totalMoveMouseY = _tpConfig.MapScaleFactor * Math.Abs(yOffset) / currentZoomLevel;
        double mouseDistance = Math.Sqrt(totalMoveMouseX * totalMoveMouseX + totalMoveMouseY * totalMoveMouseY);
        return new MapMoveState(mapCenterPoint, xOffset, yOffset, totalMoveMouseX, totalMoveMouseY, mouseDistance);
    }

    private bool TryGetMoveStateForTargetScreenPosition(
        string mapName,
        Rect bigMapInAllMapRect,
        double targetX,
        double targetY,
        double desiredClickX,
        double desiredClickY,
        double currentZoomLevel,
        out MapMoveState moveState)
    {
        moveState = default;
        if (bigMapInAllMapRect == default || bigMapInAllMapRect.Width <= 0 || bigMapInAllMapRect.Height <= 0)
        {
            return false;
        }

        try
        {
            var map = MapManager.GetMap(mapName, _mapMatchingMethod);
            var (targetPicX, targetPicY) = map.ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f((float)targetX, (float)targetY));
            var picRect = map.ConvertGenshinMapCoordinatesToImageCoordinates(bigMapInAllMapRect);
            if (picRect.Width <= 0 || picRect.Height <= 0)
            {
                return false;
            }

            var desiredPicRectX = targetPicX - desiredClickX / _captureRect.Width * picRect.Width;
            var desiredPicRectY = targetPicY - desiredClickY / _captureRect.Height * picRect.Height;
            var desiredCenterPic = new Point2f(
                (float)(desiredPicRectX + picRect.Width / 2d),
                (float)(desiredPicRectY + picRect.Height / 2d));
            var desiredCenter = map.ConvertImageCoordinatesToGenshinMapCoordinates(desiredCenterPic);
            if (desiredCenter == null)
            {
                return false;
            }

            var currentCenter = new Point2f(
                (float)(bigMapInAllMapRect.X + bigMapInAllMapRect.Width / 2d),
                (float)(bigMapInAllMapRect.Y + bigMapInAllMapRect.Height / 2d));
            moveState = GetMoveMapState(currentCenter, desiredCenter.Value.X, desiredCenter.Value.Y, currentZoomLevel);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryGetRecognizedMoveMapState(
        string mapName,
        double x,
        double y,
        double currentZoomLevel,
        out MapMoveState moveState)
    {
        try
        {
            var mapCenterPoint = GetPositionFromBigMap(mapName);
            moveState = GetMoveMapState(mapCenterPoint, x, y, currentZoomLevel);
            return true;
        }
        catch (MapPositionNotRecognizedException)
        {
            moveState = default;
            return false;
        }
    }

    private async Task<(MapMoveState MoveState, double ZoomLevel)> GetInitialMoveMapState(
        double x,
        double y,
        string mapName,
        double currentZoomLevel)
    {
        if (TryConsumeLastAreaSwitchCenterPoint(mapName, out var switchedCenterPoint))
        {
            return (GetMoveMapState(switchedCenterPoint, x, y, currentZoomLevel), currentZoomLevel);
        }

        if (TryGetRecognizedMoveMapState(mapName, x, y, currentZoomLevel, out var moveState))
        {
            return (moveState, currentZoomLevel);
        }

        var recoveredState = await TryRecoverMoveMapStateByZoom(mapName, x, y, currentZoomLevel);
        if (recoveredState.Success)
        {
            return (recoveredState.MoveState, recoveredState.ZoomLevel);
        }

        var jumpedCenterPoint = await ForceJumpToTargetArea(x, y, mapName);
        if (jumpedCenterPoint != null)
        {
            return (GetMoveMapState(jumpedCenterPoint.Value, x, y, recoveredState.ZoomLevel), recoveredState.ZoomLevel);
        }

        if (TryGetRecognizedMoveMapState(mapName, x, y, recoveredState.ZoomLevel, out moveState))
        {
            return (moveState, recoveredState.ZoomLevel);
        }

        recoveredState = await TryRecoverMoveMapStateByZoom(mapName, x, y, recoveredState.ZoomLevel);
        if (recoveredState.Success)
        {
            return (recoveredState.MoveState, recoveredState.ZoomLevel);
        }

        throw new Exception("Initial recognition failed and remains invalid after switching regions.");
    }

    private async Task<(bool Success, MapMoveState MoveState, double ZoomLevel)> TryRecoverMoveMapStateByZoom(
        string mapName,
        double x,
        double y,
        double currentZoomLevel)
    {
        if (!_tpConfig.MapZoomEnabled)
        {
            return (false, default, currentZoomLevel);
        }

        var targetZoomLevel = GetMapPositionRecognitionRecoveryZoomLevel(currentZoomLevel, mapName);
        if (IsZoomCloseEnough(currentZoomLevel, targetZoomLevel))
        {
            return (false, default, currentZoomLevel);
        }

        await AdjustMapZoomLevel(currentZoomLevel, targetZoomLevel);
        var nextZoomLevel = GetCurrentBigMapZoomLevel();
        return TryGetRecognizedMoveMapState(mapName, x, y, nextZoomLevel, out var moveState)
            ? (true, moveState, nextZoomLevel)
            : (false, default, nextZoomLevel);
    }

    private double GetMapPositionRecognitionRecoveryZoomLevel(double currentZoomLevel, string mapName)
    {
        currentZoomLevel = ClampTeleportZoomLevel(currentZoomLevel);
        var displayTpPointZoomLevel = GetDisplayTpPointZoomLevel(mapName);
        if (IsZoomCloseEnough(currentZoomLevel, displayTpPointZoomLevel))
        {
            return currentZoomLevel >= (MinTeleportZoomLevel + TeleportMaxZoomLevel) / 2d
                ? Math.Max(MinTeleportZoomLevel, currentZoomLevel - MapPositionRecognitionRecoveryZoomStep)
                : Math.Min(TeleportMaxZoomLevel, currentZoomLevel + MapPositionRecognitionRecoveryZoomStep);
        }

        if (currentZoomLevel < displayTpPointZoomLevel)
        {
            return Math.Min(displayTpPointZoomLevel, currentZoomLevel + MapPositionRecognitionRecoveryZoomStep);
        }

        return Math.Max(displayTpPointZoomLevel, currentZoomLevel - MapPositionRecognitionRecoveryZoomStep);
    }

    private static double GetDisplayTpPointZoomLevel(string mapName)
    {
        return string.Equals(mapName, MapTypes.MoonCanon.ToString(), StringComparison.Ordinal)
            ? MoonCanonDisplayTpPointZoomLevel
            : DefaultDisplayTpPointZoomLevel;
    }

    /// <summary>
    /// Click and move mouse
    /// </summary>
    /// <param name="x1">Initial mouse position x</param>
    /// <param name="y1">Initial mouse position y</param>
    /// <param name="x2">Position x</param> after mouse movement 
    /// <param name="y2">Position y</param> after moving the mouse
    public async Task MouseClickAndMove(int x1, int y1, int x2, int y2)
    {
        // GlobalMethod.MoveMouseTo(x1, y1);
        _runtime.GameRegionMove((rect, scale) => (x1 * scale, y1 * scale));
        await _runtime.Delay(GetTeleportOperationDelay(50), ct);
        GlobalMethod.LeftButtonDown();
        await _runtime.Delay(GetTeleportOperationDelay(50), ct);
        // GlobalMethod.MoveMouseTo(x2, y2);
        _runtime.GameRegionMove((rect, scale) => (x2 * scale, y2 * scale));
        await _runtime.Delay(GetTeleportOperationDelay(50), ct);
        GlobalMethod.LeftButtonUp();
        await _runtime.Delay(GetTeleportOperationDelay(50), ct);
        _runtime.GameRegionMove((rect, scale) => (rect.Width / 2d, rect.Height / 2d));
    }

    /// <summary>
    /// Adjust the map's zoom level (integer zoom level).
    /// </summary>
    /// <param name="zoomLevel">Target level: 1-6. integer. As the numbers get larger the map gets smaller and has less detail. </param>
    [Obsolete]
    public async Task AdjustMapZoomLevel(int zoomLevel)
    {
        await AdjustMapZoomLevel(GetCurrentBigMapZoomLevel(), zoomLevel);
    }

    /// <summary>
    /// Sets the large map zoom level to the specified value
    /// </summary>
    /// <remarks>
    /// Zoom level description:
    /// - Value range: 1.0 (largest map) to 6.0 (smallest map)
    /// - Zoom effect: The larger the value, the wider the map display range and the fewer details.
    /// - Zoom position: 1.0 corresponds to the top of the zoom bar, 6.0 corresponds to the bottom of the zoom bar
    /// - Recommended range: It is recommended to adjust between 2.0 and 5.0. If it is too large or too small, it may affect the operation.
    /// </remarks>
    /// <param name="zoomLevel">Current zoom level: 1.0-6.0, floating point number. </param>
    /// <param name="targetZoomLevel">Target zoom level: 1.0-6.0, floating point number. </param>
    public async Task AdjustMapZoomLevel(double zoomLevel, double targetZoomLevel)
    {
        targetZoomLevel = ClampBigMapZoomLevel(targetZoomLevel);
        zoomLevel = IsFinite(zoomLevel) ? ClampBigMapZoomLevel(zoomLevel) : GetCurrentBigMapZoomLevel();
        var currentZoomLevel = zoomLevel;
        if (IsZoomCloseEnough(currentZoomLevel, targetZoomLevel))
        {
            return;
        }

        var noProgressTimes = 0;
        while (!IsZoomCloseEnough(currentZoomLevel, targetZoomLevel))
        {
            var diff = targetZoomLevel - currentZoomLevel;
            var desiredZoomDirection = Math.Sign(diff);
            if (desiredZoomDirection == 0)
            {
                break;
            }

            var perNotch = Math.Max(_mapZoomLevelPerWheelNotch, _tpConfig.PrecisionThreshold);
            var notchCount = Math.Clamp((int)Math.Round(Math.Abs(diff) / perNotch), 1, MaxMapZoomWheelBatchNotches);
            var wheelNotches = MapZoomWheelSignForZoomLevelIncrease * desiredZoomDirection * notchCount;
            var beforeZoomLevel = currentZoomLevel;
            currentZoomLevel = await ScrollMapZoomAndMeasure(wheelNotches);
            var actualDelta = currentZoomLevel - beforeZoomLevel;
            UpdateMapZoomWheelCalibration(wheelNotches, actualDelta);

            if (Math.Abs(actualDelta) < _tpConfig.PrecisionThreshold / 2d ||
                Math.Abs(targetZoomLevel - currentZoomLevel) >= Math.Abs(targetZoomLevel - beforeZoomLevel) - _tpConfig.PrecisionThreshold / 2d)
            {
                noProgressTimes++;
                if (noProgressTimes >= 2)
                {
                    break;
                }
            }
            else
            {
                noProgressTimes = 0;
            }
        }
    }

    private async Task<double> ScrollMapZoomAndMeasure(int wheelNotches)
    {
        _runtime.GameRegionMove((rect, scale) => (rect.Width / 2d, rect.Height / 2d));
        await _runtime.Delay(GetTeleportOperationDelay(20), ct);
        var singleWheelNotch = Math.Sign(wheelNotches);
        for (var i = 0; i < Math.Abs(wheelNotches); i++)
        {
            InputHub.Foreground.Mouse.VerticalScroll(singleWheelNotch);
            if (i + 1 < Math.Abs(wheelNotches))
            {
                await _runtime.Delay(GetTeleportOperationDelay(MapZoomWheelBurstIntervalMs), ct);
            }
        }

        await _runtime.Delay(GetMapZoomWheelDelay(wheelNotches), ct);
        var afterZoomLevel = GetCurrentBigMapZoomLevel();
        return afterZoomLevel;
    }

    private int GetMapZoomWheelDelay(int wheelNotches)
    {
        var delay = 90 + Math.Min(120, Math.Abs(wheelNotches) * 8);
        return Math.Max(MapZoomWheelMeasureMinDelayMs, delay);
    }

    private int GetTeleportOperationDelay(int defaultDelayMilliseconds)
    {
        var configuredDelay = Math.Clamp(
            _tpConfig.TeleportOperationDelayMilliseconds,
            TpConfig.MinTeleportOperationDelayMilliseconds,
            TpConfig.MaxTeleportOperationDelayMilliseconds);
        var scaledDelay = defaultDelayMilliseconds * configuredDelay / (double)TpConfig.DefaultTeleportOperationDelayMilliseconds;
        return Math.Max(1, (int)Math.Round(scaledDelay));
    }

    private void UpdateMapZoomWheelCalibration(int wheelNotches, double zoomDelta)
    {
        if (wheelNotches == 0 || Math.Abs(zoomDelta) < _tpConfig.PrecisionThreshold / 2d)
        {
            return;
        }

        var measuredPerNotch = Math.Abs(zoomDelta) / Math.Abs(wheelNotches);
        _mapZoomLevelPerWheelNotch = _mapZoomLevelPerWheelNotch * 0.7d + measuredPerNotch * 0.3d;
    }

    private bool IsZoomCloseEnough(double zoomLevel, double targetZoomLevel)
    {
        var wheelTolerance = Math.Max(_tpConfig.PrecisionThreshold, _mapZoomLevelPerWheelNotch * 0.75d);
        return Math.Abs(zoomLevel - targetZoomLevel) <= wheelTolerance;
    }

    private static double ClampBigMapZoomLevel(double zoomLevel)
    {
        return Math.Clamp(zoomLevel, 1d, 6d);
    }

    private int GetDisplayScaleAdjustedMouseDelta(int pixelDelta)
    {
        double displayScale = _runtime.SystemInfo.DpiScale;
        return (int)(pixelDelta / displayScale);
    }

    private (double X, double Y) GetCursorPositionInCapture()
    {
        User32.GetCursorPos(out var cursor);
        var captureRect = _runtime.SystemInfo.CaptureAreaRect;
        return (cursor.X - captureRect.X, cursor.Y - captureRect.Y);
    }

    private static bool TryPickSafeMapDragStart(
        double preferredX,
        double preferredY,
        double startMinX,
        double startMaxX,
        double startMinY,
        double startMaxY,
        double deltaX,
        double deltaY,
        double safeMinX,
        double safeMaxX,
        double safeMinY,
        double safeMaxY,
        double forbiddenWidth,
        double forbiddenHeight,
        Rect2d layerPanel,
        double avoidPadding,
        out double startX,
        out double startY)
    {
        startX = 0;
        startY = 0;
        double bestX = 0;
        double bestY = 0;
        double bestDistance = double.MaxValue;

        bool IsSafePoint(double x, double y)
        {
            return x >= safeMinX && x <= safeMaxX &&
                   y >= safeMinY && y <= safeMaxY &&
                   !(x < forbiddenWidth && y < forbiddenHeight) &&
                   !layerPanel.Contains(x, y);
        }

        void TryCandidate(double x, double y)
        {
            x = Math.Clamp(x, startMinX, startMaxX);
            y = Math.Clamp(y, startMinY, startMaxY);
            if (!IsSafePoint(x, y) || !IsSafePoint(x + deltaX, y + deltaY))
            {
                return;
            }

            double distance = Math.Pow(x - preferredX, 2) + Math.Pow(y - preferredY, 2);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestX = x;
                bestY = y;
            }
        }

        double safeForbiddenX = forbiddenWidth + avoidPadding;
        double safeForbiddenY = forbiddenHeight + avoidPadding;
        // At the same time, try to make the starting point or end point go around to the left, above, or below the layered button bar, trying to retain the original dragging displacement.
        double leftOfLayerPanel = layerPanel.Left - avoidPadding;
        double aboveLayerPanel = layerPanel.Top - avoidPadding;
        double belowLayerPanel = layerPanel.Bottom + avoidPadding;
        double[] candidateXs =
        [
            preferredX,
            startMinX,
            startMaxX,
            safeForbiddenX,
            safeForbiddenX - deltaX,
            leftOfLayerPanel,
            leftOfLayerPanel - deltaX
        ];
        double[] candidateYs =
        [
            preferredY,
            startMinY,
            startMaxY,
            safeForbiddenY,
            safeForbiddenY - deltaY,
            aboveLayerPanel,
            aboveLayerPanel - deltaY,
            belowLayerPanel,
            belowLayerPanel - deltaY
        ];

        foreach (double x in candidateXs)
        {
            foreach (double y in candidateYs)
            {
                TryCandidate(x, y);
            }
        }

        if (bestDistance >= double.MaxValue)
        {
            return false;
        }

        startX = bestX;
        startY = bestY;
        return true;
    }

    private async Task<(int SentDeltaX, int SentDeltaY, int Steps, double StartX, double StartY, double EndX, double EndY, double ActualDeltaX, double ActualDeltaY)> MouseMoveMap(int pixelDeltaX, int pixelDeltaY)
    {
        // The starting point is offset in the opposite direction from the expected dragging direction, preserving randomness; the displacement is clipped to the draggable map area.
        double startX = 0;
        double startY = 0;
        double endX = 0;
        double endY = 0;
        int sentDeltaX = 0;
        int sentDeltaY = 0;
        _runtime.GameRegionMove((rect, scale) =>
        {
            double expectedDeltaX = pixelDeltaX * scale;
            double expectedDeltaY = pixelDeltaY * scale;
            double edgePadding = Math.Max(8d * scale, 115d * scale);
            double minX = edgePadding;
            double maxX = rect.Width - edgePadding;
            double minY = edgePadding;
            double maxY = rect.Height - edgePadding;
            double availableX = Math.Max(0, maxX - minX);
            double availableY = Math.Max(0, maxY - minY);
            double dragRatioByX = expectedDeltaX == 0 ? 1 : availableX / Math.Abs(expectedDeltaX);
            double dragRatioByY = expectedDeltaY == 0 ? 1 : availableY / Math.Abs(expectedDeltaY);
            double dragRatio = Math.Min(1, Math.Min(dragRatioByX, dragRatioByY));
            double forbiddenWidth = MapUiForbiddenAreaWidth * scale;
            double forbiddenHeight = MapUiForbiddenAreaHeight * scale;
            // Use the recognition range of the layered button vertically, align it from the right side and leave a little more margin inward.
            double layerPanelWidth = MapLayerPanelWidth * scale;
            var layerPanel = new Rect2d(
                rect.Width - layerPanelWidth,
                MapLayerPanelTop * scale,
                layerPanelWidth,
                MapLayerPanelHeight * scale);
            double avoidPadding = Math.Max(4d, 6d * scale);

            for (var attempt = 0; attempt < 12; attempt++)
            {
                sentDeltaX = (int)(pixelDeltaX * dragRatio);
                sentDeltaY = (int)(pixelDeltaY * dragRatio);
                double sentActualDeltaX = sentDeltaX * scale;
                double sentActualDeltaY = sentDeltaY * scale;
                double startMinX = Math.Max(minX, minX - sentActualDeltaX);
                double startMaxX = Math.Min(maxX, maxX - sentActualDeltaX);
                double startMinY = Math.Max(minY, minY - sentActualDeltaY);
                double startMaxY = Math.Min(maxY, maxY - sentActualDeltaY);
                if (startMinX > startMaxX || startMinY > startMaxY)
                {
                    dragRatio *= 0.85d;
                    continue;
                }

                double jitterX = (Random.Shared.NextDouble() - 0.5d) * rect.Width / 12d;
                double jitterY = (Random.Shared.NextDouble() - 0.5d) * rect.Height / 12d;
                double centeredStartX = rect.Width / 2d - sentActualDeltaX / 2d + jitterX;
                double centeredStartY = rect.Height / 2d - sentActualDeltaY / 2d + jitterY;
                if (TryPickSafeMapDragStart(
                        centeredStartX,
                        centeredStartY,
                        startMinX,
                        startMaxX,
                        startMinY,
                        startMaxY,
                        sentActualDeltaX,
                        sentActualDeltaY,
                        minX,
                        maxX,
                        minY,
                        maxY,
                        forbiddenWidth,
                        forbiddenHeight,
                        layerPanel,
                        avoidPadding,
                        out startX,
                        out startY))
                {
                    endX = startX + sentActualDeltaX;
                    endY = startY + sentActualDeltaY;
                    return (startX, startY);
                }

                dragRatio *= 0.85d;
            }

            sentDeltaX = 0;
            sentDeltaY = 0;
            startX = Math.Clamp(rect.Width / 2d, minX, maxX);
            startY = Math.Clamp(rect.Height / 2d, minY, maxY);
            endX = startX;
            endY = startY;
            return (startX, startY);
        });

        double moveMouseLength = Math.Sqrt(sentDeltaX * sentDeltaX + sentDeltaY * sentDeltaY);
        int steps = GetMapDragStepCount(moveMouseLength);
        int[] stepX = GenerateSteps(sentDeltaX, steps);
        int[] stepY = GenerateSteps(sentDeltaY, steps);
        var startCursor = GetCursorPositionInCapture();
        InputHub.Foreground.Mouse.LeftButtonDown();
        int movedX = 0;
        int movedY = 0;
        for (var i = 0; i < steps; i++)
        {
            var i1 = i;
            await _runtime.Delay(GetTeleportOperationDelay(TpConfig.DefaultTeleportOperationDelayMilliseconds), ct);
            movedX += stepX[i1];
            movedY += stepY[i1];
            if (_tpConfig.MapDragUseRelativeMove)
            {
                _runtime.GameRegionMoveBy((_, scale) => (stepX[i1] * scale, stepY[i1] * scale));
            }
            else
            {
                _runtime.GameRegionMove((_, scale) => (startX + movedX * scale, startY + movedY * scale));
            }
        }

        await _runtime.Delay(60, ct);
        InputHub.Foreground.Mouse.LeftButtonUp();
        var endCursor = GetCursorPositionInCapture();
        return (sentDeltaX, sentDeltaY, steps, startX, startY, endX, endY, endCursor.X - startCursor.X, endCursor.Y - startCursor.Y);
    }

    private static int GetMapDragStepCount(double moveMouseLength)
    {
        if (moveMouseLength <= 0)
        {
            return 3;
        }

        return Math.Clamp((int)Math.Ceiling(moveMouseLength / MapDragPixelsPerStep), 5, 60);
    }

    private static int[] GenerateSteps(int delta, int steps)
    {
        if (steps <= 1)
        {
            return [delta];
        }

        var fastSteps = Math.Clamp((int)Math.Ceiling(steps * MapDragFastStepRatio), 1, steps);
        var slowSteps = steps - fastSteps;
        if (slowSteps == 0)
        {
            return DistributeSteps(delta, steps, _ => 1d);
        }

        var fastDelta = (int)Math.Round(delta * MapDragFastDistanceRatio);
        var slowDelta = delta - fastDelta;
        var fastPart = DistributeSteps(fastDelta, fastSteps, _ => 1d);
        var slowPart = DistributeSteps(
            slowDelta,
            slowSteps,
            i =>
            {
                var t = slowSteps <= 1 ? 1d : i / (double)(slowSteps - 1);
                return 0.2d + 0.8d * Math.Cos(t * Math.PI / 2d);
            });

        var result = new int[steps];
        Array.Copy(fastPart, 0, result, 0, fastPart.Length);
        Array.Copy(slowPart, 0, result, fastPart.Length, slowPart.Length);
        return result;
    }

    private static int[] DistributeSteps(int delta, int steps, Func<int, double> weightFactory)
    {
        var result = new int[steps];
        if (steps == 0)
        {
            return result;
        }

        var weights = new double[steps];
        var sum = 0d;
        for (var i = 0; i < steps; i++)
        {
            weights[i] = Math.Max(0.001d, weightFactory(i));
            sum += weights[i];
        }

        var remaining = delta;
        for (var i = 0; i < steps; i++)
        {
            result[i] = (int)(delta * weights[i] / sum);
            remaining -= result[i];
        }

        for (var i = 0; i < Math.Abs(remaining); i++)
        {
            result[i % steps] += remaining > 0 ? 1 : -1;
        }

        return result;
    }

    private static double GetMoveDirectionCos(
        double expectedDeltaX,
        double expectedDeltaY,
        double actualDeltaX,
        double actualDeltaY)
    {
        var expectedLen = Math.Sqrt(expectedDeltaX * expectedDeltaX + expectedDeltaY * expectedDeltaY);
        var actualLen = Math.Sqrt(actualDeltaX * actualDeltaX + actualDeltaY * actualDeltaY);
        if (expectedLen <= 1 || actualLen <= 1)
        {
            return 1;
        }

        return (expectedDeltaX * actualDeltaX + expectedDeltaY * actualDeltaY) / (expectedLen * actualLen);
    }

    private static bool IsMapMoveRecognitionAnomaly(
        double expectedMoveLen,
        double actualMoveLen,
        double moveRatio,
        double moveDirectionCos,
        double jumpDistance)
    {
        if (jumpDistance > Math.Max(200, expectedMoveLen * 2))
        {
            return true;
        }

        if (expectedMoveLen > 1200 && (moveRatio < 0.55 || moveRatio > 1.85))
        {
            return true;
        }

        return expectedMoveLen > 1200 && actualMoveLen > 120 && moveDirectionCos < 0.65;
    }

    public Point2f GetPositionFromBigMap(string mapName)
    {
        return GetBigMapCenterPoint(mapName);
    }

    private Point2f GetPositionFromBigMap(string mapName, Point2f expectedCenterPoint)
    {
        return GetBigMapCenterPoint(mapName, expectedCenterPoint);
    }

    public Point2f? GetPositionFromBigMapNullable(string mapName)
    {
        try
        {
            return GetBigMapCenterPoint(mapName);
        }
        catch
        {
            return null;
        }
    }

    public Rect GetBigMapRect(string mapName)
    {
        var rect = new Rect();
        NewRetry.Do(() =>
        {
            // Determine whether it is in the map interface
            using var ra = _runtime.CaptureToRectArea();
            using var mapScaleButtonRa = ra.Find(GetQuickTeleportRecognitionObject("MapScaleButton", ra));
            if (mapScaleButtonRa.IsExist())
            {
                try
                {
                    if (!TryGetBigMapRect(ra, mapName, out rect))
                    {
                        throw new RetryException("Large map range recognition failed");
                    }
                }
                catch (Exception)
                {
                    rect = default; // An exception is considered a recognition failure
                }

                if (rect == default)
                {
                    throw new RetryException("Failed to identify large map location");
                }
            }
            else
            {
                throw new RetryException("Currently not in the map interface");
            }
        }, TimeSpan.FromMilliseconds(BigMapRectRetryIntervalMs), 5);

        if (rect == default)
        {
            throw new InvalidOperationException("After multiple retries, identifying the location on the big map failed.");
        }

        return rect;
    }

    public Point2f GetBigMapCenterPoint(string mapName)
    {
        return GetBigMapCenterPoint(mapName, null);
    }

    private Point2f GetBigMapCenterPoint(string mapName, Point2f? expectedCenterPoint)
    {
        // Determine whether it is in the map interface
        using var ra = _runtime.CaptureToRectArea();
        using var mapScaleButtonRa = ra.Find(GetQuickTeleportRecognitionObject("MapScaleButton", ra));
        if (mapScaleButtonRa.IsExist())
        {
            var point = RecognizeBigMapCenterPoint(mapName, ra.CacheGreyMat, expectedCenterPoint);

            if (point.IsEmpty())
            {
                throw new MapPositionNotRecognizedException("Large map feature point matching and identification location failed");
            }

            return point;
        }
        else
        {
            throw new InvalidOperationException("Currently not in the map interface");
        }
    }

    private Point2f RecognizeBigMapCenterPoint(string mapName, Mat greyMat, Point2f? expectedCenterPoint = null)
    {
        Point2f imagePoint;
        try
        {
            var map = MapManager.GetMap(mapName, _mapMatchingMethod);
            imagePoint = expectedCenterPoint is Point2f expectedPoint
                ? map.GetBigMapPosition(greyMat, map.ConvertGenshinMapCoordinatesToImageCoordinates(expectedPoint))
                : map.GetBigMapPosition(greyMat);
        }
        catch (Exception ex)
        {
            throw new MapPositionNotRecognizedException("Large map feature point matching causes an exception:" + ex.Message, ex);
        }

        if (imagePoint.IsEmpty())
        {
            throw new MapPositionNotRecognizedException("Large map feature point matching and identification location failed");
        }

        var (x, y) = (imagePoint.X, imagePoint.Y);
        if (mapName == MapTypes.Teyvat.ToString())
        {
            (x, y) = (imagePoint.X * TeyvatMap.BigMap256ScaleTo2048, imagePoint.Y * TeyvatMap.BigMap256ScaleTo2048);
        }

        return MapManager.GetMap(mapName, _mapMatchingMethod)
            .ConvertImageCoordinatesToGenshinMapCoordinates(new Point2f(x, y))!.Value;
    }

    private bool TryGetBigMapRect(
        ImageRegion imageRegion,
        string mapName,
        out Rect bigMapInAllMapRect)
    {
        bigMapInAllMapRect = default;
        try
        {
            var map = MapManager.GetMap(mapName, _mapMatchingMethod);
            var imageRect = map.GetBigMapRect(imageRegion.CacheGreyMat);
            if (!TryConvertBigMapImageRect(mapName, map, imageRect, out var recognizedRect))
            {
                return false;
            }

            bigMapInAllMapRect = recognizedRect;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryConvertBigMapImageRect(
        string mapName,
        ISceneMap map,
        Rect imageRect,
        out Rect bigMapInAllMapRect)
    {
        bigMapInAllMapRect = default;
        if (imageRect.Width <= 0 || imageRect.Height <= 0)
        {
            return false;
        }

        if (mapName == MapTypes.Teyvat.ToString())
        {
            const int scale = TeyvatMap.BigMap256ScaleTo2048;
            imageRect = new Rect(
                imageRect.X * scale,
                imageRect.Y * scale,
                imageRect.Width * scale,
                imageRect.Height * scale);
        }

        var converted = map.ConvertImageCoordinatesToGenshinMapCoordinates(imageRect);
        if (converted is not { } rect || rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        bigMapInAllMapRect = rect;
        return true;
    }

    /// <summary>
    /// When the current position cannot be obtained, it is directly calculated based on the target coordinates and jumps to the map of the corresponding area.
    /// </summary>
    private async Task<Point2f?> ForceJumpToTargetArea(double x, double y, string mapName)
    {
        if (mapName == MapTypes.Teyvat.ToString())
        {
            string targetCountry = "Current location";
            double minDistance = double.MaxValue;
            foreach (var (country, position) in MapLazyAssets.Get().CountryPositions)
            {
                var distance = Math.Sqrt(Math.Pow(position[0] - x, 2) + Math.Pow(position[1] - y, 2));
                if (distance < minDistance)
                {
                    minDistance = distance;
                    targetCountry = country;
                }
            }

            if (targetCountry != "Current location")
            {
                await SwitchArea(targetCountry);
                if (TryGetCountryCenterPoint(targetCountry, out var centerPoint))
                {
                    return centerPoint;
                }
            }
        }
        else
        {
            await SwitchArea(MapTypesExtensions.ParseFromName(mapName).GetDescription());
        }

        return null;
    }

    private static bool TryGetCountryCenterPoint(string country, out Point2f centerPoint)
    {
        if (MapLazyAssets.Get().CountryPositions.TryGetValue(country, out var position) && position.Length >= 2)
        {
            centerPoint = new Point2f((float)position[0], (float)position[1]);
            return true;
        }

        centerPoint = default;
        return false;
    }

    private void RememberAreaSwitchCenterPoint(string areaName)
    {
        if (TryGetCountryCenterPoint(areaName, out var centerPoint))
        {
            _lastAreaSwitchCenterPoint = centerPoint;
            _lastAreaSwitchCenterMapName = MapTypes.Teyvat.ToString();
        }
    }

    private bool TryConsumeLastAreaSwitchCenterPoint(string mapName, out Point2f centerPoint)
    {
        if (TryGetRememberedAreaSwitchCenterPoint(mapName, out centerPoint))
        {
            ClearRememberedAreaSwitchCenterPoint();
            return true;
        }

        return false;
    }

    private bool TryGetRememberedAreaSwitchCenterPoint(string mapName, out Point2f centerPoint)
    {
        if (_lastAreaSwitchCenterPoint is { } rememberedCenterPoint &&
            string.Equals(_lastAreaSwitchCenterMapName, mapName, StringComparison.Ordinal))
        {
            centerPoint = rememberedCenterPoint;
            return true;
        }

        centerPoint = default;
        return false;
    }

    private void ClearRememberedAreaSwitchCenterPoint()
    {
        _lastAreaSwitchCenterPoint = null;
        _lastAreaSwitchCenterMapName = null;
    }

    /// <summary>
    /// Get the coordinates and areas of the closest N teleport points
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="n">Get the nearest n teleport points</param>
    /// <returns></returns>
    public List<GiTpPosition> GetNearestNTpPoints(double x, double y, string mapName, int n = 1)
    {
        // Check the validity of n
        if (n < 1)
        {
            throw new ArgumentException("The value of n must be greater than or equal to 1.", nameof(n));
        }

        // Sort by distance and select first n points
        return MapLazyAssets.Get().ScenesDic[mapName].Points
            .OrderBy(tp => Math.Pow(tp.X - x, 2) + Math.Pow(tp.Y - y, 2))
            .Take(n)
            .ToList();
    }

    public async Task<bool> SwitchRecentlyCountryMap(double x, double y, string? forceCountry = null)
    {
        // Identify current location
        var minDistance = double.MaxValue;
        var bigMapCenterPointNullable = GetPositionFromBigMapNullable(MapTypes.Teyvat.ToString());

        if (bigMapCenterPointNullable != null)
        {
            var bigMapCenterPoint = bigMapCenterPointNullable.Value;
            minDistance = Math.Sqrt(Math.Pow(bigMapCenterPoint.X - x, 2) + Math.Pow(bigMapCenterPoint.Y - y, 2));
            if (minDistance < 50)
            {
                // Do not switch when the points are very close
                return false;
            }
        }

        string minCountry = "Current location";
        foreach (var (country, position) in MapLazyAssets.Get().CountryPositions)
        {
            var distance = Math.Sqrt(Math.Pow(position[0] - x, 2) + Math.Pow(position[1] - y, 2));
            if (distance < minDistance)
            {
                minDistance = distance;
                minCountry = country;
            }
        }

        if (minCountry != "Current location")
        {
            if (forceCountry != null)
            {
                minCountry = forceCountry;
            }

            await SwitchArea(minCountry);
            return true;
        }

        return false;
    }

    public async Task SwitchArea(string areaName)
    {
        if (await TrySwitchArea(areaName))
        {
            return;
        }

        throw new Exception($"切换区域[{areaName}]失败");
    }

    /// <summary>
    /// The in-game text corresponding to the Chinese name of the region. Unregistered areas (such as Strata Abyss and other sub-maps) are matched according to the original text, consistent with the behavior before the transformation.
    /// </summary>
    private string GetAreaGameText(string areaName)
    {
        return AreaNameGameTextKeys.TryGetValue(areaName, out var key)
            ? GameTextService.Instance.Get(key, _gameLanguage)
            : areaName;
    }

    private async Task<bool> TrySwitchArea(string areaName)
    {
        _runtime.GameRegionClick((rect, scale) => (rect.Width - 160 * scale, rect.Height - 60 * scale));
        await _runtime.Delay(50, ct);
        var minCountryLocalized = GetAreaGameText(areaName);
        var candidatesText = "";
        for (var attempt = 0; attempt < 19; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var ra = _runtime.CaptureToRectArea();
            var list = FindSwitchAreaCandidates(ra);
            candidatesText = FormatSwitchAreaCandidateTexts(list);
            var matchRect = list
                .OrderByDescending(r => r.Y)
                .FirstOrDefault(r => IsSwitchAreaCandidateMatch(r.Text, minCountryLocalized, areaName));
            if (matchRect != null)
            {
                var clickedCandidateRect = new Rect(matchRect.X, matchRect.Y, matchRect.Width, matchRect.Height);
                matchRect.Click();
                await _runtime.Delay(50, ct);
                await WaitForAreaSelectionApplied(areaName, minCountryLocalized, clickedCandidateRect);
                RememberAreaSwitchCenterPoint(areaName);
                Logger.LogInformation("Switch to region: {Country}", areaName);
                return true;
            }

            if (attempt + 1 < 19)
            {
                await _runtime.Delay(80, ct);
            }
        }

        Logger.LogWarning(
            "Failed to switch area: {Country}, OCR candidate: {Candidates}",
            areaName,
            string.IsNullOrWhiteSpace(candidatesText) ? "none" : candidatesText);
        return false;
    }

    private async Task WaitForAreaSelectionApplied(
        string areaName,
        string localizedAreaName,
        Rect clickedCandidateRect)
    {
        var consecutiveMissingChecks = 0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var capture = _runtime.CaptureToRectArea();
            var clickedCandidateStillVisible = FindSwitchAreaCandidates(capture).Any(candidate =>
                IsSwitchAreaCandidateMatch(candidate.Text, localizedAreaName, areaName) &&
                IsSameSwitchAreaCandidatePosition(clickedCandidateRect, candidate));

            if (!clickedCandidateStillVisible &&
                attempt >= 2)
            {
                consecutiveMissingChecks++;
                if (consecutiveMissingChecks >= 2)
                {
                    return;
                }
            }
            else
            {
                consecutiveMissingChecks = 0;
            }

            if (attempt + 1 < 8)
            {
                await _runtime.Delay(80, ct);
            }
        }

        Logger.LogDebug("Area selection animation wait reaches upper limit: {Country}", areaName);
    }

    private static bool IsSameSwitchAreaCandidatePosition(Rect clickedCandidateRect, Region candidate)
    {
        var tolerance = Math.Max(24d, clickedCandidateRect.Height * 1.5d);
        var clickedCenterX = clickedCandidateRect.X + clickedCandidateRect.Width / 2d;
        var clickedCenterY = clickedCandidateRect.Y + clickedCandidateRect.Height / 2d;
        var candidateCenterX = candidate.X + candidate.Width / 2d;
        var candidateCenterY = candidate.Y + candidate.Height / 2d;
        return Math.Abs(clickedCenterX - candidateCenterX) <= tolerance &&
               Math.Abs(clickedCenterY - candidateCenterY) <= tolerance;
    }

    private List<Region> FindSwitchAreaCandidates(ImageRegion imageRegion)
    {
        return imageRegion.FindMulti(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect(imageRegion.Width * 2 / 3, 0, imageRegion.Width / 3, imageRegion.Height),
            ReplaceDictionary = GetSwitchAreaOcrReplaceDictionary(),
        });
    }

    private static Dictionary<string, string[]> GetSwitchAreaOcrReplaceDictionary()
    {
        return new Dictionary<string, string[]>
        {
            ["Yuanxia Palace"] = ["Yuanxia Palace"],
            ["Mond"] = ["Mond"],
            ["Nata"] = ["Nata"],
        };
    }

    private static bool IsSwitchAreaCandidateMatch(string candidateText, string localizedAreaName, string areaName)
    {
        var normalizedCandidate = NormalizeSwitchAreaCandidateText(candidateText);
        return normalizedCandidate.Contains(NormalizeSwitchAreaCandidateText(localizedAreaName)) ||
               normalizedCandidate.Contains(NormalizeSwitchAreaCandidateText(areaName));
    }

    private static string NormalizeSwitchAreaCandidateText(string text)
    {
        return StringUtils.RemoveAllSpace(text)
            .Replace("\"", "")
            .Replace("“", "")
            .Replace("”", "")
            .Replace("「", "")
            .Replace("」", "");
    }

    private static string FormatSwitchAreaCandidateTexts(List<Region> candidates)
    {
        return string.Join(
            " / ",
            candidates
                .Select(candidate => NormalizeSwitchAreaCandidateText(candidate.Text))
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct()
                .Take(12));
    }

    private async Task SwitchToGroundMapLayerIfNeeded()
    {
        var layerSwitchClicked = false;
        var groundLayerClicked = false;
        // The appearance, expansion, and selection of layer buttons have fixed-duration interface animations that cannot be shortened with the speed of the transfer operation.
        for (var attempt = 0; attempt < 38; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            using var groundButton = capture.Find(
                GetQuickTeleportRecognitionObject("MapUndergroundToGroundButton", capture));
            if (!groundLayerClicked && groundButton.IsExist())
            {
                groundButton.Click();
                capture.MoveTo(capture.Width / 2, capture.Height / 2);
                groundLayerClicked = true;
            }
            else
            {
                using var undergroundButton = capture.Find(
                    GetQuickTeleportRecognitionObject("MapUndergroundSwitchButton", capture));
                var isUnderground = undergroundButton.IsExist();

                if (groundLayerClicked)
                {
                    if (!isUnderground)
                    {
                        return;
                    }
                }
                else if (!isUnderground)
                {
                    if (!layerSwitchClicked && attempt >= 2)
                    {
                        return;
                    }
                }
                else if (!layerSwitchClicked)
                {
                    undergroundButton.Click();
                    capture.MoveTo(capture.Width / 2, capture.Height / 2);
                    layerSwitchClicked = true;
                }
            }

            if (attempt + 1 < 38)
            {
                await _runtime.Delay(80, ct);
            }
        }

        Logger.LogWarning("Verification times out after switching to surface map");
        throw new TimeoutException("Verification times out after switching to surface map");
    }

    private async Task<TeleportPanelResult> HandleTeleportPanel(
        ImageRegion imageRegion,
        GiTpPosition? targetTp)
    {
        // 1. Determine whether you are in the map interface; if you have left the big map, it is deemed that the transfer has been confirmed.
        var isInBigMapUi = Bv.IsInBigMapUi(imageRegion);
        if (!isInBigMapUi)
        {
            return TeleportPanelResult.Confirmed;
        }

        // 2. Determine whether the send button has been clicked.
        var teleportButton = imageRegion.Find(GetQuickTeleportRecognitionObject("TeleportButton", imageRegion));
        using var ownedTeleportButton = teleportButton;
        if (!teleportButton.IsEmpty())
        {
            await PressTeleportConfirmKey();
            return TeleportPanelResult.Confirmed; // It's ready to be transferred. It's over.
        }

        // 3. The transfer button is not clicked: it may be that the details panel of the point/punctuation point is not activated, or the transfer point option list is selected.
        //    First identify and click on the candidate that matches the target; if there is no valid candidate in this frame, continue to wait.
        //    Avoid mismatching map UI as candidate points. After the timeout, the caller considers that the panel is not open.
        var candidate = await TryClickMapChooseCandidate(imageRegion, targetTp);
        if (candidate == null)
        {
            return TeleportPanelResult.Waiting;
        }

        // 4. Click the teleport point in the options list (inactive points will also appear in the list), and wait for the teleport button.
        for (var clickAttempt = 1; clickAttempt <= MapChooseCandidateClickRetryCount; clickAttempt++)
        {
            var result = await WaitAndPressTeleportConfirm(targetTp);
            if (result == TeleportPanelResult.Confirmed)
            {
                return result;
            }

            Logger.LogWarning(
                "Map candidate click #{Attempt} is not effective: type={IconType} text={Text}, the candidate list still exists",
                clickAttempt,
                candidate.IconType,
                string.IsNullOrWhiteSpace(candidate.Text) ? "Not recognized" : candidate.Text);
            if (clickAttempt >= MapChooseCandidateClickRetryCount)
            {
                return TeleportPanelResult.RetryPoint;
            }

            using var retryCapture = _runtime.CaptureToRectArea();
            candidate = await TryClickMapChooseCandidate(retryCapture, targetTp);
            if (candidate == null)
            {
                // When retrying, the list has disappeared or there are no more matching items: treat it as an inactive point/punctuation point, change the point and try again.
                return TeleportPanelResult.RetryPoint;
            }

        }

        return TeleportPanelResult.RetryPoint;
    }

    private async Task<TeleportPanelResult> WaitAndPressTeleportConfirm(GiTpPosition? targetTp)
    {
        var candidateVerificationCountdown = 8;
        for (var attempt = 0; attempt < 63; attempt++)
        {
            await _runtime.Delay(80, ct);

            var screen = _runtime.CaptureToRectArea();
            using var ownedScreen = screen;
            var isInBigMapUi = Bv.IsInBigMapUi(screen);

            if (!isInBigMapUi)
            {
                return TeleportPanelResult.Confirmed;
            }

            // A transfer button appears after clicking on the candidate, or the option itself is a transferable point.
            var teleportButton = screen.Find(GetQuickTeleportRecognitionObject("TeleportButton", screen));
            using var ownedTeleportButton = teleportButton;
            if (!teleportButton.IsEmpty())
            {
                await PressTeleportConfirmKey();
                return TeleportPanelResult.Confirmed;
            }

            candidateVerificationCountdown--;
            if (candidateVerificationCountdown == 0)
            {
                // The same screenshot can be recognized once; if the list is still there, clicking will not take effect (clicking on an inactive item or clicking empty).
                if (GetPreferredMapChooseCandidate(screen, targetTp) != null)
                {
                    return TeleportPanelResult.RetryPoint;
                }

                candidateVerificationCountdown = 2;
            }
        }

        return TeleportPanelResult.RetryPoint;
    }

    private async Task PressTeleportConfirmKey()
    {
        InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_F);
        await _runtime.Delay(30, ct);
    }

    private List<NearbyMapIcon> GetMapIconsInRect(
        ImageRegion imageRegion,
        Rect searchRect,
        double targetX,
        double targetY,
        double maxDistance,
        IReadOnlySet<string>? allowedIconTypes = null)
    {
        var result = new List<NearbyMapIcon>();
        using var searchGrey = new Mat(imageRegion.CacheGreyMat, searchRect);
        for (var i = 0; i < _assets.MapChooseIconGreyMatList.Count; i++)
        {
            var template = _assets.MapChooseIconGreyMatList[i];
            if (template.Empty())
            {
                continue;
            }

            var iconFileName = GetMapChooseIconFileName(_assets.MapChooseIconRoList[i]);
            var iconType = GetMapChooseIconType(iconFileName);
            if (allowedIconTypes is not null && !allowedIconTypes.Contains(iconType))
            {
                continue;
            }

            var threshold = Math.Min(_assets.MapChooseIconRoList[i].Threshold, NearbyMapIconTemplateThreshold);
            var iconRects = MatchTemplateHelper.MatchOnePicForOnePic(searchGrey, template, null, threshold);
            foreach (var relativeIconRect in iconRects)
            {
                var rect = new Rect(
                    searchRect.X + relativeIconRect.X,
                    searchRect.Y + relativeIconRect.Y,
                    relativeIconRect.Width,
                    relativeIconRect.Height);
                var centerX = rect.X + rect.Width / 2d;
                var centerY = rect.Y + rect.Height / 2d;
                var distance = GetDistance(centerX, centerY, targetX, targetY);
                if (distance > maxDistance || !IsScreenPointInMapIconSearchArea(imageRegion, centerX, centerY))
                {
                    continue;
                }

                AddNearbyMapIcon(result, new NearbyMapIcon
                {
                    IconTypes = new HashSet<string>(StringComparer.Ordinal) { iconType },
                    Rect = rect,
                    CenterX = centerX,
                    CenterY = centerY,
                    DistanceToTarget = distance,
                });
            }
        }

        var ordered = result
            .OrderBy(x => x.CenterY)
            .ThenBy(x => x.CenterX)
            .ToList();

        return ordered;
    }

    private bool IsScreenPointInMapIconSearchArea(ImageRegion imageRegion, double x, double y)
    {
        return IsScreenPointInMapIconSearchArea(imageRegion.SrcMat.Width, imageRegion.SrcMat.Height, x, y);
    }

    private bool IsScreenPointInMapIconSearchArea(int width, int height, double x, double y)
    {
        var safeMargin = MapClickSafeMargin * _zoomOutMax1080PRatio;
        if (x < safeMargin ||
            y < safeMargin ||
            x > width - safeMargin ||
            y > height - safeMargin)
        {
            return false;
        }

        return !(x < MapUiForbiddenAreaWidth * _zoomOutMax1080PRatio && y < MapUiForbiddenAreaHeight * _zoomOutMax1080PRatio);
    }

    private double GetNearbyMapIconPatternSearchRadius(double nearestNeighborScreenDistance = double.NaN)
    {
        var minRadius = Math.Max(120, NearbyMapIconPatternMinSearchRadius * _zoomOutMax1080PRatio);
        var maxRadius = Math.Max(minRadius, NearbyMapIconPatternMaxSearchRadius * _zoomOutMax1080PRatio);
        if (!IsFinite(nearestNeighborScreenDistance) || nearestNeighborScreenDistance <= 0)
        {
            return minRadius;
        }

        var neighborPatternRadius = nearestNeighborScreenDistance * NearbyMapIconPatternNeighborDistanceRatio;
        return Math.Min(maxRadius, Math.Max(minRadius, neighborPatternRadius));
    }

    private bool TryGetAbsoluteTeleportClickPosition(
        ImageRegion imageRegion,
        TeleportTargetContext target,
        TeleportClickView clickView,
        out double clickX,
        out double clickY,
        out string failureReason,
        out AbsoluteMapClickFailure failure)
    {
        var expectedIcons = GetVisibleExpectedMapIcons(target.MapName, clickView.BigMapInAllMapRect);
        var observedIcons = GetVisibleMapIcons(
            imageRegion,
            clickView.ClickX,
            clickView.ClickY,
            expectedIcons);
        var alignment = EstimateAbsoluteMapIconAlignment(expectedIcons, observedIcons);
        (clickX, clickY) = alignment.Transform.Apply(clickView.ClickX, clickView.ClickY);

        var uncertainty = GetAbsoluteMapClickUncertainty(alignment);
        var targetCorrection = GetDistance(clickView.ClickX, clickView.ClickY, clickX, clickY);
        var maxAllowedUncertainty = IsFinite(clickView.NearestNeighborScreenDistance) &&
                                    clickView.NearestNeighborScreenDistance > 0
            ? Math.Max(8d * _zoomOutMax1080PRatio,
                clickView.NearestNeighborScreenDistance * AbsoluteMapClickNeighborErrorRatio)
            : double.PositiveInfinity;

        if (!IsGameRegionPointInClickableArea(clickX, clickY, clickView.RequiredVisibleRadius))
        {
            failureReason = "The corrected target coordinates are not in the clickable area";
            failure = AbsoluteMapClickFailure.OutsideClickableArea;
        }
        else if (uncertainty > maxAllowedUncertainty)
        {
            failureReason = $"The map positioning accuracy is insufficient: uncertainty={uncertainty:0.0}, allowed={maxAllowedUncertainty:0.0}";
            failure = AbsoluteMapClickFailure.InsufficientPrecision;
        }
        else if (targetCorrection > maxAllowedUncertainty)
        {
            failureReason = $"The map correction amount exceeds the safe distance of adjacent points: correction={targetCorrection:0.0}, allowed={maxAllowedUncertainty:0.0}";
            failure = AbsoluteMapClickFailure.NeighborSafetyDistance;
        }
        else
        {
            failureReason = string.Empty;
            failure = AbsoluteMapClickFailure.None;
        }

        return failureReason.Length == 0;
    }

    private List<ExpectedVisibleMapIcon> GetVisibleExpectedMapIcons(string mapName, Rect bigMapInAllMapRect)
    {
        if (!MapLazyAssets.Get().ScenesDic.TryGetValue(mapName, out var scene))
        {
            return [];
        }

        var result = new List<ExpectedVisibleMapIcon>();
        foreach (var tp in scene.Points)
        {
            if (!bigMapInAllMapRect.Contains(tp.X, tp.Y))
            {
                continue;
            }

            var iconTypes = GetMapIconTypesForTargetType(tp.Type ?? string.Empty);
            if (iconTypes.Count == 0)
            {
                continue;
            }

            var (screenX, screenY) = ConvertToGameRegionPosition(mapName, bigMapInAllMapRect, tp.X, tp.Y);
            if (!IsScreenPointInMapIconSearchArea(_captureRect.Width, _captureRect.Height, screenX, screenY))
            {
                continue;
            }

            result.Add(new ExpectedVisibleMapIcon
            {
                Tp = tp,
                ScreenX = screenX,
                ScreenY = screenY,
                IconTypes = new HashSet<string>(iconTypes, StringComparer.Ordinal),
            });
        }

        return result;
    }

    private List<NearbyMapIcon> GetVisibleMapIcons(
        ImageRegion imageRegion,
        double targetX,
        double targetY,
        IReadOnlyCollection<ExpectedVisibleMapIcon> expectedIcons)
    {
        var allowedIconTypes = expectedIcons
            .SelectMany(x => x.IconTypes)
            .ToHashSet(StringComparer.Ordinal);
        if (allowedIconTypes.Count == 0)
        {
            return [];
        }

        var searchRect = new Rect(0, 0, imageRegion.Width, imageRegion.Height);
        return GetMapIconsInRect(
            imageRegion,
            searchRect,
            targetX,
            targetY,
            double.PositiveInfinity,
            allowedIconTypes);
    }

    private AbsoluteMapIconAlignment EstimateAbsoluteMapIconAlignment(
        List<ExpectedVisibleMapIcon> expectedIcons,
        List<NearbyMapIcon> observedIcons)
    {
        var identity = MapProjectionTransform.Identity;
        var inlierRadius = AbsoluteMapIconInlierRadius * _zoomOutMax1080PRatio;
        var identityPairs = AssignAbsoluteMapIcons(expectedIcons, observedIcons, identity, inlierRadius);
        if (expectedIcons.Count == 0 || observedIcons.Count == 0)
        {
            return CreateAbsoluteMapIconAlignment(identity, identityPairs);
        }

        var hypotheses = BuildAbsoluteMapIconTranslationHypotheses(expectedIcons, observedIcons);
        var bestTransform = identity;
        var bestPairs = identityPairs;
        foreach (var hypothesis in hypotheses)
        {
            var pairs = AssignAbsoluteMapIcons(expectedIcons, observedIcons, hypothesis, inlierRadius);
            if (IsBetterAbsoluteMapIconAlignment(hypothesis, pairs, bestTransform, bestPairs))
            {
                bestTransform = hypothesis;
                bestPairs = pairs;
            }
        }

        var correctionDistance = GetDistance(0, 0, bestTransform.OffsetX, bestTransform.OffsetY);
        var maxSinglePointCorrection = 8d * _zoomOutMax1080PRatio;
        var maxTwoPointCorrection = 10d * _zoomOutMax1080PRatio;
        if (bestPairs.Count == 0 ||
            (bestPairs.Count == 1 && correctionDistance > maxSinglePointCorrection) ||
            (bestPairs.Count == 2 && correctionDistance > maxTwoPointCorrection))
        {
            return CreateAbsoluteMapIconAlignment(identity, identityPairs);
        }

        var refinedTransform = RefineAbsoluteMapIconTransform(bestPairs);
        var refinedPairs = AssignAbsoluteMapIcons(expectedIcons, observedIcons, refinedTransform, inlierRadius);
        if (IsBetterAbsoluteMapIconAlignment(refinedTransform, refinedPairs, bestTransform, bestPairs))
        {
            bestTransform = refinedTransform;
            bestPairs = refinedPairs;
        }

        return CreateAbsoluteMapIconAlignment(bestTransform, bestPairs);
    }

    private List<MapProjectionTransform> BuildAbsoluteMapIconTranslationHypotheses(
        List<ExpectedVisibleMapIcon> expectedIcons,
        List<NearbyMapIcon> observedIcons)
    {
        var maxCorrection = AbsoluteMapIconMaxCorrection * _zoomOutMax1080PRatio;
        var bucketSize = Math.Max(1d, AbsoluteMapIconOffsetBucketSize * _zoomOutMax1080PRatio);
        var buckets = new Dictionary<(int X, int Y), List<(double X, double Y)>>();
        foreach (var expected in expectedIcons)
        {
            foreach (var observed in observedIcons)
            {
                if (!IsAbsoluteMapIconTypeCompatible(expected, observed))
                {
                    continue;
                }

                var offsetX = observed.CenterX - expected.ScreenX;
                var offsetY = observed.CenterY - expected.ScreenY;
                if (Math.Abs(offsetX) > maxCorrection || Math.Abs(offsetY) > maxCorrection)
                {
                    continue;
                }

                var key = (
                    (int)Math.Round(offsetX / bucketSize),
                    (int)Math.Round(offsetY / bucketSize));
                if (!buckets.TryGetValue(key, out var offsets))
                {
                    offsets = [];
                    buckets[key] = offsets;
                }

                offsets.Add((offsetX, offsetY));
            }
        }

        return buckets.Values
            .OrderByDescending(offsets => offsets.Count)
            .ThenBy(offsets => offsets.Average(offset => GetDistance(0, 0, offset.X, offset.Y)))
            .Take(AbsoluteMapIconMaxTranslationHypotheses)
            .Select(offsets => new MapProjectionTransform(
                1d,
                1d,
                offsets.Average(offset => offset.X),
                offsets.Average(offset => offset.Y)))
            .Prepend(MapProjectionTransform.Identity)
            .Distinct()
            .ToList();
    }

    private List<AbsoluteMapIconPair> AssignAbsoluteMapIcons(
        List<ExpectedVisibleMapIcon> expectedIcons,
        List<NearbyMapIcon> observedIcons,
        MapProjectionTransform transform,
        double maxError)
    {
        if (expectedIcons.Count == 0 || observedIcons.Count == 0)
        {
            return [];
        }

        var rowCount = expectedIcons.Count;
        var observedColumnCount = observedIcons.Count;
        var columnCount = observedColumnCount + rowCount;
        var costs = new int[rowCount, columnCount];
        for (var row = 0; row < rowCount; row++)
        {
            var expected = expectedIcons[row];
            var (expectedX, expectedY) = transform.Apply(expected.ScreenX, expected.ScreenY);
            for (var column = 0; column < observedColumnCount; column++)
            {
                var observed = observedIcons[column];
                if (!IsAbsoluteMapIconTypeCompatible(expected, observed))
                {
                    costs[row, column] = AbsoluteMapIconInvalidCost;
                    continue;
                }

                var error = GetDistance(expectedX, expectedY, observed.CenterX, observed.CenterY);
                costs[row, column] = error <= maxError
                    ? Math.Min(AbsoluteMapIconDummyCost - 1, (int)Math.Round(error * AbsoluteMapIconCostScale))
                    : AbsoluteMapIconInvalidCost;
            }

            for (var column = observedColumnCount; column < columnCount; column++)
            {
                costs[row, column] = AbsoluteMapIconDummyCost;
            }
        }

        var assignments = global::HungarianAlgorithm.HungarianAlgorithm.FindAssignments(costs);
        var result = new List<AbsoluteMapIconPair>();
        for (var row = 0; row < assignments.Length && row < rowCount; row++)
        {
            var column = assignments[row];
            if (column < 0 || column >= observedColumnCount || costs[row, column] >= AbsoluteMapIconDummyCost)
            {
                continue;
            }

            var expected = expectedIcons[row];
            var observed = observedIcons[column];
            var (expectedX, expectedY) = transform.Apply(expected.ScreenX, expected.ScreenY);
            result.Add(new AbsoluteMapIconPair
            {
                Expected = expected,
                Observed = observed,
                Error = GetDistance(expectedX, expectedY, observed.CenterX, observed.CenterY),
            });
        }

        return result;
    }

    private static bool IsAbsoluteMapIconTypeCompatible(
        ExpectedVisibleMapIcon expected,
        NearbyMapIcon observed)
    {
        return expected.IconTypes.Overlaps(observed.IconTypes);
    }

    private static bool IsBetterAbsoluteMapIconAlignment(
        MapProjectionTransform candidateTransform,
        List<AbsoluteMapIconPair> candidatePairs,
        MapProjectionTransform currentTransform,
        List<AbsoluteMapIconPair> currentPairs)
    {
        if (candidatePairs.Count != currentPairs.Count)
        {
            return candidatePairs.Count > currentPairs.Count;
        }

        var candidateError = candidatePairs.Count == 0 ? double.MaxValue : candidatePairs.Average(pair => pair.Error);
        var currentError = currentPairs.Count == 0 ? double.MaxValue : currentPairs.Average(pair => pair.Error);
        if (Math.Abs(candidateError - currentError) > 0.25d)
        {
            return candidateError < currentError;
        }

        var candidateCorrection = GetDistance(0, 0, candidateTransform.OffsetX, candidateTransform.OffsetY);
        var currentCorrection = GetDistance(0, 0, currentTransform.OffsetX, currentTransform.OffsetY);
        return candidateCorrection < currentCorrection;
    }

    private static MapProjectionTransform RefineAbsoluteMapIconTransform(List<AbsoluteMapIconPair> pairs)
    {
        var offsetX = GetMedian(pairs.Select(pair => pair.Observed.CenterX - pair.Expected.ScreenX));
        var offsetY = GetMedian(pairs.Select(pair => pair.Observed.CenterY - pair.Expected.ScreenY));
        return new MapProjectionTransform(1d, 1d, offsetX, offsetY);
    }

    private static AbsoluteMapIconAlignment CreateAbsoluteMapIconAlignment(
        MapProjectionTransform transform,
        List<AbsoluteMapIconPair> pairs)
    {
        return new AbsoluteMapIconAlignment
        {
            Transform = transform,
            Pairs = pairs,
            MeanError = pairs.Count == 0 ? 0d : pairs.Average(pair => pair.Error),
        };
    }

    private double GetAbsoluteMapClickUncertainty(AbsoluteMapIconAlignment alignment)
    {
        var scale = _zoomOutMax1080PRatio;
        return alignment.Pairs.Count switch
        {
            0 => AbsoluteMapClickBaseUncertainty * scale,
            1 => Math.Max(10d * scale, alignment.MeanError + 6d * scale),
            2 => Math.Max(7d * scale, alignment.MeanError + 4d * scale),
            _ => Math.Max(4d * scale, alignment.MeanError + 3d * scale),
        };
    }

    private static double GetMedian(IEnumerable<double> values)
    {
        var ordered = values.OrderBy(value => value).ToList();
        if (ordered.Count == 0)
        {
            return 0d;
        }

        var middle = ordered.Count / 2;
        return ordered.Count % 2 == 0
            ? (ordered[middle - 1] + ordered[middle]) / 2d
            : ordered[middle];
    }

    private List<string> GetMapIconTypesForTargetType(string targetType)
    {
        if (string.IsNullOrEmpty(targetType))
        {
            return [];
        }

        return _assets.MapChooseIconRoList
            .Select(ro => GetMapChooseIconType(GetMapChooseIconFileName(ro)))
            .Distinct(StringComparer.Ordinal)
            .Where(iconType => IsMapChooseIconTypeMatch(iconType, targetType))
            .ToList();
    }

    private static void AddNearbyMapIcon(List<NearbyMapIcon> icons, NearbyMapIcon newIcon)
    {
        const double sameIconMaxDistance = 18;
        var sameIcon = icons.FirstOrDefault(icon => GetDistance(icon.CenterX, icon.CenterY, newIcon.CenterX, newIcon.CenterY) <= sameIconMaxDistance);
        if (sameIcon == null)
        {
            icons.Add(newIcon);
            return;
        }

        sameIcon.IconTypes.UnionWith(newIcon.IconTypes);

        if (newIcon.DistanceToTarget < sameIcon.DistanceToTarget)
        {
            newIcon.IconTypes.UnionWith(sameIcon.IconTypes);
            icons.Remove(sameIcon);
            icons.Add(newIcon);
        }
    }

    /// <summary>
    /// Identify the candidate list once and click; Template/OCR determines the result of the same frame and does not perform stable re-checking.
    /// </summary>
    private async Task<MapChooseCandidate?> TryClickMapChooseCandidate(
        ImageRegion imageRegion,
        GiTpPosition? targetTp)
    {
        var candidate = GetPreferredMapChooseCandidate(imageRegion, targetTp);
        if (candidate == null)
        {
            return null;
        }

        await ClickMapChooseCandidate(imageRegion, candidate);
        return candidate;
    }

    private MapChooseCandidate? GetPreferredMapChooseCandidate(
        ImageRegion imageRegion,
        GiTpPosition? targetTp)
    {
        // The icon + text line is given priority; if there is no match, scan the entire OCR column by the target name.
        var candidates = GetMapChooseCandidates(imageRegion);
        if (candidates.Count > 0)
        {
            return ChooseMapCandidate(candidates, targetTp);
        }

        return GetMapChooseCandidateByTargetText(imageRegion, targetTp);
    }

    private MapChooseCandidate? GetMapChooseCandidateByTargetText(
        ImageRegion imageRegion,
        GiTpPosition? targetTp)
    {
        if (targetTp == null)
        {
            return null;
        }

        var targetName = NormalizeCandidateText(targetTp.Name ?? string.Empty);
        if (string.IsNullOrEmpty(targetName))
        {
            return null;
        }

        // Fallback when icon match fails: Candidate column 220 wide range OCR, must hit target name uniquely.
        var assetScale = imageRegion.Width / 1920d;
        var textSearchRect = new Rect(
            _assets.MapChooseIconRoi.Right - (int)Math.Round(12 * assetScale),
            _assets.MapChooseIconRoi.Y,
            (int)Math.Round(220 * assetScale),
            _assets.MapChooseIconRoi.Height).ClampTo(imageRegion.SrcMat);
        if (textSearchRect.Width <= 0 || textSearchRect.Height <= 0)
        {
            return null;
        }

        var textRegions = imageRegion.FindMulti(RecognitionObject.Ocr(textSearchRect));

        try
        {
            var matchedRegions = textRegions
                .Where(region =>
                {
                    var optionName = NormalizeCandidateText(region.Text);
                    return !string.IsNullOrEmpty(optionName) && region.Text.Length < 10 &&
                           (optionName == targetName || optionName.Contains(targetName) || targetName.Contains(optionName));
                })
                .ToList();
            if (matchedRegions.Count != 1)
            {
                return null;
            }

            var matchedRegion = matchedRegions[0];
            var horizontalPadding = (int)Math.Round(12 * assetScale);
            var verticalPadding = (int)Math.Round(8 * assetScale);
            var minClickWidth = (int)Math.Round(220 * assetScale);
            var textRect = matchedRegion.ToRect().ClampTo(imageRegion.SrcMat);
            var clickRect = new Rect(
                textRect.X - horizontalPadding,
                textRect.Y - verticalPadding,
                Math.Max(minClickWidth, textRect.Width + horizontalPadding * 2),
                textRect.Height + verticalPadding * 2).ClampTo(imageRegion.SrcMat);

            return new MapChooseCandidate
            {
                IconFileName = string.Empty,
                IconType = string.Empty,
                Text = CleanCandidateText(matchedRegion.Text),
                IconRect = new Rect(
                    _assets.MapChooseIconRoi.X,
                    clickRect.Y,
                    _assets.MapChooseIconRoi.Width,
                    clickRect.Height),
                TextRect = textRect,
                ClickRect = clickRect,
            };
        }
        finally
        {
            textRegions.ForEach(region => region.Dispose());
        }
    }

    /// <summary>
    /// Match all icons in MapChooseIconRoi and perform text recognition on each line.
    /// </summary>
    private List<MapChooseCandidate> GetMapChooseCandidates(ImageRegion imageRegion)
    {
        var candidates = new List<MapChooseCandidate>();
        var isHdrCapture = _config.CaptureMode == nameof(CaptureModes.WindowsGraphicsCaptureHdr);
        var threshold = isHdrCapture ? 0.7 : 0.8;

        // Match all icons in MapChooseIconRoi.
        var mapChooseIconRoi = imageRegion.CacheGreyMat[_assets.MapChooseIconRoi];
        using var ownedMapChooseIconRoi = mapChooseIconRoi;
        for (var i = 0; i < _assets.MapChooseIconGreyMatList.Count; i++)
        {
            var iconFileName = GetMapChooseIconFileName(_assets.MapChooseIconRoList[i]);
            var iconType = GetMapChooseIconType(iconFileName);
            var iconRects = MatchTemplateHelper.MatchOnePicForOnePic(
                mapChooseIconRoi,
                _assets.MapChooseIconGreyMatList[i],
                null,
                threshold);

            // Sort by height, processing each row from top to bottom.
            foreach (var relativeIconRect in iconRects.OrderBy(x => x.Y))
            {
                var iconRect = new Rect(
                    _assets.MapChooseIconRoi.X + relativeIconRect.X,
                    _assets.MapChooseIconRoi.Y + relativeIconRect.Y,
                    relativeIconRect.Width,
                    relativeIconRect.Height);
                if (HasSameMapChooseCandidate(candidates, iconRect))
                {
                    continue;
                }

                // 220 width text area to the right of the icon.
                var textRect = new Rect(iconRect.X + iconRect.Width, iconRect.Y - 8, 220, iconRect.Height + 16).ClampTo(imageRegion.SrcMat);
                if (textRect.Width <= 0 || textRect.Height <= 0)
                {
                    continue;
                }

                string text;
                {
                    using var textRa = imageRegion.DeriveCrop(textRect);
                    using var textRegion = textRa.Find(new RecognitionObject
                    {
                        RecognitionType = RecognitionTypes.ColorRangeAndOcr,
                        ColorConversionCode = ColorConversionCodes.BGR2HLS,
                        LowerColor = new Scalar(0, 245, 0), // Only highlight white text
                        UpperColor = new Scalar(180, 255, 15),
                    });
                    text = CleanCandidateText(textRegion.Text);
                }

                // Real candidate rows must have option text. No text/single word matching is probably a mismatch by the map UI (such as Domain.png) and cannot be clicked.
                if (text.Length <= 1)
                {
                    continue;
                }

                var clickRect = new Rect(textRect.X, textRect.Y, Math.Min(textRect.Width, 220), textRect.Height).ClampTo(imageRegion.SrcMat);
                candidates.Add(new MapChooseCandidate
                {
                    IconFileName = iconFileName,
                    IconType = iconType,
                    Text = text,
                    IconRect = iconRect,
                    TextRect = textRect,
                    ClickRect = clickRect,
                });
            }
        }

        var orderedCandidates = candidates.OrderBy(x => x.IconRect.Y).ToList();
        for (var i = 0; i < orderedCandidates.Count; i++)
        {
            orderedCandidates[i].Index = i + 1;
        }

        return orderedCandidates;
    }

    private MapChooseCandidate? ChooseMapCandidate(
        List<MapChooseCandidate> candidates,
        GiTpPosition? targetTp)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        var orderedByY = candidates.OrderBy(x => x.IconRect.Y).ToList();
        var targetName = NormalizeCandidateText(targetTp?.Name?.Trim() ?? string.Empty);
        if (string.IsNullOrEmpty(targetName))
        {
            return orderedByY[0]; // When there is no target name, it is the same as the old version. Click on the top item.
        }

        MapChooseCandidate? best = null;
        var bestScore = -1;
        foreach (var candidate in orderedByY)
        {
            var score = GetCandidateNameOverlapScore(candidate.Text, targetName);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        if (bestScore <= 0 || best == null)
        {
            return orderedByY[0]; // If the name does not match, return to the previous item.
        }

        return best;
    }

    /// <summary>
    /// Similarity between OCR text and tp.json name: the number of characters that appear repeatedly with the name in OCR (no lower limit).
    /// </summary>
    private static int GetCandidateNameOverlapScore(string candidateText, string normalizedTargetName)
    {
        var normalizedCandidate = NormalizeCandidateText(candidateText);
        if (string.IsNullOrEmpty(normalizedCandidate) || string.IsNullOrEmpty(normalizedTargetName))
        {
            return 0;
        }

        return normalizedCandidate.Count(ch => normalizedTargetName.Contains(ch));
    }

    private static bool IsMapChooseIconTypeMatch(string iconType, string targetType)
    {
        if (string.IsNullOrEmpty(iconType) || string.IsNullOrEmpty(targetType))
        {
            return false;
        }

        return iconType switch
        {
            "Domain" => targetType is "OneTimeDomain" or "BlessDomain" or "ForgeryDomain" or "MasteryDomain" or "TrounceDomain",
            _ => string.Equals(iconType, targetType, StringComparison.Ordinal)
        };
    }

    private static string GetMapChooseIconFileName(RecognitionObject recognitionObject)
    {
        return (recognitionObject.Name ?? string.Empty).Replace("MapChooseIcon", string.Empty);
    }

    private static string GetMapChooseIconType(string iconFileName)
    {
        return iconFileName switch
        {
            "TeleportWaypoint.png" or "MarkTransPointMoonTower.png" => "TeleportWaypoint",
            "StatueOfTheSeven.png" => "Goddess",
            "Domain.png" or "Domain2.png" => "Domain",
            "ObsidianTotemPole.png" => "NatlanObsidianTotemPole",
            "NodKraiMeetingPoint.png" => "NodKraiMeetingPoint",
            "SnezhnayaMeetingPoint.png" => "SnezhnayaMeetingPoint",
            "Train.png" => "Train",
            "TheCatsTail.png" => "TheCatsTail",
            "StygianOnslaught.png" => "StygianOnslaught",
            _ => iconFileName.Replace(".png", string.Empty)
        };
    }

    private static bool HasSameMapChooseCandidate(List<MapChooseCandidate> candidates, Rect iconRect)
    {
        return candidates.Any(candidate =>
            Math.Abs(candidate.IconRect.X - iconRect.X) <= 6 &&
            Math.Abs(candidate.IconRect.Y - iconRect.Y) <= 6);
    }

    private async Task ClickMapChooseCandidate(ImageRegion imageRegion, MapChooseCandidate candidate)
    {
        // There is an animation in the candidate list. After recognition, you must wait for a while to click.
        var time = _config.QuickTeleportConfig.TeleportListClickDelay;
        await _runtime.Delay(time < 200 ? 200 : time, ct);
        Logger.LogInformation("Click on the candidate list: {Text}", candidate.Text);
        imageRegion.ClickTo(candidate.ClickRect.X, candidate.ClickRect.Y, candidate.ClickRect.Width, candidate.ClickRect.Height);
        await _runtime.Delay(150, ct);
    }

    private static double GetDistance(double x1, double y1, double x2, double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static string CleanCandidateText(string text)
    {
        return text.Replace(">", string.Empty).Replace("＞", string.Empty).Trim();
    }

    private static string NormalizeCandidateText(string text)
    {
        var cleaned = CleanCandidateText(text);
        return new string(cleaned.Where(ch => !char.IsWhiteSpace(ch) && ch != '-' && ch != '－' && ch != '·').ToArray());
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private static bool IsTaskStopException(Exception exception)
    {
        return exception is NormalEndException or OperationCanceledException;
    }

    /// <summary>
    /// A given mapping relationship can be expressed in the form of (x, y) pairs, where x is the input value and y is the output value
    ///    1 - 1
    ///  0.8 - 2
    ///  0.6 - 3
    ///  0.4 - 4
    ///  0.2 - 5
    ///    0 - 6
    /// y=−5x+6
    /// </summary>
    /// <param name="region"></param>
    /// <returns></returns>
    public double GetBigMapZoomLevel(ImageRegion region)
    {
        var s = Bv.GetBigMapScale(region);
        // Zoom levels 1~6
        return (-5 * s) + 6;
    }
}

public class MapPositionNotRecognizedException : Exception
{
    public MapPositionNotRecognizedException(string message) : base(message)
    {
    }

    public MapPositionNotRecognizedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
