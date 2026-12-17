using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using static Vanara.PInvoke.User32;

namespace BetterGenshinImpact.GameTask.QuickSereniteaPot;

public class QuickSereniteaPotTask
{
    /// <summary>
    /// Wait for the backpack interface to open
    /// </summary>
    /// <param name="runtime">The operating environment used in this operation</param>
    private static void WaitForBagToOpen(GameRuntime runtime)
    {
        NewRetry.Do(() =>
        {
            runtime.Sleep(1);
            using var ra1 = runtime.CaptureToRectArea();
            using var ra2 = ra1.Find(RecognitionAssets.Get("QuickTeleport", "MapCloseButton", ra1));
            if (ra2.IsEmpty())
            {
                throw new RetryException("The backpack is not opened");
            }
        }, TimeSpan.FromMilliseconds(500), 5);
    }

    /// <summary>
    /// Find the Dustsong Pot icon in your backpack and click on it
    /// </summary>
    /// <param name="runtime">The operating environment used in this operation</param>
    private static void FindPotIcon(GameRuntime runtime)
    {
        NewRetry.Do(() =>
        {
            runtime.Sleep(1);
            using var ra1 = runtime.CaptureToRectArea();
            using var ra2 = ra1.Find(RecognitionAssets.Get("QuickSereniteaPot", "SereniteaPotIcon", ra1));
            if (ra2.IsEmpty())
            {
                throw new RetryException("Pot not detected");
            }
            else
            {
                ra2.Click();
            }
        }, TimeSpan.FromMilliseconds(200), 3);
    }

    /// <summary>
    /// Quickly get in and out of the Dust Song Pot. Both hotkeys and tasks can be called; whether the running environment exists is determined by the caller.
    /// </summary>
    /// <param name="runtime">The running environment used for this operation, only use it for screenshots, waiting and clicking </param>
    public static void Done(GameRuntime runtime)
    {
        if (!runtime.IsOperable())
        {
            return;
        }

        try
        {
            // Open Inventory
            InputHub.Foreground.SimulateAction(GIActions.OpenInventory);
            runtime.CheckAndSleep(500);
            WaitForBagToOpen(runtime);

            // Click on the props page
            runtime.GameRegion1080PPosClick(1050, 50);
            runtime.CheckAndSleep(200);

            // Try to place the pot
            FindPotIcon(runtime);
            runtime.CheckAndSleep(200);

            // Click to place lower right 225,60
            // GameCaptureRegion.GameRegionClick((size, assetScale) => (size.Width - 225 * assetScale, size.Height - 60 * assetScale));
            // You can also click the Place button using the following method
            using (var confirmCapture = runtime.CaptureToRectArea())
            {
                Bv.ClickWhiteConfirmButton(confirmCapture);
            }
            runtime.CheckAndSleep(800);
            // Verify whether deployment is successful
            var seccess = false;
            for (int i = 0; i < 5; i++)
            {
                using var mainUiCapture = runtime.CaptureToRectArea();
                if (Bv.IsInMainUi(mainUiCapture))
                {
                    seccess = true;
                    break;
                }
            }
            if (!seccess) {
                for (int i = 0; i < 5; ++i)
                {
                    using var bigMapCapture = runtime.CaptureToRectArea();
                    if (!Bv.IsInBigMapUi(bigMapCapture))
                    {
                        InputHub.Foreground.SimulateAction(GIActions.OpenInventory);
                    }
                    else
                    {
                        return;
                    }
                }
            }
            // Verify whether the F interaction is entering/leaving [dust song pot] 
            using var capture = runtime.CaptureToRectArea();
            bool isEnter = Bv.FindF(capture, "Enter", "Dustsong Pot");
            bool isLeave = Bv.FindF(capture, "leave", "Dustsong Pot");

            if (isEnter || isLeave) {
                string action = isEnter ? "Enter" : "leave";
                TaskControl.Logger.LogInformation($"Quickly enter and exit the Chenge Pot: {action}Chenge Pot recognized");
                
                // Press F to trigger interaction
                InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
                TaskControl.Logger.LogInformation($"Quickly enter and exit the Chensong Pot: F{action}Chensong Pot");
                runtime.CheckAndSleep(200);
                // Click to enter/leave Chensong Pot
                // If not online, the player should have entered the transfer interface at this time, and this click will not affect the actual function.
                runtime.GameRegion1080PPosClick(1010, 760);
            }
            else
            {
                TaskControl.Logger.LogInformation("Quickly enter and exit the Chenge Kettle: Not recognized Entering or leaving the Chenge Kettle");
            }
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogWarning(e.Message);
        }
        finally
        {
            runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }
}
