using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace BetterGenshinImpact.View.Converters;

/// <summary>
/// Assemble multiple binding values ​​of MultiBinding into an object[], which is used for CommandParameter that needs to pass multiple values ​​at the same time.
/// The binding value (<see cref="DependencyProperty.UnsetValue"/>) that is not ready yet is converted to null, and the command end only needs to judge by type.
/// </summary>
public sealed class MultiValueArrayConverter : IMultiValueConverter
{
    /// <summary>
    /// Copy the bound value array. WPF will reuse the passed array, and returning it directly will be overwritten during subsequent evaluation, so a copy must be returned.
    /// </summary>
    /// <param name="values">The current value of each child binding. </param>
    /// <param name="targetType">Target attribute type. </param>
    /// <param name="parameter">Not used. </param>
    /// <param name="culture">Not used. </param>
    /// <returns>A new array in the same order as the child bindings. </returns>
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
        => values.Select(value => value == DependencyProperty.UnsetValue ? null : value).ToArray();

    /// <summary>
    /// Only used for one-way assembly parameters, reverse conversion is not supported.
    /// </summary>
    /// <param name="value">Target value. </param>
    /// <param name="targetTypes">The source type of each subbinding. </param>
    /// <param name="parameter">Not used. </param>
    /// <param name="culture">Not used. </param>
    /// <returns>Does not return. </returns>
    /// <exception cref="NotSupportedException"> is always thrown. </exception>
    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
