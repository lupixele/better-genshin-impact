using System;
using System.Windows;
using System.Windows.Media;
using BetterGenshinImpact.Core.Mask;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Drawing implementation of numerical logos (like skill CD). The mask drawing layer and the preview in edit mode are shared to ensure that both have the same appearance.
/// All dimensions are in current units of the calling element
/// </summary>
internal static class MaskWindowBadgeRenderer
{
    /// <summary>
    /// The ratio of the size of each part to the height of the logo (based on the 74×36 logo under 1080P: rounded corners 7, stroke 1.2, drop shadow 2, progress bar 5, font size 25)
    /// </summary>
    private const double RadiusRatio = 7d / 36;
    private const double BorderRatio = 1.2 / 36;
    private const double ShadowOffsetRatio = 2d / 36;
    private const double ProgressHeightRatio = 5d / 36;
    private const double FontSizeRatio = 25d / 36;

    /// <summary>
    /// The distance the number moves upward when there is a progress bar (relative to the height of the logo), so that the number is centered in the area above the progress bar
    /// </summary>
    private const double TextLiftRatio = 2d / 36;

    /// <summary>
    /// Digital bolding: Use strokes of the same color to simulate bold fonts, and the ratio of line width to font size (numeric fonts only have regular font weight)
    /// </summary>
    private const double EmboldenRatio = 0.036;

    /// <summary>
    /// The color projected below the color block gives the logo a clear outline even on a bright screen
    /// </summary>
    private static readonly Color ShadowColor = Color.FromArgb(0x59, 0, 0, 0);

    /// <summary>
    /// Draw the logo: Drop Shadow → Circle character block and stroke → Bottom progress bar (cut with rounded corners) → Bold numbers
    /// </summary>
    /// <param name="dc">Draw context</param>
    /// <param name="badge">Logo content and style (the Bounds are converted by the caller and passed in separately) </param>
    /// <param name="bounds">Logo scope, unit at this level </param>
    /// <param name="hairline">The minimum width of thin lines (stroke, projection offset), generally 1 DIP</param>
    /// <param name="pixelsPerDip">DPI ratio used for text rendering</param>
    public static void Draw(DrawingContext dc, MaskWindowDrawingBadge badge, Rect bounds, double hairline, double pixelsPerDip)
    {
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var style = badge.Style;
        var height = bounds.Height;
        var radius = height * RadiusRatio;

        // 1. Projection: Same-shaped color block shifted downwards
        var shadowOffset = Math.Max(hairline, height * ShadowOffsetRatio);
        var shadowRect = new Rect(bounds.X, bounds.Y + shadowOffset, bounds.Width, bounds.Height);
        dc.DrawRoundedRectangle(CreateBrush(ShadowColor), null, shadowRect, radius, radius);

        // 2. Color blocks and strokes
        var borderPen = new Pen(CreateBrush(style.Border), Math.Max(hairline, height * BorderRatio));
        borderPen.Freeze();
        dc.DrawRoundedRectangle(CreateBrush(style.Background), borderPen, bounds, radius, radius);

        // 3. Bottom progress bar: stick the bottom edge of the color block, cut according to the rounded corners of the color block, draw the bottom groove first and then the completed part
        if (badge.Progress is { } progress)
        {
            var barHeight = Math.Max(hairline, height * ProgressHeightRatio);
            var track = new Rect(bounds.Left, bounds.Bottom - barHeight, bounds.Width, barHeight);
            var value = double.IsFinite(progress.Value) ? Math.Clamp(progress.Value, 0, 1) : 0;

            dc.PushClip(new RectangleGeometry(bounds, radius, radius));
            dc.DrawRectangle(CreateBrush(progress.Track), null, track);
            if (value > 0)
            {
                dc.DrawRectangle(CreateBrush(progress.Fill), null, new Rect(track.Left, track.Top, track.Width * value, track.Height));
            }

            dc.Pop();
        }

        // 4. Numbers: horizontally centered; vertically centered according to capital height to avoid up and down offset caused by font line height; slightly moved upward when there is a progress bar
        if (string.IsNullOrEmpty(badge.Text))
        {
            return;
        }

        var typeface = MaskWindowTypefaces.Numeric.Value;
        var fontSize = Math.Max(1, height * FontSizeRatio);
        var foreground = CreateBrush(style.Foreground);
        var text = new FormattedText(
            badge.Text,
            MaskWindowTypefaces.TextCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            foreground,
            pixelsPerDip);

        var centerY = bounds.Top + height / 2 - (badge.Progress != null ? height * TextLiftRatio : 0);
        var capsHeight = typeface.CapsHeight > 0 ? typeface.CapsHeight * fontSize : fontSize * 0.7;
        var origin = new Point(
            bounds.Left + (bounds.Width - text.WidthIncludingTrailingWhitespace) / 2,
            centerY - text.Baseline + capsHeight / 2);

        // Bold strokes of the same color make the numbers more eye-catching on the game screen.
        var emboldenPen = new Pen(foreground, fontSize * EmboldenRatio) { LineJoin = PenLineJoin.Round };
        emboldenPen.Freeze();
        dc.DrawGeometry(foreground, emboldenPen, text.BuildGeometry(origin));
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
