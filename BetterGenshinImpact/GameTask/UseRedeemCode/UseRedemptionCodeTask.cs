using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.UseRedeemCode.Model;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using Rect = OpenCvSharp.Rect;

namespace BetterGenshinImpact.GameTask.UseRedeemCode;

/// <summary>
/// Automatically use redemption codes: Open the redemption interface in settings, paste the redemption codes one by one and identify the redemption results.
/// </summary>
[SoloTaskInfo(TaskId, "Auto Redeem Codes", Group = "tool", Order = 420)]
public class UseRedemptionCodeTask : ISoloTask<UseRedemptionCodeParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "redeem_code";

    /// <summary>
    /// Reason code: A redemption code was rejected by the game (expired, wrong, or already used).
    /// </summary>
    public const string CodeRejectedReason = "redeem_code_rejected";

    private static readonly ILogger _logger = App.GetLogger<UseRedemptionCodeTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// The redemption code to be used in this run is obtained by converting parameters at the beginning of RunAsync
    /// </summary>
    private List<RedeemCode> _list = [];

    /// <summary>
    /// Create a task to automatically use redemption codes
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public UseRedemptionCodeTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Use the redemption codes in the parameters in sequence, and summarize the task results according to the redemption results returned by the game.
    /// </summary>
    /// <param name="param">Redemption Code Parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>If all redemptions are successful, Success will be returned; if some are successful, Partial will be returned; if all are failed or the redemption interface is not entered, Failed will be returned. </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(UseRedemptionCodeParam param, CancellationToken ct)
    {
        // Text redemption codes are converted to internal models, blank items are ignored
        _list = (param.Codes ?? [])
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => new RedeemCode(code, null))
            .ToList();
        if (_list.Count == 0)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "No redemption code available");
        }

        InitLog(_list);

        // Record the redemption results of each redemption code for final summary
        int successCount = 0;
        List<string> rejectedCodes = [];
        try
        {
            Rect captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;

            await new ReturnMainUiTask(_runtime).Start(ct);

            var page = new BvPage(_runtime, ct);

            _logger.LogInformation("Use redemption code: {Msg}", "Open settings");
            // Press the ESC key to open the menu
            page.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            // Wait for the menu to appear after ESC
            await page.Locator(new BvImage(_runtime, "UseRedeemCode:esc_return_button.png")).WaitFor();
            // Click the settings button
            page.Click(45, 825);
            await page.Wait(1000);

            // Click on account
            _logger.LogInformation("Use redemption code: {Msg}", "Click on account - go to redemption");
            await page.GetByText("Account").WithRoi(captureRect.CutLeft(0.2)).Click();
            await page.Wait(300);

            // Click to redeem
            await page.GetByText("Go to redeem").WithRoi(captureRect.CutRight(0.3)).Click();

            // Wait for the redemption code input box to appear
            await page.GetByText("Redeem rewards").WaitFor();

            // Use redemption codes one by one
            foreach (var redeemCode in _list)
            {
                if (await UseRedeemCode(redeemCode, page))
                {
                    successCount++;
                }
                else
                {
                    rejectedCodes.Add(redeemCode.Code);
                }
            }
        }
        catch (TimeoutException ex)
        {
            // The timeout of identifying the element indicates that the expected interface has not been entered; cancellation and running environment stop are not captured here and continue to be thrown upward.
            _logger.LogError("An error occurred while using the redemption code: {Message}", ex.Message);
            _logger.LogDebug(ex, "An error occurred while using the redemption code");
            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached,
                $"The target interface was not recognized when using the redemption code ({successCount} successfully redeemed): {ex.Message}");
        }
        finally
        {
            // Clear clipboard
            UIDispatcherHelper.Invoke(Clipboard.Clear);
            // Return to main interface
            await new ReturnMainUiTask(_runtime).Start(ct);
        }

        // Summary by exchange results
        if (rejectedCodes.Count == 0)
        {
            return SoloTaskResult.Success($"All {successCount} redemption codes were successfully redeemed");
        }

        string rejectedText = string.Join("、", rejectedCodes);
        if (successCount == 0)
        {
            return SoloTaskResult.Failed(CodeRejectedReason,
                $"{rejectedCodes.Count} redemption codes failed to be redeemed. They may be expired, wrong or already used: {rejectedText}");
        }

        return SoloTaskResult.Partial(CodeRejectedReason,
            $"Redemption was successful for {successCount} and failed for {rejectedCodes.Count}. The failed redemption code may be expired, wrong or has been used: {rejectedText}");
    }

    /// <summary>
    /// Use a redemption code on the redemption interface
    /// </summary>
    /// <param name="redeemCode">Redeem code to use</param>
    /// <param name="page">The page operation object of the current running environment</param>
    /// <returns>Return true when "redeem successful" is recognized, otherwise return false</returns>
    private async Task<bool> UseRedeemCode(RedeemCode redeemCode, BvPage page)
    {
        Rect captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        
        _logger.LogInformation("Enter redemption code: {Code}", redeemCode.Code);
        // Copy the text to be entered to the clipboard
        UIDispatcherHelper.Invoke(() => Clipboard.SetDataObject(redeemCode.Code));
        // Paste the redemption code
        await page.GetByText("Paste").WithRoi(captureRect.CutRight(0.5)).Click();
        // Click to redeem
        await page.Locator(ElementRecognition.Get("BtnWhiteConfirm", _runtime.SystemInfo)).Click();

        // Redemption successful
        var list = await page.GetByText("Redemption successful").TryWaitFor(1000);
        if (list.Count > 0)
        {
            _logger.LogInformation("Redemption code {Code} Redemption successful", redeemCode.Code);
            // Click to confirm
            await page.Locator(ElementRecognition.Get("BtnBlackConfirm", _runtime.SystemInfo)).Click();
            await page.Wait(5100);
            return true;
        }

        _logger.LogWarning("Redemption code {Code} Failed to redeem. It may be expired, wrong or has been used.", redeemCode.Code);
        // Click Clear
        await page.GetByText("Clear").WithRoi(captureRect.CutRight(0.5)).Click();
        return false;
    }


    private static void InitLog(List<RedeemCode> list)
    {
        _logger.LogInformation("Get started with your redemption code:");
        foreach (var redeemCode in list)
        {
            if (string.IsNullOrEmpty(redeemCode.Items))
            {
                _logger.LogInformation("{Code}", redeemCode.Code);
            }
            else
            {
                _logger.LogInformation("{Code} - {Msg}", redeemCode.Code, redeemCode.Items);
            }
        }
    }
}
