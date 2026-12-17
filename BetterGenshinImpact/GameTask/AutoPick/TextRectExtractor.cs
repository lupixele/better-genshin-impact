using System;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoPick;

using OpenCvSharp;

public static class TextRectExtractor
{
    /// <summary>
    /// Extract the text range from the image (assuming the text starts from the leftmost edge and continues to the right)
    /// The resulting rectangle is fixed at x=0, y=0, h=height of the original image, and only the width of the continuous text is calculated.
    /// </summary>
    /// <param name="textMat">Text picture</param>
    /// <param name="min">Binarization threshold</param>
    /// <param name="max">Binarization threshold</param>
    /// <returns></returns>
    public static Rect GetTextBoundingRect(Mat textMat, double min = 160, double max = 255)
    {
        // Convert to grayscale
        Mat gray;
        if (textMat.Channels() == 3)
        {
            gray = new Mat();
            Cv2.CvtColor(textMat, gray, ColorConversionCodes.BGR2GRAY);
        }
        else
        {
            gray = textMat.Clone();
        }

        // Binarize using threshold 160
        using var bin = new Mat();
        Cv2.Threshold(gray, bin, min, max, ThresholdTypes.Binary);

        // Morphological operation: first erode and then expand, remove noise and keep text intact
        Mat kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.Erode(bin, bin, kernel, iterations: 1);
        Cv2.Dilate(bin, bin, kernel, iterations: 2);
        kernel.Dispose();
        gray.Dispose();
        return ProjectionRect(textMat, bin);
    }

    public static Rect GetNumberBoundingRect(Mat textMat, double min = 180, double max = 255)
    {
        // Convert to grayscale
        Mat gray;
        if (textMat.Channels() == 3)
        {
            gray = new Mat();
            Cv2.CvtColor(textMat, gray, ColorConversionCodes.BGR2GRAY);
        }
        else
        {
            gray = textMat.Clone();
        }

        // Binarize using threshold 160
        using var bin = new Mat();
        Cv2.Threshold(gray, bin, min, max, ThresholdTypes.Binary);

        // Morphological operations: direct dilation
        Cv2.Dilate(bin, bin, new Mat(), iterations: 2);
        gray.Dispose();
        var rect = ProjectionRect(textMat, bin);
        // Add dot width after number
        if (rect != new Rect())
        {
            var newWidth = rect.Width + 10;
            rect.Width = newWidth > textMat.Width ? textMat.Width : newWidth;
        }

        return rect;
    }

    /// <summary>
    /// Projection, obtains the bounding rectangle of continuous text
    /// </summary>
    /// <param name="textMat"></param>
    /// <param name="bin"></param>
    /// <param name="maxGap">Maximum number of consecutive empty columns allowed</param>
    /// <returns></returns>
    public static Rect ProjectionRect(Mat textMat, Mat bin, int maxGap = 30)
    {
        // Projection: do ReduceSum on the rows and get the column sum of 1 x width
        using var projection = new Mat();
        Cv2.Reduce(bin, projection, 0, ReduceTypes.Sum, MatType.CV_32S);
        int width = projection.Cols;
        projection.GetArray(out int[] colSums);

        int gapCount = 0;
        int lastNonEmpty = -1;

        for (int x = 0; x < width; x++)
        {
            bool hasInk = colSums[x] > 0;
            if (hasInk)
            {
                lastNonEmpty = x;
                gapCount = 0;
            }
            else
            {
                gapCount++;
                if (gapCount > maxGap)
                {
                    break;
                }
            }
        }

        if (lastNonEmpty == -1)
        {
            // No text detected
            return new Rect();
        }

        Rect boundingRect = new Rect(0, 0, lastNonEmpty, textMat.Height);
        return boundingRect;
    }
}