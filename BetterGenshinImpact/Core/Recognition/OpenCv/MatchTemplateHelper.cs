using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

/// <summary>
///     Template matching helper methods
/// </summary>
public class MatchTemplateHelper
{
    // Unit tests and offline tools without a WPF App should not initialize the full app host just to log exceptions.
    private static ILogger<MatchTemplateHelper>? Logger => System.Windows.Application.Current is App
        ? App.GetLogger<MatchTemplateHelper>()
        : null;

    /// <summary>
    ///  template matching
    /// </summary>
    /// <param name="srcMat">Original image</param>
    /// <param name="dstMat">Template</param>
    /// <param name="matchMode">Matching method</param>
    /// <param name="maskMat">Mask</param>
    /// <param name="threshold">Threshold</param>
    /// <returns>The punctuation point in the upper left corner, since the (0,0) point is used as an unmatched result, the exact same template matching cannot be done </returns>
    public static Point MatchTemplate(Mat srcMat, Mat dstMat, TemplateMatchModes matchMode, Mat? maskMat = null, double threshold = 0.8)
    {
        return FindBestMatch(srcMat, dstMat, matchMode, maskMat, threshold)?.Location ?? default;
    }

    /// <summary>
    ///     Template matches multiple results
    ///     Extract candidates from the result matrix of a match and perform NMS within the current template
    /// </summary>
    /// <param name="srcMat"></param>
    /// <param name="dstMat"></param>
    /// <param name="maskMat"></param>
    /// <param name="threshold"></param>
    /// <param name="maxCount"></param>
    /// <returns></returns>
    [Obsolete]
    public static List<Point> MatchTemplateMulti(Mat srcMat, Mat dstMat, Mat? maskMat = null, double threshold = 0.8, int maxCount = 8)
    {
        var matches = FindMatches(srcMat, dstMat, TemplateMatchModes.CCoeffNormed, maskMat, threshold, maxCount);
        var points = new List<Point>(matches.Count);
        foreach (var match in matches)
        {
            points.Add(match.Location);
        }

        return points;
    }

    public static List<Point> MatchTemplateMulti(Mat srcMat, Mat dstMat, double threshold)
    {
        return MatchTemplateMulti(srcMat, dstMat, null, threshold);
    }

    /// <summary>
    ///     Find multiple templates in one image
    /// </summary>
    /// <param name="srcMat"></param>
    /// <param name="imgSubDictionary"></param>
    /// <param name="threshold"></param>
    /// <returns></returns>
    public static Dictionary<string, List<Point>> MatchMultiPicForOnePic(Mat srcMat, Dictionary<string, Mat> imgSubDictionary, double threshold = 0.8)
    {
        var dictionary = new Dictionary<string, List<Point>>();
        foreach (var kvp in imgSubDictionary)
        {
            var matches = FindMatches(srcMat, kvp.Value, TemplateMatchModes.CCoeffNormed, null, threshold, -1);
            var list = new List<Point>(matches.Count);
            foreach (var match in matches)
            {
                list.Add(match.Location);
            }

            dictionary.Add(kvp.Key, list);
        }

        return dictionary;
    }

    /// <summary>
    ///     Find multiple templates in one image
    /// </summary>
    /// <param name="srcMat"></param>
    /// <param name="imgSubList"></param>
    /// <param name="threshold"></param>
    /// <returns></returns>
    public static List<Rect> MatchMultiPicForOnePic(Mat srcMat, IReadOnlyList<Mat> imgSubList, double threshold = 0.8)
    {
        List<Rect> list = [];
        foreach (var sub in imgSubList)
        {
            var matches = FindMatches(srcMat, sub, TemplateMatchModes.CCoeffNormed, null, threshold, -1);
            foreach (var match in matches)
            {
                list.Add(new Rect(match.Location.X, match.Location.Y, sub.Width, sub.Height));
            }
        }

        return list;
    }

    /// <summary>
    ///     Find templates in a picture
    /// </summary>
    /// <param name="srcMat"></param>
    /// <param name="dstMat"></param>
    /// <param name="maskMat"></param>
    /// <param name="threshold"></param>
    /// <returns></returns>
    public static List<Rect> MatchOnePicForOnePic(Mat srcMat, Mat dstMat, Mat? maskMat = null, double threshold = 0.8)
    {
        return MatchOnePicForOnePic(srcMat, dstMat, TemplateMatchModes.CCoeffNormed, maskMat, threshold);
    }

    /// <summary>
    ///    Find templates in a picture
    /// </summary>
    /// <param name="srcMat"></param>
    /// <param name="dstMat"></param>
    /// <param name="matchMode"></param>
    /// <param name="maskMat"></param>
    /// <param name="threshold"></param>
    /// <param name="maxCount"></param>
    /// <returns></returns>
    public static List<Rect> MatchOnePicForOnePic(Mat srcMat, Mat dstMat, TemplateMatchModes matchMode, Mat? maskMat, double threshold, int maxCount = -1)
    {
        var matches = FindMatches(srcMat, dstMat, matchMode, maskMat, threshold, maxCount);
        var list = new List<Rect>(matches.Count);
        foreach (var match in matches)
        {
            list.Add(new Rect(match.Location.X, match.Location.Y, dstMat.Width, dstMat.Height));
        }

        return list;
    }

