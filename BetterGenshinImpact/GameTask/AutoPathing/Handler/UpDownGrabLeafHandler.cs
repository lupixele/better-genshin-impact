using BetterGenshinImpact.Core.Input;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;
using static BetterGenshinImpact.Core.Recognition.OpenCv.OpenCvCommonHelper;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Sumeru four-leaf seal
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class UpDownGrabLeafHandler(GameRuntime runtime) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    private const int InitialVerticalMovement = 1000;
    private const int MovementDirectionChangeInterval = 10;
    private const int TotalCycles = 40;
    private const int DelayBetweenCycles = 100;
    private const int ConsecutiveDetectionsRequired = 2;
    private const int DetectionDelayMs = 150;
    
    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Try to find {syy}", "four-leaf seal");
        int direction = 1;
        if (!String.IsNullOrEmpty(waypointForTrack?.ActionParams))
        {
            direction = waypointForTrack.ActionParams == "up" ? 1 : -1;
        }
        int verticalMovement = direction * InitialVerticalMovement;
        int remainingCycles = TotalCycles;
        int consecutiveDetections = 0;
        
        while (remainingCycles > 0 && !ct.IsCancellationRequested)
        {
            if (remainingCycles % MovementDirectionChangeInterval == 0)
                verticalMovement = -verticalMovement;
                
            bool currentDetection = DetectLeaf();
            
            if (currentDetection)
            {
                consecutiveDetections++;
                Logger.LogInformation("检测到四叶印 ({current}/{required})", consecutiveDetections, ConsecutiveDetectionsRequired);
                
                if (consecutiveDetections >= ConsecutiveDetectionsRequired)
                {
                    await InteractWithLeaf(ct);
                    return;
                }
                
                await _runtime.Delay(DetectionDelayMs, ct);
            }
            else
            {
                consecutiveDetections = 0;
                InputHub.Foreground.Mouse.MoveMouseBy(0, verticalMovement);
                await _runtime.Delay(DelayBetweenCycles, ct);
                remainingCycles--;
            }
        }
        // Perspective returns to normal after failure
        InputHub.Foreground.Mouse.MiddleButtonClick();
        await _runtime.Delay(300, ct);
        Logger.LogError("No four-leaf seal found");
    }
    
    private bool DetectLeaf()
    {
        using var captureRegion = _runtime.CaptureToRectArea();
        if (captureRegion.SrcMat.Empty())
            return false;
            
        // The first set of detection points (original position)
        Point[] detectPoints = { new(1500, 1000), new( 1508, 1041), new(1500, 987), new(1500, 1010) };
        // The second set of detection points (shifted 120 pixels to the right)
        Point[] detectPointsShifted1 = { new(1620, 1000), new(1628, 1041), new(1620, 987), new(1620, 1010)};
        // The second set of detection points (shifted 104 pixels to the left)
        Point[] detectPointsShifted2 = { new(1396, 1000), new(1404, 1041), new(1396, 987), new(1396, 1010)};
        
        var lower = new Scalar(245, 245, 245);
        var upper = new Scalar(255, 255, 255);
        return CheckPointsInRange(captureRegion.SrcMat, detectPoints, lower, upper) ||
               CheckPointsInRange(captureRegion.SrcMat, detectPointsShifted1, lower, upper) ||
               CheckPointsInRange(captureRegion.SrcMat, detectPointsShifted2, lower, upper);
    }
    
    private async Task InteractWithLeaf(CancellationToken ct)
    {
        Logger.LogInformation("Continuously detect {syy}, start interaction", "four-leaf seal");
        InputHub.Foreground.SimulateAction(GIActions.InteractionInSomeMode);
        await _runtime.Delay(200, ct);
        InputHub.Foreground.Mouse.MiddleButtonClick();
        
        for (int i = 0; i < 20; i++)
        {
            using var screen = _runtime.CaptureToRectArea();
            var isFlying = Bv.GetMotionStatus(screen) == MotionStatus.Fly;
            if (!isFlying)
            {
                // If you can press the space button to take off, it means you have reached the end point.
                InputHub.Foreground.SimulateAction(GIActions.Jump);
                await _runtime.Delay(500, ct);
            }
            else
            {
                break;
            }
        }

        await _runtime.Delay(200, ct);
    }
    
}