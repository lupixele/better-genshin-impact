using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>Convert directory depth to left indent of range lines, domain nodes do not rely on WPF. </summary>
public sealed class ScopeIndentConverter : IValueConverter
{
    /// <summary>Indent each layer by 18 device-independent pixels. </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => new Thickness(value is int depth ? Math.Max(0, depth) * 18 : 0, 0, 0, 0);

    /// <summary>Display conversion does not write back the source value. </summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
