using BetterGenshinImpact.Core.Input;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.Core.Recognition.OpenCv;

namespace BetterGenshinImpact.GameTask.Common.Job;

public partial class ChooseTalkOptionTask
{
    private readonly ILogger<ChooseTalkOptionTask> _logger = App.GetLogger<ChooseTalkOptionTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create an ongoing conversation and select option tasks
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public ChooseTalkOptionTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    private static RecognitionObject GetOptionIconRecognitionObject(ImageRegion region)
    {
        return RecognitionAssets.Get("AutoSkip", "OptionIcon", region.Width, region.Height);
    }

    private static RecognitionObject GetChatExitRecognitionObject(ImageRegion region)
    {
        return RecognitionAssets.Get("AutoSkip", "ChatExit", region.Width, region.Height);
    }

    public string Name => "Continue the conversation and select target options";

    /// <summary>
    /// Single interface single option selection
    /// </summary>
    /// <param name="option"></param>
    /// <param name="ct"></param>
    /// <param name="skipTimes">Once every 200ms, click the space several times</param>
    /// <param name="isOrange"></param>
    /// <returns></returns>
    public async Task<TalkOptionRes> SingleSelectText(string option, CancellationToken ct, int skipTimes = 10, bool isOrange = false)
    {
        if (!await Bv.WaitAndSkipForTalkUi(_runtime, ct, 10))
        {
            Logger.LogError("Option selection: {Text}", "The current interface is not in the dialogue options interface");
            return TalkOptionRes.NotFound;
        }

        await Task.Delay(500, ct);

        bool firstOcrOption = true;
        for (var i = 0; i < skipTimes; i++) // Retry N times
        {
            using var region = _runtime.CaptureToRectArea();
            var optionRegions = RecognizeOption(region, ct);
            if (optionRegions == null)
            {
                InputHub.Background.Keyboard.KeyPress(User32.VK.VK_SPACE);
                await _runtime.Delay(500, ct);
                continue; // retry
            }
            else
            {
                // When text is recognized for the first time, it will be re-recognized with a delay of 1 second to ensure that the text has been fully displayed.
                if (firstOcrOption)
                {
                    await _runtime.Delay(1000, ct);
                    firstOcrOption = false;
                    continue; // Screenshot and identify again in the next round
                }
            }

            foreach (var optionRa in optionRegions)
            {
                if (optionRa.Text.Contains(option))
                {
                    if (isOrange)
                    {
                        // region.DeriveCrop(optionRa.ToRect()).SrcMat.SaveImage(Global.Absolute($"log\\t{optionRa.Text}.png"));
                        if (!IsOrangeOption(region.DeriveCrop(optionRa.ToRect()).SrcMat))
                        {
                            return TalkOptionRes.FoundButNotOrange;
                        }
                    }

                    ClickOcrRegion(optionRa);
                    await Task.Delay(300, ct);
                    return TalkOptionRes.FoundAndClick;
                }
            }
        }

        return TalkOptionRes.NotFound;
    }

    public async Task SelectLastOptionOnce(CancellationToken ct)
    {
        using var region = _runtime.CaptureToRectArea();
        if (Bv.IsInTalkUi(region))
        {
            var chatOptionResultList = region.FindMulti(GetOptionIconRecognitionObject(region));
            chatOptionResultList = [.. chatOptionResultList.OrderByDescending(r => r.Y)];
            if (chatOptionResultList.Count > 0)
            {
                ClickOcrRegion(chatOptionResultList[0]);
                await Task.Delay(200, ct);
            }
        }
    }

    /// <summary>
    /// Identify and click the exit conversation button until you return to the main interface
    /// </summary>
    /// <param name="ct"></param>
    /// <param name="retryTimes">Maximum recognition times</param>
    /// <returns>Have you returned to the main interface</returns>
    public async Task<bool> ClickChatExitUntilMainUi(CancellationToken ct, int retryTimes = 15)
    {
        for (var i = 0; i < retryTimes; i++)
        {
            using var region = _runtime.CaptureToRectArea();
            if (Bv.IsInMainUi(region))
            {
                return true;
            }

            using var chatExit = region.Find(GetChatExitRecognitionObject(region));
            if (chatExit.IsExist())
            {
                chatExit.Click();
                _logger.LogInformation("Click the exit conversation button");
                await _runtime.Delay(200, ct);
            }
            else if (Bv.IsInTalkUi(region))
            {
                InputHub.Background.Keyboard.KeyPress(User32.VK.VK_SPACE);
            }

            await _runtime.Delay(500, ct);
        }

        using var finalRegion = _runtime.CaptureToRectArea();
        return Bv.IsInMainUi(finalRegion);
    }

