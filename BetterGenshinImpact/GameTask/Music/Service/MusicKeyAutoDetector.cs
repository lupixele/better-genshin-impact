using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// A key array automatically measured from a game screenshot. **All are proportional coordinates** (X takes the screen width as 1, Y takes the screen height as 1),
/// So it has nothing to do with resolution, DPI, or Windows scaling: if you switch to a 1080P/2K/4K machine, the calculated ratio of the same composition will be the same.
/// </summary>
public sealed record MusicDetectedKeyGrid(
    double OriginXFrac,
    double OriginYFrac,
    double ColumnSpacingFrac,
    double RowSpacingFrac,
    double RadiusFrac,
    double FrameWidth,
    double FrameHeight)
{
    /// <summary>base resolution, consistent with <c>MusicKeyLayout.ReferenceWidth</c> / <c>ReferenceHeight</c></summary>
    public const double ReferenceWidth = 1920d;

    /// <inheritdoc cref="ReferenceWidth" />
    public const double ReferenceHeight = 1080d;

    /// <summary>Convert back to the pixel value of "1080P benchmark" for easy comparison with the default value in the configuration </summary>
    public double OriginX1080P => OriginXFrac * ReferenceWidth;

    /// <inheritdoc cref="OriginX1080P" />
    public double OriginY1080P => OriginYFrac * ReferenceHeight;

    /// <inheritdoc cref="OriginX1080P" />
    public double ColumnSpacing1080P => ColumnSpacingFrac * ReferenceWidth;

    /// <inheritdoc cref="OriginX1080P" />
    public double RowSpacing1080P => RowSpacingFrac * ReferenceHeight;

    /// <inheritdoc cref="OriginX1080P" />
    public double Radius1080P => RadiusFrac * ReferenceHeight;

    public string Describe()
    {
        return $"Automatic key recognition successful: screenshot {FrameWidth:F0}x{FrameHeight:F0}," +
               $"Converted to 1080P reference Q key circle center ({OriginX1080P:F1}, {OriginY1080P:F1})," +
               $"Column spacing {ColumnSpacing1080P:F1}, Row spacing {RowSpacing1080P:F1}, Key radius {Radius1080P:F1}";
    }
}

/// <summary>
/// Look for the 3 rows × 7 columns of keys in the screenshot of the Genshin Impact performance interface.
///
/// Why you need it: The actual position of the keys is determined by the interface scaling of the game itself, and may be different in different resolutions/aspect ratios/game versions.
/// There will always be a deviation in the calculation based on "1080P standard × conversion ratio". Here, the keys are measured directly from the game screen, and the default value of the configuration will be returned when the measurement is not achieved.
///
/// Identification idea (consistent with the algorithm verified in <c>_tmp/center_keys.py</c>):
/// 1. The keys are milky white discs - use the three conditions of "bright enough + warm (R&gt;B) + not too saturated" as a mask, and the blue background, characters, and dark UI are all filtered out;
/// 2. Project the mask in rows to find the three horizontal strips of the "key row", and then select an equidistant group from the three strips to get the center y of each row;
/// 3. Project the mask in columns and use "7-tooth comb matching" to search for the most suitable column spacing and starting point near the configuration default value (even if the character's hand/body blocks individual keys, it will not affect the overall matching);
/// 4. The position of each tooth is then measured locally with the center of mass and least squares fitted, and the radius of the key is measured.
/// If any step does not satisfy the sanity check, null will be returned (the caller will return to the default layout and will not draw more outrageous circles).
/// </summary>
public static class MusicKeyAutoDetector
{
    /// <summary>The performance interface is fixed to 3 rows</summary>
    public const int ExpectedRowCount = 3;

    /// <summary>7 keys per row</summary>
    public const int ExpectedColumnCount = 7;

    /// <summary> Only if the projection of the row exceeds the ratio of the screen width is "there are keys in this row" </summary>
    private const double RowBandWidthRatio = 0.12;

