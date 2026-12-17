using BetterGenshinImpact.Core.Input;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Get email rewards
/// </summary>
[SoloTaskInfo(TaskId, "Get mail", Group = "daily rewards", Order = 110, OneDragonOrder = 1)]
public class ClaimMailRewardsTask : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "claim_mail";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Return to main interface subtask
    /// </summary>
    private readonly ReturnMainUiTask _returnMainUiTask;

    /// <summary>
    /// Create a task to receive email rewards
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public ClaimMailRewardsTask(GameRuntime runtime)
    {
        _runtime = runtime;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    /// <summary>
    /// Open the Paimon menu, enter the email page and click "Receive All", then return to the main interface.
    /// Recognition or operation exceptions are thrown out directly, and the caller decides whether to swallow them.
    /// </summary>
    /// <param name="param">Empty parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The process ends normally and returns Unverified (cannot confirm whether the reward has actually arrived) </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        await _returnMainUiTask.Start(ct);

        await _runtime.Delay(200, ct);

        InputHub.Background.SimulateAction(GIActions.OpenPaimonMenu); // ESC 

        await _runtime.Delay(1300, ct);

        // Generate summary of results based on recognition of email icons and "Receive all" buttons
        string message;
        using (var ra = _runtime.CaptureToRectArea())
        {
            var mailIcon = ra.Find(ElementRecognition.Get("EscMailReward", ra));
            if (mailIcon.IsExist())
            {
                mailIcon.Click();
                await _runtime.Delay(1000, ct);

                using var claimArea = _runtime.CaptureToRectArea();
                var claimAll = claimArea.Find(ElementRecognition.Get("Collect", claimArea));
                if (claimAll.IsExist())
                {
                    claimAll.Click();
                    Logger.LogInformation("Email:{Text}", "Collect them all");
                    await _runtime.Delay(200, ct);
                    // TODO screenshot

                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE); // ESC 
                    message = "Clicked on the email to receive them all.";
                }
                else
                {
                    message = "The email page has been opened, but the Receive All button is not found.";
                }
            }
            else
            {
                Logger.LogInformation("Email:{Text}", "No email rewards");
                message = "There are no mail rewards.";
            }
        }

        // Close
        await _returnMainUiTask.Start(ct);
        return SoloTaskResult.Unverified(message);
    }
}
