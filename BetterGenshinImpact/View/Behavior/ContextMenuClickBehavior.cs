using Microsoft.Xaml.Behaviors;
using System.Windows;
using System.Windows.Input;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Only allow complete right-clicks to trigger the menu to avoid accidentally popping up the menu by right-clicking up when clearing analog input.
/// Don't intercept keyboard-triggered context menus.
/// </summary>
public sealed class ContextMenuClickBehavior : Behavior<FrameworkElement>
{
    private bool _isRightButtonPressed;

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.AddHandler(UIElement.PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(OnRightButtonDown), true);
        AssociatedObject.AddHandler(UIElement.PreviewMouseRightButtonUpEvent,
            new MouseButtonEventHandler(OnRightButtonUp), true);
        AssociatedObject.MouseLeave += OnReset;
        AssociatedObject.LostMouseCapture += OnReset;
        AssociatedObject.Unloaded += OnReset;
    }

    protected override void OnDetaching()
    {
        AssociatedObject.RemoveHandler(UIElement.PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(OnRightButtonDown));
        AssociatedObject.RemoveHandler(UIElement.PreviewMouseRightButtonUpEvent,
            new MouseButtonEventHandler(OnRightButtonUp));
        AssociatedObject.MouseLeave -= OnReset;
        AssociatedObject.LostMouseCapture -= OnReset;
        AssociatedObject.Unloaded -= OnReset;
        _isRightButtonPressed = false;
        base.OnDetaching();
    }

    private void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isRightButtonPressed = true;
    }

    private void OnRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isRightButtonPressed)
        {
            e.Handled = true;
        }

        _isRightButtonPressed = false;
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        _isRightButtonPressed = false;
    }
}
