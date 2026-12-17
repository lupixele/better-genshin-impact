using BetterGenshinImpact.Core.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoPathing.Handler;

/// <summary>
/// Trigger the use of props
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class UseGadgetHandler(GameRuntime runtime) : IActionHandler
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public async Task RunAsync(CancellationToken ct, WaypointForTrack? waypointForTrack = null, object? config = null)
    {
        Logger.LogInformation("Execute {Text}", "Use props");
        InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);


        if (waypointForTrack != null
            && !string.IsNullOrEmpty(waypointForTrack.ActionParams)
            && waypointForTrack.ActionParams.Contains("not_wait", StringComparison.OrdinalIgnoreCase))
        {
            // don't wait
            InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
        }
        else
        {
            double maxWaitSeconds = 100;
            if (waypointForTrack != null
                && !string.IsNullOrEmpty(waypointForTrack.ActionParams))
            {
                double.TryParse(waypointForTrack.ActionParams, out maxWaitSeconds); // Maximum waiting time, in seconds
            }

            using var screen = _runtime.CaptureToRectArea();
            var cd = GetCurrentCd(screen);
            if (cd > 100)
            {
                Logger.LogWarning("The props are in the CD. The current remaining time is: {Cd} seconds. The time is too long and it may be a recognition error. jump over!", cd);
                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
            }
            else if (cd > 0)
            {
                Logger.LogInformation("The props are in the CD, waiting for the CD to end: {Cd} seconds", cd);
                // Wait for the props CD to end
                int waitTime; // Wait for the CD to end before continuing
                if (cd > maxWaitSeconds)
                {
                    waitTime = (int)(maxWaitSeconds * 1000);
                    Logger.LogInformation("CD is too long, use maximum CD: {Max} seconds", maxWaitSeconds);
                }
                else
                {
                    waitTime = (int)(cd * 1000) + 100; // Wait for the CD to end before continuing
                }

                await _runtime.Delay(waitTime, ct);
                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
            }
            else
            {
                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
            }
        }

        Logger.LogInformation("Use props");
        await _runtime.Delay(300, ct);
    }

    /// <summary>
    /// Whether the props are in the CD
    /// 77x77
    /// </summary>
    private double GetCurrentCd(ImageRegion imageRegion)
    {
        var eRa = imageRegion.DeriveCrop(AutoFightAssets.Get(imageRegion).ZCooldownRect);
        var eRaWhite = OpenCvCommonHelper.InRangeHsv(eRa.SrcMat, new Scalar(0, 0, 235), new Scalar(0, 25, 255));
        var text = OcrFactory.Paddle.OcrWithoutDetector(eRaWhite);
        return StringUtils.TryParseDouble(text);
    }
}
