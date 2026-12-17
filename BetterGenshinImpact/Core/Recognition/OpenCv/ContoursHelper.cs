using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace BetterGenshinImpact.Core.Recognition.OpenCv;

/// <summary>
/// Morphological operation parameter class
/// </summary>
public class MorphologyParam
{
    /// <summary>
    /// Core size
    /// </summary>
    public Size KernelSize { get; set; }

    /// <summary>
    /// Operation method
    /// </summary>
    public MorphTypes MorphType { get; set; }

    /// <summary>
    /// Number of operations
    /// </summary>
    public int Iterations { get; set; }

    /// <summary>
    /// Morphological operation parameter constructor
    /// </summary>
    /// <param name="kernelSize">Arithmetic core size</param>
    /// <param name="morphType">Operation method</param>
    /// <param name="iterations">Number of operations</param>
    public MorphologyParam(Size kernelSize, MorphTypes morphType, int iterations)
    {
        KernelSize = kernelSize;
        MorphType = morphType;
        Iterations = iterations;
    }
}

public class ContoursHelper
{
    /// <summary>
    /// Find a rectangle of the specified color
    /// </summary>
    /// <param name="srcMat">Image</param>
    /// <param name="low">RGB color low bit</param>
    /// <param name="high">RGB color high bit</param>
    /// <param name="minWidth">Minimum width of rectangle</param>
    /// <param name="minHeight">Minimum height of rectangle</param>
    /// <param name="morphologyParam">Morphological operation parameters (optional) </param>
    /// <returns></returns>
    public static List<Rect> FindSpecifyColorRects(Mat srcMat, Scalar low, Scalar high, int minWidth = -1, int minHeight = -1, MorphologyParam? morphologyParam = null)
    {
        try
        {
            using var src = srcMat.Clone();
            Cv2.CvtColor(src, src, ColorConversionCodes.BGR2RGB);
            Cv2.InRange(src, low, high, src);
            
            if (morphologyParam != null)
            {
                using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, morphologyParam.KernelSize);
                Cv2.MorphologyEx(src, src, morphologyParam.MorphType, kernel, iterations: morphologyParam.Iterations);
            }

            Cv2.FindContours(src, out var contours, out _, RetrievalModes.External,
                ContourApproximationModes.ApproxSimple);
            if (contours.Length > 0)
            {
                var boxes = contours.Select(Cv2.BoundingRect).Where(r =>
                {
                    if (minWidth > 0 && r.Width < minWidth)
                    {
                        return false;
                    }
                    if (minHeight > 0 && r.Height < minHeight)
                    {
                        return false;
                    }
                    return true;
                });
                return boxes.ToList();
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        return [];
    }

    public static List<Rect> FindSpecifyColorRects(Mat srcMat, Scalar color, int minWidth = -1, int minHeight = -1)
    {
        return FindSpecifyColorRects(srcMat, color, color, minWidth, minHeight);
    }
    
    public static List<Rect> FindSpecifyColorRects(Mat srcMat, Scalar color, int minWidth, int minHeight, MorphologyParam morphologyParam)
    {
        return FindSpecifyColorRects(srcMat, color, color, minWidth, minHeight, morphologyParam);
    }
}