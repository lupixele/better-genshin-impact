using BetterGenshinImpact.GameTask.Model.Area.Converter;
using BetterGenshinImpact.Core.Mask;
using OpenCvSharp;
using System;
using System.Drawing;
using Size = OpenCvSharp.Size;

namespace BetterGenshinImpact.GameTask.Model.Area;

/// <summary>
/// Game capture area class
/// Mainly used to convert to coordinates of the mask window
/// </summary>
public class GameCaptureRegion(Mat mat, int initX, int initY, Region? owner = null, INodeConverter? converter = null, IMaskWindowDrawingBoard? drawingBoard = null) : ImageRegion(mat, initX, initY, owner, converter, drawingBoard)
{
    /// <summary>
    /// If the initial screenshot of the game window is larger than 1080P, it will be uniformly converted to 1080P.
    /// </summary>
    /// <returns></returns>
    public ImageRegion DeriveTo1080P()
    {
        if (Width <= 1920 && Height <= 1080)
        {
            return this;
        }

        // Take the smaller value of the width and height relative to the scaling ratio of the 1920x1080 reference canvas to maintain the original aspect ratio without distortion;
        // At non-16:9 resolutions the larger side will extend beyond the reference canvas dimensions instead of being squashed to match the reference width.
        var scale = Math.Min(Width / 1920d, Height / 1080d);

        var newMat = new Mat();
        Cv2.Resize(SrcMat, newMat, new Size(Width / scale, Height / scale));
        Dispose();
        return new ImageRegion(newMat, 0, 0, this, new ScaleConverter(scale));
    }
}