    /// <summary>The allowed column distance search range of comb matching (relative to the a priori value, leave it wider, the old value in the configuration can still be recognized if it is written crookedly) </summary>
    private const double ColumnSpacingSearchMin = 0.5;

    /// <inheritdoc cref="ColumnSpacingSearchMin" />
    private const double ColumnSpacingSearchMax = 2.0;

    public static MusicDetectedKeyGrid? TryDetect(
        Mat frame,
        double expectedColumnSpacing = 167.4,
        double expectedRowSpacing = 134.5,
        double expectedRadius = 52d)
    {
        if (frame == null || frame.Empty() || frame.Width < 320 || frame.Height < 240)
        {
            return null;
        }

        var width = frame.Width;
        var height = frame.Height;

        // The expected value in the configuration is recorded in 1080P; the screenshots here may have been normalized to other sizes, first converted to pixels of the current screen.
        var spacingPrior = expectedColumnSpacing * width / MusicDetectedKeyGrid.ReferenceWidth;
        var rowSpacingPrior = expectedRowSpacing * height / MusicDetectedKeyGrid.ReferenceHeight;
        var radiusPrior = expectedRadius * height / MusicDetectedKeyGrid.ReferenceHeight;
        if (spacingPrior < 8 || rowSpacingPrior < 8)
        {
            return null;
        }

        using var bgr = ToBgr(frame);
        using var mask = BuildKeyMask(bgr);
        var maskBytes = ToBytes(mask);

        var rowCounts = ProjectRows(maskBytes, width, height);
        var bands = FindRowBands(rowCounts, (int)(width * RowBandWidthRatio));
        var rows = PickThreeEvenBands(bands, rowCounts);
        if (rows == null)
        {
            return null;
        }

        var rowCenters = rows.Select(band => BandCenterY(band, rowCounts)).ToArray();
        var rowGaps = new[] { rowCenters[1] - rowCenters[0], rowCenters[2] - rowCenters[1] };
        var rowSpacing = (rowGaps[0] + rowGaps[1]) / 2d;
        if (rowSpacing <= 0 || Math.Abs(rowGaps[0] - rowGaps[1]) > rowSpacing * 0.25)
        {
            return null;
        }

        // Three rows are used for column projection together: the three rows are aligned up and down, and the signal-to-noise ratio is higher when stacked.
        var columnProfile = ProjectColumns(maskBytes, width, rows);
        var comb = FitColumnComb(columnProfile, spacingPrior);
        if (comb == null)
        {
            return null;
        }

        var (originX, columnSpacing, centers) = comb.Value;
        if (columnSpacing < spacingPrior * 0.4 || columnSpacing > spacingPrior * 2.2)
        {
            return null;
        }

        var radius = MeasureRadius(columnProfile, centers, columnSpacing, radiusPrior);
        if (radius <= 0)
        {
            return null;
        }

        return new MusicDetectedKeyGrid(
            originX / width,
            rowCenters[0] / height,
            columnSpacing / width,
            rowSpacing / height,
            radius / height,
            width,
            height);
    }

    private static Mat ToBgr(Mat frame)
    {
        if (frame.Channels() == 3)
        {
            return frame.Clone();
        }

        var bgr = new Mat();
        Cv2.CvtColor(frame, bgr, frame.Channels() == 4 ? ColorConversionCodes.BGRA2BGR : ColorConversionCodes.GRAY2BGR);
        return bgr;
    }

