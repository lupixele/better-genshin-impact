using System;
using System.Globalization;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common;

/// <summary>
/// Resin identification results in the top bar of the large map.
/// </summary>
/// <param name="Current">Current original resin quantity</param>
/// <param name="Max">Original resin upper limit</param>
/// <param name="Condensed">Concentrated resin quantity; empty if icon or quantity recognition fails</param>
/// <param name="OriginalIconRect">Original resin icon rectangle</param>
/// <param name="CondensedIconRect">Condensed resin icon rectangle; empty when the icon does not match </param>
public readonly record struct ResinRecognitionResult(
    int Current,
    int Max,
    int? Condensed,
    Rect OriginalIconRect,
    Rect? CondensedIconRect);

/// <summary>
/// Identification of original resin and concentrated resin in the top bar of the big map.
/// </summary>
public static class ResinRecognition
{
    private const int TextThreshold = 180;

    /// <summary>
    /// The search range of the top bar resin icon (1080P coordinates).
    /// The number of elements in the top bar will change with the increase or decrease of progress badges such as Abyss/Fantasy Reality Drama Poetry. The entire set of elements is anchored by the close button on the right.
    /// Arranged to the left, the position of the resin icon is not fixed; the fixed left border will directly miss the icon when there are many badges.
    /// This is changed to cover the entire top bar after the "Train" card on the left to avoid being affected by changes in the number of badges.
    /// </summary>
    private const int IconSearchLeft = 360;

    private const int IconSearchTop = 25;
    private const int IconSearchHeight = 50;

    /// <summary>
    /// The position and range of the quantity text relative to the resin icon (1080P coordinates).
    /// The width is reserved according to the three-digit upper limit of "200/200" to avoid truncating the last 200 when it is 100+.
    /// </summary>
    private const int CountOffsetX = 25;
    private const int CountOffsetY = 30;
    private const int CountWidth = 150;
    private const int CountHeight = 32;

    /// <summary>
    /// "+" supplements the search range of the resin button (1080P coordinates, relative quantity text left border).
    /// The button is immediately to the right of the quantity text. Using it as the right border of the quantity text can avoid sending the white round bottom into OCR.
    /// </summary>
    private const int PlusSearchWidth = 220;
    private const int PlusSearchTop = 25;
    private const int PlusSearchHeight = 50;
    private const int CountRightPadding = 4;