    internal readonly record struct TemplateMatchResult(Point Location, double Score);

    /// <summary>
    ///     Returns the best template match in the source image, retaining the match score.
    /// </summary>
    internal static TemplateMatchResult? FindBestMatch(
        Mat srcMat,
        Mat template,
        TemplateMatchModes matchMode,
        Mat? mask,
        double threshold)
    {
        var matches = FindMatches(srcMat, template, matchMode, mask, threshold, 1);
        return matches.Count == 0 ? null : matches[0];
    }

    /// <summary>
    ///     Match the specified template in the source image, extract candidates in score order from the response matrix, and remove duplicate results via NMS.
    /// </summary>
    /// <param name="srcMat">Source image to be searched. </param>
    /// <param name="template">Requires matching template image. </param>
    /// <param name="matchMode">OpenCV template matching mode. </param>
    /// <param name="mask">Template mask; when it is <see langword="null"/>, all areas of the template participate in matching. </param>
    /// <param name="threshold">Matching threshold, the larger the value, the stricter the filtering. </param>
    /// <param name="maxCount">Maximum number of results; when less than 0, it is automatically estimated based on the source image and template area. </param>
    /// <returns>The coordinates and scores of the upper left corner of the templates arranged from best to worst in terms of matching quality. </returns>
    internal static List<TemplateMatchResult> FindMatches(
        Mat srcMat,
        Mat template,
        TemplateMatchModes matchMode,
        Mat? mask,
        double threshold,
        int maxCount)
    {
        var matches = new List<TemplateMatchResult>();
        try
        {
            // The template must be able to slide completely in the source image, otherwise OpenCV cannot generate a valid matching result matrix.
            if (srcMat.Empty() || template.Empty()
                || srcMat.Width < template.Width || srcMat.Height < template.Height)
            {
                return matches;
            }

            // A negative number means there is no limit to the explicit number. Here, the maximum number of templates that the source image can accommodate is used as the upper limit of cycle safety.
            if (maxCount < 0)
            {
                maxCount = srcMat.Width * srcMat.Height / template.Width / template.Height;
            }

            if (maxCount <= 0)
            {
                return matches;
            }

            // Each coordinate of result represents the matching score when the upper left corner of the template is placed at the corresponding coordinates of the source image.
            using var result = new Mat();
            Cv2.MatchTemplate(srcMat, template, result, matchMode, mask);

            if (matchMode is TemplateMatchModes.SqDiff or TemplateMatchModes.CCoeff or TemplateMatchModes.CCorr)
            {
                // The scores for non-Normed modes have no fixed range and are uniformly normalized to [0, 1] in order to apply a threshold.
                Cv2.Normalize(result, result, 0, 1, NormTypes.MinMax);
            }

            // The smaller the squared difference mode score, the better; the larger the other mode scores, the better.
            // Using 1 - threshold for the squared difference allows the caller to always understand threshold in terms of "the larger the threshold, the more stringent it is."
            var isLowerBetter = matchMode is TemplateMatchModes.SqDiff or TemplateMatchModes.SqDiffNormed;
            var scoreThreshold = isLowerBetter ? 1 - threshold : threshold;

            // Masked matching will result in NaN / ±Inf for all pixels in the mask, which will be regarded as candidate points and need to be replaced with the worst score first.
            if (mask != null)
            {
                ReplaceNonFiniteScores(result, isLowerBetter);
            }

            // Mark the position that passes the threshold as a candidate point; subsequent NMS only modifies the mask and does not modify the original matching score.
            using var candidateMask = new Mat();
            Cv2.Compare(result, new Scalar(scoreThreshold), candidateMask,
                isLowerBetter ? CmpType.LE : CmpType.GE);

            // When the search area is exactly the same as the template, the response matrix has only one element.
            // Some versions of OpenCV throw a native exception when performing MinMaxLoc with mask on a 1x1 mask, so the unique score is read directly.
            if (result.Width == 1 && result.Height == 1)
            {
                var rawScore = result.At<float>(0, 0);
                var passed = float.IsFinite(rawScore)
                             && (isLowerBetter ? rawScore <= scoreThreshold : rawScore >= scoreThreshold);
                if (passed)
                {
                    var score = isLowerBetter ? 1 - rawScore : rawScore;
                    matches.Add(new TemplateMatchResult(new Point(0, 0), score));
                }

                return matches;
            }

            while (matches.Count < maxCount)
            {
                // Only in positions where the candidate mask is non-zero, the matching point with the best current score is extracted.
                Cv2.MinMaxLoc(result, out var minScore, out var maxScore, out var minLocation, out var maxLocation, candidateMask);
                var location = isLowerBetter ? minLocation : maxLocation;

                // When there are no valid candidate points, the MinMaxLoc position can no longer be used, and the extraction ends.
                if (location.X < 0 || location.X >= candidateMask.Width
                    || location.Y < 0 || location.Y >= candidateMask.Height
                    || candidateMask.At<byte>(location.Y, location.X) == 0)
                {
                    break;
                }

                var rawScore = isLowerBetter ? minScore : maxScore;
                if (!double.IsFinite(rawScore))
                {
                    // Ignore the abnormal scores and remove the candidate to avoid repeated selection in the next round.
                    candidateMask.Set(location.Y, location.X, (byte)0);
                    continue;
                }

                // Externally, the higher the score, the better the match, and the squared difference mode needs to reverse the direction of the original score.
                var score = isLowerBetter ? 1 - rawScore : rawScore;
                matches.Add(new TemplateMatchResult(location, score));

                // Suppress nearby candidates that have a high IoU with the current result to prevent the same target from being returned repeatedly.
                SuppressOverlappingCandidates(candidateMask, location, template.Width, template.Height);
            }
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex.Message);
            Logger?.LogDebug(ex, ex.Message);
        }

