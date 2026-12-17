using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Controls;

/// <summary> Display seconds and years incrementally according to the available width of the time cell; width units are WPF logical pixels. </summary>
public sealed class AccountRecordsTimeConverter : IMultiValueConverter
{
    /// <summary>Uniformly use the local time zone, and the default is accurate to minutes. After dragging, add seconds and years in sequence. </summary>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not DateTimeOffset time) return "Not recorded";
        var width = values[1] is double actualWidth ? actualWidth : 0;
        var format = width >= 184 ? "yyyy-MM-dd HH:mm:ss" : width >= 142 ? "MM-dd HH:mm:ss" : "MM-dd HH:mm";
        return time.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>Display conversion does not write back the inventory time. </summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => [Binding.DoNothing, Binding.DoNothing];
}