    /// <summary>Key mask: bright enough + warm + not fancy </summary>
    private static Mat BuildKeyMask(Mat bgr)
    {
        var channels = Cv2.Split(bgr);
        using var b = channels[0];
        using var g = channels[1];
        using var r = channels[2];

        using var minMat = new Mat();
        using var maxMat = new Mat();
        Cv2.Min(b, g, minMat);
        Cv2.Min(minMat, r, minMat);
        Cv2.Max(b, g, maxMat);
        Cv2.Max(maxMat, r, maxMat);

        using var brightness = new Mat();
        Cv2.Threshold(minMat, brightness, 150, 255, ThresholdTypes.Binary);

        using var warmDiff = new Mat();
        Cv2.Subtract(r, b, warmDiff);
        using var warm = new Mat();
        Cv2.Threshold(warmDiff, warm, 6, 255, ThresholdTypes.Binary);

        using var saturationRange = new Mat();
        Cv2.Subtract(maxMat, minMat, saturationRange);
        using var calm = new Mat();
        Cv2.Threshold(saturationRange, calm, 90, 255, ThresholdTypes.BinaryInv);

        var mask = new Mat();
        Cv2.BitwiseAnd(brightness, warm, mask);
        Cv2.BitwiseAnd(mask, calm, mask);

        foreach (var channel in channels)
        {
            channel.Dispose();
        }

        return mask;
    }

    /// <summary>Convert the mask into a byte array of 0/255, and the subsequent projections are calculated directly on the CPU (faster than repeatedly entering OpenCV) </summary>
    private static byte[] ToBytes(Mat mask)
    {
        var bytes = new byte[mask.Rows * mask.Cols];
        if (mask.IsContinuous())
        {
            Marshal.Copy(mask.Data, bytes, 0, bytes.Length);
            return bytes;
        }

        for (var y = 0; y < mask.Rows; y++)
        {
            Marshal.Copy(mask.Data + (int)(y * mask.Step()), bytes, y * mask.Cols, mask.Cols);
        }

        return bytes;
    }

    /// <summary>How many key pixels are there in each row</summary>
    private static double[] ProjectRows(byte[] mask, int width, int height)
    {
        var counts = new double[height];
        for (var y = 0; y < height; y++)
        {
            var offset = y * width;
            var count = 0;
            for (var x = 0; x < width; x++)
            {
                if (mask[offset + x] > 0)
                {
                    count++;
                }
            }

            counts[y] = count;
        }

        return counts;
    }

    private readonly record struct RowBand(int Start, int End)
    {
        public int Height => End - Start + 1;
    }

    /// <summary> Combine the consecutive "keyed areas" in the row projection into a horizontal strip </summary>
    private static List<RowBand> FindRowBands(double[] rowCounts, int threshold)
    {
        threshold = Math.Max(6, threshold);
        var bands = new List<RowBand>();
        var start = -1;
        var gap = 0;

        for (var y = 0; y < rowCounts.Length; y++)
        {
            if (rowCounts[y] >= threshold)
            {
                if (start < 0)
                {
                    start = y;
                }

                gap = 0;
            }
            else if (start >= 0)
            {
                gap++;
                if (gap >= 6)
                {
                    var end = y - gap;
                    if (end - start + 1 >= 6)
                    {
                        bands.Add(new RowBand(start, end));
                    }

                    start = -1;
                    gap = 0;
                }
            }
        }

        if (start >= 0)
        {
            var end = rowCounts.Length - 1 - gap;
            if (end - start + 1 >= 6)
            {
                bands.Add(new RowBand(start, end));
            }
        }

        return bands;
    }

