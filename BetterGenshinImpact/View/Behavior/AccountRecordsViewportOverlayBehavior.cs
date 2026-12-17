using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary> Make the loading layer or bottom notification follow the table body viewport to avoid the area occupied by the scroll bar. </summary>
public sealed class AccountRecordsViewportOverlayBehavior : Behavior<FrameworkElement>
{
    /// <summary>Aligns only horizontal boundaries, retaining the row position and height of the bottom notification itself. </summary>
    public bool HorizontalOnly { get; set; }
    /// <summary>The table needs to cover the table body. </summary>
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(DataGrid), typeof(AccountRecordsViewportOverlayBehavior));
    /// <summary>Provides a table of actual scrolling viewports. </summary>
    public DataGrid? Target
    {
        get => (DataGrid?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>The position is updated after the layout is completed, and it is compatible with theme templates and scroll bar visible and invisible changes. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.LayoutUpdated += UpdateBounds;
    }

    /// <summary>Release layout event. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.LayoutUpdated -= UpdateBounds;
        base.OnDetaching();
    }

    /// <summary> Position according to the actual boundary of the table body renderer in the template, without guessing the width of the table header and scroll bar. </summary>
    private void UpdateBounds(object? sender, EventArgs e)
    {
        if (!AssociatedObject.IsVisible || Target == null || AssociatedObject.Parent is not Visual parent) return;
        var presenter = FindViewport(Target);
        if (presenter == null) return;
        var origin = presenter.TranslatePoint(new Point(), parent as UIElement);
        var margin = HorizontalOnly
            ? new Thickness(origin.X, AssociatedObject.Margin.Top, 0, AssociatedObject.Margin.Bottom)
            : new Thickness(origin.X, origin.Y, 0, 0);
        if (AssociatedObject.Margin != margin) AssociatedObject.Margin = margin;
        if (AssociatedObject.Width != presenter.ActualWidth) AssociatedObject.Width = presenter.ActualWidth;
        if (!HorizontalOnly && AssociatedObject.Height != presenter.ActualHeight) AssociatedObject.Height = presenter.ActualHeight;
    }

    /// <summary>Prioritize the viewport of the table scroll container to avoid misuse of internal cell controls. </summary>
    private static ScrollContentPresenter? FindViewport(DependencyObject root)
    {
        if (root is ScrollContentPresenter presenter && presenter.Name == "PART_ScrollContentPresenter") return presenter;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var found = FindViewport(VisualTreeHelper.GetChild(root, index));
            if (found != null) return found;
        }
        return null;
    }
}
