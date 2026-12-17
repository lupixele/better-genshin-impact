using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Let the tree or list select the item where the mouse is located before opening the right-click menu to ensure that contextual commands act on the object clicked by the user.
/// </summary>
public static class RightClickSelectBehavior
{
    /// <summary>
    /// Read whether the right-click selection behavior is enabled.
    /// </summary>
    public static bool GetEnabled(DependencyObject obj)
    {
        return (bool)obj.GetValue(EnabledProperty);
    }

    /// <summary>
    /// Set whether to enable right-click selection behavior.
    /// </summary>
    public static void SetEnabled(DependencyObject obj, bool value)
    {
        obj.SetValue(EnabledProperty, value);
    }

    /// <summary>
    /// Additional properties that control right-click selection behavior.
    /// </summary>
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(RightClickSelectBehavior), new PropertyMetadata(false, OnEnabledChanged));

    /// <summary>
    /// Subscribe to or remove the mouse events of the corresponding control based on changes in attached properties.
    /// </summary>
    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreeView treeView)
        {
            if ((bool)e.NewValue)
            {
                treeView.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
            }
            else
            {
                treeView.PreviewMouseRightButtonDown -= OnPreviewMouseRightButtonDown;
            }
        }
        else if (d is ListBox listBox)
        {
            if ((bool)e.NewValue)
            {
                listBox.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
            }
            else
            {
                listBox.PreviewMouseRightButtonDown -= OnPreviewMouseRightButtonDown;
            }
        }
    }

    /// <summary>
    /// Sets the tree node or list item where the right button is located as the current selection.
    /// </summary>
    private static void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeView treeView)
        {
            var item = VisualUpwardSearch<TreeViewItem>(e.OriginalSource as DependencyObject);
            if (item != null)
            {
                item.Focus();
                item.IsSelected = true;
            }
        }
        else if (sender is ListBox)
        {
            var item = VisualUpwardSearch<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item != null)
            {
                item.Focus();
                item.IsSelected = true;
            }
        }
    }

    /// <summary>
    /// Finds a container of the specified type up the visual tree.
    /// </summary>
    private static T? VisualUpwardSearch<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null && !(source is T))
        {
            source = VisualTreeHelper.GetParent(source);
        }
        return source as T;
    }
}
