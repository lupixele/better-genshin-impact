using System;
using System.Globalization;
using System.Windows.Data;
using BetterGenshinImpact.Service.AccountRecords;

namespace BetterGenshinImpact.View.Controls;

/// <summary>Convert the original description of the event to the current display copy without modifying the event or historical evidence. </summary>
public sealed class AccountRecordsMessageConverter : IValueConverter
{
    /// <summary>Use the same copy conversion as inventory notifications and event details. </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is string message ? AccountRecordsErrorMessages.ForDisplay(message) : "";

    /// <summary>The display copy does not write back the original description. </summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
