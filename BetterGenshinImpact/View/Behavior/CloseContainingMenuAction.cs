using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Find the menu it belongs to from the trigger button to prevent the behavior object from being unable to resolve the visual ancestor binding. </summary>
public sealed class CloseContainingMenuAction : TriggerAction<FrameworkElement>
{
    /// <summary>Close the menu hosting the button without changing the filter results. </summary>
    protected override void Invoke(object parameter)
    {
        DependencyObject? current = AssociatedObject;
        while (current != null)
        {
            if (current is ContextMenu menu)
            {
                menu.IsOpen = false;
                return;
            }
            current = current is MenuItem item
                ? ItemsControl.ItemsControlFromItemContainer(item)
                : VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }
    }
}