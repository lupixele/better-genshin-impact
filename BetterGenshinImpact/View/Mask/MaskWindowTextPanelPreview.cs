using System;
using System.Windows;
using System.Windows.Media;
using BetterGenshinImpact.Core.Mask;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Text panel preview: Shows the appearance of the panel with sample text in mask editing mode, using the same drawing implementation as the runtime drawing layer.
/// The range of the element itself is the display area. The panel is attached to the upper left corner and shrunk according to the content.
/// </summary>
public sealed class MaskWindowTextPanelPreview : FrameworkElement
{
    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string), null);

    public static readonly DependencyProperty MarkupTextProperty = Register(nameof(MarkupText), typeof(string), string.Empty);

    public static readonly DependencyProperty PanelForegroundProperty = Register(nameof(PanelForeground), typeof(Color), Colors.White);

    public static readonly DependencyProperty PanelBackgroundProperty = Register(nameof(PanelBackground), typeof(Color), Color.FromArgb(0xD9, 0, 0, 0));

    public static readonly DependencyProperty PanelAccentProperty = Register(nameof(PanelAccent), typeof(Color), Colors.Gold);

    public static readonly DependencyProperty PanelFontSizeProperty = Register(nameof(PanelFontSize), typeof(double), 26d);

    public MaskWindowTextPanelPreview()
    {
        IsHitTestVisible = false;
    }

    /// <summary>
    /// title
    /// </summary>
    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>
    /// Text, supports &lt;b&gt; emphasis mark
    /// </summary>
    public string MarkupText
    {
        get => (string)GetValue(MarkupTextProperty);
        set => SetValue(MarkupTextProperty, value);
    }

    /// <summary>
    /// Text color
    /// </summary>
    public Color PanelForeground
    {
        get => (Color)GetValue(PanelForegroundProperty);
        set => SetValue(PanelForegroundProperty, value);
    }

    /// <summary>
    /// Base plate color
    /// </summary>
    public Color PanelBackground
    {
        get => (Color)GetValue(PanelBackgroundProperty);
        set => SetValue(PanelBackgroundProperty, value);
    }

    /// <summary>
    /// accent color
    /// </summary>
    public Color PanelAccent
    {
        get => (Color)GetValue(PanelAccentProperty);
        set => SetValue(PanelAccentProperty, value);
    }

    /// <summary>
    /// Text number, unit is DIP
    /// </summary>
    public double PanelFontSize
    {
        get => (double)GetValue(PanelFontSizeProperty);
        set => SetValue(PanelFontSizeProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var (text, highlights) = MaskWindowTextMarkup.Parse(MarkupText);
        var style = new MaskWindowDrawingTextPanelStyle(PanelForeground, PanelBackground, PanelAccent, PanelFontSize);
        var panel = new MaskWindowDrawingTextPanel(Rect.Empty, text, style, Title, highlights);

        // Consistent with the drawing layer: font size and thin lines are converted to units of this layer according to DIP
        var metrics = MaskWindowLayerMetrics.From(this);
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        MaskWindowTextPanelRenderer.Draw(dc, panel, new Rect(RenderSize), PanelFontSize * metrics.DipToUnit,
            metrics.DipToUnit, pixelsPerDip, null);
    }

    private static DependencyProperty Register(string name, Type type, object? defaultValue)
    {
        return DependencyProperty.Register(name, type, typeof(MaskWindowTextPanelPreview),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