    /// <summary>
    /// Pick out "three equally spaced strips" from all the horizontal strips. Characters, piano bodies, and white objects in the scene may mix in unnecessary bands.
    /// Therefore, the score is based on area weighting + isometric degree, rather than taking the first three directly.
    /// </summary>
    private static RowBand[]? PickThreeEvenBands(List<RowBand> bands, double[] rowCounts)
    {
        if (bands.Count < ExpectedRowCount)
        {
            return null;
        }

        if (bands.Count == ExpectedRowCount)
        {
            return bands.ToArray();
        }

        var ordered = bands.OrderBy(x => x.Start).ToArray();
        var area = ordered.Select(band => rowCounts.Skip(band.Start).Take(band.Height).Sum()).ToArray();

        double bestScore = double.NegativeInfinity;
        RowBand[]? best = null;
        for (var i = 0; i < ordered.Length; i++)
        {
            for (var j = i + 1; j < ordered.Length; j++)
            {
                for (var k = j + 1; k < ordered.Length; k++)
                {
                    var c0 = (ordered[i].Start + ordered[i].End) / 2d;
                    var c1 = (ordered[j].Start + ordered[j].End) / 2d;
                    var c2 = (ordered[k].Start + ordered[k].End) / 2d;
                    var gapA = c1 - c0;
                    var gapB = c2 - c1;
                    if (gapA <= 0 || gapB <= 0)
                    {
                        continue;
                    }

                    var evenness = Math.Abs(gapA - gapB) / Math.Max(1d, (gapA + gapB) / 2d);
                    var score = area[i] + area[j] + area[k] - evenness * (area[i] + area[j] + area[k] + 1) * 2;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = [ordered[i], ordered[j], ordered[k]];
                    }
                }
            }
        }

