using BetterGenshinImpact.Core.Input;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Look down to find the designated icon
/// </summary>
public class LowerHeadThenWalkToTask
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    private Rect CaptureRect => _runtime.SystemInfo.ScaleMax1080PCaptureRect;

    private double AssetScale => _runtime.SystemInfo.AssetScale;

    private readonly RecognitionObject _trackPoint;

    private int _timeoutMilliseconds;


    /// <summary>
    /// Create the task of looking down to find the specified icon
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="targetMatName">Target icon material name</param>
    /// <param name="timeoutMilliseconds">Trace timeout (milliseconds) </param>
    public LowerHeadThenWalkToTask(GameRuntime runtime, string targetMatName, int timeoutMilliseconds = 30000)
    {
        _runtime = runtime;
        _timeoutMilliseconds = timeoutMilliseconds;
        _trackPoint = new RecognitionObject
        {
            Name = "TrackPoint",
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage(@"Common\Element", targetMatName, runtime.SystemInfo),
            RegionOfInterest = new Rect((int)(300 * AssetScale), 0, CaptureRect.Width - (int)(600 * AssetScale), CaptureRect.Height),
            Threshold = 0.6,
            DrawOnWindow = true
        }.InitTemplate();
    }

    public async Task<bool> Start(CancellationToken ct)
    {
        using var initialCapture = _runtime.CaptureToRectArea();
        if (initialCapture.Find(_trackPoint).IsEmpty())
        {
            // Not recognized for the first time: lower your head and rotate the view once and try again.
            // Tracking point icons that are occluded (such as the battle preparation interaction box) may be exposed after the perspective changes. Actively lowering your head and turning is more time-saving than waiting for automatic zooming.
            Logger.LogInformation("Tracking point not found, lower your head and rotate the camera angle and try again");
            InputHub.Foreground.Mouse.MoveMouseBy(0, 800); // Lower your head (guarantee a bird’s-eye view)
            await _runtime.Delay(500, ct);

            using var retryCapture = _runtime.CaptureToRectArea();
            if (retryCapture.Find(_trackPoint).IsEmpty())
            {
                Logger.LogInformation("Tracking point not found, mission stopped");
                throw new Exception("Tracking point not found");
            }

            return await MakeTrackPointDirectlyAbove(ct);
        }

        return await MakeTrackPointDirectlyAbove(ct);
    }

    private async Task<bool> MakeTrackPointDirectlyAbove(CancellationToken ct)
    {
        try
        {
            double dpi = _runtime.SystemInfo.DpiScale;
            var startTime = DateTime.Now;
            int prevMoveX = 0;
            while (!ct.IsCancellationRequested)
            {
                using var ra = _runtime.CaptureToRectArea();
                var trackPointRa = ra.Find(_trackPoint);
                if (trackPointRa.IsExist())
                {
                    // Position the tracking point above the bird's eye view
                    var centerY = trackPointRa.Y + trackPointRa.Height / 2;
                    if (centerY > CaptureRect.Height / 2)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy(-50, 0);
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

                        Debug.WriteLine("Position the tracking point above the bird's eye view");
                        continue;
                    }

                    // Adjust direction
                    var centerX = trackPointRa.X + trackPointRa.Width / 2;
                    var moveX = (int)((centerX - CaptureRect.Width / 2.0) / 8 / dpi);
                    moveX = moveX switch
                    {
                        >= 10 and < 50 => 80 + moveX,
                        > -50 and <= -10 => -80 + moveX,
                        > 0 and < 10 => 10 + moveX,
                        > -10 and < 0 => -10 + moveX,
                        _ => moveX
                    };
                    if (moveX != 0)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy(moveX, 0);
                        Debug.WriteLine("Adjust direction:" + moveX);
                    }

                    if (moveX == 0 || prevMoveX * moveX < 0)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                    }
                    else
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    }

                    // Identify F
                    var text = Bv.FindFKeyText(ra);
                    if (!string.IsNullOrEmpty(text) && text.Contains("activation"))
                    {
                        Logger.LogInformation("追踪：识别到[{Msg}]", text);
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                        return true;
                    }

                    prevMoveX = moveX;
                }
                else
                {
                    // random move
                    Logger.LogInformation("Tracking target not found");
                }

                if (DateTime.Now - startTime > TimeSpan.FromMilliseconds(_timeoutMilliseconds))
                {
                    Logger.LogInformation("Trace timeout");
                    return false;
                }

                InputHub.Foreground.Mouse.MoveMouseBy(0, 800); // Guaranteed bird's-eye view (head down)
                await _runtime.Delay(100, ct);
            }

            return false;
        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }
}
