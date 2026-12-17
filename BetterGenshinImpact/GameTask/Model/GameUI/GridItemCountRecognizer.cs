using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Helpers;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.Model.GameUI;

/// <summary>
/// Image processing parameters for backpack item quantity cropping recognition.
/// </summary>
/// The magnification factor of the <param name="Scale"> quantity area before entering the preprocessing process. </param>
/// <param name="MaxSaturation">Maximum saturation allowed by the HSV mask, used to preserve gray numbers and exclude colored patterns. </param>
/// <param name="MaxValue">HSV The maximum brightness allowed by the mask, used to extract dark digital foregrounds. </param>
/// <param name="MinComponentArea">The minimum circumscribed rectangular area of ​​the effective foreground connected domain. </param>
/// <param name="MinComponentHeight">The minimum height of the effective foreground connected domain. </param>
/// <param name="MinComponentBottomRatio">The minimum ratio of the height of the relative quantity area to the bottom edge of the connected domain, used to exclude upper noise. </param>
/// <param name="NarrowOneMaxAspectRatio">A single narrow connected domain is determined to be the maximum aspect ratio of the number 1 candidate. </param>
/// <param name="SevenMinAspectRatio"> Minimum aspect ratio required for structure correction when OCR misreads the number 7 as 1. </param>
/// <param name="NormalizedHeight">Normalized digital height before being fed into detectorless OCR. </param>
/// <param name="VerticalPadding">Normalizes the number of pixels the canvas retains above and below the number. </param>
internal sealed record GridItemCountRecognizerOptions(
    int Scale = 3,
    int MaxSaturation = 140,
    int MaxValue = 210,
    int MinComponentArea = 20,
    int MinComponentHeight = 12,
    double MinComponentBottomRatio = 0.55,
    double NarrowOneMaxAspectRatio = 0.45,
    double SevenMinAspectRatio = 0.65,
    int NormalizedHeight = 48,
    int VerticalPadding = 6);

/// <summary>
/// The results and diagnostic information of backpack item quantity cropping identification.
/// </summary>
internal sealed class GridItemCountRecognitionResult : IDisposable
{
    /// <summary>
    /// Raw text returned by detectorless OCR.
    /// </summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>
    /// Strictly parsed or structurally corrected quantity; -2 if recognition fails.
    /// </summary>
    public int Count { get; init; } = -2;

    /// <summary>
    /// The number of connected domains that pass through the filter and participate in the overall outlook calculation.
    /// </summary>
    public int ComponentCount { get; init; }

    /// <summary>
    /// The bounding rectangle of all significant digital foregrounds merged.
    /// </summary>
    public Rect ForegroundBounds { get; init; }

    /// <summary>
    /// Reason for failure or structure correction; empty when normal recognition is successful.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// The normalized digital image fed into OCR is released by the current result.
    /// </summary>
    public Mat? NormalizedImage { get; init; }

    /// <summary>
    /// Release the normalized number map held by the result.
    /// </summary>
    public void Dispose()
    {
        NormalizedImage?.Dispose();
    }
}

/// <summary>
/// Cropped OCR recognizer for fixed backpack grid area.
/// </summary>
internal static class GridItemCountRecognizer
{
    /// <summary>
    /// Default preprocessing parameters used in actual testing.
    /// </summary>
    internal static readonly GridItemCountRecognizerOptions DefaultOptions = new();

