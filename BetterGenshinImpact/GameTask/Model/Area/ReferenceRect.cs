using System;
using BetterGenshinImpact.Core.Recognition;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Model.Area;

/// <summary>
/// Convert the rectangle in the reference canvas (default 1920×1080) to the current screenshot coordinates: maintain the aspect ratio according to the smaller zoom ratio,
/// When the aspect ratio is inconsistent, the anchor point determines which side the reference canvas is attached to. Consistent with the rules of search.anchor / search.box in Recognition.json,
/// It can be used directly when manually specifying ROI, and is compatible with non-16:9 resolutions such as 16:10 and 21:9.
/// </summary>
public static class ReferenceRect
{
    /// <summary>The default reference canvas size is consistent with the annotation resolution of the identified resource. </summary>
    public static readonly Size DefaultReferenceSize = new(1920, 1080);

    /// <summary>Horizontal anchoring direction. </summary>
    private enum HorizontalAnchor
    {
        Left,
        Center,
        Right
    }

    /// <summary>Vertical anchor direction. </summary>
    private enum VerticalAnchor
    {
        Top,
        Center,
        Bottom
    }

    /// <summary>
    /// Convert the rectangle in the reference canvas to the current screenshot and crop it to the screenshot range.
    /// </summary>
    /// <param name="referenceRect">Reference the rectangle in the canvas coordinate system, such as the ROI measured at 1080P. </param>
    /// <param name="imageSize">Current screenshot size. </param>
    /// <param name="anchorMode">Anchor mode; Auto automatically selects according to the area where the center of the rectangle is located. </param>
    /// <param name="referenceSize">Reference canvas size; when null, it is 1920×1080. </param>
    /// <returns>The rectangle in the current screenshot; when completely outside the screenshot, the width and height are 0. </returns>
    public static Rect ToImage(Rect referenceRect, Size imageSize, SearchAnchorMode anchorMode = SearchAnchorMode.Auto,
        Size? referenceSize = null)
    {
        var reference = referenceSize ?? DefaultReferenceSize;
        if (!TryResolve(reference, imageSize, anchorMode, referenceRect, out var scale, out var offsetX, out var offsetY))
        {
            return default;
        }

        return Clamp(Transform(referenceRect, scale, offsetX, offsetY), imageSize);
    }

    /// <summary>
    /// Convert the rectangle in the 1080P reference canvas to the coordinates of this area. This area should represent the entire game screenshot (such as the result of CaptureToRectArea),
    /// Locally clipped regions have no global coordinate semantics and should not be used.
    /// </summary>
    /// <param name="region">Screenshot of the entire game. </param>
    /// Rectangle at <param name="referenceRect">1080P. </param>
    /// <param name="anchorMode">Anchor mode; Auto automatically selects according to the area where the center of the rectangle is located. </param>
    /// <returns>The rectangle in this area has been clipped to the area. </returns>
    public static Rect ReferenceRoi(this ImageRegion region, Rect referenceRect, SearchAnchorMode anchorMode = SearchAnchorMode.Auto)
        => ToImage(referenceRect, new Size(region.Width, region.Height), anchorMode);

    /// <summary>
    /// Calculate the zoom ratio and anchor offset of the reference canvas to the current screenshot.
    /// </summary>
    /// <param name="referenceSize">Reference canvas size. </param>
    /// <param name="imageSize">Current screenshot size. </param>
    /// <param name="anchorMode">Anchoring method. </param>
    /// <param name="anchorRect"> Reference rectangle used to determine anchor points in Auto mode. </param>
    /// <param name="scale">Scale ratio. </param>
    /// <param name="offsetX"> Horizontal offset. </param>
    /// <param name="offsetY">Vertical offset. </param>
    /// Return false when <returns>size is invalid (scaling ratio is not greater than 0). </returns>
    internal static bool TryResolve(Size referenceSize, Size imageSize, SearchAnchorMode anchorMode, Rect anchorRect,
        out double scale, out double offsetX, out double offsetY)
    {
        offsetX = 0;
        offsetY = 0;
        scale = referenceSize.Width <= 0 || referenceSize.Height <= 0
            ? 0
            : Math.Min(imageSize.Width / (double)referenceSize.Width, imageSize.Height / (double)referenceSize.Height);
        if (scale <= 0)
        {
            return false;
        }

        // Select a smaller scaling ratio and keep the aspect ratio of the reference canvas unchanged; the extra sides are offset based on the anchor points.
        var (horizontal, vertical) = ResolveAnchor(anchorMode, anchorRect, referenceSize);
        var scaledWidth = referenceSize.Width * scale;
        var scaledHeight = referenceSize.Height * scale;

        // When the aspect ratio of the input image and the reference image are inconsistent, the anchor point determines which side the reference canvas is attached to.
        offsetX = horizontal switch
        {
            HorizontalAnchor.Right => imageSize.Width - scaledWidth,
            HorizontalAnchor.Center => (imageSize.Width - scaledWidth) / 2d,
            _ => 0d
        };
        offsetY = vertical switch
        {
            VerticalAnchor.Bottom => imageSize.Height - scaledHeight,
            VerticalAnchor.Center => (imageSize.Height - scaledHeight) / 2d,
            _ => 0d
        };
        return true;
    }

