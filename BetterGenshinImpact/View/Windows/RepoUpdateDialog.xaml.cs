using System;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Warehouse update prompt dialog box
/// </summary>
public partial class RepoUpdateDialog : Wpf.Ui.Controls.FluentWindow
{
    private System.Windows.Threading.DispatcherTimer? _dialogTimer;
    private int _remainingSeconds;
    private readonly int _daysSinceUpdate;
    private TaskCompletionSource<MessageBoxResult>? _taskCompletionSource;

    /// <summary>
    /// Initialize warehouse update prompt dialog box
    /// </summary>
    /// <param name="daysSinceUpdate">Days since last update</param>
    public RepoUpdateDialog(int daysSinceUpdate)
    {
        _daysSinceUpdate = daysSinceUpdate;

        InitializeComponent();

        // Configure window properties
        Title = "Warehouse update tips";
        MessageTextBlock.Text = $"The script warehouse has not been updated for {daysSinceUpdate} days \n\n Warm reminder: \nThe script content follows the warehouse version, and the old version of the warehouse will be subscribed to the old version of the script. \nAfter updating the warehouse, you need to re-subscribe to the script to update the script content. \n\nUpdate now?";
        Owner = Application.Current.MainWindow;

        // Register event
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowHelper.TryApplySystemBackdrop(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Calculate countdown seconds: 5 seconds for 30 days, add 1 second for every 2 days beyond 30 days
        _remainingSeconds = 5 + (_daysSinceUpdate - 30) / 2;
        SecondaryButton.Content = $"Open directly ({_remainingSeconds}s)";
        StartDialogTimer();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        StopDialogTimer();
        _taskCompletionSource?.TrySetResult(MessageBoxResult.None);
    }

    /// <summary>
    /// Show dialog box and wait for result
    /// </summary>
    public Task<MessageBoxResult> ShowDialogAsync()
    {
        _taskCompletionSource = new TaskCompletionSource<MessageBoxResult>();
        ShowDialog();
        return _taskCompletionSource.Task;
    }

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        _taskCompletionSource?.TrySetResult(MessageBoxResult.Primary);
        Close();
    }

    private void SecondaryButton_Click(object sender, RoutedEventArgs e)
    {
        _taskCompletionSource?.TrySetResult(MessageBoxResult.Secondary);
        Close();
    }

    /// <summary>
    /// Start dialog timer
    /// </summary>
    private void StartDialogTimer()
    {
        // Create timer
        _dialogTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };

        _dialogTimer.Tick += OnTimerTick;
        _dialogTimer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _remainingSeconds--;

        if (_remainingSeconds > 0)
        {
            SecondaryButton.Content = $"Open directly ({_remainingSeconds}s)";
        }
        else
        {
            // Countdown ends, enable button
            SecondaryButton.Content = "Open Directly";
            SecondaryButton.IsEnabled = true;
            _dialogTimer?.Stop();
        }
    }

    /// <summary>
    /// Stop dialog timer
    /// </summary>
    private void StopDialogTimer()
    {
        if (_dialogTimer != null)
        {
            _dialogTimer.Tick -= OnTimerTick;
            _dialogTimer.Stop();
            _dialogTimer = null;
        }
    }
}
