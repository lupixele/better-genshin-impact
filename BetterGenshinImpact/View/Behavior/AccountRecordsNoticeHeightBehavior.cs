using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>For multiple notifications, only the first one and part of the next one are displayed, retaining the scrolling entry without crowding out the inventory table. </summary>
public sealed class AccountRecordsNoticeHeightBehavior : Behavior<ScrollViewer>
{
    /// <summary>Reset the position when the current prompt target changes, and retain the scroll position when the content of the same target is refreshed. </summary>
    public static readonly DependencyProperty NoticeTargetProperty = DependencyProperty.Register(
        nameof(NoticeTarget), typeof(object), typeof(AccountRecordsNoticeHeightBehavior),
        new PropertyMetadata(null, OnNoticeTargetChanged));

    /// <summary>The current prompt item is bound by the view, and the behavior does not depend on the specific business type. </summary>
    public object? NoticeTarget
    {
        get => GetValue(NoticeTargetProperty);
        set => SetValue(NoticeTargetProperty, value);
    }

    /// <summary>After switching items or closing the prompt, the next display will start from the first item. </summary>
    private static void OnNoticeTargetChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var behavior = (AccountRecordsNoticeHeightBehavior)sender;
        behavior.AssociatedObject?.ScrollToTop();
    }

    /// <summary>Monitor template layout, compatible with notification refresh, text wrapping and window width changes. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.LayoutUpdated += OnLayoutUpdated;
    }

    /// <summary>Release layout monitoring. </summary>
    protected override void OnDetaching()
    {
        AssociatedObject.LayoutUpdated -= OnLayoutUpdated;
        base.OnDetaching();
    }

    /// <summary>The visible area is calculated based on the actual height of the first card, and the upper limit is used to protect overly long single notifications. </summary>
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var height = 260d;
        if (AssociatedObject.Content is ItemsControl { Items.Count: > 1 } items &&
            items.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement { ActualHeight: > 0 } first)
            height = Math.Min(height, first.ActualHeight * 1.2);
        // Relayout only when the target height changes to avoid repeated failures caused by LayoutUpdated.
        if (Math.Abs(AssociatedObject.MaxHeight - height) > 0.5)
            AssociatedObject.MaxHeight = height;
    }
}