    /// <summary>
    /// Transform the rectangle in the reference canvas to the current screenshot coordinate system.
    /// Convert the left and right, top and bottom boundaries respectively before calculating the width and height to avoid one pixel deviation caused by independent rounding of position and size.
    /// </summary>
    internal static Rect Transform(Rect referenceRect, double scale, double offsetX, double offsetY)
    {
        var left = (int)Math.Round(offsetX + referenceRect.Left * scale);
        var top = (int)Math.Round(offsetY + referenceRect.Top * scale);
        var right = (int)Math.Round(offsetX + referenceRect.Right * scale);
        var bottom = (int)Math.Round(offsetY + referenceRect.Bottom * scale);

        return new Rect(
            left,
            top,
            Math.Max(1, right - left),
            Math.Max(1, bottom - top));
    }

    /// <summary>Crop the rectangle to the screenshot range. </summary>
    /// <param name="rect">Rectangle. </param>
    /// <param name="imageSize">Screenshot size. </param>
    /// <returns>The cropped rectangle; when there is no intersection, the width and height are 0. </returns>
    private static Rect Clamp(Rect rect, Size imageSize)
    {
        var left = Math.Clamp(rect.Left, 0, imageSize.Width);
        var top = Math.Clamp(rect.Top, 0, imageSize.Height);
        var right = Math.Clamp(rect.Right, 0, imageSize.Width);
        var bottom = Math.Clamp(rect.Bottom, 0, imageSize.Height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>Split the anchoring method into horizontal and vertical directions. </summary>
    private static (HorizontalAnchor horizontal, VerticalAnchor vertical) ResolveAnchor(
        SearchAnchorMode anchorMode, Rect anchorRect, Size referenceSize)
    {
        return anchorMode switch
        {
            SearchAnchorMode.TopLeft => (HorizontalAnchor.Left, VerticalAnchor.Top),
            SearchAnchorMode.TopRight => (HorizontalAnchor.Right, VerticalAnchor.Top),
            SearchAnchorMode.BottomLeft => (HorizontalAnchor.Left, VerticalAnchor.Bottom),
            SearchAnchorMode.BottomRight => (HorizontalAnchor.Right, VerticalAnchor.Bottom),
            SearchAnchorMode.Center => (HorizontalAnchor.Center, VerticalAnchor.Center),
            _ => ResolveAutoAnchor(anchorRect, referenceSize)
        };
    }

    /// <summary>
    /// Auto mode simulates the responsive layout of the game UI: select horizontal and vertical anchoring according to the area where the center of the reference frame is located,
    /// The edge elements follow the corresponding edges, and the middle elements follow the center of the canvas. The 0.4/0.6 divide is used to preserve the central response region.
    /// </summary>
    private static (HorizontalAnchor horizontal, VerticalAnchor vertical) ResolveAutoAnchor(Rect anchorRect, Size referenceSize)
    {
        var centerX = anchorRect.X + anchorRect.Width / 2d;
        var centerY = anchorRect.Y + anchorRect.Height / 2d;

        var horizontal = centerX switch
        {
            var x when x < referenceSize.Width * 0.4 => HorizontalAnchor.Left,
            var x when x > referenceSize.Width * 0.6 => HorizontalAnchor.Right,
            _ => HorizontalAnchor.Center
        };

        var vertical = centerY switch
        {
            var y when y < referenceSize.Height * 0.4 => VerticalAnchor.Top,
            var y when y > referenceSize.Height * 0.6 => VerticalAnchor.Bottom,
            _ => VerticalAnchor.Center
        };

        return (horizontal, vertical);
    }
}
