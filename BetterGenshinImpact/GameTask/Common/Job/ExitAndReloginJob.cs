using BetterGenshinImpact.Core.Input;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoWood.Utils;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Log out to the login page and log in again
/// </summary>
public class ExitAndReloginJob
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Third-party channel (server B) login assistance
    /// </summary>
    private readonly Login3rdParty _login3rdParty;

    /// <summary>
    /// Create an exit and re-login task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public ExitAndReloginJob(GameRuntime runtime)
    {
        _runtime = runtime;
        _login3rdParty = new Login3rdParty(runtime);
    }

    private RecognitionObject GetAutoWoodRecognitionObject(string objectName)
    {
        return RecognitionAssets.Get("AutoWood", objectName, _runtime.SystemInfo);
    }

    public async Task Start(CancellationToken ct)
    {
        Logger.LogInformation("Exit to login page");
        SystemControl.FocusWindow(_runtime.Window.Handle);

        // Wait for the menu interface to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            GetAutoWoodRecognitionObject("MenuBag"),
            () => InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE),
            ct,
            10,
            1200
        );

        // Click the Exit button and wait for the confirmation pop-up to appear
        await NewRetry.WaitForElementAppear(
            _runtime,
            GetAutoWoodRecognitionObject("Confirm"),
            () => _runtime.GameRegionClick((size, scale) => (50 * scale, size.Height - 50 * scale)),
            ct,
            5,
            800
        );

        // Click Confirm to exit and wait for the confirmation pop-up window to disappear.
        await NewRetry.WaitForElementDisappear(
            _runtime,
            GetAutoWoodRecognitionObject("Confirm"),
            screen =>
            {
                // Receives the current screenshot as parameter
                screen.Find(RecognitionAssets.Get("AutoWood", "Confirm", screen), ra =>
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

        //============== Re-login process ==============
        Logger.LogInformation("Click to log in");
        _login3rdParty.RefreshAvailabled();
        if (_login3rdParty is { Type: Login3rdParty.The3rdPartyType.Bilibili, IsAvailabled: true })
        {
            // await Delay(1, ct);
            Thread.Sleep(100);
            _login3rdParty.Login(ct);
            Logger.LogInformation("Exit and log in again to enable B server mode");
        }

        // Wait for the Enter Game button to appear and click it
        var enterGameAppear = await NewRetry.WaitForElementAppear(
            _runtime,
            GetAutoWoodRecognitionObject("EnterGame"),
            () => { },
            ct,
            120,
            1000
        );
        if (!enterGameAppear)
        {
            throw new RetryException("Undetected and entering the game interface");
        }

        // Click the Enter Game button until it disappears
        var waitForEnterGameRoDisappear = await NewRetry.WaitForElementDisappear(
            _runtime,
            GetAutoWoodRecognitionObject("EnterGame"),
            () => _runtime.GameRegion1080PPosClick(955, 666),
            ct,
            120,
            1000
        );
        if (!waitForEnterGameRoDisappear)
        {
            throw new RetryException("It is not detected that the enter game button disappears, it may not be clicked successfully.");
        }


        // Wait for the main interface to appear
        var mainUiFound = await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("PaimonMenu", _runtime.SystemInfo),
            () => { },
            ct,
            120,
            1000
        );

        if (mainUiFound)
        {
            Logger.LogInformation("Log out and log in again to finish!");
        }
        else
        {
            Logger.LogWarning("Main interface not detected, login may not be completed");
        }

        await _runtime.Delay(500, ct);
    }
}
