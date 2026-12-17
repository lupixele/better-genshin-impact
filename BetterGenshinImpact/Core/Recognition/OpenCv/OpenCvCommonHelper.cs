using System;
using System.Collections.Generic;
using OpenCvSharp;
using System.Diagnostics;
using System.Linq;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

public class OpenCvCommonHelper
{
    /// <summary>
    ///     Count the number of pixels of a certain color in a grayscale image
    /// </summary>
    /// <param name="mat"></param>
    /// <param name="color"></param>
    /// <returns></returns>
    public static int CountGrayMatColor(Mat mat, byte color)
    {
        Debug.Assert(mat.Depth() == MatType.CV_8U);
        return SplitChannal(mat, m => CountGrayMatColorC1(m, color)).Sum();
    }

    private static IEnumerable<T> SplitChannal<T>(Mat mat, Func<Mat, T> func)
    {
        if (mat.Empty()) return [];
        if (mat.Channels() == 1)
        {
            return [func.Invoke(mat)];
        }

        Mat[]? channels = null;
        try
        {
            channels = mat.Split();
            return channels.AsParallel().Select(func);
        }
        finally
        {
            // Release all detached channel memory
            if (channels is not null)
                foreach (var ch in channels)
                    ch.Dispose();
        }
    }

    /// <summary>
    /// Single channel only, statistics equal to color
    /// </summary>
    /// <param name="mat">Matrix</param>
    /// <param name="color"> value </param>
    /// <returns></returns>
    public static int CountGrayMatColorC1(Mat mat, byte color)
    {
        Debug.Assert(mat.Depth() == MatType.CV_8U);
        Debug.Assert(mat.Channels() == 1);
        using var dst = new Mat();
        Cv2.Compare(mat, color, dst, CmpType.EQ);
        return Cv2.CountNonZero(dst);
    }

    /// <summary>
    /// Single channel only, statistical color ranges between lowColor and highColor
    /// </summary>
    /// <param name="mat">Matrix</param>
    /// <param name="lowColor">Low</param>
    /// <param name="highColor">High</param>
    /// <returns></returns>
    public static int CountGrayMatColorC1(Mat mat, byte lowColor, byte highColor)
    {
        using var mask = new Mat();
        // Use InRange to directly generate binary masks
        Cv2.InRange(mat, new Scalar(lowColor), new Scalar(highColor), mask);
        return Cv2.CountNonZero(mask);
    }

    public static int CountGrayMatColor(Mat mat, byte lowColor, byte highColor)
    {
        return SplitChannal(mat, m => CountGrayMatColorC1(m, lowColor, highColor)).Sum();
    }

    public static Mat Threshold(Mat src, Scalar low, Scalar high)
    {
        using var mask = new Mat();
        using var rgbMat = new Mat();

        Cv2.CvtColor(src, rgbMat, ColorConversionCodes.BGR2RGB);
        Cv2.InRange(rgbMat, low, high, mask);
        // Cv2.Threshold(mask, mask, 0, 255, ThresholdTypes.Binary); //Binarization //Not required
        return mask.Clone();
    }

    public static Mat InRangeHsv(Mat src, Scalar low, Scalar high)
    {
        using var rgbMat = src.CvtColor(ColorConversionCodes.BGR2HSV);
        return rgbMat.InRange(low, high);
    }

    public static Mat InRangeHsvFull(Mat src, Scalar low, Scalar high)
    {
        using var rgbMat = src.CvtColor(ColorConversionCodes.BGR2HSV_FULL);
        return rgbMat.InRange(low, high);
    }

    public static Scalar CommonHSV2OpenCVHSVFull(Scalar commonHSV)
    {
        return new Scalar(commonHSV.Val0 / 255 * 180, commonHSV.Val1 * 255, commonHSV.Val2 * 255);
    }

    public static Mat Threshold(Mat src, Scalar s)
    {
        return Threshold(src, s, s);
    }

    /// <summary>
    ///     Just the opposite of the binary color
    /// </summary>
    /// <param name="src"></param>
    /// <param name="s"></param>
    /// <returns></returns>
    public static Mat CreateMask(Mat src, Scalar s)
    {
        var mask = new Mat();
        Cv2.InRange(src, s, s, mask);
        return ~ mask;
    }
    
    /// <summary>
    /// Check whether multiple points are within the specified color range
    /// </summary>
    /// <param name="image">Input image</param>
    /// <param name="points">Point set to be detected</param>
    /// <param name="lower">Color lower limit</param>
    /// <param name="upper">Color upper limit</param>
    /// <returns> Returns true if all points are within the range, otherwise false </returns>
    public static bool CheckPointsInRange(Mat image, Point[] points, Scalar lower, Scalar upper)
    {
        if (image.Empty()) return false;
        if (points.Length == 0) return true;
        
        var channels = image.Channels();
        var isContinuous = image.IsContinuous();
        var step = image.Step();
        var width = image.Width;
        var height = image.Height;
        unsafe
        {
            var dataPtr = (byte*)image.Data;
            foreach (var (x, y) in points)
            {
                if (x < 0 || x >= width || y < 0 || y >= height)
                {
                    Debug.WriteLine($"Coordinates ({x}, {y}) exceed the image range ({width}, {height})");
                    continue;
                }
                var index = isContinuous ? (y * width + x) * channels : y * step + x * channels;
                for (var ch = 0; ch < channels; ch++)
                {
                    byte pixelValue = dataPtr[index + ch];
                    if (pixelValue < lower[ch] || pixelValue > upper[ch])
                    {
                        return false;
                    }
                }
            }
        }
        return true;
    }
}
