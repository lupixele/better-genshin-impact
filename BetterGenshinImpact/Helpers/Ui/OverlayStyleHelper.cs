using System;
using System.Globalization;
using System.Windows.Media;

namespace BetterGenshinImpact.Helpers.Ui;

public static class OverlayStyleHelper
{
    public static Color ParseColorOrDefault(string? value, Color fallback)
    {
        return TryParseColor(value, out var color) ? color : fallback;
    }

    /// <summary>
    /// Parse WPF color string: #RRGGBB, #AARRGGBB or color name (such as LightGray)
    /// </summary>
    public static bool TryParseColor(string? value, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (TryParseHexColor(text, out color))
        {
            return true;
        }

        try
        {
            if (ColorConverter.ConvertFromString(text) is Color converted)
            {
                color = converted;
                return true;
            }
        }
        catch
        {
            // Invalid color name, handled as parsing failure
        }

        return false;
    }

    /// <summary>
    /// Parses #RRGGBB or #RRGGBBAA (note that Alpha is at the end, unlike WPF's #AARRGGBB).
    /// Configuration items such as crosshairs and skill CDs use this format. Returns null if parsing fails
    /// </summary>
    public static Color? ParseRgbaHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var hex = value.Trim().TrimStart('#');
        if ((hex.Length != 6 && hex.Length != 8)
            || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return null;
        }

        var r = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var a = hex.Length == 8 ? byte.Parse(hex[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : byte.MaxValue;
        return Color.FromArgb(a, r, g, b);
    }

    public static SolidColorBrush CreateBrush(string? value, Color fallback)
    {
        var brush = new SolidColorBrush(ParseColorOrDefault(value, fallback));
        brush.Freeze();
        return brush;
    }

    private static bool TryParseHexColor(string text, out Color color)
    {
        color = default;
        var hex = text.StartsWith("#", StringComparison.Ordinal) ? text[1..] : text;

        if (hex.Length != 6 && hex.Length != 8)
        {
            return false;
        }

        if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        var start = 0;
        var a = byte.MaxValue;
        if (hex.Length == 8)
        {
            a = byte.Parse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            start = 2;
        }

        var r = byte.Parse(hex[start..(start + 2)], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(hex[(start + 2)..(start + 4)], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(hex[(start + 4)..(start + 6)], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        color = Color.FromArgb(a, r, g, b);
        return true;
    }
}
