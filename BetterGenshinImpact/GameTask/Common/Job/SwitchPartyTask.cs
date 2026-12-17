using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Exceptions;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

public class SwitchPartyTask
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Snapshot of asset scaling during construction
    /// </summary>
    private readonly double _assetScale;

    public string Name => "Switch Party";

    /// <summary>
    /// Return to main interface subtask
    /// </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;

    /// <summary>
    /// Create a team switching task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public SwitchPartyTask(GameRuntime runtime)
    {
        _runtime = runtime;
        _assetScale = runtime.SystemInfo.AssetScale;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    public async Task<bool> Start(string partyName, CancellationToken ct)
    {
        bool isInPartyViewUi = false;

        Logger.LogInformation("Try switching to team: {Name}", partyName);
        using var ra1 = _runtime.CaptureToRectArea();

        if (!Bv.IsInPartyViewUi(ra1))
        {
            isInPartyViewUi = true;
            // If not in the main interface, return to the main interface
            if (!Bv.IsInMainUi(ra1))
            {
                await _returnMainUiTask.Start(ct);
                await _runtime.Delay(200, ct);
                using var raAfterMain = _runtime.CaptureToRectArea();
                if (!Bv.IsInMainUi(raAfterMain))
                {
                    throw new InvalidOperationException("Failed to return to main interface");
                }
            }

            // Try opening the team configuration page
            const int maxAttempts = 2;
            bool isOpened = false;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);

                // Consider a loading time of 2s, check for a total of 4.2s, and throw an exception if it fails

                for (int i = 0; i < 7; i++) // Checked 7 times
                {
                    await _runtime.Delay(600, ct);
                    using var raCheck = _runtime.CaptureToRectArea();
                    if (Bv.IsInPartyViewUi(raCheck))
                    {
                        isOpened = true;
                        break;
                    }
                }

                if (isOpened)
                {
                    break; // The page is open, break out of the loop
                }
            }

            if (!isOpened)
            {
                throw new PartySetupFailedException("Unable to open team configuration interface");
            }
        }

        await _runtime.Delay(500, ct);

        using var ra = _runtime.CaptureToRectArea();
        var partyViewBtn = ra.Find(ElementRecognition.Get("PartyBtnChooseView", ra));

        // OCR current team name (single characters are not allowed, spaces are not allowed in the middle)
        var currTeamName = ra.Find(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect(partyViewBtn.Right, partyViewBtn.Top, (int)(350 * _assetScale),
                partyViewBtn.Height)
        }).Text;
        
        var tempName = currTeamName
            .Replace("\"", "")        // Remove all double quotes (new in the core to solve the "" problem in the log)
            .Replace("\r\n", "")      // Clean Windows line breaks
            .Replace("\r", "");   // First clear all double quotes to avoid quotes interfering with subsequent processing.
                              
        // Core logic: Find the position of the first newline character (\n), truncate and delete all characters after the newline +
        int firstNewLineIndex = tempName.IndexOf('\n');
        if (firstNewLineIndex != -1) // If there is a newline character, intercept it before the newline character.
        {
            tempName = tempName.Substring(0, firstNewLineIndex);
        }
                          
        // Finally, remove all leading and trailing blanks (spaces, tabs, carriage returns\r, etc.) to get a pure team name
        currTeamName = tempName.Trim();

        Logger.LogInformation("Switch teams, current team name: {Text}, use regular expression rules for fuzzy matching", currTeamName);
        if (Regex.IsMatch(currTeamName, partyName))
        {
            Logger.LogInformation("当前队伍[{Name}]即为目标队伍，无需切换", currTeamName);
            if (isInPartyViewUi)
            {
                InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                await _runtime.Delay(500, ct);
                await _returnMainUiTask.Start(ct);
            }

            return true;
        }

        var menu = await NewRetry.WaitForElementAppear(
            _runtime,
            ElementRecognition.Get("PartyBtnDelete", ra),
            () => partyViewBtn.Click(),// Click the team selection button
            ct,
            4,
            500
        );
        if (!menu)
        {
            throw new PartySetupFailedException("Unable to open team selection page");
        }

        ImageRegion? switchRa = null;
        Region? partyDeleteBtn = null;
        using (var ocrRa = _runtime.CaptureToRectArea())
        {
            var openPartyChooseSuccess = await NewRetry.WaitForAction(_runtime, () =>
            {
                switchRa = ocrRa;
                partyDeleteBtn = switchRa.Find(ElementRecognition.Get("PartyBtnDelete", switchRa));
                return partyDeleteBtn.IsExist();
            }, ct, 5);

            if (!openPartyChooseSuccess || switchRa == null || partyDeleteBtn == null)
            {
                throw new PartySetupFailedException("Unable to open team configuration interface");
            }
        }

        // Click to the top
        await Task.Delay(50, ct);
        _runtime.GameRegion1080PPosClick(700, 125);
        await Task.Delay(50, ct);
        InputHub.Foreground.Mouse.LeftButtonDown();
        await Task.Delay(450, ct);
        InputHub.Foreground.Mouse.LeftButtonUp();
        await Task.Delay(100, ct);

        Rect regionOfInterest = new Rect(0, (int)(80 * _assetScale), partyDeleteBtn.Right, partyDeleteBtn.Top - (int)(80 * _assetScale));
        RecognitionObject recognitionObject = new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = regionOfInterest,
            DrawOnWindow = true,
            Name = "Team name",
            DrawOnWindowPen= System.Drawing.Pens.White
        };
        // Search page by page
        try
        {
            for (var i = 0; i < 16; i++)    // Version 6.0 has a maximum of 20 teams
            {
                using var page = _runtime.CaptureToRectArea();

                var partySwitchNameRaList = page.FindMulti(recognitionObject);

                if (partySwitchNameRaList == null || partySwitchNameRaList.Count <= 0)
                {
                    Logger.LogInformation("Text recognition failed in the management team interface");
                    break;
                }

                // If the current page exists, click directly
                foreach (var textRegion in partySwitchNameRaList)
                {
                    if (Regex.IsMatch(textRegion.Text, partyName))
                    {
                        page.ClickTo(textRegion.Right + 100 * _assetScale, textRegion.Bottom);
                        await _runtime.Delay(200, ct);
                        Logger.LogInformation("Successfully switched teams: {Text}", textRegion.Text);
                        await ConfirmParty(page, ct, isInPartyViewUi);

                        RunnerContext.Instance.ClearCombatScenes();
                        return true;
                    }
                }

                Region? lowest = partySwitchNameRaList.Where(r => r.X > 35 * _assetScale && r.X < 100 * _assetScale).OrderBy(r => r.Y).LastOrDefault();
                lowest?.DrawSelf("bottom team");
                if (lowest == null)
                {
                    Logger.LogWarning("The team management interface cannot recognize the team text at the bottom. The current recognition result is: {Text}", string.Join(" | ", partySwitchNameRaList.Select(r => r.Text)));
                    break;
                }

                if (lowest.Y < 777 * _assetScale)   // If there is an empty team at the bottom, there will be no team name to determine whether the traversal has been completed.
                {
                    Logger.LogInformation("The last team has been reached");
                    break;
                }

                // Click next page
                if (i == 0)
                {
                    // #ebe4d8 Click the first one for the first time to prevent the fifth one from being clicked.
                    page.ClickTo(600 * _assetScale, 200 * _assetScale);
                    await Task.Delay(300, ct); // wait animation
                }

                page.ClickTo(regionOfInterest.X + regionOfInterest.Width / 2, lowest.Bottom); // Click the bottom team to move down
                await _runtime.Delay(400, ct);
            }
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }

        // not found
        Logger.LogError("Team not found: {Name}, return to the main interface", partyName);
        Logger.LogInformation("If you cannot find the set team name, it may be that the text recognition effect is not good. Please try regular expressions.");
        await _returnMainUiTask.Start(ct);
        return false;
    }

    private async Task ConfirmParty(ImageRegion page, CancellationToken ct, bool isInPartyViewUi = false)
    {
        var r1 = Bv.ClickWhiteConfirmButton(page, new Rect(0, page.Height / 4, page.Width / 4, page.Height - page.Height / 4));
        var partyChooseUiClosed = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra2 = _runtime.CaptureToRectArea();
            return ra2.Find(ElementRecognition.Get("PartyBtnDelete", ra2)).IsEmpty();
        }, ct, 10);
        if (!partyChooseUiClosed)
        {
            throw new PartySetupFailedException("Failed to select team, waiting for team switch timed out!");
        }
        await _runtime.Delay(200, ct);
        using var ra = _runtime.CaptureToRectArea();
        var r2 = Bv.ClickWhiteConfirmButton(ra, new Rect(page.Width - page.Width / 4, page.Height / 4, page.Width / 4, page.Height - page.Height / 4));
        await _runtime.Delay(500, ct);
        if (isInPartyViewUi) await _returnMainUiTask.Start(ct);
    }
}
