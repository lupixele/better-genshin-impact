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
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using static BetterGenshinImpact.GameTask.Common.TaskControl;


namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Check rewards and notify tasks
/// </summary>
public class CheckRewardsTask
{
    private readonly ILogger<CheckRewardsTask> _logger = App.GetLogger<CheckRewardsTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    private readonly string _dailyRewardsClaimedLocalizedString;
    private readonly string _dailyCommissionRewardsString;
    private readonly string _commissionsButtonString;

    /// <summary>
    /// Create tasks to check rewards and notify
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public CheckRewardsTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this._dailyRewardsClaimedLocalizedString = GameTextService.Instance.Get(GameTextKeys.Rewards.DailyClaimed, gameLanguage);
        this._dailyCommissionRewardsString = GameTextService.Instance.Get(GameTextKeys.Rewards.DailyCommissionRewards, gameLanguage);
        this._commissionsButtonString = GameTextService.Instance.Get(GameTextKeys.Common.Commissions, gameLanguage);
    }

    public string Name => "Check rewards and notify tasks";

    private RecognitionObject GetConfirmRa(bool isOcrMatch = false, params string[] targetText)
    {
        var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        var x = (int)(captureRect.Width * 0.1);
        var y = (int)(captureRect.Height * 0.1);
        var width = (int)(captureRect.Width * 0.3);
        var height = (int)(captureRect.Height * 0.7);

        return isOcrMatch ? RecognitionObject.OcrMatch(x, y, width, height, targetText) :
            RecognitionObject.Ocr(x, y, width, height);
    }

    public async Task Start(CancellationToken ct)
    {
        try
        {
            if (_config.NotificationConfig.DragonEndSummaryEnabled)
            {
                await StartSummaryAsync(ct);
            }
            else
            {
                await StartOriginalAsync(ct);
            }
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            Logger.LogDebug(e, "Check rewards and notify task exceptions");
            Logger.LogError("Task exception to check rewards and notify: {Msg}", e.Message);
        }
    }

    private async Task StartOriginalAsync(CancellationToken ct)
    {
        await new ReturnMainUiTask(_runtime).Start(ct);

        _ = await NewRetry.WaitForElementAppear(
            _runtime,
            GetConfirmRa(true,_dailyCommissionRewardsString),
            ()=>
            {
                InputHub.Foreground.SimulateAction(GIActions.OpenAdventurerHandbook);
                using var screen = _runtime.CaptureToRectArea();
                var ra = screen.FindMulti(GetConfirmRa())
                    .FirstOrDefault(btn => Regex.IsMatch(btn.Text.Trim(), $"^(?:{_commissionsButtonString})$", RegexOptions.IgnoreCase));
                    ra?.Click();
            },ct,4,1000);

        // OCR identifies whether daily completion
        var done = await NewRetry.WaitForElementAppear(
            _runtime,
            GetConfirmRa(true,_dailyRewardsClaimedLocalizedString),null,
            ct,4,500);
        if (done)
        {
            Logger.LogInformation("Check daily reward results: {Msg}", "Today’s reward has been collected");
            Notify.Event(NotificationEvent.DailyReward).Success("Check daily rewards: claimed");
        }
        else
        {
            Logger.LogWarning("Check daily reward result: {Msg}, please check manually!", "Not collected");
            Notify.Event(NotificationEvent.DailyReward).Error("It is found that the daily rewards have not been claimed, please check manually!");
        }
        await _runtime.Delay(200, ct);
        await new ReturnMainUiTask(_runtime).Start(ct);
    }

    /// <summary>
    /// One-stop summary: open the big map to identify the original resin, open the adventure certificate to identify the commissioned reward collection status,
    /// The two screenshots are stitched together and sent with a notification. If any step fails, only the text content will be degraded and the process will not be interrupted.
    /// </summary>
    private async Task StartSummaryAsync(CancellationToken ct)
    {
        var assetScale = _runtime.SystemInfo.AssetScale;
        Mat? resinStrip = null;
        Mat? commissionStrip = null;
        try
        {
            // Physical strength: Open the big map to identify the original resin in the top bar and intercept the icon + number bar
            var resinOk = false;
            var resinText = "Physical recognition failed";
            try
            {
                await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct).OpenBigMapUi();
                await _runtime.Delay(300, ct);
                using var capture = _runtime.CaptureToRectArea();
                var resin = ResinRecognition.RecognizeInBigMapTopBar(capture);
                if (resin != null)
                {
                    var result = resin.Value;
                    // When the concentrated resin reaches zero, no icon is displayed on the top bar of the game (the missing icon is considered 0);
                    // Only if the icon is matched but the quantity OCR fails will the recognition fail.
                    resinOk = result.Condensed.HasValue || result.CondensedIconRect == null;
                    var condensedText = result.Condensed is int condensed
                        ? $"Concentrated resin {condensed}"
                        : result.CondensedIconRect == null
                            ? "Concentrated Resin 0"
                            : "Concentrated resin identification failed";
                    resinText = $"{condensedText}; Original resin{result.Current}/{result.Max}";
                    using var mapCloseButton = capture.Find(RecognitionAssets.Get(
                        "QuickTeleport", "MapCloseButton", capture));
                    if (mapCloseButton.IsEmpty())
                    {
                        Logger.LogWarning("Summary notification: The large map close button fails to be recognized, and the resin screenshot uses the default right border");
                    }

                    using var resinStripRegion = capture.DeriveCrop(BuildResinStripRect(
                        result.OriginalIconRect, result.CondensedIconRect,
                        mapCloseButton.IsEmpty() ? null : mapCloseButton.Left, assetScale));
                    resinStrip = resinStripRegion.SrcMat.Clone();
                    if (!result.Condensed.HasValue && result.CondensedIconRect != null)
                    {
                        Logger.LogWarning("Summary notification: The OCR of the large map’s concentrated resin quantity failed.");
                    }
                }
                else
                {
                    Logger.LogWarning("Summary notification: Failed to identify the original resin of the big map");
                }
            }
            catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
            {
                Logger.LogDebug(e, "Summary notification: Reading physical strength abnormality");
                Logger.LogWarning("Summary notification: Failed to read physical strength: {Msg}", e.Message);
            }
            finally
            {
                await SafeReturnMainUiAsync(ct);
            }

            // Commission: Open the Adventure Certificate commission page to identify the reward collection status and capture the left tab + reward area
            bool? commissionClaimed = null;
            var commissionText = "Delegation status recognition failed";
            try
            {
                await new ReturnMainUiTask(_runtime).Start(ct);
                await _runtime.Delay(200, ct);

                var opened = await NewRetry.WaitForElementAppear(
                    _runtime,
                    GetConfirmRa(true, _dailyCommissionRewardsString),
                    () =>
                    {
                        InputHub.Foreground.SimulateAction(GIActions.OpenAdventurerHandbook);
                        using var screen = _runtime.CaptureToRectArea();
                        var ra = screen.FindMulti(GetConfirmRa())
                            .FirstOrDefault(btn => Regex.IsMatch(btn.Text.Trim(), $"^(?:{_commissionsButtonString})$", RegexOptions.IgnoreCase));
                        ra?.Click();
                    }, ct, 4, 1000);

                if (!opened)
                {
                    Logger.LogWarning("Summary notification: Failed to open the Adventure Certificate commission page");
                }
                else
                {
                    commissionClaimed = await NewRetry.WaitForElementAppear(
                        _runtime,
                        GetConfirmRa(true, _dailyRewardsClaimedLocalizedString), null,
                        ct, 4, 500);
                    commissionText = commissionClaimed == true ? "Daily commission reward: Received" : "Daily commission reward: not claimed";

                    using var handbookCapture = _runtime.CaptureToRectArea();
                    using var commissionStripRegion = handbookCapture.DeriveCrop(new Rect(
                        (int)(366 * assetScale), (int)(161 * assetScale),
                        (int)(1260 * assetScale), (int)(749 * assetScale)));
                    commissionStrip = commissionStripRegion.SrcMat.Clone();
                }
            }
            catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
            {
                Logger.LogDebug(e, "Summary notification: Exception in reading commission status");
                Logger.LogWarning("Summary notification: Failed to read commission status: {Msg}", e.Message);
            }
            finally
            {
                await SafeReturnMainUiAsync(ct);
            }

            // Splicing two screenshots: arranged up and down, filled with equal width white background, and gray dividing line in the middle
            Image<Rgb24>? stitched = null;
            try
            {
                stitched = StitchStrips(resinStrip, commissionStrip);
            }
            catch (Exception e)
            {
                Logger.LogDebug(e, "Summary notification: Exception in splicing screenshots");
                Logger.LogWarning("Summary notification: Failed to stitch screenshots: {Msg}", e.Message);
            }

            var message = $"{resinText}；{commissionText}";
            Logger.LogInformation("One-stop summary:{Msg}", message);

            var data = Notify.Event(NotificationEvent.DailyReward);
            data.Screenshot = stitched;
            if (!resinOk || commissionClaimed == null)
            {
                data.Result = NotificationEventResult.PartialSuccess;
                data.Send(message);
            }
            else if (commissionClaimed == true)
            {
                data.Success(message);
            }
            else
            {
                data.Fail(message);
            }
        }
        finally
        {
            resinStrip?.Dispose();
            commissionStrip?.Dispose();
        }
    }

    /// <summary>
    /// Using the two resin icons as anchor points, construct a screenshot bar rectangle covering the concentrated resin and original resin.
    /// </summary>
    private static Rect BuildResinStripRect(
        Rect originalIconRect, Rect? condensedIconRect, int? mapCloseButtonLeft, double assetScale)
    {
        var left = condensedIconRect is Rect condensed
            ? Math.Max(0, condensed.Left - (int)(25 * assetScale))
            : Math.Max(0, originalIconRect.Left - (int)(200 * assetScale));
        var topIcon = condensedIconRect is Rect topCondensed
            ? Math.Min(originalIconRect.Top, topCondensed.Top)
            : originalIconRect.Top;
        var bottomIcon = condensedIconRect is Rect bottomCondensed
            ? Math.Max(originalIconRect.Bottom, bottomCondensed.Bottom)
            : originalIconRect.Bottom;
        var top = Math.Max(0, topIcon - (int)(15 * assetScale));
        var right = mapCloseButtonLeft is int closeButtonLeft
            ? closeButtonLeft - (int)(10 * assetScale)
            : originalIconRect.Right + (int)(165 * assetScale);
        var bottom = bottomIcon + (int)(15 * assetScale);
        return new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Splice two screenshots up and down, fill them with a white background of equal width and draw a gray dividing line in the middle; if there is only one screenshot, return to that block directly.
    /// </summary>
    private static Image<Rgb24>? StitchStrips(Mat? top, Mat? bottom)
    {
        if (top == null && bottom == null)
        {
            return null;
        }

        if (top == null || bottom == null)
        {
            using var single = (top ?? bottom)!.Clone();
            using var singleRegion = new ImageRegion(single, 0, 0);
            return singleRegion.CacheImage.Clone();
        }

        var width = Math.Max(top.Width, bottom.Width);
        using var paddedTop = PadWhiteToWidth(top, width);
        using var paddedBottom = PadWhiteToWidth(bottom, width);
        Cv2.Line(paddedTop, 0, paddedTop.Rows - 1, paddedTop.Cols - 1, paddedTop.Rows - 1, new Scalar(128, 128, 128), 2);
        using var result = new Mat();
        Cv2.VConcat(paddedTop, paddedBottom, result);
        using var resultRegion = new ImageRegion(result, 0, 0);
        return resultRegion.CacheImage.Clone();
    }

    private static Mat PadWhiteToWidth(Mat src, int width)
    {
        var left = (width - src.Width) / 2;
        var right = width - src.Width - left;
        var padded = new Mat();
        Cv2.CopyMakeBorder(src, padded, 0, 0, left, right, BorderTypes.Constant, Scalar.White);
        return padded;
    }

    private async Task SafeReturnMainUiAsync(CancellationToken ct)
    {
        try
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
        }
        catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
        {
            Logger.LogDebug(e, "Summary notification: Failed to return to the main interface");
        }
    }
}
