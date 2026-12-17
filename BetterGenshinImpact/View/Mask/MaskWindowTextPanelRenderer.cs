using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using BetterGenshinImpact.Core.Mask;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// The drawing implementation of text panels (such as plot introduction). The mask drawing layer and the preview in edit mode are shared to ensure that both have the same appearance.
/// All dimensions are in current units of the calling element
/// </summary>
internal static class MaskWindowTextPanelRenderer
{
    /// <summary>
    /// The ratio of the size of each part to the main text size
    /// </summary>
    private const double PaddingXRatio = 0.9;
    private const double PaddingYRatio = 0.7;
    private const double RadiusRatio = 0.4;
    private const double BorderRatio = 0.06;
    private const double TitleSizeRatio = 0.8;
    private const double TitleGapRatio = 0.4;
    private const double LineHeightRatio = 1.6;
    private const double ShadowOffsetRatio = 0.06;
    private const double DiamondRatio = 0.38;
    private const double DiamondGapRatio = 0.4;
    private const double SeparatorRatio = 0.04;

    /// <summary>
    /// Minimum distance the panel maintains from the edge of the visible range
    /// </summary>
    private const double VisibleAreaMargin = 8;

    /// <summary>
    /// Text shadow color to keep text outlines clear on bright game screens or transparent substrates
    /// </summary>
    private static readonly Color TextShadowColor = Color.FromArgb(0xB0, 0, 0, 0);

    /// <summary>
    /// Draw the text panel: baseboard and stroke → title line (diamond decoration, title, fade divider) → body text. The text is drawn first with shadow and then with the main body.
    /// </summary>
    /// <param name="dc">Draw context</param>
    /// <param name="panel">Panel content and style (Bounds and FontSize are converted by the caller and passed in separately) </param>
    /// <param name="bounds">Display area: The panel sticks to the upper left corner and shrinks according to the content, not exceeding the area </param>
    /// <param name="fontSize">Text number</param>
    /// <param name="hairline">The minimum line width of thin lines (strokes, separation lines), generally 1 DIP</param>
    /// <param name="pixelsPerDip">DPI ratio used for text rendering</param>
    /// <param name="visibleArea">Visible range, when the panel exceeds it, it will be moved back and the size will be limited; if it is empty, it will not be processed </param>
    public static void Draw(DrawingContext dc, MaskWindowDrawingTextPanel panel, Rect bounds, double fontSize,
        double hairline, double pixelsPerDip, Rect? visibleArea)
    {
        if (string.IsNullOrEmpty(panel.Body) || bounds.IsEmpty)
        {
            return;
        }

        // 1. Convert the size of each part according to the text size
        var style = panel.Style;
        fontSize = Math.Max(1, fontSize);
        var paddingX = fontSize * PaddingXRatio;
        var paddingY = fontSize * PaddingYRatio;
        var radius = fontSize * RadiusRatio;
        var titleGap = fontSize * TitleGapRatio;
        var lineHeight = fontSize * LineHeightRatio;
        var shadowOffset = Math.Max(hairline, fontSize * ShadowOffsetRatio);
        var borderThickness = Math.Max(hairline, fontSize * BorderRatio);

        // Available area = intersection of display area and visible range (only used to limit size, position is translated in step 4)
        var maxWidth = bounds.Width;
        var maxHeight = bounds.Height;
        if (visibleArea is { IsEmpty: false } area)
        {
            maxWidth = Math.Min(maxWidth, area.Width - VisibleAreaMargin * 2);
            maxHeight = Math.Min(maxHeight, area.Height - VisibleAreaMargin * 2);
        }

        // 2. Title row: title text + top and bottom spacing + separation line
        FormattedText? title = null;
        FormattedText? titleShadow = null;
        var diamondSize = fontSize * DiamondRatio;
        var titleIndent = 0d;
        var headerHeight = 0d;
        if (!string.IsNullOrWhiteSpace(panel.Title))
        {
            var titleFontSize = fontSize * TitleSizeRatio;
            title = CreateTitle(panel.Title, style.Accent, titleFontSize, pixelsPerDip);
            titleShadow = CreateTitle(panel.Title, TextShadowColor, titleFontSize, pixelsPerDip);
            titleIndent = diamondSize + fontSize * DiamondGapRatio;
            headerHeight = title.Height + titleGap * 2;
        }

        // 3. Text: The width and height are limited by the available area, and the excess parts are truncated with ellipses.
        var maxTextWidth = Math.Max(fontSize, maxWidth - paddingX * 2);
        var maxTextHeight = Math.Max(lineHeight, maxHeight - paddingY * 2 - headerHeight);
        var body = CreateBody(panel, style.Foreground, style.Accent, fontSize, lineHeight, maxTextWidth, maxTextHeight, pixelsPerDip);
        var bodyShadow = CreateBody(panel, TextShadowColor, TextShadowColor, fontSize, lineHeight, maxTextWidth, maxTextHeight, pixelsPerDip);

        // 4. Calculate the outer frame of the panel and translate it back when it exceeds the visible range.
        var contentWidth = Math.Max(body.Width, title == null ? 0 : titleIndent + title.Width);
        var width = contentWidth + paddingX * 2;
        var height = paddingY * 2 + headerHeight + body.Height;
        var x = bounds.X;
        var y = bounds.Y;
        if (visibleArea is { IsEmpty: false } visible)
        {
            x = Math.Max(visible.Left, Math.Min(x, visible.Right - VisibleAreaMargin - width));
            y = Math.Max(visible.Top, Math.Min(y, visible.Bottom - VisibleAreaMargin - height));
        }

        // 5. Base plate and stroke (the stroke should be reduced by half the line width to avoid being cut by the rounded corners)
        var panelRect = new Rect(x, y, width, height);
        dc.DrawRoundedRectangle(CreateBrush(style.Background), null, panelRect, radius, radius);
        var borderRect = panelRect;
        borderRect.Inflate(-borderThickness / 2, -borderThickness / 2);
        var borderPen = new Pen(CreateBrush(WithOpacity(style.Accent, 0.45)), borderThickness);
        borderPen.Freeze();
        dc.DrawRoundedRectangle(null, borderPen, borderRect, radius, radius);

        // 6. Title line
        var contentLeft = x + paddingX;
        var bodyTop = y + paddingY;
        if (title != null && titleShadow != null)
        {
            var titleTop = y + paddingY;
            DrawDiamond(dc, new Point(contentLeft + diamondSize / 2, titleTop + title.Height / 2), diamondSize, style.Accent);
            dc.DrawText(titleShadow, new Point(contentLeft + titleIndent + shadowOffset, titleTop + shadowOffset));
            dc.DrawText(title, new Point(contentLeft + titleIndent, titleTop));

            // Dividers fade from left to right
            var separatorY = titleTop + title.Height + titleGap;
            var separatorBrush = new LinearGradientBrush(WithOpacity(style.Accent, 0.6), WithOpacity(style.Accent, 0), 0);
            separatorBrush.Freeze();
            var separatorPen = new Pen(separatorBrush, Math.Max(hairline, fontSize * SeparatorRatio));
            separatorPen.Freeze();
            dc.DrawLine(separatorPen, new Point(contentLeft, separatorY), new Point(contentLeft + contentWidth, separatorY));

            bodyTop = separatorY + titleGap;
        }

        // 7. Text
        dc.DrawText(bodyShadow, new Point(contentLeft + shadowOffset, bodyTop + shadowOffset));
        dc.DrawText(body, new Point(contentLeft, bodyTop));
    }

