using System.Windows;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Forward page data context in a separate visual tree such as ContextMenu.
/// </summary>
public sealed class BindingProxy : Freezable
{
    /// <summary>
    /// The forwarded data context depends on the attribute.
    /// </summary>
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(object), typeof(BindingProxy));

    /// <summary>
    /// The data context being forwarded.
    /// </summary>
    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>
    /// Create a separate proxy instance for each usage location in the resource dictionary.
    /// </summary>
    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