    /// <summary>
    /// Extract and normalize the numeric foreground at the bottom of the item grid, and then use detectorless OCR to identify the quantity.
    /// </summary>
    /// <param name="item">Complete item grid image. </param>
    /// <param name="ocrService">Provides OCR service without detector recognition capability. </param>
    /// <param name="options"> Optional image processing parameters; use default parameters when empty. </param>
    /// <returns>Contains quantity, OCR original text, structural information and recognition results of standardized images. </returns>
    public static GridItemCountRecognitionResult RecognizeCropped(
        Mat item,
        IOcrService ocrService,
        GridItemCountRecognizerOptions? options = null)
    {
        options ??= DefaultOptions;

        // Fixed cropping the quantity area at the bottom of the grid and enlarging it to avoid icons and star areas interfering with number extraction.
        using Mat resized = CropCountArea(item, options.Scale);
        using Mat hsv = resized.CvtColor(ColorConversionCodes.BGR2HSV);

        // Extract dark gray numbers through low saturation and low brightness conditions; no closing operations are performed to avoid adhesion of adjacent strokes.
        using Mat mask = hsv.InRange(
            new Scalar(0, 0, 0),
            new Scalar(180, options.MaxSaturation, options.MaxValue));

        Point[][] contours = mask.FindContoursAsArray(
            RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        // Filter outlines that are too small, too short, or far away from the bottom of the quantity area to exclude top marks and scattered noise.
        List<Rect> components = contours
            .Select(Cv2.BoundingRect)
            .Where(rect => rect.Width > 1
                           && rect.Height >= options.MinComponentHeight
                           && rect.Width * rect.Height >= options.MinComponentArea
                           && rect.Bottom >= mask.Height * options.MinComponentBottomRatio)
            .OrderBy(rect => rect.X)
            .ToList();

        if (components.Count == 0)
        {
            return new GridItemCountRecognitionResult { Reason = "EMPTY" };
        }

        // Combine the digital foreground and crop it tightly, then invert the color and scale it proportionally to a fixed height.
        Rect bounds = Union(components);
        using Mat foreground = mask.SubMat(bounds);
        using Mat inverted = new();
        Cv2.BitwiseNot(foreground, inverted);
        int scaledWidth = Math.Max(1,
            (int)Math.Round((double)inverted.Width * options.NormalizedHeight / inverted.Height));
        using Mat scaled = inverted.Resize(
            new Size(scaledWidth, options.NormalizedHeight), interpolation: InterpolationFlags.Nearest);
        int horizontalPadding = options.NormalizedHeight / 2;
        // Add stable white space to the white canvas to prevent narrow characters from clinging to the edges of OCR input.
        Mat normalized = new(
            options.NormalizedHeight + options.VerticalPadding * 2,
            scaledWidth + horizontalPadding * 2,
            MatType.CV_8UC1,
            Scalar.White);
        using (Mat target = normalized.SubMat(
                   options.VerticalPadding,
                   options.VerticalPadding + scaled.Height,
                   horizontalPadding,
                   horizontalPadding + scaled.Width))
        {
            scaled.CopyTo(target);
        }

        try
        {
            // The fixed area has completed foreground positioning, and detector-less OCR is directly called to avoid single character 1 being missed in the detection stage.
            string rawText = ocrService.OcrWithoutDetector(normalized);
            string normalizedText = NormalizeNumberText(rawText);
            bool isNarrowOne = components.Count == 1
                               && (double)bounds.Width / bounds.Height <= options.NarrowOneMaxAspectRatio;
            bool isWideSeven = components.Count == 1
                               && normalizedText == "1"
                               && (double)bounds.Width / bounds.Height >= options.SevenMinAspectRatio;

            // A single narrow vertical foreground can be determined as 1, which is used to correct for OCR zero-padding or unresolvable results.
            if (isNarrowOne && (!TryParseStrict(normalizedText, out int narrowCount)
                                || narrowCount != 1))
            {
                return new GridItemCountRecognitionResult
                {
                    RawText = rawText,
                    Count = 1,
                    ComponentCount = components.Count,
                    ForegroundBounds = bounds,
                    Reason = "NARROW_ONE",
                    NormalizedImage = normalized,
                };
            }

            if (!TryParseStrict(normalizedText, out int count))
            {
                return new GridItemCountRecognitionResult
                {
                    RawText = rawText,
                    ComponentCount = components.Count,
                    ForegroundBounds = bounds,
                    Reason = "PARSE",
                    NormalizedImage = normalized,
                };
            }

            // When the simply connected domain is obviously wider but is recognized as 1 by OCR, it is corrected according to the structural characteristics of number 7.
            if (isWideSeven)
            {
                return new GridItemCountRecognitionResult
                {
                    RawText = rawText,
                    Count = 7,
                    ComponentCount = components.Count,
                    ForegroundBounds = bounds,
                    Reason = "WIDE_SEVEN",
                    NormalizedImage = normalized,
                };
            }

            return new GridItemCountRecognitionResult
            {
                RawText = rawText,
                Count = count,
                ComponentCount = components.Count,
                ForegroundBounds = bounds,
                NormalizedImage = normalized,
            };
        }
        catch
        {
            // The current method is responsible for cleaning up the exception path when the result has not yet taken ownership.
            normalized.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Crop the bottom quantity area according to the fixed proportion of the backpack grid and enlarge it.
    /// </summary>
    /// <param name="item">Complete item grid image. </param>
    /// <param name="scale">The magnification of the output image. </param>
    /// <returns>The caller is responsible for freeing the number of area images. </returns>
    internal static Mat CropCountArea(Mat item, int scale)
    {
        using Mat countArea = item.SubMat(
            item.Height * 128 / 153,
            item.Height * 150 / 153,
            item.Width * 5 / 125,
            item.Width * 120 / 125);
        return countArea.Resize(new Size(countArea.Width * scale, countArea.Height * scale));
    }

    /// <summary>
    /// Strictly parse complete numeric text after converting full-width numbers to half-width.
    /// </summary>
    /// <param name="text">The OCR text to be parsed. </param>
    /// <param name="count">The number obtained when parsing is successful. </param>
    /// Returns true if the <returns> text consists entirely of numbers and can be converted to <see cref="int"/>. </returns>
    internal static bool TryParseStrict(string text, out int count)
    {
        string normalized = NormalizeNumberText(text);
        if (normalized.Length == 0 || normalized.Any(c => c is < '0' or > '9'))
        {
            count = default;
            return false;
        }

        return int.TryParse(normalized, out count);
    }

    private static string NormalizeNumberText(string text)
    {
        return StringUtils.ConvertFullWidthNumToHalfWidth(text ?? string.Empty).Trim();
    }

    private static Rect Union(IReadOnlyList<Rect> rects)
    {
        int left = rects.Min(rect => rect.Left);
        int top = rects.Min(rect => rect.Top);
        int right = rects.Max(rect => rect.Right);
        int bottom = rects.Max(rect => rect.Bottom);
        return new Rect(left, top, right - left, bottom - top);
    }

}
