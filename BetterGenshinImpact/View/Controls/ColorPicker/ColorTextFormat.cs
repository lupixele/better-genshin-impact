namespace BetterGenshinImpact.View.Controls.ColorPicker;

/// <summary>
/// The string format used by the color picker when reading and writing color values.
/// </summary>
public enum ColorTextFormat
{
    /// <summary>
    /// WPF format: #AARRGGBB, compatible with #RRGGBB and color names when reading
    /// </summary>
    Argb,

    /// <summary>
    /// Transparency at the end: #RRGGBBAA, read compatible with #RRGGBB. Configuration items such as crosshairs and skill CDs use this format.
    /// </summary>
    Rgba,
}
