using BetterGenshinImpact.Core.Input;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// After entering the Thousand Stars Wonderland Hall, return to Teyvat
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class EnterAndExitWonderlandJob(GameRuntime runtime)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public async Task Start(CancellationToken ct)
    {
        Logger.LogInformation("Entering the Wonderful Land of Thousand Stars");
        SystemControl.FocusWindow(_runtime.Window.Handle);

        // Wait for the Qianxingqiyu interface to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("WonderlandClose", _runtime.SystemInfo),
            () => InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_F6),
            ct,
            10,
            1000
        );

        // Click on a wonderland and wait for the lobby button to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("BtnBlackConfirm", _runtime.SystemInfo),
            () => _runtime.GameRegion1080PPosClick(680, 310),
            ct,
            5,
            800
        );
        
        // // Click the lobby button and wait for the public lobby button to appear
        // await NewRetry.WaitForElementAppear(
        //     _assets.WonderlandEnter,
        //     () =>
        //     {
        //         using var ra = CaptureToRectArea();
        //         Bv.FindAndClick(ra, _assets.EscWonderlandHome);
        //     },
        //     ct,
        //     5,
        //     1000
        // );
        //
        // // Click the public lobby button and wait for the confirmation pop-up to appear
        // await NewRetry.WaitForElementAppear(
        //     _assets.BtnBlackConfirm,
        //     () => 
        //     {
        //         using var ra = CaptureToRectArea();
        //         Bv.FindAndClick(ra, _assets.WonderlandEnter);
        //     },
        //     ct,
        //     5,
        //     800
        // );
        
        // Click to go to the lobby and wait for the pop-up window to disappear
        await NewRetry.WaitForElementDisappear(
            _runtime,
            ElementRecognition.Get("BtnBlackConfirm", _runtime.SystemInfo),
            screen =>
            {
                // Receives the current screenshot as parameter
                screen.Find(ElementRecognition.Get("BtnBlackConfirm", screen), ra =>
                {
                    ra.Click();
                    ra.Dispose();
                });
            },
            ct,
            5,
            1000
        );
        await _runtime.Delay(1000, ct);

        // Wait for the main interface to appear
        var mainUiFound1 = await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("PaimonMenu", _runtime.SystemInfo),
            () => { },
            ct,
            120,
            1000
        );

        if (mainUiFound1)
        {
            Logger.LogInformation("Have entered the Thousand Stars Wonderland Hall and are ready to return to Teyvat");
        }
        else
        {
            Logger.LogWarning("The main interface has not been detected, and may not be in the Qianxingqiyu.");
        }

        await _runtime.Delay(500, ct);
        
        // Wait for the menu interface to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("BtnBackTeyvat", _runtime.SystemInfo),
            () => InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE),
            ct,
            20,
            800
        );
        
        // Click the Return to Teyvat button and wait for the confirmation pop-up to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("BtnBlackConfirm", _runtime.SystemInfo),
            () => 
            {
                using var ra = _runtime.CaptureToRectArea();
                Bv.FindAndClick(ra, ElementRecognition.Get("BtnBackTeyvat", ra));
            },
            ct,
            5,
            800
        );
        
        // Click Confirm and wait for the confirmation pop-up to disappear.
        await NewRetry.WaitForElementDisappear(
            _runtime,
            ElementRecognition.Get("BtnBlackConfirm", _runtime.SystemInfo),
            screen =>
            {
                // Receives the current screenshot as parameter
                screen.Find(ElementRecognition.Get("BtnBlackConfirm", screen), ra =>
                {
                    ra.Click();
                    ra.Dispose();
                });
            },
            ct,
            5,
            1000
        );
        await _runtime.Delay(1000, ct);
        
        // Wait for the main interface to appear
        var mainUiFound2 = await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("PaimonMenu", _runtime.SystemInfo),
            () => { },
            ct,
            120,
            1000
        );

        if (mainUiFound2)
        {
            Logger.LogInformation("Returned to Teyvat");
        }
        else
        {
            Logger.LogWarning("Home screen not detected, may not be in Teyvat");
        }

        await _runtime.Delay(500, ct);
    }
}
