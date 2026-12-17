using BetterGenshinImpact.Core.Input;
using System;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.GameTask.QuickBuy;

public class QuickBuyTask
{
    private static readonly ILogger<QuickBuyTask> _logger = App.GetLogger<QuickBuyTask>();

    /// <summary>
    /// Quick purchase hotkey entry. Whether the running environment exists is determined by the hotkey caller
    /// </summary>
    /// <param name="runtime">The running environment when the hotkey is triggered, only use it for screenshots, waiting and clicking </param>
    public static void Done(GameRuntime runtime)
    {
        if (!runtime.IsOperable())
        {
            return;
        }

        try
        {
            using ImageRegion ra = runtime.CaptureToRectArea();
            if (ra.Find(RecognitionAssets.Get("QuickBuy", "SereniteaPotCoin", ra)).IsExist())
            {
                // _logger.LogInformation("Trigger the quick purchase logic of Chenge Pot");
                // Dust Song Pot purchase logic
                // GameCaptureRegion.GameRegionClick((size, scale) => (200 * scale, 200 * scale));
                // TaskControl.CheckAndSleep(100);
                // Select left point 
                runtime.GameRegion1080PPosMove(1450, 690);
                runtime.CheckAndSleep(100);
                InputHub.Foreground.Mouse.LeftButtonDown();
                runtime.CheckAndSleep(50);

                // swipe right
                InputHub.Foreground.Mouse.MoveMouseBy(1000, 0);
                runtime.CheckAndSleep(200);
                InputHub.Foreground.Mouse.LeftButtonUp();
                runtime.CheckAndSleep(200);

                runtime.GameRegion1080PPosClick(1600, 1020);
                runtime.CheckAndSleep(200); // Wait for the window to disappear
                runtime.GameRegion1080PPosClick(960, 850);

                return;
            }

            // Click to buy/redeem lower right 225x60
            runtime.GameRegionClick((size, scale) => (size.Width - 225 * scale, size.Height - 60 * scale));
            runtime.CheckAndSleep(100); // Wait for the window to pop up

            // Select the left point 742x601
            runtime.GameRegion1080PPosMove(742, 601);
            runtime.CheckAndSleep(100);
            InputHub.Foreground.Mouse.LeftButtonDown();
            runtime.CheckAndSleep(50);

            // swipe right
            InputHub.Foreground.Mouse.MoveMouseBy(1000, 0);
            runtime.CheckAndSleep(200);
            InputHub.Foreground.Mouse.LeftButtonUp();
            runtime.CheckAndSleep(100);

            // Click the purchase/redemption pop-up page 1100x780
            runtime.GameRegion1080PPosClick(1100, 780);
            runtime.CheckAndSleep(200); // Wait for the window to disappear
            runtime.GameRegionClick((size, scale) => (size.Width - 225 * scale, size.Height - 60 * scale));
            runtime.CheckAndSleep(200);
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
