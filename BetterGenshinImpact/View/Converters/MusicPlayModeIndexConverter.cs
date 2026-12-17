using System;
using System.Globalization;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Converters;

/// <summary>
/// The "Performance Mode" drop-down field uses: 0 = automatic performance, 1 = guided follow-up, and interchangeable with the Boolean value on the ViewModel.
/// </summary>
[ValueConversion(typeof(bool), typeof(int))]
public sealed class MusicPlayModeIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true ? 1 : 0;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is int index && index == 1;
    }
}
