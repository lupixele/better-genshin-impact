using System.Windows;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Explicitly select native scrolling by the control to prevent the main window's smooth scrolling from taking over its virtualized layout. </summary>
public static class NativeScrolling
{
    /// <summary>Inherits native scrolling preferences to the scrolling area within the control template, and does not change existing behavior by default. </summary>
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(NativeScrolling),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    /// <summary>Reads the native scrolling preference specified by the control or its parent. </summary>
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    /// <summary>Specifies that this control and its internal scroll area use native scrolling. </summary>
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
}
