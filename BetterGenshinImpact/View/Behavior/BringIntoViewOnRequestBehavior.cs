using System;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>
/// When the RequestId changes, scroll the element to the visible position.
/// Used to locate the specified setting item after jumping from other pages; when the element has not been loaded, wait until the loading is completed before positioning.
/// </summary>
public sealed class BringIntoViewOnRequestBehavior : Behavior<FrameworkElement>
{
    /// <summary>
    /// Positioning request sequence number, if it is greater than 0 and changes, positioning will be executed.
    /// </summary>
    public static readonly DependencyProperty RequestIdProperty =
        DependencyProperty.Register(
            nameof(RequestId),
            typeof(int),
            typeof(BringIntoViewOnRequestBehavior),
            new PropertyMetadata(0, OnRequestIdChanged));

    /// <summary>
    /// The positioning request received when the element is not loaded will be executed after it is loaded.
    /// </summary>
    private bool _hasPendingRequest;

    public int RequestId
    {
        get => (int)GetValue(RequestIdProperty);
        set => SetValue(RequestIdProperty, value);
    }

    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.Loaded += OnLoaded;
    }

    protected override void OnDetaching()
    {
        AssociatedObject.Loaded -= OnLoaded;
        base.OnDetaching();
    }

    private static void OnRequestIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BringIntoViewOnRequestBehavior behavior && (int)e.NewValue > 0)
        {
            behavior.RequestBringIntoView();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hasPendingRequest)
        {
            RequestBringIntoView();
        }
    }

    private void RequestBringIntoView()
    {
        var element = AssociatedObject;
        if (element == null || !element.IsLoaded)
        {
            _hasPendingRequest = true;
            return;
        }

        _hasPendingRequest = false;

        // Wait until the expansion animation and layout are completed before positioning, ensuring that only the top area of ​​the element is visible.
        element.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var height = element.ActualHeight > 0 ? Math.Min(element.ActualHeight, 480) : 1;
            element.BringIntoView(new Rect(0, 0, element.ActualWidth, height));
        });
    }
}
