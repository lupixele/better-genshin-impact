using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using static Vanara.PInvoke.User32;

namespace BetterGenshinImpact.GameTask.AutoSkip;

/// <summary>
/// Collect and re-dispatch explore dispatches with one click
/// </summary>
/// <param name="runtime">The running environment used for this run, only use it for screenshots, waiting and window activation</param>
public class OneKeyExpeditionTask(GameRuntime runtime)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Receive all rewards on the exploration and dispatch interface and dispatch again
    /// </summary>
    public void Run()
    {
        try
        {
            _runtime.Window.Activate();

            for (int i = 0; i < 2; i++)
            {
                // 1. Receive them all
                var region = _runtime.CaptureToRectArea();
                // Cv2.ImWrite($"log/ts.png", region.SrcMat);
                var ra = region.Find(RecognitionAssets.Get("AutoSkip", "Collect", region.Width, region.Height));
                if (!ra.IsEmpty())
                {
                    ra.Click();
                    Logger.LogInformation("Exploration Dispatch: {Text}", "Collect them all");
                    _runtime.Sleep(1100);
                    // 2.Redispatch
                    NewRetry.Do(() =>
                    {
                        _runtime.Sleep(1);
                        region = _runtime.CaptureToRectArea();
                        var ra2 = region.Find(RecognitionAssets.Get("AutoSkip", "Re", region.Width, region.Height));
                        if (ra2.IsEmpty())
                        {
                            throw new RetryException("Popup menu not detected");
                        }
                        else
                        {
                            ra2.Click();
                            Logger.LogInformation("Exploration Dispatch: {Text}", "dispatch again");
                        }
                    }, TimeSpan.FromSeconds(1), 3);

                    // 3. Exit the dispatch page ESC
                    _runtime.Sleep(500);
                    InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
                    Logger.LogInformation("Exploration Dispatch: {Text}", "Finish");
                    break;
                }
                else
                {
                    Logger.LogInformation("Exploration Dispatch: {Text}", "No claim button found");
                    if (i == 0)
                    {
                        Logger.LogInformation("Exploration Dispatch: {Text}", "Wait 1s and try again");
                        _runtime.Sleep(1000);
                    }
                    continue;
                }
            }
        }
        catch (Exception e)
        {
            Logger.LogInformation(e.Message);
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }
}
