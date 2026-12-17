using System;
using System.Globalization;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Controls;

/// <summary>Converts the zero-based display numbers of the list to line numbers with periods. </summary>
public sealed class AccountRecordsRowNumberConverter : IValueConverter
{
    /// The <summary> line number is only used as a placeholder when the icon is missing, and is not used as an item identifier. </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int index && index >= 0 ? (index + 1L).ToString(CultureInfo.InvariantCulture) + "." : "";

    /// <summary>Do not write back the line number. </summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
