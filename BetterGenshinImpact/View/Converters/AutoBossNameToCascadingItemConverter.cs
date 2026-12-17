using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;
using BetterGenshinImpact.Helpers;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.View.Converters;

/// <summary>
/// Converts the AutoBoss configuration saved boss name to and from cascading dropdown selections.
/// </summary>
public class AutoBossNameToCascadingItemConverter : IValueConverter
{
    /// <summary>
    /// Convert Boss names in configuration to children of cascading dropdowns.
    /// </summary>
    /// <param name="value">Boss name string. </param>
    /// <param name="targetType">Bind target type. </param>
    /// <param name="parameter">Binding parameter, currently unused. </param>
    /// <param name="culture">Regional information. </param>
    /// <returns>The matching cascading dropdown item; returns null if not found. </returns>
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string name && !string.IsNullOrEmpty(name))
        {
            foreach (var country in AutoBossCascadingItems.Items)
            {
                var found = country.Children?.FirstOrDefault(boss => boss.Tag as string == name);
                if (found != null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Convert the Boss sub-item selected by the cascading drop-down back to the Boss name saved by the configuration.
    /// </summary>
    /// <param name="value">Cascading drop-down selected items. </param>
    /// <param name="targetType">Bind target type. </param>
    /// <param name="parameter">Binding parameter, currently unused. </param>
    /// <param name="culture">Regional information. </param>
    /// <returns>Boss name; returns <see cref="Binding.DoNothing"/> when the selected item is invalid. </returns>
    public object? ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is ICascadingItem { Tag: string name } && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return Binding.DoNothing;
    }
}
