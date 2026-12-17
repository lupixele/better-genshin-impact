using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// The type of drawing group determines the display rules of the group on the mask window
/// </summary>
public enum MaskWindowDrawingKind
{
    /// <summary>
    /// Recognition results (debugging visualization): controlled by the "Show recognition results on mask" switch and unified style
    /// </summary>
    Recognition,

    /// <summary>
    /// Functional tips (skill CD, leyline OCR area, etc.): Display the mask when it is visible, and use the graphics’ own style
    /// </summary>
    Feature,
}

/// <summary>
/// Draw groups. A group of graphics is replaced as a whole by Name, and Kind determines the display rules.
/// </summary>
public readonly record struct MaskWindowDrawingGroup(string Name, MaskWindowDrawingKind Kind = MaskWindowDrawingKind.Recognition)
{
    public static implicit operator MaskWindowDrawingGroup(string name) => new(name);
}

/// <summary>
/// Mask the graphics on the window. Coordinates are unified using the physical pixels of the game capture area (same as screenshot Mat)
/// </summary>
public abstract record MaskWindowDrawingShape;

public sealed record MaskWindowDrawingRect(Rect Bounds, MaskWindowDrawingStroke? Stroke = null) : MaskWindowDrawingShape;

public sealed record MaskWindowDrawingLine(Point From, Point To, MaskWindowDrawingStroke? Stroke = null) : MaskWindowDrawingShape;

public sealed record MaskWindowDrawingText(string Text, Point Origin, MaskWindowDrawingTextStyle? Style = null) : MaskWindowDrawingShape;

/// <summary>
/// Titled text panel (e.g. synopsis): semi-transparent base with rounded corners + thin stroke + optional title + body text automatically wrapped to width.
/// The panel sticks to the upper left corner of the display area and shrinks according to the content. When the text exceeds the height of the area, it is truncated with an ellipsis; when the area exceeds the mask, it will be translated back to the visible range.
/// </summary>
/// <param name="Bounds">Display area (maximum range of panel), unit is capture pixel </param>
/// <param name="Body">Body plain text</param>
/// <param name="Style">Panel Style</param>
/// <param name="Title">Title, no title row is drawn when empty </param>
/// <param name="Highlights">The sections in the text that need to be bolded in accent color</param>
public sealed record MaskWindowDrawingTextPanel(
    Rect Bounds,
    string Body,
    MaskWindowDrawingTextPanelStyle Style,
    string? Title = null,
    IReadOnlyList<MaskWindowDrawingTextRange>? Highlights = null) : MaskWindowDrawingShape;

/// <summary>
/// Numerical logo (like skill CD): fixed size round character block + centered bold number + optional bottom progress bar.
/// Font size, rounded corners, strokes, progress bar thickness, etc. are calculated in proportion to the height of the logo. The size of the logo is fixed and will not jump left or right when the value changes.
/// </summary>
/// <param name="Bounds">Logo range in captured pixels </param>
/// <param name="Text">Display text</param>
/// <param name="Style">Logo Style</param>
/// <param name="Progress">Bottom progress bar, no progress bar is drawn when empty, the number is vertically centered in the color block</param>
public sealed record MaskWindowDrawingBadge(
    Rect Bounds,
    string Text,
    MaskWindowDrawingBadgeStyle Style,
    MaskWindowDrawingProgress? Progress = null) : MaskWindowDrawingShape;

/// <summary>
/// Numeric logo style
/// </summary>
/// <param name="Foreground">Text Color</param>
/// <param name="Background">Color block color (including transparency)</param>
/// <param name="Border">Stroke color</param>
public sealed record MaskWindowDrawingBadgeStyle(
    Color Foreground,
    Color Background,
    Color Border);

/// <summary>
/// Logo bottom progress bar
/// </summary>
/// <param name="Value">Progress, 0~1, when out of range, it will be processed according to the boundary </param>
/// <param name="Fill">Color of completed part</param>
/// <param name="Track">Bottom slot color</param>
public readonly record struct MaskWindowDrawingProgress(double Value, Color Fill, Color Track);

/// <summary>
/// Text panel style. Padding, rounded corners, line spacing, etc. are calculated in proportion to the font size.
/// </summary>
/// <param name="Foreground">Text color</param>
/// <param name="Background">Board color (including transparency)</param>
/// <param name="Accent">Accent colors: titles, text emphasis, strokes and dividers</param>
/// <param name="FontSize">Text size, unit is DIP (same as other text on the mask, converted by the caller according to the mask font scaling rules) </param>
public sealed record MaskWindowDrawingTextPanelStyle(
    Color Foreground,
    Color Background,
    Color Accent,
    double FontSize);

/// <summary>
/// Text range
/// </summary>
/// <param name="Start">Start index</param>
/// <param name="Length">Length</param>
public readonly record struct MaskWindowDrawingTextRange(int Start, int Length);

/// <summary>
/// Line style. Thickness to DIP
/// </summary>
public readonly record struct MaskWindowDrawingStroke(Color Color, double Thickness = 2)
{
    /// <summary>
    /// Compatible with existing System.Drawing.Pen in business code (such as Pens.Lime, object-identifying DrawOnWindowPen)
    /// </summary>
    public static MaskWindowDrawingStroke? FromPen(System.Drawing.Pen? pen)
    {
        if (pen == null)
        {
            return null;
        }

        var c = pen.Color;
        return new MaskWindowDrawingStroke(Color.FromArgb(c.A, c.R, c.G, c.B), pen.Width);
    }
}

/// <summary>
/// Text style. Fields that are null use the recognition result style in MaskWindowConfig
/// </summary>
/// <param name="Foreground">Text Color</param>
/// <param name="FontSize">Font size, unit is capture pixel </param>
/// When <param name="Background"> is not empty, draw a rounded background under the text </param>
/// <param name="Numeric"> Whether to use digital fonts (Fgi) </param>
public sealed record MaskWindowDrawingTextStyle(
    Color? Foreground = null,
    double? FontSize = null,
    Color? Background = null,
    bool Numeric = false);

/// <summary>
/// Draw a group in a snapshot
/// </summary>
public sealed record MaskWindowDrawingEntry(MaskWindowDrawingGroup Group, IReadOnlyList<MaskWindowDrawingShape> Shapes);

/// <summary>
/// An immutable snapshot of the drawn content, read directly by the UI thread
/// </summary>
public sealed record MaskWindowDrawingSnapshot(long Version, IReadOnlyList<MaskWindowDrawingEntry> Entries)
{
    public static MaskWindowDrawingSnapshot Empty { get; } = new(0, Array.Empty<MaskWindowDrawingEntry>());

    public bool IsEmpty => Entries.Count == 0;
}