    /// <summary>
    /// Create panel title text (bold)
    /// </summary>
    private static FormattedText CreateTitle(string title, Color color, double fontSize, double pixelsPerDip)
    {
        return new FormattedText(
            title,
            MaskWindowTypefaces.TextCulture,
            FlowDirection.LeftToRight,
            MaskWindowTypefaces.BoldText.Value,
            fontSize,
            CreateBrush(color),
            pixelsPerDip);
    }

    /// <summary>
    /// Create panel body text: automatically wrap lines according to width, set line spacing, and use accent colors and boldness in emphasized areas.
    /// The shadow and text must be created using the same method to ensure that the folding position after bolding is consistent.
    /// </summary>
    private static FormattedText CreateBody(MaskWindowDrawingTextPanel panel, Color foreground, Color highlight,
        double fontSize, double lineHeight, double maxTextWidth, double maxTextHeight, double pixelsPerDip)
    {
        var text = new FormattedText(
            panel.Body,
            MaskWindowTypefaces.TextCulture,
            FlowDirection.LeftToRight,
            MaskWindowTypefaces.Text.Value,
            fontSize,
            CreateBrush(foreground),
            pixelsPerDip)
        {
            MaxTextWidth = maxTextWidth,
            MaxTextHeight = maxTextHeight,
            LineHeight = lineHeight,
            Trimming = TextTrimming.CharacterEllipsis,
        };

        if (panel.Highlights == null)
        {
            return text;
        }

        var highlightBrush = CreateBrush(highlight);
        foreach (var range in panel.Highlights)
        {
            var start = Math.Clamp(range.Start, 0, panel.Body.Length);
            var length = Math.Min(range.Length, panel.Body.Length - start);
            if (length <= 0)
            {
                continue;
            }

            text.SetForegroundBrush(highlightBrush, start, length);
            text.SetFontWeight(FontWeights.Bold, start, length);
        }

        return text;
    }

    /// <summary>
    /// Draw a diamond-shaped decoration with center as the center
    /// </summary>
    private static void DrawDiamond(DrawingContext dc, Point center, double size, Color color)
    {
        var half = size / 2;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(center.X, center.Y - half), true, true);
            context.LineTo(new Point(center.X + half, center.Y), false, false);
            context.LineTo(new Point(center.X, center.Y + half), false, false);
            context.LineTo(new Point(center.X - half, center.Y), false, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(CreateBrush(color), null, geometry);
    }

    /// <summary>
    /// Create a frozen solid color brush. Panels are only redrawn when content or style changes, no caching required
    /// </summary>
    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Scale the transparency of a color proportionally
    /// </summary>
    private static Color WithOpacity(Color color, double opacity)
    {
        return Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);
    }
}
