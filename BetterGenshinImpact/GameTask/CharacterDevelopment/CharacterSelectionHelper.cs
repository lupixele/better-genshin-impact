using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.CharacterDevelopment;

/// <summary>
/// Criteria names, candidate names, and filtering strategies required for one role selection.
/// </summary>
/// <remarks>
/// Travelers will be expanded into two candidates: empty/fluorescent; custom display name characters can skip character name OCR confirmation.
/// </remarks>
internal sealed record CharacterSelectionTarget(
    string Name,
    string[] CandidateNames,
    bool SkipElementFilter,
    string? ForcedWeaponType,
    bool SkipDisplayNameConfirmation,
    bool RecognizeElementType)
{
    public string PrimaryCandidateName => CandidateNames[0];

    public bool Matches(string? characterName) =>
        characterName != null && CandidateNames.Contains(characterName, StringComparer.Ordinal);

    public bool MatchesDisplayText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalizedText = text.Trim();
        return CandidateNames.Any(candidate =>
            1 - WeaponNameMatcher.LevenshteinDistance(normalizedText, candidate)
            / (double)Math.Max(normalizedText.Length, candidate.Length) >= 0.5);
    }
}

/// <summary>
/// The character card and model input cropping area, the coordinates are relative to the character list ROI.
/// </summary>
internal sealed record CharacterCardRect(Rect CardRect, Rect AvatarRect, Rect ElementRect);

/// <summary>
/// Dedicated implementation of character list filtering, card positioning and avatar matching, not shared with the old character switching grid.
/// </summary>
internal static class CharacterSelectionHelper
{
    /// <summary>Avatar embedding Minimum accepted score for cosine similarity. </summary>
    internal const double MatchThreshold = 0.7;
    private const int EmptyDetectionRetryCount = 3;
    private static readonly Rect GridRoi1080 = new(40, 76, 641, 897);

    public static CharacterSelectionTarget CreateTarget(string name)
    {
        var normalizedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            throw new ArgumentException("Role name cannot be empty.", nameof(name));
        }

        var standardName = ToConfiguredAvatarName(normalizedName);
        if (standardName == "traveler")
        {
            return new CharacterSelectionTarget(
                "traveler",
                ["null", "fluorescent"],
                true,
                "one handed sword",
                true,
                true);
        }

        if (standardName is "null" or "fluorescent")
        {
            return new CharacterSelectionTarget(
                standardName,
                [standardName],
                true,
                "one handed sword",
                true,
                true);
        }

