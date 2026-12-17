namespace BetterGenshinImpact.Core.Mask;

public static class MaskWindowDrawingConversions
{
    /// <summary>
    /// Captures an OpenCV rectangle in pixel coordinates and converts it to a mask window drawing rectangle.
    /// It can only be used for rectangles whose coordinates are already in the entire game capture area; please use Region.ToMaskWindowDrawingRect for coordinates within a sub-area.
    /// </summary>
    public static MaskWindowDrawingRect ToMaskWindowDrawingRect(this OpenCvSharp.Rect rect, System.Drawing.Pen? pen = null)
    {
        return new MaskWindowDrawingRect(
            new System.Windows.Rect(rect.X, rect.Y, rect.Width, rect.Height),
            MaskWindowDrawingStroke.FromPen(pen));
    }
}