        return matches;
    }

    /// <summary>
    ///     Replace NaN / ±Inf in the response matrix with the worst scores to avoid them being selected as candidate points.
    /// </summary>
    /// <param name="result">MatchTemplate's response matrix, modified in place. </param>
    /// <param name="isLowerBetter">The squared difference mode is true, and the worst score takes the maximum finite value; otherwise, it takes -1. </param>
    private static void ReplaceNonFiniteScores(Mat result, bool isLowerBetter)
    {
        // A finite value minus itself is 0, and a non-finite value is NaN, so the negation of EQ is a non-finite value mask.
        using var selfSubtract = new Mat();
        Cv2.Subtract(result, result, selfSubtract);
        using var finiteMask = new Mat();
        Cv2.Compare(selfSubtract, new Scalar(0), finiteMask, CmpType.EQ);
        using var nonFiniteMask = new Mat();
        Cv2.BitwiseNot(finiteMask, nonFiniteMask);

        if (Cv2.CountNonZero(nonFiniteMask) == 0)
        {
            return;
        }

        result.SetTo(new Scalar(isLowerBetter ? float.MaxValue : -1f), nonFiniteMask);
    }

    /// <summary>
    ///     Eliminate candidate points whose IoU reaches the threshold with the selected result in the candidate mask to avoid returning to the same target repeatedly.
    /// </summary>
    /// <param name="candidateMask">Candidate point mask, non-zero pixels indicate that the coordinates can still participate in matching. </param>
    /// <param name="selected">The coordinates of the upper left corner of the selected template in the source image. </param>
    /// <param name="templateWidth">Template width. </param>
    /// <param name="templateHeight">Template height. </param>
    private static void SuppressOverlappingCandidates(
        Mat candidateMask,
        Point selected,
        int templateWidth,
        int templateHeight)
    {
        // The maximum coordinate offset that may trigger suppression is derived based on the IoU threshold, and only the area near the selected point is traversed.
        var maxDeltaX = (int)Math.Floor(templateWidth * (1 - 0.5) / (1 + 0.5)) + 1;
        var maxDeltaY = (int)Math.Floor(templateHeight * (1 - 0.5) / (1 + 0.5)) + 1;

        // Crop the search area to within the candidate mask boundaries to prevent out-of-bounds access.
        var minX = Math.Max(0, selected.X - maxDeltaX);
        var maxX = Math.Min(candidateMask.Width - 1, selected.X + maxDeltaX);
        var minY = Math.Max(0, selected.Y - maxDeltaY);
        var maxY = Math.Min(candidateMask.Height - 1, selected.Y + maxDeltaY);

        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (HasSuppressingOverlap(selected, new Point(x, y), templateWidth, templateHeight)
                    && candidateMask.At<byte>(y, x) != 0)
                {
                    // After clearing, the coordinate will no longer be selected by subsequent MinMaxLoc.
                    candidateMask.Set(y, x, (byte)0);
                }
            }
        }
    }

    /// <summary>
    ///     Determine whether two template rectangles of the same size reach the overlap ratio required for NMS suppression.
    /// </summary>
    /// <param name="first">The coordinates of the upper left corner of the first template rectangle. </param>
    /// <param name="second">The coordinates of the upper left corner of the second template rectangle. </param>
    /// <param name="templateWidth">The width of the template rectangle. </param>
    /// <param name="templateHeight">The height of the template rectangle. </param>
    /// <returns> Returns <see langword="true"/> when the IoU of the two rectangles is greater than or equal to 0.5. </returns>
    private static bool HasSuppressingOverlap(
        Point first,
        Point second,
        int templateWidth,
        int templateHeight)
    {
        var templateArea = (double)templateWidth * templateHeight;

        // The two rectangles have the same dimensions, so the overlapping side length is equal to the template side length minus the coordinate offset in the corresponding direction.
        var overlapWidth = templateWidth - Math.Abs(first.X - second.X);
        var overlapHeight = templateHeight - Math.Abs(first.Y - second.Y);
        if (overlapWidth <= 0 || overlapHeight <= 0)
        {
            return false;
        }

        // IoU = intersection area / union area; the union is the sum of the two template areas minus the intersection area.
        var intersection = (double)overlapWidth * overlapHeight;
        var union = templateArea * 2 - intersection;
        return intersection / union >= 0.5;
    }
}
