using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoSkip.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoSkip;

/// <summary>
/// Legacy automated tracking tasks
/// </summary>
/// <param name="runtime">The running environment used for this run, only use it for screenshots, waiting and window activation</param>
/// <param name="param">Task parameters</param>
public class AutoTrackTask(GameRuntime runtime, AutoTrackParam param) : BaseIndependentTask(runtime.SystemInfo)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    // /// <summary>
    // /// Ready to move forward
    // /// </summary>
    // private bool _readyMoveForward = false;

    /// <summary>
    /// task distance
    /// </summary>
    private Rect _missionDistanceRect = default;

    private CancellationToken _ct;

    /// <summary>
    /// Start legacy automated tracing tasks using the caller token.
    /// </summary>
    public async Task Start(CancellationToken ct)
    {
        var hasLock = false;
        try
        {
            hasLock = await TaskSemaphore.WaitAsync(0);
            if (!hasLock)
            {
                Logger.LogError("Failed to start the automatic tracking function: There is currently an independent task running, please do not repeat the task!");
                return;
            }

            _runtime.Window.Activate();

            Logger.LogInformation("→ {Text}", "Automatic tracking, start!");

            _ct = ct;

            TrackMission();
        }
        catch (NormalEndException e)
        {
            Logger.LogInformation("Automatic tracking interruption:" + e.Message);
        }
        catch (Exception e)
        {
            Logger.LogError(e.Message);
            Logger.LogDebug(e.StackTrace);
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
            Logger.LogInformation("→ {Text}", "Automatic tracking ends");

            if (hasLock)
            {
                TaskSemaphore.Release();
            }
        }
    }

    private void TrackMission()
    {
        // Confirm that the following task will be executed only in the main interface.
        using var ra = _runtime.CaptureToRectArea();
        var paimonMenuRa = ra.Find(ElementRecognition.Get("PaimonMenu", ra));
        if (!paimonMenuRa.IsExist())
        {
            _runtime.Sleep(5000, _ct);
            return;
        }

        // The task text has animation effects, please wait 2 seconds to take a screenshot again.
        InputHub.Foreground.Mouse.MoveMouseBy(0, 7000);
        _runtime.Sleep(2000, _ct);

        // OCR mission text below the minimap
        var textRaList = OcrMissionTextRaList(paimonMenuRa);
        if (textRaList.Count == 0)
        {
            Logger.LogInformation("Task text not found");
            _runtime.Sleep(5000, _ct);
            return;
        }

        // Extract distance from task text
        var distance = GetDistanceFromMissionText(textRaList);
        Logger.LogInformation("Task tracking: {Text}", "distance" + distance + "m");
        if (distance >= 150)
        {
            // If the distance is greater than 150 meters, teleport to the nearest teleportation point first.
            // J Open the mission, switch tracking and open the map. The center point is the mission point.
            InputHub.Foreground.SimulateAction(GIActions.OpenQuestMenu);
            _runtime.Sleep(800, _ct);
            // TODO identifies whether it is in the task interface
            // Switch tracking
            var btn = ra.Derive(CaptureRect.Width - 250, CaptureRect.Height - 60);
            btn.Click();
            _runtime.Sleep(200, _ct);
            btn.Click();
            _runtime.Sleep(1500, _ct);

            // Find all teleport points
            using var mapCapture = _runtime.CaptureToRectArea();
            var tpPointList = MatchTemplateHelper.MatchMultiPicForOnePic(mapCapture.CacheGreyMat, QuickTeleportAssets.Get(mapCapture).MapChooseIconGreyMatList);
            if (tpPointList.Count > 0)
            {
                // Select the teleport point closest to the center point
                var centerX = mapCapture.Width / 2;
                var centerY = mapCapture.Height / 2;
                var minDistance = double.MaxValue;
                Rect nearestRect = default;
                foreach (var tpPoint in tpPointList)
                {
                    var distanceTp = Math.Sqrt(Math.Pow(Math.Abs(tpPoint.X - centerX), 2) + Math.Pow(Math.Abs(tpPoint.Y - centerY), 2));
                    if (distanceTp < minDistance)
                    {
                        minDistance = distanceTp;
                        nearestRect = tpPoint;
                    }
                }

                mapCapture.Derive(nearestRect).Click();
                // Wait for automatic transfer to complete
                _runtime.Sleep(2000, _ct);

                using var bigMapCapture = _runtime.CaptureToRectArea();
                if (Bv.IsInBigMapUi(bigMapCapture))
                {
                    Logger.LogWarning("Still in the big map interface, the transfer failed.");
                }
                else
                {
                    _runtime.Sleep(500, _ct);
                    NewRetry.Do(() =>
                    {
                        using var mainUiCapture = _runtime.CaptureToRectArea();
                        if (!Bv.IsInMainUi(mainUiCapture))
                        {
                            Logger.LogInformation("Did not enter the main interface, continue to wait.");
                            throw new RetryException("Did not enter the main interface");
                        }
                    }, TimeSpan.FromSeconds(1), 100);
                    StartTrackPoint();
                }
            }
            else
            {
                Logger.LogWarning("Teleport not found");
            }
        }
        else
        {
            StartTrackPoint();
        }
    }

    private void StartTrackPoint()
    {
        // V key direct tracking
        InputHub.Foreground.SimulateAction(GIActions.QuestNavigation);
        _runtime.Sleep(3000, _ct);

        using var ra = _runtime.CaptureToRectArea();
        var blueTrackPointRa = ra.Find(ElementRecognition.Get("BlueTrackPoint", ra));
        if (blueTrackPointRa.IsExist())
        {
            MakeBlueTrackPointDirectlyAbove();
        }
        else
        {
            Logger.LogWarning("Tracking point not found for the first time");
        }
    }

    /// <summary>
    /// Find the tracking point and adjust the direction
    /// </summary>
    private void MakeBlueTrackPointDirectlyAbove()
    {
        // return new Task(() =>
        // {
        int prevMoveX = 0;
        bool wDown = false;
        while (!_ct.IsCancellationRequested)
        {
            using var ra = _runtime.CaptureToRectArea();
            var blueTrackPointRa = ra.Find(ElementRecognition.Get("BlueTrackPoint", ra));
            if (blueTrackPointRa.IsExist())
            {
                // Position the tracking point above the bird's eye view
                var centerY = blueTrackPointRa.Y + blueTrackPointRa.Height / 2;
                if (centerY > CaptureRect.Height / 2)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(-50, 0);
                    if (wDown)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                        wDown = false;
                    }
                    Debug.WriteLine("Position the tracking point above the bird's eye view");
                    continue;
                }

                // Adjust direction
                var centerX = blueTrackPointRa.X + blueTrackPointRa.Width / 2;
                var moveX = (centerX - CaptureRect.Width / 2) / 8;
                moveX = moveX switch
                {
                    > 0 and < 10 => 10,
                    > -10 and < 0 => -10,
                    _ => moveX
                };
                if (moveX != 0)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(moveX, 0);
                    Debug.WriteLine("Adjust direction:" + moveX);
                }

                if (moveX == 0 || prevMoveX * moveX < 0)
                {
                    if (!wDown)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                        wDown = true;
                    }
                }

                if (Math.Abs(moveX) < 50 && Math.Abs(centerY - CaptureRect.Height / 2) < 200)
                {
                    if (wDown)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                        wDown = false;
                    }
                    // recognition distance
                    using var distanceRegion = ra.CacheGreyMat[_missionDistanceRect];
                    var text = OcrFactory.Paddle.OcrWithoutDetector(distanceRegion);
                    if (StringUtils.TryExtractPositiveInt(text) is > -1 and <= 3)
                    {
                        Logger.LogInformation("任务追踪：到达目标,识别结果[{Text}]", text);
                        break;
                    }
                    Logger.LogInformation("Mission Tracking: Reaching the Goal");
                    break;
                }

                prevMoveX = moveX;
            }
            else
            {
                // random move
                Logger.LogInformation("Tracking point not found");
            }

            InputHub.Foreground.Mouse.MoveMouseBy(0, 500); // Guaranteed bird's-eye view
            _runtime.Sleep(100);
        }
        // });
    }

    private int GetDistanceFromMissionText(List<Region> textRaList)
    {
        // Print all task text
        var text = textRaList.Aggregate(string.Empty, (current, textRa) => current + textRa.Text.Trim() + "|");
        Logger.LogInformation("Task tracking: {Text}", text);

        foreach (var textRa in textRaList)
        {
            if (textRa.Text.Length < 8 && textRa.Text.Contains('m', StringComparison.OrdinalIgnoreCase))
            {
                _missionDistanceRect = textRa.ConvertSelfPositionToGameCaptureRegion();
                return StringUtils.TryExtractPositiveInt(textRa.Text);
            }
        }

        return -1;
    }

    private List<Region> OcrMissionTextRaList(Region paimonMenuRa)
    {
        using var capture = _runtime.CaptureToRectArea();
        return capture.FindMulti(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect(paimonMenuRa.X, paimonMenuRa.Y - 15 + 210,
                (int)(300 * AssetScale), (int)(100 * AssetScale))
        });
    }
}
