using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoSkip.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoSkip;

/// <summary>
/// Rediscovering Dispatch
///
/// Must be used when exploration dispatch has been completed
///
/// Deprecated in version 4.3
/// </summary>
[Obsolete]
public class ExpeditionTask
{
    private static readonly List<string> ExpeditionCharacterList = [];

    private int _expeditionCount = 0;

    /// <summary>
    /// The running environment used in this run, screenshots, waiting and screen size only use it
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create a re-exploration dispatch mission
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public ExpeditionTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    public void Run(CaptureContent content)
    {
        InitConfig();
        var assetScale = _runtime.SystemInfo.AssetScale;
        ReExplorationGameArea(content);
        for (var i = 0; i <= 4; i++)
        {
            if (_expeditionCount >= 5)
            {
                // A maximum of 5 people can be dispatched
                break;
            }
            else
            {
                content.CaptureRectArea
                    .Derive(new Rect((int)(110 * assetScale), (int)((145 + 70 * i) * assetScale),
                        (int)(60 * assetScale), (int)(33 * assetScale)))
                    .Click();
                _runtime.Sleep(500);
                ReExplorationGameArea(content);
            }
        }

        TaskControl.Logger.LogInformation("Exploration Dispatch: {Text}", "Rescheduling completed");
        content.CaptureRectArea.DrawingBoard.ClearAll();
    }

    private void InitConfig()
    {
        var str = _config.AutoSkipConfig.AutoReExploreCharacter;
        if (!string.IsNullOrEmpty(str))
        {
            ExpeditionCharacterList.Clear();
            str = str.Replace("，", ",");
            str.Split(',').ToList().ForEach(x => ExpeditionCharacterList.Add(x.Trim()));
            _config.AutoSkipConfig.AutoReExploreCharacter =
                string.Join(",", ExpeditionCharacterList);
        }
    }

    private void ReExplorationGameArea(CaptureContent content)
    {
        var captureRect = _runtime.SystemInfo.CaptureAreaRect;
        var assetScale = _runtime.SystemInfo.AssetScale;

        for (var i = 0; i < 5; i++)
        {
            var result = CaptureAndOcr(content,
                new Rect(0, 0, captureRect.Width - (int)(480 * assetScale), captureRect.Height));
            var rect = result.FindRectByText("Adventure completed");
            // When TODO i>1, you can use the keyword "Explore Dispatch Limit 4 / 5" to determine whether dispatch has been completed?
            if (rect != default)
            {
                // Click on the character avatar below to complete the adventure
                content.CaptureRectArea
                    .Derive(new Rect(rect.X, rect.Y + (int)(50 * assetScale), rect.Width, (int)(80 * assetScale)))
                    .Click();
                _runtime.Sleep(100);
                // Retake the screenshot and get it
                result = CaptureAndOcr(content);
                rect = result.FindRectByText("receive");
                if (rect != default)
                {
                    using var ra = content.CaptureRectArea.Derive(rect);
                    ra.Click();
                    //TaskControl.Logger.LogInformation("Exploration Dispatch: Click {Text}", "Receive");
                    _runtime.Sleep(200);
                    // Click on an empty area to continue
                    ra.Click();
                    _runtime.Sleep(250);

                    // Select role
                    result = CaptureAndOcr(content);
                    rect = result.FindRectByText("Select role");
                    if (rect != default)
                    {
                        content.CaptureRectArea.Derive(rect).Click();
                        _runtime.Sleep(400); // wait animation
                        var success = SelectCharacter(content);
                        if (success)
                        {
                            _expeditionCount++;
                        }
                    }
                }
                else
                {
                    TaskControl.Logger.LogWarning("Exploration Dispatch: {Text} text not found", "receive");
                }
            }
            else
            {
                break;
            }
        }
    }