        var isOddity = standardName.StartsWith("odd and even", StringComparison.Ordinal);
        return new CharacterSelectionTarget(
            standardName,
            [standardName],
            isOddity,
            null,
            isOddity || standardName == "wanderer",
            isOddity);
    }

    public static (string? ElementType, string WeaponType) GetFilterTypes(
        CharacterSelectionTarget target,
        AvatarGridIconRecognizer recognizer)
    {
        var elementType = target.SkipElementFilter
            ? null
            : recognizer.GetElementType(target.PrimaryCandidateName);
        var weaponType = target.ForcedWeaponType
                         ?? recognizer.GetWeaponType(target.PrimaryCandidateName);
        return (elementType, weaponType);
    }

    public static bool IsFilterTagSelected(
        ImageRegion capture,
        string? text,
        double assetScale)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var ocrTexts = OcrFilterTags(capture, assetScale);
        var matched = ocrTexts.Any(ocrText => ocrText.Contains(text, StringComparison.Ordinal));
        return matched;
    }

    private static List<string> OcrFilterTags(ImageRegion capture, double assetScale)
    {
        using var tagRegion = capture.DeriveCrop(Rect1080(assetScale, 35, 910, 745, 55));
        using var hsv = tagRegion.SrcMat.CvtColor(ColorConversionCodes.BGR2HSV);
        using var darkMask = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(180, 95, 120), darkMask);
        using var binary = new Mat(tagRegion.SrcMat.Size(), MatType.CV_8UC3, Scalar.White);
        binary.SetTo(Scalar.Black, darkMask);
        var result = OcrFactory.Paddle.OcrResult(binary);
        return result.Regions
            .OrderBy(region => region.Rect.Center.Y)
            .ThenBy(region => region.Rect.Center.X)
            .Select(region => region.Text)
            .ToList();
    }

    public static bool IsFilterApplied(ImageRegion capture, double assetScale) =>
        ContainsText(capture, "Clear", GetClearFilterRoi(assetScale));

    public static void ClearFilter(BvPage page, double assetScale, ILogger logger)
    {
        if (!TryClickText(page, "Clear", GetClearFilterRoi(assetScale)))
        {
            logger.LogDebug("Character development identification: Clear filter button not found, continue execution");
        }
    }

    private static Rect GetClearFilterRoi(double assetScale) =>
        Rect1080(assetScale, 605, 925, 54, 28);

    public static bool IsFilterPanel(ImageRegion capture, double assetScale) =>
        ContainsText(capture, "Confirm filter", GetConfirmFilterRoi(assetScale));

    public static Rect GetElementFilterOptionsRoi(double assetScale) =>
        Rect1080(assetScale, 35, 150, 745, 360);

    public static Rect GetWeaponFilterOptionsRoi(double assetScale) =>
        Rect1080(assetScale, 35, 560, 745, 280);

    public static Rect GetConfirmFilterRoi(double assetScale) =>
        Rect1080(assetScale, 310, 999, 128, 40);

    public static bool TryClickText(BvPage page, string text, Rect roi)
    {
        var regions = page.GetByText(text, roi).FindAll();
        try
        {
            var region = regions.OrderBy(item => item.Y).ThenBy(item => item.X).FirstOrDefault();
            if (region == null)
            {
                return false;
            }

            region.Click();
            return true;
        }
        finally
        {
            foreach (var region in regions)
            {
                region.Dispose();
            }
        }
    }

    private static bool ContainsText(ImageRegion capture, string text, Rect roi)
    {
        var regions = capture.FindMulti(RecognitionObject.Ocr(roi));
        try
        {
            var matched = regions.Any(region => region.Text.Contains(text, StringComparison.Ordinal));
            return matched;
        }
        finally
        {
            foreach (var region in regions)
            {
                region.Dispose();
            }
        }
    }

    /// <summary>
    /// Detect the card in the character list, run the avatar model and click on the target character; continue scrolling down if the current page is not hit.
    /// </summary>
    /// <param name="runtime">Running environment, only use it for screenshots, waiting and scrolling </param>
    public static async Task<AvatarGridIconCandidate?> FindAndClickAvatar(
        GameRuntime runtime,
        CharacterSelectionTarget target,
        AvatarGridIconRecognizer recognizer,
        double assetScale,
        ILogger logger,
        CancellationToken ct)
    {
        var gridParams = new GridParams(GridRoi1080, 5, 3, 40, 32, 0.024);
        var scroller = new GridScroller(runtime, gridParams, logger, InputHub.Foreground, ct);
        var gridRoi = Rect1080(assetScale, GridRoi1080.X, GridRoi1080.Y, GridRoi1080.Width, GridRoi1080.Height);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            for (var attempt = 1; attempt <= EmptyDetectionRetryCount; attempt++)
            {
                using var capture = runtime.CaptureToRectArea();
                using var gridRegion = capture.DeriveCrop(gridRoi);
                var cards = DetectCharacterCards(
                    gridRegion.SrcMat, assetScale, out var rejectedCount, out var connectedComponentCount);
                logger.LogDebug(
                    "角色养成识别：白色底栏连通域 {ConnectedComponentCount} 个，生成 {CardCount} 个合法卡片，边界丢弃 {RejectedCount} 个（第 {Attempt}/{RetryCount} 次）",
                    connectedComponentCount, cards.Count, rejectedCount, attempt, EmptyDetectionRetryCount);

                if (cards.Count == 0)
                {
                    if (attempt < EmptyDetectionRetryCount)
                    {
                        await runtime.Delay(200, ct);
                        continue;
                    }

                    throw new InvalidOperationException("No legal character card detected.");
                }

                foreach (var card in cards.OrderBy(card => card.CardRect.Y).ThenBy(card => card.CardRect.X))
                {
                    using var cardRegion = gridRegion.DeriveCrop(card.CardRect);
                    using var avatar = gridRegion.SrcMat.SubMat(card.AvatarRect);
                    using var element = gridRegion.SrcMat.SubMat(card.ElementRect);
                    var candidate = recognizer.Recognize(avatar, element, target.RecognizeElementType);
                    logger.LogDebug("Character development identification: identify avatar {CharacterName}, element={ElementType}, score={Score:0.000}",
                        candidate.CharacterName, candidate.ElementType, candidate.Score);
                    if (target.Matches(candidate.CharacterName) && candidate.Score >= MatchThreshold)
                    {
                        cardRegion.Click();
                        await runtime.Delay(300, ct);
                        return candidate;
                    }
                }

                break;
            }

            if (!await scroller.TryVerticalScollDown((src, _) =>
                {
                    var scrollCards = DetectCharacterCards(src, assetScale, out _, out _);
                    return scrollCards.Select(card => card.CardRect);
                }))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Detect the real card in the current screen through the white area at the bottom of the character card.
    /// </summary>
    /// <remarks>
    /// The process is consistent with the parameter adjustment tool: HSV binarization → 5x5 Close → 8-neighbor connected domain → filter by white pixel area.
    /// <paramref name="connectedComponentCount"/> does not include the background connected domain; the area refers to the number of pixels in the connected domain, not the area of ​​the circumscribed rectangle.
    /// </remarks>
    internal static List<CharacterCardRect> DetectCharacterCards(
        Mat gridMat,
        double assetScale,
        out int rejectedCount,
        out int connectedComponentCount)
    {
        const int elementSize1080 = 48;
        var elementSize = Math.Max(1, (int)Math.Round(elementSize1080 * assetScale));
        return FixedSizeGridCardDetector
            .Detect(
                gridMat,
                assetScale,
                FixedSizeGridCardLayout.CharacterDevelopment,
                out rejectedCount,
                out connectedComponentCount)
            .Select(card => new CharacterCardRect(
                card.CardRect,
                card.AvatarRect,
                new Rect(card.CardRect.X, card.CardRect.Y, elementSize, elementSize)))
            .ToList();
    }

    private static Rect Rect1080(double assetScale, int x, int y, int width, int height) =>
        new(
            (int)Math.Round(x * assetScale),
            (int)Math.Round(y * assetScale),
            (int)Math.Round(width * assetScale),
            (int)Math.Round(height * assetScale));

    private static string ToConfiguredAvatarName(string name)
    {
        if (DefaultAutoFightConfig.CombatAvatarMap.ContainsKey(name))
        {
            return name;
        }
        return DefaultAutoFightConfig.AvatarAliasToStandardName(name);
    }
}
