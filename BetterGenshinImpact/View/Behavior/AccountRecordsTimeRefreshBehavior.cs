using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Xaml.Behaviors;

namespace BetterGenshinImpact.View.Behavior;

/// <summary>The visible inventory page refreshes the temporary display and rules every minute, and stops the timer when uninstalling. </summary>
public sealed class AccountRecordsTimeRefreshBehavior : Behavior<FrameworkElement>
{
    /// <summary>Leave it to ViewModel to perform the refresh. </summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(AccountRecordsTimeRefreshBehavior));
    /// <summary>Refresh command. </summary>
    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }
    /// <summary>A minute timer that runs only while the UI is alive. </summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    /// <summary>Register for view lifecycle events. </summary>
    protected override void OnAttached()
    {
        base.OnAttached();
        _timer.Tick += Tick;
        AssociatedObject.Loaded += Loaded;
        AssociatedObject.Unloaded += Unloaded;
        if (AssociatedObject.IsLoaded) _timer.Start();
    }
    /// <summary>Start when loading, the first data reading is handled by the original process of the page. </summary>
    private void Loaded(object sender, RoutedEventArgs e) => _timer.Start();
    /// <summary>Do not continue polling after the page is unloaded. </summary>
    private void Unloaded(object sender, RoutedEventArgs e) => _timer.Stop();
    /// <summary>Only refresh the visible page, and the asynchronous command will not be executed repeatedly during operation. </summary>
    private void Tick(object? sender, EventArgs e)
    {
        if (AssociatedObject.IsVisible && Command?.CanExecute(null) == true) Command.Execute(null);
    }
    /// <summary>Remove timer and view references. </summary>
    protected override void OnDetaching()
    {
        _timer.Stop(); _timer.Tick -= Tick;
        AssociatedObject.Loaded -= Loaded; AssociatedObject.Unloaded -= Unloaded;
        base.OnDetaching();
    }
}