    public async Task SelectLastOptionUntilEnd(CancellationToken ct, Func<ImageRegion, bool>? endAction = null, int retry = 2400)
    {
        for (var i = 0; i < retry; i++)
        {
            using var region = _runtime.CaptureToRectArea();
            if (Bv.IsInTalkUi(region))
            {
                var chatOptionResultList = region.FindMulti(GetOptionIconRecognitionObject(region));
                chatOptionResultList = [.. chatOptionResultList.OrderByDescending(r => r.Y)];
                if (chatOptionResultList.Count > 0)
                {
                    ClickOcrRegion(chatOptionResultList[0]);
                }
                else
                {
                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_SPACE);
                }
            }
            else if (Bv.IsInMainUi(region))
            {
                break;
            }
            else if (endAction != null && endAction(region))
            {
                break;
            }
            await Task.Delay(200, ct);
        }
    }

    [GeneratedRegex(@"^[a-zA-Z0-9]+$")]
    private static partial Regex EnOrNumRegex();

    /// <summary>
    /// Identify all options in the current conversation interface
    /// </summary>
    /// <param name="region"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    public List<Region>? RecognizeOption(ImageRegion region, CancellationToken ct)
    {
        var assetScale = _runtime.SystemInfo.AssetScale;

        // Bubble recognition
        var chatOptionResultList = region.FindMulti(GetOptionIconRecognitionObject(region));
        if (chatOptionResultList.Count > 0)
        {
            // The first element is the bottom one
            chatOptionResultList = [.. chatOptionResultList.OrderByDescending(r => r.Y)];

            // Text recognition through the bubble box at the bottom
            var lowest = chatOptionResultList[0];
            var ocrRect = new Rect((int)(lowest.X + lowest.Width + 8 * assetScale), region.Height / 8,
                (int)(535 * assetScale), (int)(lowest.Y + lowest.Height + 30 * assetScale - region.Height / 12d));
            var ocrResList = region.FindMulti(RecognitionObject.Ocr(ocrRect));

            // Delete empty results and pure English results
            var rs = new List<Region>();
            // Sort by y coordinate
            ocrResList = [.. ocrResList.OrderBy(r => r.Y)];
            for (var i = 0; i < ocrResList.Count; i++)
            {
                var item = ocrResList[i];
                if (string.IsNullOrEmpty(item.Text) || (item.Text.Length < 5 && EnOrNumRegex().IsMatch(item.Text)))
                {
                    continue;
                }

                if (i != ocrResList.Count - 1)
                {
                    if (ocrResList[i + 1].Y - ocrResList[i].Y > 150)
                    {
                        Debug.WriteLine($"There is a result that the Y-axis deviation is too large, ignore:{item.Text}");
                        continue;
                    }
                }

                rs.Add(item);
            }

            return ocrResList;
        }

        return null; // no bubble found
    }

    private void ClickOcrRegion(Region region)
    {
        region.Click();
        AutoSkipLog(region.Text);
    }

    private void AutoSkipLog(string text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            _logger.LogInformation("Dialogue options: {Text}", text);
        }
    }

    private bool IsOrangeOption(Mat textMat)
    {
        // Extract only orange
        Scalar lowerOrange = new Scalar(10, 150, 150);
        Scalar upperOrange = new Scalar(25, 255, 255);
        var mask = OpenCvCommonHelper.InRangeHsv(textMat, lowerOrange, upperOrange);
        int highConfidencePixels = Cv2.CountNonZero(mask);
        double rate = highConfidencePixels * 1.0 / (mask.Width * mask.Height);
        Debug.WriteLine($"Proportion of orange text area recognized:{rate}");
        _logger.LogInformation($"Proportion of orange text area recognized:{rate}");
        return rate > 0.1;
    }
}

public enum TalkOptionRes
{
    // not found
    NotFound,

    // Found but not orange
    FoundButNotOrange,

    // Find and click
    FoundAndClick,
}
