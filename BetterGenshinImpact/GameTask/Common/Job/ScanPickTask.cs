using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Scan and pick tasks
/// Please use it in a safe area
/// </summary>
public class ScanPickTask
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
    /// Snapshot of input coordinate scaling at construction time
    /// </summary>
    private readonly double _dpi;

    /// <summary>
    /// Snapshot of capture window area at construction time
    /// </summary>
    private readonly RECT _realCaptureRect;

    /// <summary>
    /// Create a scan pick task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ScanPickTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _dpi = runtime.SystemInfo.DpiScale;
        _realCaptureRect = runtime.SystemInfo.CaptureAreaRect;
    }

    public async Task Start(CancellationToken ct, int? seconds = null)
    {
        try
        {
            await DoOnce(ct, seconds);
        }
        catch (Exception e)
        {
            Logger.LogDebug(e, "Abnormality in picking up surrounding items");
            Logger.LogError("Abnormality in picking up surrounding items: {Msg}", e.Message);
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }

    public async Task DoOnce(CancellationToken ct, int? seconds = null)
    {
        // Each scan holds the model independently and is released when it ends or is canceled, allowing the same task instance to be scanned again.
        using var predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiWorld);
        var sec = seconds ?? _config.AutoFightConfig.PickDropsAfterFightSeconds;
        Stopwatch timeoutStopwatch = Stopwatch.StartNew();
        TimeSpan finishTime = TimeSpan.FromSeconds(sec);

        InputHub.Foreground.SimulateAction(GIActions.Drop);
        await ResetCamera(ct);

        while (!ct.IsCancellationRequested && timeoutStopwatch.Elapsed < finishTime)
        {
            var (hasItems, pickItems) = DetectPickableItems(predictor);
            // Logger.LogInformation("There are items that can be picked up: {0}", hasItems);
            if (!hasItems)
            {
                InputHub.ReleaseAll();
                await ResetCamera(ct);
                for (var i = 0; i < 10 && timeoutStopwatch.Elapsed < finishTime; i++)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(400, 0);
                    if (i > 5) //Mobile scanning is not considered in the early stage
                        await WalkByDirection(ct, GIActions.MoveForward, 100);
                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                    await _runtime.Delay(300, ct);
                    (hasItems, pickItems) = DetectPickableItems(predictor);
                    if (hasItems) break;
                }
            }

            // When no items are found in the entire circle, do not end the scan early and continue scanning for the configured duration.
            if (!hasItems)
            {
                continue;
            }

            // When an object is hit in the scanning circle, the camera has been turned to the direction of the object and moves directly while maintaining the current perspective;
            // The detected coordinates are only valid under the current perspective. Returning to the camera will cause the object to move out of the field of view and the coordinates to become invalid.

            // Assume 1080p resolution
            // approximate dist=(x-960)**2+14*(y-888.88)**2

            pickItems = pickItems.OrderBy(rect => Math.Pow(rect.X - 960, 2) +
                14 * Math.Pow(rect.Bottom - 888.88, 2)).ToList();
            var toPickItem = pickItems[0];
            Logger.LogDebug("Fetching: {0}", toPickItem);
            Logger.LogDebug("Using coord: {0} {1}", toPickItem.X, toPickItem.Bottom);
            MoveTowardsItem(toPickItem);

            await _runtime.Delay(200, ct);
            InputHub.Foreground.SimulateAction(GIActions.Drop);
        }
        Logger.LogInformation("Timeout or there are no items to pick up in the field of view, the scan ends.");
        InputHub.ReleaseAll();
        InputHub.Foreground.SimulateAction(GIActions.Drop);
    }

    /// <summary>
    /// Moves the character towards the specified item by controlling movement keys
    /// </summary>
    /// <param name="toPickItem">The item to move towards</param>
    private static void MoveTowardsItem(Rect toPickItem)
    {
        // Need to avoid pressing two opposite keys at the same time
        // The left and right steering is no longer limited by the y coordinate of the bottom edge of the item: regardless of distance, the steering is based on the lateral offset of the center of the item relative to the center of the screen (960).
        // Avoid the problem that objects dropped diagonally in the distance can only be approached straight away and cannot be picked up.
        var itemCenterX = toPickItem.X + toPickItem.Width / 2.0;
        if (itemCenterX < 880)
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
        }
        else if (itemCenterX > 1040)
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyDown);
        }
        else
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
        }

        if (toPickItem.Bottom < 770)
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        }
        else if (toPickItem.Bottom > 900)
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
        }
        else
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
        }
    }

    /// <summary>
    /// Detects pickable items in the current view
    /// </summary>
    /// <returns>A tuple containing whether items were found and the list of pickable items</returns>
    private (bool hasItems, List<Rect> pickItems) DetectPickableItems(BgiYoloPredictor predictor)
    {
        using var ra = _runtime.CaptureToRectArea();
        var resultDic = predictor.Detect(ra);
        // Filter out items that can be picked up
        var pickItems = resultDic.Where(x => x.Key is "drops" or "ore")
            .SelectMany(x => x.Value).ToList();
        return (pickItems.Count > 0, pickItems);
    }

    private async Task WalkByDirection(CancellationToken ct, GIActions act, int ms = 1000)
    {
        InputHub.Foreground.SimulateAction(act, KeyType.KeyDown);
        await _runtime.Delay(ms, ct);
        InputHub.Foreground.SimulateAction(act, KeyType.KeyUp);
    }

    // Return to normal and move the perspective down
    private async Task ResetCamera(CancellationToken ct)
    {
        InputHub.Foreground.Mouse.MiddleButtonClick();
        await _runtime.Delay(500, ct);
        InputHub.Foreground.Mouse.MoveMouseBy(0, (int)(500 * _dpi));
        await _runtime.Delay(100, ct);
    }
}
