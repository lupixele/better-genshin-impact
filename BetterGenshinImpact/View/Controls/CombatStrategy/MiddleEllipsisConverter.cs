using System;
using System.Globalization;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Controls.CombatStrategy;

/// <summary>The long name is omitted from the middle, and the directory prefix and the end of the policy name are retained. </summary>
public sealed class MiddleEllipsisConverter : IValueConverter
{
    /// <summary>Omits display text according to the given character limit, and the full value is still in the hover prompt. </summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value as string ?? "";
        var limit = int.TryParse(parameter as string, out var length) ? Math.Max(5, length) : 32;
        if (text.Length <= limit) return text;
        var head = (limit - 1) / 2;
        return text[..head] + "…" + text[^(limit - head - 1)..];
    }

    /// <summary>The display converter does not participate in bidirectional writeback. </summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
