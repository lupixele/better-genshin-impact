using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>Render existing views first when navigating, then check for inventory snapshots when the UI is idle. </summary>
public sealed class AccountRecordsDeferredLoadBehavior : Behavior<FrameworkElement>
{
    /// <summary>Page inspection and loading commands. </summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(AccountRecordsDeferredLoadBehavior));

    /// <summary>The loading command executed by the page ViewModel. </summary>
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    /// <summary>Check that has not yet started; cancel when switching to avoid expired navigation triggering loading. </summary>
    private DispatcherOperation? _pendingLoad;

    /// <summary>Monitor page loading and visibility, compatible with re-display of cached pages. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.Loaded += Loaded;
        AssociatedObject.Unloaded += Unloaded;
        AssociatedObject.IsVisibleChanged += VisibilityChanged;
        ScheduleLoad();
    }

    /// <summary>Load events are only queued and do not directly read data or update bindings. </summary>
    private void Loaded(object sender, RoutedEventArgs e) => ScheduleLoad();

    /// <summary>Cancel unstarted checks when leaving the page. </summary>
    private void Unloaded(object sender, RoutedEventArgs e) => CancelPendingLoad();

    /// <summary>Cancel the check when hidden and requeue when shown again. </summary>
    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => ScheduleLoad();

    /// <summary> Let queued layout, rendering and input complete first before performing a snapshot time check. </summary>
    private void ScheduleLoad()
    {
        CancelPendingLoad();
        if (!AssociatedObject.IsLoaded || !AssociatedObject.IsVisible) return;
        _pendingLoad = AssociatedObject.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            _pendingLoad = null;
            if (AssociatedObject.IsLoaded && AssociatedObject.IsVisible && Command?.CanExecute(null) == true)
                Command.Execute(null);
        }));
    }

    /// <summary>Cancel the queued operation; asynchronous loading that has already started is still managed by the ViewModel. </summary>
    private void CancelPendingLoad()
    {
        _pendingLoad?.Abort();
        _pendingLoad = null;
    }

    /// <summary>Release queued operations and page event references. </summary>
    protected override void OnDetaching()
    {
        CancelPendingLoad();
        AssociatedObject.Loaded -= Loaded;
        AssociatedObject.Unloaded -= Unloaded;
        AssociatedObject.IsVisibleChanged -= VisibilityChanged;
        base.OnDetaching();
    }
}
