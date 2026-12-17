using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Microsoft.Xaml.Behaviors;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Constrain the numerical range of NumberBox: backfill <see cref="EmptyValue"/> when it is empty, and return to <see cref="MinimumValue"/> when it is below the lower limit.
/// Synchronize Value, display text and binding source when correcting. WPF-UI's NumberBox has three behaviors that need to be completed here:
/// First, when entering out-of-bounds content such as 0 or negative numbers, the framework directly rejects the input, neither updating the value nor refreshing the display, and the input box will stay in illegal text;
/// Second, the correction where the value has not changed will not refresh the displayed text, and just writing Value will give the illusion that "the value has been backfilled, and the input box still displays 0 or blank";
/// Third, its defocus verification will not write the correction results back to the binding source. After clearing, the source must be updated explicitly, otherwise the configuration value will stay at the old value.
/// </summary>
public sealed class NumberBoxValueConstraintBehavior : Behavior<NumberBox>
{
    public static readonly DependencyProperty EmptyValueProperty =
        DependencyProperty.Register(
            nameof(EmptyValue),
            typeof(double),
            typeof(NumberBoxValueConstraintBehavior),
            new PropertyMetadata(0d));

    public static readonly DependencyProperty MinimumValueProperty =
        DependencyProperty.Register(
            nameof(MinimumValue),
            typeof(double),
            typeof(NumberBoxValueConstraintBehavior),
            new PropertyMetadata(double.NegativeInfinity));

    private bool _coercing;

    /// <summary>
    /// The value to backfill when the input is empty.
    /// </summary>
    public double EmptyValue
    {
        get => (double)GetValue(EmptyValueProperty);
        set => SetValue(EmptyValueProperty, value);
    }

    /// <summary>
    /// Minimum allowed value; values ​​below which will be reset.
    /// </summary>
    public double MinimumValue
    {
        get => (double)GetValue(MinimumValueProperty);
        set => SetValue(MinimumValueProperty, value);
    }

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.ValueChanged += OnValueChanged;
        AssociatedObject.LostFocus += OnLostFocus;
    }

    protected override void OnDetaching()
    {
        AssociatedObject.ValueChanged -= OnValueChanged;
        AssociatedObject.LostFocus -= OnLostFocus;
        base.OnDetaching();
    }

    private void OnValueChanged(object sender, NumberBoxValueChangedEventArgs e)
    {
        Coerce(e.NewValue);
    }

    private void OnLostFocus(object sender, RoutedEventArgs e)
    {
        // When entering illegal content such as 0 or negative numbers, NumberBox will reject the input and not refresh the display.
        // ValueChanged will not be triggered; a correction will be made when out of focus to prevent the input box from staying on illegal text.
        Coerce(ParseText());
    }

    private double? ParseText()
    {
        return double.TryParse(
            AssociatedObject.Text?.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : null;
    }

    private void Coerce(double? value)
    {
        if (_coercing)
        {
            return;
        }

        var isEmpty = value is null;
        if (!isEmpty && value >= MinimumValue)
        {
            return;
        }

        double target = isEmpty ? EmptyValue : MinimumValue;

        _coercing = true;
        try
        {
            // The displayed text is always corrected to avoid leaving 0, negative numbers or blanks in the input box when the value does not change.
            if (value != target)
            {
                AssociatedObject.SetCurrentValue(NumberBox.ValueProperty, target);
            }

            AssociatedObject.Text = target.ToString(CultureInfo.InvariantCulture);
            AssociatedObject.GetBindingExpression(NumberBox.ValueProperty)?.UpdateSource();
        }
        finally
        {
            _coercing = false;
        }
    }
}