        return best;
    }

    /// <summary>The center row of the horizontal band: take the center of gravity of the rows whose counts are close to the peak (more stable than taking the highest row) </summary>
    private static double BandCenterY(RowBand band, double[] rowCounts)
    {
        var max = 0d;
        for (var y = band.Start; y <= band.End; y++)
        {
            max = Math.Max(max, rowCounts[y]);
        }

        var limit = max * 0.6;
        var sum = 0d;
        var weight = 0d;
        for (var y = band.Start; y <= band.End; y++)
        {
            if (rowCounts[y] >= limit)
            {
                sum += rowCounts[y] * y;
                weight += rowCounts[y];
            }
        }

        return weight > 0 ? sum / weight : (band.Start + band.End) / 2d;
    }

    /// <summary>Add the key pixels of several rows of horizontal strips in columns </summary>
    private static double[] ProjectColumns(byte[] mask, int width, RowBand[] rows)
    {
        var profile = new double[width];
        foreach (var band in rows)
        {
            for (var y = band.Start; y <= band.End; y++)
            {
                var offset = y * width;
                for (var x = 0; x < width; x++)
                {
                    if (mask[offset + x] > 0)
                    {
                        profile[x]++;
                    }
                }
            }
        }

        return profile;
    }

    /// <summary>
    /// 7-tooth comb matching: Find a group (starting point, column distance) so that all 7 teeth fall on the column projection peak of the key.
    /// First perform a rough search (the column distance is stepped between 0.6 and 1.7 times the default value), and then take the local centroid of each tooth to perform least squares refinement.
    /// </summary>
    private static (double OriginX, double ColumnSpacing, double[] Centers)? FitColumnComb(double[] profile, double spacingPrior)
    {
        var width = profile.Length;
        var minSpacing = Math.Max(6d, spacingPrior * ColumnSpacingSearchMin);
        var maxSpacing = spacingPrior * ColumnSpacingSearchMax;
        if (width < minSpacing * ExpectedColumnCount)
        {
            return null;
        }

        var step = Math.Max(0.5, spacingPrior * 0.01);
        var bestScore = double.NegativeInfinity;
        var bestOrigin = 0d;
        var bestSpacing = 0d;

        for (var spacing = minSpacing; spacing <= maxSpacing; spacing += step)
        {
            var window = spacing * 0.12;
            var span = spacing * (ExpectedColumnCount - 1);
            for (var origin = 0d; origin + span < width; origin += 2d)
            {
                var score = 0d;
                for (var i = 0; i < ExpectedColumnCount; i++)
                {
                    score += WindowSum(profile, origin + i * spacing, window);
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestOrigin = origin;
                    bestSpacing = spacing;
                }
            }
        }

        if (bestScore <= 0)
        {
            return null;
        }

        // Refinement: Take the center of mass near each tooth (take two rounds, the first round will straighten the search window, and the second round will not be biased by the window boundary),
        // Then least squares fitting (starting point, column distance)
        var centers = new double[ExpectedColumnCount];
        for (var i = 0; i < ExpectedColumnCount; i++)
        {
            var seed = bestOrigin + i * bestSpacing;
            var center = LocalCentroid(profile, seed, bestSpacing * 0.45);
            if (center < 0)
            {
                return null;
            }

            center = LocalCentroid(profile, center, bestSpacing * 0.45);
            if (center < 0)
            {
                return null;
            }

            centers[i] = center;
        }

        var meanIndex = (ExpectedColumnCount - 1) / 2d;
        var meanCenter = centers.Average();
        var numerator = 0d;
        var denominator = 0d;
        for (var i = 0; i < ExpectedColumnCount; i++)
        {
            var di = i - meanIndex;
            numerator += di * (centers[i] - meanCenter);
            denominator += di * di;
        }

        var spacingFit = numerator / denominator;
        if (spacingFit <= 0)
        {
            return null;
        }

        var originFit = meanCenter - spacingFit * meanIndex;

        // If the fitting residual is too large, it means that the result is not a neat seven columns.
        for (var i = 0; i < ExpectedColumnCount; i++)
        {
            var predicted = originFit + i * spacingFit;
            if (Math.Abs(predicted - centers[i]) > spacingFit * 0.25)
            {
                return null;
            }
        }

        return (originFit, spacingFit, centers);
    }

    private static double WindowSum(double[] profile, double center, double halfWindow)
    {
        var from = Math.Max(0, (int)Math.Round(center - halfWindow));
        var to = Math.Min(profile.Length - 1, (int)Math.Round(center + halfWindow));
        var sum = 0d;
        for (var x = from; x <= to; x++)
        {
            sum += profile[x];
        }

        return sum;
    }

    /// <summary>Get the center of mass </summary> based on energy in the center neighborhood
    private static double LocalCentroid(double[] profile, double center, double halfWindow)
    {
        var from = Math.Max(0, (int)Math.Round(center - halfWindow));
        var to = Math.Min(profile.Length - 1, (int)Math.Round(center + halfWindow));
        var sum = 0d;
        var weight = 0d;
        for (var x = from; x <= to; x++)
        {
            sum += profile[x] * x;
            weight += profile[x];
        }

        return weight > 0 ? sum / weight : -1;
    }

    /// <summary>Use the projected width of each tooth on the left and right sides to measure the key radius </summary>
    private static double MeasureRadius(double[] profile, double[] centers, double columnSpacing, double radiusPrior)
    {
        var max = profile.Max();
        if (max <= 0)
        {
            return 0;
        }

        var limit = max * 0.15;
        var widths = new List<double>();
        foreach (var center in centers)
        {
            var from = Math.Max(0, (int)Math.Round(center - columnSpacing * 0.5));
            var to = Math.Min(profile.Length - 1, (int)Math.Round(center + columnSpacing * 0.5));
            var left = center;
            while (left > from && profile[(int)Math.Round(left)] >= limit)
            {
                left -= 1;
            }

            var right = center;
            while (right < to && profile[(int)Math.Round(right)] >= limit)
            {
                right += 1;
            }

            var width = right - left;
            if (width > 0)
            {
                widths.Add(width);
            }
        }

        if (widths.Count < ExpectedColumnCount / 2)
        {
            return 0;
        }

        widths.Sort();
        var radius = widths[widths.Count / 2] / 2d;
        if (radius <= 0 || radius > columnSpacing * 0.75)
        {
            return 0;
        }

        // If it is too different from the expected value, it means that the measured key is not the key.
        if (radiusPrior > 0 && (radius < radiusPrior * 0.45 || radius > radiusPrior * 2.2))
        {
            return 0;
        }

        return radius;
    }
}
