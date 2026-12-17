using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service.I18n;

namespace BetterGenshinImpact.View.Controls.ColorPicker;

/// <summary>
/// Color picker: The button displays the current color. Click to pop up the saturation/lightness panel, hue bar, transparency bar, hexadecimal input and commonly used colors.
/// The color value format is determined by ColorFormat: the default is a WPF color string, which is compatible with #RRGGBB, #AARRGGBB and color names when reading, and is unified as #AARRGGBB when writing back;
/// Read and write #RRGGBBAA when set to Rgba (compatible with #RRGGBB)
/// </summary>
public partial class ColorPickerBox : UserControl
{
    /// <summary>
    /// Color value, default two-way binding
    /// </summary>
    public static readonly DependencyProperty ColorTextProperty =
        DependencyProperty.Register(
            nameof(ColorText),
            typeof(string),
            typeof(ColorPickerBox),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnColorTextChanged));

    /// <summary>
    /// String format of color value, default #AARRGGBB
    /// </summary>
    public static readonly DependencyProperty ColorFormatProperty =
        DependencyProperty.Register(
            nameof(ColorFormat),
            typeof(ColorTextFormat),
            typeof(ColorPickerBox),
            new PropertyMetadata(ColorTextFormat.Argb, OnColorFormatChanged));

    /// <summary>
    /// Commonly used colors, including several translucent background colors; the default values ​​are written as #AARRGGBB and have nothing to do with ColorFormat
    /// </summary>
    private static readonly IReadOnlyList<ColorPreset> Presets =
    [
        new("transparent", "#00000000"),
        new("White", "#FFFFFFFF"),
        new("ice blue white", "#FFE6F0FF"),
        new("light gray", "#FFD3D3D3"),
        new("black", "#FF000000"),
        new("translucent black", "#80000000"),
        new("Dark blue gray base plate", "#D9161B26"),
        new("light gold", "#FFE0C38C"),
        new("red", "#FFFF4D4F"),
        new("orange color", "#FFFFA940"),
        new("yellow", "#FFFFE066"),
        new("green", "#FF73D13D"),
        new("blue", "#FF36CFC9"),
        new("blue", "#FF4096FF"),
        new("Purple", "#FF9254DE"),
        new("pink", "#FFFF85C0"),
    ];

    // The HSV and transparency components of the current color, and the hue are saved separately to avoid losing the hue when the saturation or lightness is 0
    private double _hue;
    private double _saturation;
    private double _value = 1;
    private double _alpha = 1;

    /// <summary>
    /// ColorText is being written back from within the control, and is no longer parsed in reverse at this time.
    /// </summary>
    private bool _isWritingColorText;

    public ColorPickerBox()
    {
        InitializeComponent();
        PresetList.ItemsSource = Presets;
        UpdateHexToolTip();
        UpdateVisuals();
    }

    /// <summary>
    /// Color value, see ColorFormat for format
    /// </summary>
    public string ColorText
    {
        get => (string)GetValue(ColorTextProperty);
        set => SetValue(ColorTextProperty, value);
    }

    /// <summary>
    /// String format for color values
    /// </summary>
    public ColorTextFormat ColorFormat
    {
        get => (ColorTextFormat)GetValue(ColorFormatProperty);
        set => SetValue(ColorFormatProperty, value);
    }

    /// <summary>
    /// Synchronize HSV components with interface when setting color values ​​externally
    /// </summary>
    private static void OnColorTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorPickerBox)d;
        if (picker._isWritingColorText)
        {
            return;
        }

        if (picker.TryParseColorText(e.NewValue as string, out var color))
        {
            picker.LoadColor(color);
        }

        picker.UpdateVisuals();
    }

    /// <summary>
    /// When the format changes, re-parse the current color value according to the new format.
    /// </summary>
    private static void OnColorFormatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorPickerBox)d;
        if (picker.TryParseColorText(picker.ColorText, out var color))
        {
            picker.LoadColor(color);
        }

        picker.UpdateHexToolTip();
        picker.UpdateVisuals();
    }

    /// <summary>
    /// Parse color strings by ColorFormat
    /// </summary>
    private bool TryParseColorText(string? text, out Color color)
    {
        if (ColorFormat == ColorTextFormat.Rgba)
        {
            var parsed = OverlayStyleHelper.ParseRgbaHexColor(text);
            color = parsed ?? default;
            return parsed.HasValue;
        }

        return OverlayStyleHelper.TryParseColor(text, out color);
    }

    /// <summary>
    /// Output color string by ColorFormat
    /// </summary>
    private string FormatColor(Color color) => ColorFormat == ColorTextFormat.Rgba
        ? $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}"
        : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>
    /// The input box prompt is consistent with the current format
    /// </summary>
    private void UpdateHexToolTip()
    {
        HexTextBox.ToolTip = I18nService.Instance.Translate(ColorFormat == ColorTextFormat.Rgba
            ? "Format is #RRGGBBAA or #RRGGBB, AA is opacity"
            : "Format is #AARRGGBB or #RRGGBB, AA is opacity");
    }

    /// <summary>
    /// Calculate HSV component from color
    /// </summary>
    private void LoadColor(Color color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        if (delta > 0)
        {
            double hue;
            if (max == r)
            {
                hue = (g - b) / delta % 6;
            }
            else if (max == g)
            {
                hue = (b - r) / delta + 2;
            }
            else
            {
                hue = (r - g) / delta + 4;
            }

            _hue = (hue * 60 + 360) % 360;
        }

        _saturation = max <= 0 ? 0 : delta / max;
        _value = max;
        _alpha = color.A / 255d;
    }

    /// <summary>
    /// Calculate color from HSV components
    /// </summary>
    private static Color FromHsv(double hue, double saturation, double value, double alpha)
    {
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        var (r, g, b) = (hue % 360) switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };

        return Color.FromArgb(ToByte(alpha), ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }

    private static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    private Color CurrentColor => FromHsv(_hue, _saturation, _value, _alpha);

    /// <summary>
    /// Write back the color value and refresh the interface after user operation
    /// </summary>
    private void CommitColor()
    {
        _isWritingColorText = true;
        try
        {
            ColorText = FormatColor(CurrentColor);
        }
        finally
        {
            _isWritingColorText = false;
        }

        UpdateVisuals();
    }

    /// <summary>
    /// Refresh color blocks, gradient layers, thumb positions, and text
    /// </summary>
    private void UpdateVisuals()
    {
        var color = CurrentColor;
        var opaque = Color.FromRgb(color.R, color.G, color.B);
        var swatch = CreateBrush(color);

        TriggerSwatch.Background = swatch;
        PreviewSwatch.Background = swatch;
        TriggerText.Text = string.IsNullOrWhiteSpace(ColorText) ? FormatColor(color) : ColorText;
        SvHueLayer.Background = CreateBrush(FromHsv(_hue, 1, 1, 1));

        var alphaGradient = new LinearGradientBrush(Color.FromArgb(0, opaque.R, opaque.G, opaque.B), opaque, 0);
        alphaGradient.Freeze();
        AlphaGradientLayer.Background = alphaGradient;

        if (!HexTextBox.IsKeyboardFocusWithin)
        {
            HexTextBox.Text = FormatColor(color);
        }

        AlphaPercentText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0}%", _alpha * 100);
        UpdateThumbs();
    }

    /// <summary>
    /// Position thumb by current component
    /// </summary>
    private void UpdateThumbs()
    {
        Canvas.SetLeft(SvThumb, _saturation * SvArea.ActualWidth - SvThumb.Width / 2);
        Canvas.SetTop(SvThumb, (1 - _value) * SvArea.ActualHeight - SvThumb.Height / 2);
        Canvas.SetLeft(HueThumb, _hue / 360 * HueArea.ActualWidth - HueThumb.Width / 2);
        Canvas.SetLeft(AlphaThumb, _alpha * AlphaArea.ActualWidth - AlphaThumb.Width / 2);
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    #region 交互

    private void ColorPopup_OnOpened(object? sender, EventArgs e)
    {
        UpdateVisuals();
    }

    private void PickArea_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateThumbs();
    }

    private void PickArea_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement area)
        {
            return;
        }

        area.CaptureMouse();
        PickAt(area, e.GetPosition(area));
        e.Handled = true;
    }

    private void PickArea_OnMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { IsMouseCaptured: true } area)
        {
            PickAt(area, e.GetPosition(area));
        }
    }

    private void PickArea_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement area)
        {
            area.ReleaseMouseCapture();
        }
    }

    /// <summary>
    /// Update the corresponding component according to the position of the mouse in the color picking area
    /// </summary>
    private void PickAt(FrameworkElement area, Point position)
    {
        if (area.ActualWidth <= 0 || area.ActualHeight <= 0)
        {
            return;
        }

        var x = Math.Clamp(position.X / area.ActualWidth, 0, 1);
        var y = Math.Clamp(position.Y / area.ActualHeight, 0, 1);
        if (ReferenceEquals(area, SvArea))
        {
            _saturation = x;
            _value = 1 - y;
        }
        else if (ReferenceEquals(area, HueArea))
        {
            _hue = x * 360 % 360;
        }
        else if (ReferenceEquals(area, AlphaArea))
        {
            _alpha = x;
        }

        CommitColor();
    }

    private void HexTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyHexText();
            e.Handled = true;
        }
    }

    private void HexTextBox_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        ApplyHexText();
    }

    /// <summary>
    /// Apply the entered color value and revert to the current color if invalid
    /// </summary>
    private void ApplyHexText()
    {
        if (TryParseColorText(HexTextBox.Text, out var color))
        {
            LoadColor(color);
            CommitColor();
        }

        HexTextBox.Text = FormatColor(CurrentColor);
    }

    private void Preset_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ColorPreset preset }
            && OverlayStyleHelper.TryParseColor(preset.Value, out var color))
        {
            LoadColor(color);
            CommitColor();
        }
    }

    #endregion

    /// <summary>
    /// Commonly used color items
    /// </summary>
    public sealed class ColorPreset
    {
        public ColorPreset(string name, string value)
        {
            DisplayName = I18nService.Instance.Translate(name);
            Value = value;
            Brush = CreateBrush(OverlayStyleHelper.ParseColorOrDefault(value, Colors.Transparent));
        }

        /// <summary>
        /// Display name (prompt text)
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// color value
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// color block brush
        /// </summary>
        public Brush Brush { get; }
    }
}
