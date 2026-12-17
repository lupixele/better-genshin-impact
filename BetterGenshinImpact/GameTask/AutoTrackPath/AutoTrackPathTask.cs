using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoTrackPath.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.GameTask.Model.Area;

using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Runtime;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

/// <summary>
/// Coordinate calculation principle
/// 1. All non-rectangular point coordinates will be converted to the in-game Genshin Impact coordinate system first.
/// 2. All operations involving rectangles will be converted to the full map coordinate system first.
/// 3. All calculations involving the minimap’s viewing angle will be converted to the degree standard used by warpPolar first.
/// </summary>
[Obsolete]
public class AutoTrackPathTask
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    private readonly AutoTrackPathParam _taskParam;

    private GiPath _way;

    // View offset movement unit
    private const int CharMovingUnit = 500;

    private CancellationToken _ct;

    /// <summary>
    /// Create automated route tasks
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="taskParam">Task parameters</param>
    public AutoTrackPathTask(GameRuntime runtime, AllConfig config, AutoTrackPathParam taskParam)
    {
        _runtime = runtime;
        _config = config;
        _taskParam = taskParam;

        var wayJson = File.ReadAllText(Global.Absolute(@"log\way\way2.json"));
        _way = JsonSerializer.Deserialize<GiPath>(wayJson, ConfigService.JsonOptions) ?? throw new Exception("way json deserialize failed");
    }

    /// <summary>
    /// Launch legacy automated route tasks using the caller token.
    /// </summary>
    public async Task Start(CancellationToken ct)
    {
        var hasLock = false;
        try
        {
            hasLock = await TaskSemaphore.WaitAsync(0);
            if (!hasLock)
            {
                Logger.LogError("Failed to start the automatic route function: There is currently an independent task running, please do not repeat the task!");
                return;
            }

            _ct = ct;

            Init();

            // Tp(_tpPositions[260].X, _tpPositions[260].Y);

            await DoTask();
        }
        catch (NormalEndException)
        {
            Logger.LogInformation("Manually interrupting an automatic route");
        }
        catch (Exception e)
        {
            Logger.LogError(e.Message);
            Logger.LogDebug(e.StackTrace);
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
            Logger.LogInformation("→ {Text}", "Automatic route ends");

            if (hasLock)
            {
                TaskSemaphore.Release();
            }
        }
    }

    private void Init()
    {
        _runtime.Window.Activate();
        Logger.LogInformation("→ {Text}", "Automatic route, start!");
    }

    public async Task DoTask()
    {
        // 1. Teleport to the nearest teleport point
        var first = _way.WayPointList[0]; // Analyze the route, the first point is the starting point
        await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).Tp(first.Pt.X, first.Pt.Y);

        // 2. Wait for the transfer to complete
        _runtime.Sleep(1000);
        NewRetry.Do((Action)(() =>
        {
            var ra = _runtime.CaptureToRectArea();
            var miniMapMat = GetMiniMapMat(ra) ?? throw new RetryException("Wait for transfer to complete");
        }), TimeSpan.FromSeconds(1), 100);
        Logger.LogInformation("Transmission completed");
        _runtime.Sleep(1000);

        // 3. Lateral movement offset calibration, move the specified offset, press W and identify the orientation
        var angleOffset = GetOffsetAngle();
        if (angleOffset == 0)
        {
            throw new InvalidOperationException("Lateral shift offset calibration failed");
        }

        // 4. Perform straight line tracking on points

        var trackCts = new CancellationTokenSource();
        _ct.Register(trackCts.Cancel);
        var trackTask = Track(_way.WayPointList, angleOffset, trackCts);
        trackTask.Start();
        var refreshStatusTask = RefreshStatus(trackCts.Token);
        refreshStatusTask.Start();
        var jumpTask = Jump(trackCts.Token);
        jumpTask.Start();
        await Task.WhenAll(trackTask, refreshStatusTask, jumpTask);
    }

    private MotionStatus _motionStatus = MotionStatus.Normal;

    public Task Jump(CancellationToken trackCt)
    {
        return new Task(() =>
        {
            while (!_ct.IsCancellationRequested && !trackCt.IsCancellationRequested)
            {
                if (_motionStatus == MotionStatus.Normal)
                {
                    MovementControl.Instance.SpacePress();
                    _runtime.Sleep(300);
                    if (_motionStatus == MotionStatus.Normal)
                    {
                        MovementControl.Instance.SpacePress();
                        _runtime.Sleep(3500);
                    }
                    else
                    {
                        _runtime.Sleep(1600);
                    }
                }
                else
                {
                    _runtime.Sleep(1600);
                }
            }
        });
    }

    private double _targetAngle = 0;

    public Task RefreshStatus(CancellationToken trackCt)
    {
        return new Task(() =>
        {
            while (!_ct.IsCancellationRequested && !trackCt.IsCancellationRequested)
            {
                using var ra = _runtime.CaptureToRectArea();
                _motionStatus = Bv.GetMotionStatus(ra);

                // var miniMapMat = GetMiniMapMat(ra);
                // if (miniMapMat == null)
                // {
                //     throw new InvalidOperationException("Currently not in the main interface");
                // }
                //
                // var angle = CharacterOrientation.Compute(miniMapMat);
                // CameraOrientation.DrawDirection(ra, angle, "avatar", new Pen(Color.Blue, 1));
                // Debug.WriteLine($"Current character image coordinate system angle: {angle}");

                // var moveAngle = (int)(_targetAngle - angle);
                // Debug.WriteLine($"Rotate to target angle: {_targetAngle}, mouse translation {moveAngle} unit");
                // InputHub.Foreground.Mouse.MoveMouseBy(moveAngle, 0);
                _runtime.Sleep(60);
            }
        });
    }

    public Task Track(List<GiPathPoint> pList, int angleOffsetUnit, CancellationTokenSource trackCts)
    {
        return new Task(() =>
        {
            var currIndex = 0;
            while (!_ct.IsCancellationRequested)
            {
                var ra = _runtime.CaptureToRectArea();
                var miniMapMat = GetMiniMapMat(ra) ?? throw new InvalidOperationException("Currently not in the main interface");

                // Note that the angle of the game coordinate system is clockwise
                var matchingMethod = _config.PathingConditionConfig.MapMatchingMethod;
                var currMapImageAvatarPos = MapManager.GetMap(MapTypes.Teyvat, matchingMethod).GetMiniMapPosition(miniMapMat);
                if (currMapImageAvatarPos.IsEmpty())
                {
                    Debug.WriteLine("Failed to identify minimap location");
                    continue;
                }
                var (nextMapImagePathPoint, nextPointIndex) = GetNextPoint(currMapImageAvatarPos, pList, currIndex); // Dynamically calculate the next point
                var nextMapImagePathPos = nextMapImagePathPoint.MatchPt;
                Logger.LogInformation("下个点位[{Index}]：{nextMapImagePathPos}", nextPointIndex, nextMapImagePathPos);

                var angle = CharacterOrientation.Compute(miniMapMat);
                CameraOrientation.DrawDirection(ra, angle, "avatar", new Pen(Color.Blue, 1));
                Debug.WriteLine($"Current character image coordinate system angle: {angle}, position: {currMapImageAvatarPos}");

                var nextAngle = Math.Round(Math.Atan2(nextMapImagePathPos.Y - currMapImageAvatarPos.Y, nextMapImagePathPos.X - currMapImageAvatarPos.X) * 180 / Math.PI);
                var nextDistance = MathHelper.Distance(nextMapImagePathPos, currMapImageAvatarPos);
                Debug.WriteLine($"Current target point image coordinate system angle: {nextAngle}, distance: {nextDistance}");
                CameraOrientation.DrawDirection(ra, nextAngle, "target", new Pen(Color.Red, 1));

                if (nextDistance < 10)
                {
                    Logger.LogInformation("Reach target point");
                    currIndex = nextPointIndex;
                    MovementControl.Instance.WUp();
                    if (currIndex == pList.Count - 1)
                    {
                        Logger.LogInformation("reach the end");
                        trackCts.Cancel();
                        break;
                    }
                }

                // Convert to mouse movement units
                _targetAngle = nextAngle;
                var moveAngle = (int)(nextAngle - angle);
                moveAngle = (int)(moveAngle * 1d / angleOffsetUnit * CharMovingUnit);
                Debug.WriteLine($"Rotate to target angle: {nextAngle}, mouse translation {moveAngle} unit");
                InputHub.Foreground.Mouse.MoveMouseBy(moveAngle, 0);
                _runtime.Sleep(100);

                miniMapMat = GetMiniMapMat(ra);
                if (miniMapMat == null)
                {
                    throw new InvalidOperationException("Currently not in the main interface");
                }
                angle = CharacterOrientation.Compute(miniMapMat);
                CameraOrientation.DrawDirection(ra, angle, "avatar", new Pen(Color.Blue, 1));

                _runtime.Sleep(100);
                MovementControl.Instance.WDown();

                _runtime.Sleep(50);

                // MovementControl.Instance.WDown();
                // Sleep(80);
            }
        });
    }

    /// <summary>
    ///  map image point
    ///  Find the next closest point among the next 20 points. The key point must go to
    /// </summary>
    /// <param name="currPoint"></param>
    /// <param name="pList"></param>
    /// <param name="currIndex"></param>
    /// <returns></returns>
    public (GiPathPoint, int) GetNextPoint(Point2f currPoint, List<GiPathPoint> pList, int currIndex)
    {
        var nextNum = Math.Min(currIndex + 20, pList.Count - 1); // Find the latest 20 points at most
        var minDistance = double.MaxValue;
        var minDistancePoint = pList[currIndex];
        var minDistanceIndex = currIndex;
        // var minDistanceButGt = double.MaxValue;
        // var minDistancePointButGt = pList[currIndex];
        // var minDistanceIndexButGt = currIndex;
        for (var i = currIndex; i < nextNum; i++)
        {
            var nextPoint = pList[i + 1];
            var nextMapImagePos = nextPoint.MatchPt;
            var distance = MathHelper.Distance(nextMapImagePos, currPoint);
            if (distance < minDistance)
            {
                minDistance = distance;
                minDistancePoint = nextPoint;
                minDistanceIndex = i + 1;
                // if (distance > 5)
                // {
                //     minDistanceButGt = distance;
                //     minDistancePointButGt = nextPoint;
                //     minDistanceIndexButGt = i;
                // }
            }

            if (GiPathPoint.IsKeyPoint(nextPoint))
            {
                break;
            }
        }

        // return minDistanceButGt >= double.MaxValue ? (minDistancePointButGt, minDistanceIndexButGt) : (minDistancePoint, minDistanceIndex);
        return (minDistancePoint, minDistanceIndex);
    }

    public int GetOffsetAngle()
    {
        var angle1 = GetCharacterOrientationAngle();
        InputHub.Foreground.Mouse.MoveMouseBy(CharMovingUnit, 0);
        _runtime.Sleep(500);
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        _runtime.Sleep(100);
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        // InputHub.Foreground.Keyboard.KeyDown(User32.VK.VK_W).Sleep(100).KeyUp(User32.VK.VK_W);
        _runtime.Sleep(1000);
        var angle2 = GetCharacterOrientationAngle();
        var angleOffset = angle2 - angle1;
        Logger.LogInformation("Lateral movement offset calibration: mouse translation {CharMovingUnit} unit, angle rotation {AngleOffset}", CharMovingUnit, angleOffset);
        return angleOffset;
    }

    public Mat? GetMiniMapMat(ImageRegion ra)
    {
        var paimon = ra.Find(ElementRecognition.Get("PaimonMenu", ra));
        if (paimon.IsExist())
        {
            return new Mat(ra.SrcMat, new Rect(paimon.X + 24, paimon.Y - 15, 210, 210));
        }

        return null;
    }

    public int GetCharacterOrientationAngle()
    {
        var ra = _runtime.CaptureToRectArea();
        var miniMapMat = GetMiniMapMat(ra) ?? throw new InvalidOperationException("Currently not in the main interface");
        var angle = CharacterOrientation.Compute(miniMapMat);
        Logger.LogInformation("Current angle: {Angle}", angle);
        // CameraOrientation.DrawDirection(ra, angle);
        return angle;
    }
}
