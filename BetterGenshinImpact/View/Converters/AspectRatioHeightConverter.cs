using System;
using System.Globalization;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Converters;

/// <summary>
/// Calculates the height given the width and aspect ratio, used to keep the content area at a fixed proportion in a responsive layout.
/// </summary>
[ValueConversion(typeof(double), typeof(double))]
public sealed class AspectRatioHeightConverter : IValueConverter
{
    /// <summary>
    /// Converts width to height; the parameter is the aspect ratio, which defaults to 16:9.
    /// </summary>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double width || !double.IsFinite(width) || width <= 0)
        {
            return 0d;
        }

        var aspectRatio = 16d / 9d;
        if (parameter is string parameterText
            && double.TryParse(parameterText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRatio)
            && double.IsFinite(parsedRatio)
            && parsedRatio > 0)
        {
            aspectRatio = parsedRatio;
        }

        return width / aspectRatio;
    }

    /// <summary>
    /// The layout scale is only used for one-way display and does not support reverse scaling.
    /// </summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
