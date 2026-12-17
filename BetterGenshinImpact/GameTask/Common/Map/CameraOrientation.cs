using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using System;
using System.Diagnostics;
using System.Drawing;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Map.Camera;
using BetterGenshinImpact.GameTask.Common.Map.MiniMap;
using Point = OpenCvSharp.Point;

namespace BetterGenshinImpact.GameTask.Common.Map;

public class CameraOrientation
{
    private static readonly MiniMapPreprocessor _coV2 = new();
    
    /// <summary>
    /// Calculate the angle of the current minimap camera
    /// </summary>
    /// <param name="mat">Full game screenshots in color</param>
    /// <returns>angle</returns>
    public static float Compute(Mat mat)
    {
        using var mimiMap = new Mat(mat, MapAssets.Get(mat.Width, mat.Height).MimiMapRect);
        return ComputeMiniMap(mimiMap);
    }

    /// <summary>
    /// Calculate the angle of the current minimap camera
    /// </summary>
    /// <param name="mat">Mini map color picture</param>
    /// <returns>angle</returns>
    public static float ComputeMiniMap(Mat mat)
    {
       var (angle, confidence)  = _coV2.PredictRotationWithConfidence(mat);
       if (confidence < 0.2)
       {
           Debug.WriteLine($"Confidence is too low, {confidence}<0.2, unreliable perspective {angle}");
           Cv2.CvtColor(mat, mat, ColorConversionCodes.BGR2GRAY);
           return CameraOrientationFromGia.ComputeMiniMap(mat);
       }
       return angle;
    }

    public static void DrawDirection(ImageRegion region, double angle, string name = "camera", Pen? pen = null)
    {
        // Drawing
        var scale = region.GetAssetScale();
        const int r = 100;
        var center = new Point(168 * scale, 125 * scale); // Map center point. Subsequent adjustments are recommended.
        var x1 = center.X + r * Math.Cos(angle * Math.PI / 180);
        var y1 = center.Y + r * Math.Sin(angle * Math.PI / 180);

        // var line = new LineDrawable(center, new Point(x1, y1))
        // {
        //     Pen = new Pen(Color.Yellow, 1)
        // };
        // VisionContext.Instance().DrawContent.PutLine("camera", line);

        pen ??= new Pen(Color.Yellow, 1);

        region.DrawLine(center.X, center.Y, (int)x1, (int)y1, name, pen);
    }
}