    private bool SelectCharacter(CaptureContent content)
    {
        var captureRect = _runtime.SystemInfo.CaptureAreaRect;
        var result = CaptureAndOcr(content, new Rect(0, 0, captureRect.Width / 2, captureRect.Height));
        if (result.RegionHasText("Character selection"))
        {
            var cards = GetCharacterCards(result);
            if (cards.Count > 0)
            {
                var card = cards.FirstOrDefault(c =>
                    c.Idle && c.Name != null && ExpeditionCharacterList.Contains(c.Name)) ?? cards.First(c => c.Idle);
                var rect = card.Rects.First();

                using var ra = content.CaptureRectArea.Derive(rect);
                ra.Click();
                TaskControl.Logger.LogInformation("Explore Dispatch: Dispatch {Name}", card.Name);
                _runtime.Sleep(500);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Get all character options based on text recognition results
    /// </summary>
    /// <param name="result"></param>
    /// <returns></returns>
    private List<ExpeditionCharacterCard> GetCharacterCards(OcrResult result)
    {
        var captureRect = _runtime.SystemInfo.CaptureAreaRect;
        var assetScale = _runtime.SystemInfo.AssetScale;

        var ocrResultRects = result.Regions
            .Select(x => x.ToOcrResultRect())
            .Where(r => r.Rect.X + r.Rect.Width < captureRect.Width / 2)
            .OrderBy(r => r.Rect.Y)
            .ThenBy(r => r.Rect.X)
            .ToList();

        var cards = new List<ExpeditionCharacterCard>();
        foreach (var ocrResultRect in ocrResultRects)
        {
            if (ocrResultRect.Text.Contains("time shortened") || ocrResultRect.Text.Contains("Increased rewards") ||
                ocrResultRect.Text.Contains("No bonus yet"))
            {
                var card = new ExpeditionCharacterCard();
                card.Rects.Add(ocrResultRect.Rect);
                card.Addition = ocrResultRect.Text;
                foreach (var ocrResultRect2 in ocrResultRects)
                {
                    if (ocrResultRect2.Rect.Y > ocrResultRect.Rect.Y - 50 * assetScale
                        && ocrResultRect2.Rect.Y + ocrResultRect2.Rect.Height <
                        ocrResultRect.Rect.Y + ocrResultRect.Rect.Height)
                    {
                        if (ocrResultRect2.Text.Contains("Adventure completed") || ocrResultRect2.Text.Contains("On adventure"))
                        {
                            card.Idle = false;
                            var name = ocrResultRect2.Text.Replace("Adventure completed", "").Replace("On adventure", "").Replace("/", "")
                                .Trim();
                            if (!string.IsNullOrEmpty(name))
                            {
                                card.Name = name;
                            }
                        }
                        else if (!ocrResultRect2.Text.Contains("time shortened") && !ocrResultRect2.Text.Contains("Increased rewards") &&
                                 !ocrResultRect2.Text.Contains("No bonus yet"))
                        {
                            card.Name = ocrResultRect2.Text;
                        }

                        card.Rects.Add(ocrResultRect2.Rect);
                    }
                }

                if (!string.IsNullOrEmpty(card.Name))
                {
                    cards.Add(card);
                }
                else
                {
                    TaskControl.Logger.LogWarning("Exploration Dispatch: There is identification content for which the character's life has not been found.");
                }
            }
        }

        return cards;
    }

    private readonly Pen _pen = new(Color.Red, 1);

    private OcrResult CaptureAndOcr(CaptureContent content)
    {
        using var ra = _runtime.CaptureToRectArea();
        var result = OcrFactory.Paddle.OcrResult(ra.CacheGreyMat);
        //VisionContext.Instance().DrawContent.PutOrRemoveRectList("OcrResultRects", result.ToRectDrawableList(_pen));
        return result;
    }

    private OcrResult CaptureAndOcr(CaptureContent content, Rect rect)
    {
        using var ra = _runtime.CaptureToRectArea();
        var result = OcrFactory.Paddle.OcrResult(ra.CacheGreyMat);
        //VisionContext.Instance().DrawContent.PutOrRemoveRectList("OcrResultRects", result.ToRectDrawableList(_pen));
        return result;
    }
}