    /// <summary>
    /// Identify the current value and upper limit of the original resin in the top bar of the big map interface, and use the original resin icon as an anchor point to identify the amount of concentrated resin on the left.
    /// </summary>
    /// <param name="capture">Screenshot area of ​​the big map interface</param>
    /// <returns> Resin identification result; null</returns> is returned when original resin identification fails.
    public static ResinRecognitionResult? RecognizeInBigMapTopBar(ImageRegion capture)
    {
        var assetScale = capture.GetAssetScale();

        var iconSearchLeft = (int)(IconSearchLeft * assetScale);
        var iconSearchTop = (int)(IconSearchTop * assetScale);
        var iconSearchWidth = capture.Width - iconSearchLeft;
        var iconSearchHeight = (int)(IconSearchHeight * assetScale);
        if (iconSearchWidth <= 0 || iconSearchHeight <= 0)
        {
            TaskControl.Logger.LogDebug(
                "The search area for the resin icon on the top bar of the big map is invalid: screenshot {Width}x{Height}, material zoom {Scale}",
                capture.Width, capture.Height, assetScale);
            return null;
        }

        using var iconSearchRegion = capture.DeriveCrop(new Rect(
            iconSearchLeft, iconSearchTop, iconSearchWidth, iconSearchHeight));
        var captureRect = capture.GetScaleMax1080PFrameSize();
        var iconRa = iconSearchRegion.Find(RecognitionAssets.Get("AutoBoss", "OriginalResinTopIcon", captureRect.Width, captureRect.Height));
        if (iconRa.IsEmpty())
        {
            TaskControl.Logger.LogDebug(
                "The top bar of the big map does not match the original resin icon: search area ({X},{Y},{W},{H})",
                iconSearchLeft, iconSearchTop, iconSearchWidth, iconSearchHeight);
            return null;
        }

        var resinIconRect = new Rect(
            iconSearchRegion.X + iconRa.Left,
            iconSearchRegion.Y + iconRa.Top,
            iconRa.Width,
            iconRa.Height);
        TaskControl.Logger.LogDebug(
            "Original resin icon on the top bar of the big map: ({X},{Y}) Matching degree {Score:F3}",
            resinIconRect.X, resinIconRect.Y, iconRa.MatchScore);
        var (condensedResin, condensedIconRect) = RecognizeCondensedResin(
            capture, resinIconRect, assetScale);

        var countLeft = resinIconRect.Right + (int)(CountOffsetX * assetScale);
        var countRight = Math.Min(capture.Width, countLeft + (int)(CountWidth * assetScale));

        // The "+" button is immediately to the right of the quantity text; it is preferred as the right border:
        // This not only avoids sending the white round bottom of the button into OCR, but also ensures that the 100+ three-position resin will not be cut off.
        var plusLeft = TryFindResinSupplementButtonLeft(capture, countLeft, assetScale, captureRect);
        if (plusLeft is int plusButtonLeft
            && plusButtonLeft - (int)(CountRightPadding * assetScale) > countLeft)
        {
            countRight = Math.Min(countRight, plusButtonLeft - (int)(CountRightPadding * assetScale));
        }

        if (countRight <= countLeft)
        {
            TaskControl.Logger.LogDebug(
                "The original resin quantity area in the top bar of the big map is invalid: icon ({X},{Y},{W},{H})",
                resinIconRect.X, resinIconRect.Y, resinIconRect.Width, resinIconRect.Height);
            return null;
        }

        var countRect = new Rect(
            countLeft,
            (int)(CountOffsetY * assetScale),
            countRight - countLeft,
            (int)(CountHeight * assetScale));
        using var countRegion = capture.DeriveCrop(countRect);

        using var threshold = countRegion.CacheGreyMat.Threshold(
            TextThreshold, 255, ThresholdTypes.Binary);
        using var inverted = new Mat();
        Cv2.BitwiseNot(threshold, inverted);

        var countText = OcrFactory.Paddle.OcrWithoutDetector(inverted);

        // The text in the top column is "Current/Upper Limit", and the upper limit is fixed to three digits (200); the slash may be recognized by OCR as 1 or 7,
        // Therefore, /, 1, and 7 are all treated as separators. The original resin can temporarily exceed the upper limit after using supplementary items.
        // So current <= max is not checked.
        var match = Regex.Match(
            StringUtils.ConvertFullWidthNumToHalfWidth(countText),
            @"(\d{1,3})\s*[/17]\s*(200)");
        if (!match.Success)
        {
            TaskControl.Logger.LogDebug(
                "The number of original resins in the top bar of the big map OCR results do not match: \'{Text}\' (Area ({X},{Y},{W},{H}))",
                countText, countRect.X, countRect.Y, countRect.Width, countRect.Height);
            return null;
        }

        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var current)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var max))
        {
            return null;
        }

        return new ResinRecognitionResult(
            current, max, condensedResin, resinIconRect, condensedIconRect);
    }

    /// <summary>
    /// Find the "+" replenish resin button to the right of the quantity text and return its left edge; return null if not found.
    /// </summary>
    private static int? TryFindResinSupplementButtonLeft(
        ImageRegion capture, int searchLeft, double assetScale, Size captureRect)
    {
        var width = Math.Min(capture.Width - searchLeft, (int)(PlusSearchWidth * assetScale));
        var height = (int)(PlusSearchHeight * assetScale);
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        using var searchRegion = capture.DeriveCrop(new Rect(
            searchLeft, (int)(PlusSearchTop * assetScale), width, height));
        using var buttonRa = searchRegion.Find(RecognitionAssets.Get(
            "AutoBoss", "OpenResinSupplementPaneButton", captureRect.Width, captureRect.Height));
        return buttonRa.IsEmpty() ? null : searchRegion.X + buttonRa.Left;
    }

    private static (int? Count, Rect? IconRect) RecognizeCondensedResin(
        ImageRegion capture,
        Rect originalResinIconRect,
        double assetScale)
    {
        // Relative relationship in reused secret resin identification: the concentrated resin icon is located about 90 to 180 pixels to the left of the original resin icon.
        var desiredLeft = originalResinIconRect.Left - (int)(180 * assetScale);
        var desiredTop = originalResinIconRect.Top - (int)(15 * assetScale);
        var searchLeft = Math.Max(0, desiredLeft);
        var searchTop = Math.Max(0, desiredTop);
        var searchRight = Math.Min(capture.Width, originalResinIconRect.Left - (int)(90 * assetScale));
        var searchBottom = Math.Min(capture.Height, desiredTop + (int)(50 * assetScale));
        if (searchRight <= searchLeft || searchBottom <= searchTop)
        {
            return (null, null);
        }

        using var searchRegion = capture.DeriveCrop(new Rect(
            searchLeft, searchTop, searchRight - searchLeft, searchBottom - searchTop));

        var captureRect = capture.GetScaleMax1080PFrameSize();
        var iconRa = searchRegion.Find(RecognitionAssets.Get(
            "AutoFight", "CondensedResinTopIcon", captureRect.Width, captureRect.Height));
        if (iconRa.IsEmpty())
        {
            TaskControl.Logger.LogDebug("The top bar of the big map does not match the concentrated resin icon.");
            return (null, null);
        }

        var iconRect = new Rect(
            searchRegion.X + iconRa.Left,
            searchRegion.Y + iconRa.Top,
            iconRa.Width,
            iconRa.Height);

        var countLeft = iconRect.Right + (int)(20 * assetScale);
        var countRight = Math.Min(capture.Width, countLeft + (int)(30 * assetScale));
        var countBottom = Math.Min(capture.Height, iconRect.Bottom);
        if (countRight <= countLeft || countBottom <= iconRect.Top)
        {
            return (null, iconRect);
        }

        using var countRegion = capture.DeriveCrop(new Rect(
            countLeft, iconRect.Top, countRight - countLeft, countBottom - iconRect.Top));

        using var threshold = countRegion.CacheGreyMat.Threshold(
            TextThreshold, 255, ThresholdTypes.Binary);
        using var inverted = new Mat();
        Cv2.BitwiseNot(threshold, inverted);

        var countText = OcrFactory.Paddle.OcrWithoutDetector(inverted);
        var digits = Regex.Replace(StringUtils.ConvertFullWidthNumToHalfWidth(countText), @"\D", "");
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count is < 0 or > 5)
        {
            TaskControl.Logger.LogDebug("Concentrated resin quantity OCR failed: {Text}", countText);
            return (null, iconRect);
        }

        TaskControl.Logger.LogDebug("Concentrated resin quantity OCR: {Text} -> {Count}", countText, count);
        return (count, iconRect);
    }
}
