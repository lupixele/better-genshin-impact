using Microsoft.Xaml.Behaviors;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Exclusively occupy the right-click event in the custom title bar and open the control's own menu to avoid popping up the Windows system menu at the same time.
/// </summary>
public sealed class TitleBarContextMenuBehavior : Behavior<FrameworkElement>
{
    /// <summary>
    /// Subscribe to the right-click raise event of the title bar interactive control.
    /// </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.PreviewMouseRightButtonUp += OnPreviewMouseRightButtonUp;
    }

    /// <summary>
    /// Unsubscribe from the right-click event to prevent the control from being referenced by the behavior after it is released.
    /// </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.PreviewMouseRightButtonUp -= OnPreviewMouseRightButtonUp;
        base.OnDetaching();
    }

    /// <summary>
    /// Manually open the instance menu and terminate event routing so that the title bar no longer displays the system menu.
    /// </summary>
    private void OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (AssociatedObject.ContextMenu is not ContextMenu contextMenu)
        {
            return;
        }

        contextMenu.PlacementTarget = AssociatedObject;
        contextMenu.IsOpen = true;
        e.Handled = true;
    }
}
