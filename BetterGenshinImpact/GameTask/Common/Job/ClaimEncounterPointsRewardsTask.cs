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
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Receive long-term experience point rewards
/// </summary>
[SoloTaskInfo(TaskId, "Get experience points", Group = "daily rewards", Order = 160)]
public class ClaimEncounterPointsRewardsTask : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "claim_encounter_points";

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

    private readonly string commissionsLocalizedString;

    /// <summary>
    /// Create a task to receive long-term experience point rewards
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ClaimEncounterPointsRewardsTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.commissionsLocalizedString = GameTextService.Instance.Get(GameTextKeys.Common.Commissions, gameLanguage);
    }

    /// <summary>
    /// F1 opens the adventure certificate and enters the commission page, receives long-term experience point rewards, and returns to the main interface after completion.
    /// Recognition or operation exceptions are thrown out directly, and the caller decides whether to swallow them.
    /// </summary>
    /// <param name="param">Empty parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The commission button is not found and returns Failed(page_not_reached); the process ends normally and returns Unverified (cannot confirm whether the reward has actually been received) </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        await _returnMainUiTask.Start(ct);

        await _runtime.Delay(200, ct);

        InputHub.Background.SimulateAction(GIActions.OpenAdventurerHandbook); // F1 open book

        await _runtime.Delay(1000, ct);

        var assetScale = _runtime.SystemInfo.AssetScale;

        var earlyClaim = false; // No need to click on the commission to receive it directly
        // Find the delegate button
        var f1Success = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra = _runtime.CaptureToRectArea();

            var ocrList = ra.FindMulti(RecognitionObject.Ocr(0, 0, 380 * assetScale, ra.Height));

            var wt = ocrList.FirstOrDefault(txt => Regex.IsMatch(txt.Text, this.commissionsLocalizedString));

            if (wt != null)
            {
                using var claimCapture = _runtime.CaptureToRectArea();
                if (ClickClaimBtn(claimCapture))
                {
                    earlyClaim = true;
                    return true;
                }

                wt.Click();
                return true;
            }

            return false;
        }, ct, 5);

        if (!f1Success)
        {
            Logger.LogError("{F}The commission button was not found, and F1 failed to open the adventure certificate.", "Experience points:");
            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "Unable to enter or process the experience point collection page.");
        }

        if (earlyClaim)
        {
            // Already received
            await _runtime.Delay(1000, ct);

            // TODO screenshot and notify
            return SoloTaskResult.Unverified("Received long-term experience point rewards.");
        }

        await _runtime.Delay(1000, ct);

        // receive
        var claimed = false;
        using var claimCapture = _runtime.CaptureToRectArea();
        if (ClickClaimBtn(claimCapture))
        {
            claimed = true;
            await _runtime.Delay(1000, ct);

            // TODO screenshot and notify
        }

        // Close
        await _returnMainUiTask.Start(ct);
        return SoloTaskResult.Unverified(claimed ? "Received long-term experience point rewards." : "There are no long-term experience point rewards to claim.");
    }

    private static bool ClickClaimBtn(ImageRegion ra2)
    {
        var claimBtn = ra2.Find(ElementRecognition.Get("BtnClaimEncounterPointsRewards", ra2));
        if (claimBtn.IsExist())
        {
            claimBtn.Click();
            Logger.LogInformation("{F}Receive long-term experience point rewards", "Experience points:");


            return true;
        }
        else
        {
            Logger.LogInformation("{F}No button to receive experience point rewards found", "Experience points:");
            return false;
        }
    }
}
