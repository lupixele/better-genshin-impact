using System;
using System.Collections.Generic;
using System.Linq;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary> Position reward icons through icon borders and same-row spacing to avoid blue background interference. </summary>
public static class TrainingGuideEntryMaterialIconLocator
{
    public static IReadOnlyList<Rect> FindIcons(Mat strip, double scale,
        Action<string>? diagnostic = null, Action<Mat, string>? saveDiagnostic = null)
    {
        diagnostic?.Invoke($"area={strip.Width}x{strip.Height};zoom={scale:F4}；数量范围=3～7；轮廓宽=70～125*scale，高=65～135*scale，宽高比=0.7～1.4，面积占比>=0.65");
        using var gray = new Mat();
        Cv2.CvtColor(strip, gray, strip.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
        var candidates = new List<Rect>();
        foreach (var threshold in new[] { 25, 50, 85 })
        {
            using var edges = new Mat();
            Cv2.Canny(gray, edges, threshold, threshold * 2);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
            Cv2.MorphologyEx(edges, edges, MorphTypes.Close, kernel);
            Cv2.FindContours(edges, out Point[][] contours, out _, RetrievalModes.List, ContourApproximationModes.ApproxSimple);
            saveDiagnostic?.Invoke(edges, $"edges-{threshold}");
            var sizeRejected = 0;
            var areaRejected = 0;
            var duplicateRejected = 0;
            var initialCount = candidates.Count;
            foreach (var contour in contours)
            {
                var rect = Cv2.BoundingRect(contour);
                if (rect.Width < 70 * scale || rect.Width > 125 * scale ||
                    rect.Height < 65 * scale || rect.Height > 135 * scale ||
                    rect.Width / (double)rect.Height is < .7 or > 1.4 ||
                    rect.X <= 1 || rect.Right >= strip.Width - 1 || rect.Y <= 1 || rect.Bottom >= strip.Height - 1)
                {
                    sizeRejected++;
                    if (rect.Width >= 50 * scale && rect.Height >= 50 * scale)
                        diagnostic?.Invoke($"Contour threshold ={threshold};rectangle={rect}；拒绝=尺寸/宽高比/触边；宽高比={rect.Width / (double)rect.Height:F4}");
                    continue;
                }
                if (Math.Abs(Cv2.ContourArea(contour)) < rect.Width * rect.Height * .65)
                {
                    areaRejected++;
                    diagnostic?.Invoke($"Contour threshold ={threshold};rectangle={rect};Rejection=insufficient area;area ratio={Math.Abs(Cv2.ContourArea(contour)) / (rect.Width * rect.Height):F4}");
                    continue;
                }
                if (candidates.Any(r => Math.Abs(CenterX(r) - CenterX(rect)) < 12 * scale &&
                    Math.Abs(CenterY(r) - CenterY(rect)) < 15 * scale))
                {
                    duplicateRejected++;
                    diagnostic?.Invoke($"Contour threshold={threshold}; Rectangle={rect}; Rejection=overlap with existing candidate centers");
                    continue;
                }
                candidates.Add(rect);
                diagnostic?.Invoke($"Contour threshold={threshold}; Accept candidate={rect}");
            }
            diagnostic?.Invoke($"Contour threshold ={threshold}; Total number of contours ={contours.Length}；尺寸/触边拒绝={sizeRejected};area reject ={areaRejected};Duplicate rejection={duplicateRejected};New ={candidates.Count - initialCount};accumulation={candidates.Count}");
        }

        if (saveDiagnostic != null)
        {
            using var overlay = strip.Clone();
            for (var i = 0; i < candidates.Count; i++)
            {
                Cv2.Rectangle(overlay, candidates[i], new Scalar(0, 255, 0), 1);
                Cv2.PutText(overlay, (i + 1).ToString(), new Point(candidates[i].X, Math.Max(12, candidates[i].Y)),
                    HersheyFonts.HersheySimplex, .4, new Scalar(0, 0, 255));
            }
            saveDiagnostic(overlay, "contour-candidates");
        }

        // Contours may only cover generic rewards. Regardless of whether the number of candidates is qualified or not, the vertical edges are read to check the completeness of the entire row.
        var verticalIcons = FindByVerticalEdges(strip, scale, diagnostic, saveDiagnostic, out var boundaries);
        // The total of general rewards and material icons of the current difficulty is verified based on 3 to 7 items.
        foreach (var anchor in candidates.OrderBy(r => r.Y))
        {
            var row = candidates.Where(r => Math.Abs(CenterY(r) - CenterY(anchor)) < 15 * scale &&
                Math.Abs(r.Width - anchor.Width) < 20 * scale).OrderBy(r => r.X).ToArray();
            if (row.Length is < 3 or > 7)
            {
                diagnostic?.Invoke($"Peer anchor={anchor}; Quantity={row.Length}; Rejection=not in the range of 3~7");
                continue;
            }
            var gaps = row.Zip(row.Skip(1), (left, right) => CenterX(right) - CenterX(left)).ToArray();
            if (gaps.Any(g => g < 90 * scale || g > 140 * scale) || gaps.Max() - gaps.Min() > 16 * scale)
            {
                diagnostic?.Invoke($"peer anchor ={anchor};Quantity={row.Length}；间距=[{string.Join(",", gaps)}]；拒绝=间距不在90～140*scale或极差超过16*scale");
                continue;
            }
            var previousLeft = row[0].X - 110.5 * scale;
            var nextLeft = row[^1].X + 110.5 * scale;
            var hasPrevious = boundaries.Any(x => Math.Abs(x - previousLeft) <= 7 * scale);
            var hasNext = boundaries.Any(x => Math.Abs(x - nextLeft) <= 7 * scale);
            var verticalCoversRow = verticalIcons.Count >= row.Length && row.All(rect =>
                verticalIcons.Any(icon => Math.Abs(CenterX(icon) - CenterX(rect)) <= 12 * scale));
            if (hasPrevious || hasNext || (verticalCoversRow && verticalIcons.Count > row.Length))
            {
                diagnostic?.Invoke($"Outline row incomplete; quantity={row.Length}; extra edge on the left={hasPrevious}; extra edge on the right={hasNext}; number of vertical edges={verticalIcons.Count}; vertical edges covering the outline={verticalCoversRow}");
                if (verticalCoversRow && verticalIcons.Count > row.Length)
                {
                    diagnostic?.Invoke($"Use vertical edges to complete the entire row: {row.Length} -> {verticalIcons.Count} items");
                    return verticalIcons;
                }
                // When extended edges are detected but cannot be completed, truncated contour lines are not returned.
                diagnostic?.Invoke("An additional icon edge was found but the complete line could not be confirmed. The positioning failed and the caller tried again.");
                return Array.Empty<Rect>();
            }
            diagnostic?.Invoke($"The contour positioning is successful and the integrity of both sides has been checked; quantity ={row.Length}；矩形=[{string.Join(" | ", row)}]");
            return row;
        }
        diagnostic?.Invoke("The outline does not form a valid row and enters the vertical edge pocket.");
        return verticalIcons;
    }

    // The icon borders are very light, and the training mark also interrupts the top outline. Use the colored vertical edge in the middle,
    // The border is not required to be closed; the "Required Role" bar at the bottom does not participate in positioning.
    private static IReadOnlyList<Rect> FindByVerticalEdges(Mat strip, double scale,
        Action<string>? diagnostic, Action<Mat, string>? saveDiagnostic, out List<int> boundaries)
    {
        boundaries = new List<int>();
        using var bgr = new Mat();
        if (strip.Channels() == 4) Cv2.CvtColor(strip, bgr, ColorConversionCodes.BGRA2BGR);
        else strip.CopyTo(bgr);
        var top = (int)Math.Round(20 * scale);
        var bottom = Math.Min(strip.Height, (int)Math.Round(80 * scale));
        var offset = Math.Max(1, (int)Math.Round(2 * scale));
        if (bottom <= top)
        {
            diagnostic?.Invoke($"Vertical edge rejection = insufficient sampling height; top={top}, bottom={bottom}");
            return Array.Empty<Rect>();
        }
        var runStart = -1;
        for (var x = offset; x < strip.Width - offset; x++)
        {
            var hits = 0;
            for (var y = top; y < bottom; y++)
            {
                var left = bgr.At<Vec3b>(y, x - offset);
                var right = bgr.At<Vec3b>(y, x + offset);
                var contrast = Math.Max(Math.Abs(left.Item0 - right.Item0),
                    Math.Max(Math.Abs(left.Item1 - right.Item1), Math.Abs(left.Item2 - right.Item2)));
                if (contrast >= 10) hits++;
            }
            var edge = hits >= (bottom - top) * .7;
            if (edge && runStart < 0) runStart = x;
            if (!edge && runStart >= 0)
            {
                boundaries.Add((runStart + x - 1) / 2);
                runStart = -1;
            }
        }

        diagnostic?.Invoke($"竖边采样Y=[{top},{bottom});offset={offset}；对比阈值=10；命中比例>=0.7；边界X=[{string.Join(",", boundaries)}]；末尾未闭合边缘起点={runStart};Effective starting point X<{70 * scale:F2}");
        if (saveDiagnostic != null)
        {
            using var overlay = bgr.Clone();
            foreach (var x in boundaries)
                Cv2.Line(overlay, new Point(x, top), new Point(x, bottom - 1), new Scalar(0, 0, 255));
            saveDiagnostic(overlay, "vertical-boundaries");
        }

        // Under 1080p, the icon is about 95px and the spacing is about 110px; all positions still need to be confirmed by the actual vertical edges.
        // Prioritize finding longer rows, low difficulty allows only 3/4 items.
        foreach (var count in new[] { 7, 6, 5, 4, 3 })
        foreach (var start in boundaries.Where(x => x < 70 * scale))
        {
            var icons = new List<Rect>();
            for (var index = 0; index < count; index++)
            {
                var expectedLeft = start + index * 110.5 * scale;
                var left = boundaries.Where(x => Math.Abs(x - expectedLeft) <= 5 * scale)
                    .OrderBy(x => Math.Abs(x - expectedLeft)).Select(x => (int?)x).FirstOrDefault();
                if (left == null)
                {
                    diagnostic?.Invoke($"Number of vertical edge attempts ={count}, starting point ={start}, position ={index + 1};reject=missing left side;expectedX={expectedLeft:F2}±{5 * scale:F2}");
                    break;
                }
                var right = boundaries.Where(x => Math.Abs(x - (left.Value + 95 * scale)) <= 6 * scale)
                    .OrderBy(x => Math.Abs(x - (left.Value + 95 * scale))).Select(x => (int?)x).FirstOrDefault();
                if (right == null)
                {
                    diagnostic?.Invoke($"Number of vertical edge attempts ={count}, starting point ={start}, position ={index + 1};left ={left};reject=missing right hand side;expected x={left.Value + 95 * scale:F2}±{6 * scale:F2}");
                    break;
                }
                var y = Math.Max(0, (int)Math.Round(4 * scale));
                var height = (int)Math.Round(95 * scale);
                if (y + height > strip.Height)
                {
                    diagnostic?.Invoke($"Vertical edge rejection = the bottom of the icon is out of bounds; y={y}, height={height}, area height={strip.Height}");
                    break;
                }
                icons.Add(new Rect(left.Value, y, right.Value - left.Value, height));
            }
            if (icons.Count != count) continue;
            // When there is still a vertical edge for the next item, the positioning failure cannot be regarded as that the difficulty is not displayed.
            if (boundaries.Any(x => Math.Abs(x - (start + count * 110.5 * scale)) <= 5 * scale))
            {
                diagnostic?.Invoke($"Number of vertical edge attempts ={count}, starting point ={start};Rejection=next edge still exists;Next expected X={start + count * 110.5 * scale:F2}");
                continue;
            }
            diagnostic?.Invoke($"Vertical edge positioning successful; quantity ={icons.Count}；矩形=[{string.Join(" | ", icons)}]");
            return icons;
        }
        diagnostic?.Invoke("Positioning failed: neither outline nor vertical edge produced a valid icon row");
        return Array.Empty<Rect>();
    }
    private static double CenterX(Rect rect) => rect.X + rect.Width / 2d;
    private static double CenterY(Rect rect) => rect.Y + rect.Height / 2d;
}
