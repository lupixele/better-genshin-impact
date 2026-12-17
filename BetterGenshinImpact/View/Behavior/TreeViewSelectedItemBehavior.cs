using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// Provide WPF TreeView with bidirectionally bindable selections to avoid having to handle interactions in the page code-behind.
/// </summary>
public sealed class TreeViewSelectedItemBehavior : Behavior<TreeView>
{
    /// <summary>
    /// A bidirectionally bindable tree selection dependency property.
    /// </summary>
    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(object), typeof(TreeViewSelectedItemBehavior),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedItemChanged));

    /// <summary>
    /// Whether to deselect the dependent property when clicking on a blank area of ​​the tree; it is turned off by default and the original selection behavior is maintained.
    /// </summary>
    public static readonly DependencyProperty ClearSelectionOnEmptyClickProperty = DependencyProperty.Register(
        nameof(ClearSelectionOnEmptyClick), typeof(bool), typeof(TreeViewSelectedItemBehavior), new PropertyMetadata(false));

    /// <summary>
    /// The current tree selection.
    /// </summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// Whether to cancel the currently selected item when clicking on a blank area of ​​the tree, so that the "Add by selected position" toolbar can return to "Add to end".
    /// </summary>
    public bool ClearSelectionOnEmptyClick
    {
        get => (bool)GetValue(ClearSelectionOnEmptyClickProperty);
        set => SetValue(ClearSelectionOnEmptyClickProperty, value);
    }

    /// <summary>
    /// After associating the TreeView, subscribe to the selected item and blank click events.
    /// </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.SelectedItemChanged += OnTreeSelectedItemChanged;
        AssociatedObject.PreviewMouseLeftButtonDown += OnTreePreviewMouseLeftButtonDown;
    }

    /// <summary>
    /// Remove event subscription when disassociating.
    /// </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.SelectedItemChanged -= OnTreeSelectedItemChanged;
        AssociatedObject.PreviewMouseLeftButtonDown -= OnTreePreviewMouseLeftButtonDown;
        base.OnDetaching();
    }

    /// <summary>
    /// Synchronize the user's selection in the tree back to the ViewModel.
    /// </summary>
    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!ReferenceEquals(SelectedItem, e.NewValue))
            SelectedItem = e.NewValue;
    }

    /// <summary>
    /// When blank click is enabled to deselect, clicking outside the tree item and scroll bar will deselect the current selection; the selected item will be null simultaneously with SelectedItemChanged.
    /// </summary>
    private void OnTreePreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!ClearSelectionOnEmptyClick || AssociatedObject.SelectedItem is not { } selected
            || IsInsideItemOrScrollBar(e.OriginalSource as DependencyObject))
            return;
        if (FindContainer(AssociatedObject, selected) is { } container)
            container.IsSelected = false;
    }

    /// <summary>
    /// Determine whether the click position is within a tree item or scroll bar; search content elements such as text upward along the logical tree.
    /// </summary>
    private static bool IsInsideItemOrScrollBar(DependencyObject? source)
    {
        for (var current = source; current is not null;
             current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is TreeViewItem or ScrollBar)
                return true;
        }
        return false;
    }

    /// <summary>
    /// After the ViewModel restores and undoes the snapshot, try to re-select the corresponding container.
    /// </summary>
    private static void OnSelectedItemChanged(DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        var behavior = (TreeViewSelectedItemBehavior)dependencyObject;
        if (behavior.AssociatedObject is null || args.NewValue is null
            || ReferenceEquals(behavior.AssociatedObject.SelectedItem, args.NewValue))
            return;
        if (FindContainer(behavior.AssociatedObject, args.NewValue) is { } container)
        {
            container.IsSelected = true;
            container.BringIntoView();
        }
    }

    /// <summary>
    /// Generated tree item containers are searched recursively; unexpanded branches are not forced to be instantiated.
    /// </summary>
    private static TreeViewItem? FindContainer(ItemsControl parent, object item)
    {
        if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem direct)
            return direct;
        foreach (var parentItem in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(parentItem) is not TreeViewItem child)
                continue;
            if (FindContainer(child, item) is { } nested)
                return nested;
        }
        return null;
    }
}
