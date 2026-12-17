using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Get your itinerary with one click
/// </summary>
[SoloTaskInfo(TaskId, "Get itinerary", Group = "daily rewards", Order = 150)]
public class ClaimBattlePassRewardsTask : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "claim_battle_pass";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Return to main interface subtask
    /// </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;

    private readonly string[] claimAllLocalizedStrings;

    private bool _manualSelectionReminderLogged;

    /// <summary>
    /// Create a one-click quest to collect travel notes
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ClaimBattlePassRewardsTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.claimAllLocalizedStrings = [GameTextService.Instance.Get(GameTextKeys.BattlePass.OneClick, gameLanguage), GameTextService.Instance.Get(GameTextKeys.BattlePass.Claim, gameLanguage)];
    }

    /// <summary>
    /// Open the trip, first collect trip points on the task page, then return to the reward page to claim the reward with one click, and return to the main interface after the end.
    /// Recognition or operation exceptions are thrown out directly, and the caller decides whether to swallow them.
    /// </summary>
    /// <param name="param">Empty parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The process ends normally and returns Unverified (cannot confirm whether the reward has actually arrived) </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        await _returnMainUiTask.Start(ct);

        await _runtime.Delay(200, ct);
        InputHub.Background.SimulateAction(GIActions.OpenBattlePassScreen); // F4 start trip

        // Collect trip points first to avoid blocking subsequent processes due to optional reward pop-ups as soon as you enter the trip.
        await _runtime.Delay(1000, ct);
        _runtime.GameRegion1080PPosClick(960, 45); // Click in the middle
        await _runtime.Delay(500, ct);
        var pointsClaimed = await ClaimAll(ct);

        // Finally, return to the reward page to claim it. If there is a manually selected reward, only a log reminder will be recorded.
        await _runtime.Delay(2500, ct); // Waiting for upgrade animation
        // There may also be situations where you can receive rough stones.
        using (var ra = _runtime.CaptureToRectArea())
        {
            using var primogem = ra.Find(ElementRecognition.Get("Primogem", ra));
            if (primogem.IsExist())
            {
                InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            }
        }
        _runtime.GameRegion1080PPosClick(858, 45);
        await _runtime.Delay(1500, ct);
        var rewardsClaimed = await ClaimAll(ct);

        // Close
        await _returnMainUiTask.Start(ct);
        return SoloTaskResult.Unverified(pointsClaimed || rewardsClaimed ? "One-click collection of the executed trip." : "There is no need to collect the travel notes.");
    }

    /// <summary>
    /// Get it with one click
    /// </summary>
    /// <returns></returns>
    private async Task<bool> ClaimAll(CancellationToken ct)
    {
        using var ra = _runtime.CaptureToRectArea();
        var ocrList = ra.FindMulti(RecognitionObject.Ocr(ra.ToRect().CutRightBottom(0.3, 0.2)));
        var wt = ocrList.FirstOrDefault(txt => this.claimAllLocalizedStrings.Any(i => Regex.IsMatch(txt.Text, i)));
        if (wt != null)
        {
            wt.Click();
            Logger.LogInformation("Travel history:{Text}", "Get it with one click");
            await _runtime.Delay(1000, ct);
            using var ra2 = _runtime.CaptureToRectArea();
            if (IsManualSelectionDialog(ra2))
            {
                LogManualSelectionReminder();
                return true;
            }

            if (ra2.Find(ElementRecognition.Get("Primogem", ra2)).IsExist())
            {
                InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            }

            return true;
        }
        else
        {
            Logger.LogInformation("Travel history:{Text}", "No need to collect");
            return false;
        }
    }

    private static bool IsManualSelectionDialog(ImageRegion region)
    {
        if (Bv.IsInPromptDialog(region))
        {
            return true;
        }

        var hasCancelButton = HasDialogButton(region, ElementRecognition.Get("BtnBlackCancel", region))
                              || HasDialogButton(region, ElementRecognition.Get("BtnWhiteCancel", region));
        if (!hasCancelButton)
        {
            return false;
        }

        return HasDialogButton(region, ElementRecognition.Get("BtnBlackConfirm", region))
               || HasDialogButton(region, ElementRecognition.Get("BtnWhiteConfirm", region));
    }

    private static bool HasDialogButton(ImageRegion region, RecognitionObject recognitionObject)
    {
        using var buttonRegion = region.Find(recognitionObject);
        return buttonRegion.IsExist();
    }

    private void LogManualSelectionReminder()
    {
        if (_manualSelectionReminderLogged)
        {
            return;
        }

        _manualSelectionReminderLogged = true;
        Logger.LogWarning("Log: A reward that needs to be selected manually has been detected, please process it manually.");
    }
}
