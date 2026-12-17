using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// Title bar download center: download task list, total progress and failure prompt for this run (see section 9.4 of the design document)
/// </summary>
public partial class DownloadCenterViewModel : ObservableObject
{
    /// <summary>
    /// There is an interval to refresh the progress while the download is in progress.
    /// </summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Download task list
    /// </summary>
    private readonly IDownloadMonitor _monitor;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<DownloadCenterViewModel> _logger;

    /// <summary>
    /// interface thread
    /// </summary>
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// Progress is refreshed regularly when a download is in progress; task list and status changes are triggered by monitor events
    /// </summary>
    private readonly DispatcherTimer _timer;

    /// <summary>
    /// Whether a refresh has been scheduled, merging consecutive events from the background thread
    /// </summary>
    private int _syncQueued;

    /// <summary>
    /// The user has confirmed exit. Shutdown is called after the tray "exits" is confirmed, and the Closing of the main window will be triggered again without repeated questions.
    /// </summary>
    private bool _exitConfirmed;

    public DownloadCenterViewModel(IDownloadMonitor monitor, ILogger<DownloadCenterViewModel> logger)
    {
        _monitor = monitor;
        _logger = logger;
        _dispatcher = Application.Current.Dispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = RefreshInterval };
        _timer.Tick += (_, _) => Sync();
        _monitor.Changed += OnMonitorChanged;
        _dispatcher.InvokeAsync(Sync, DispatcherPriority.Background);
    }

    /// <summary>
    /// Download task rows, sorted by start time
    /// </summary>
    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];

    /// <summary>
    /// Whether the pop-up layer is open
    /// </summary>
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>
    /// Whether there is a download task for this run; if not, the title bar button will not be displayed.
    /// </summary>
    [ObservableProperty]
    private bool _hasItems;

    /// <summary>
    /// Are there any tasks queued, downloaded or verified?
    /// </summary>
    [ObservableProperty]
    private bool _hasActive;

    /// <summary>
    /// If there are failed tasks, the title bar button displays a red dot.
    /// </summary>
    [ObservableProperty]
    private bool _hasFailed;

    /// <summary>
    /// Total progress percentage of ongoing tasks
    /// </summary>
    [ObservableProperty]
    private double _overallProgress;

    /// <summary>
    /// When the total size of the ongoing tasks is not known, the total progress is displayed as uncertain
    /// </summary>
    [ObservableProperty]
    private bool _isOverallIndeterminate;

    /// <summary>
    /// Tips for title bar buttons
    /// </summary>
    [ObservableProperty]
    private string _buttonToolTip = "download";

    /// <summary>
    /// Confirm before exiting: Ask when downloading is in progress, return true to continue exiting. Need to be called in the interface thread
    /// </summary>
    public bool ConfirmExit()
    {
        var count = _monitor.Tasks.Count(task => !task.Progress.IsFinished);
        if (count == 0 || _exitConfirmed)
        {
            return true;
        }

        _exitConfirmed = ThemedMessageBox.Question($"There are {count} downloads in progress. You can continue downloading next time after exiting. \nAre you sure you want to exit?",
            "Download not completed", MessageBoxButton.OKCancel, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        return _exitConfirmed;
    }

    /// <summary>
    /// Open popup layer
    /// </summary>
    [RelayCommand]
    private void Open() => IsOpen = true;

    /// <summary>
    /// Cancel the download and keep the downloaded part
    /// </summary>
    [RelayCommand]
    private void Cancel(DownloadItemViewModel? item) => item?.Source.Cancel();

    /// <summary>
    /// Use the original request to download again, and the downloaded part will be resumed.
    /// </summary>
    [RelayCommand]
    private void Retry(DownloadItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            item.Replace(_monitor.Retry(item.Source.Id));
            Sync();
        }
        catch (InvalidOperationException e)
        {
            Toast.Warning(e.Message);
        }
    }

    /// <summary>
    /// Select the downloaded file in the resource manager
    /// </summary>
    [RelayCommand]
    private void OpenFolder(DownloadItemViewModel? item)
    {
        if (item?.Source.ResultPath is not { } path || !File.Exists(path))
        {
            Toast.Warning("File has been moved or deleted");
            return;
        }

        try
        {
            Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to open download folder");
            Toast.Error($"Unable to open folder: {e.Message}");
        }
    }

    /// <summary>
    /// Remove completed, failed, and canceled tasks
    /// </summary>
    [RelayCommand]
    private void ClearFinished() => _monitor.ClearFinished();

    /// <summary>
    /// Monitor events are triggered in the background thread, and after merging, switch to the interface thread to refresh
    /// </summary>
    private void OnMonitorChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _syncQueued, 1) == 0 && !_dispatcher.HasShutdownStarted)
        {
            _dispatcher.InvokeAsync(Sync, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// Add and delete rows according to the monitor's task list, refresh each row and overview, and pop up a prompt when a task fails
    /// </summary>
    private void Sync()
    {
        Interlocked.Exchange(ref _syncQueued, 0);
        var tasks = _monitor.Tasks;

        // 1. Delete tasks that have been removed from the list
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!tasks.Contains(Items[i].Source))
            {
                Items.RemoveAt(i);
            }
        }

        // 2. Add new tasks in the order in the monitor
        for (var i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (!Items.Any(item => ReferenceEquals(item.Source, task)))
            {
                Items.Insert(Math.Min(i, Items.Count), new DownloadItemViewModel(task));
            }
        }

        // 3. Refresh each line and pop up a prompt for new failures; the download is only marked in the list and does not disturb the user.
        foreach (var item in Items)
        {
            var previous = item.State;
            item.Update();
            if (item.State == DownloadState.Failed && previous != DownloadState.Failed)
            {
                Toast.Error($"'{item.DisplayName}' download failed: {item.Source.Progress.Error}");
            }
        }

        UpdateSummary();
    }

    /// <summary>
    /// Refresh title bar button: whether to display, total progress, red dots and prompts; keep refreshing regularly when downloading is in progress
    /// </summary>
    private void UpdateSummary()
    {
        var active = Items.Where(item => item.IsActive).Select(item => item.Source.Progress).ToList();
        var known = active.Where(progress => progress.TotalBytes > 0).ToList();
        HasItems = Items.Count > 0;
        HasActive = active.Count > 0;
        HasFailed = Items.Any(item => item.IsFailed);
        IsOverallIndeterminate = HasActive && known.Count == 0;
        OverallProgress = known.Count > 0
            ? Math.Clamp(known.Sum(progress => progress.ReceivedBytes) * 100d / known.Sum(progress => progress.TotalBytes!.Value), 0, 100)
            : 0;
        ButtonToolTip = HasActive ? $"Downloads: {active.Count} ongoing"
            : HasFailed ? "Download: There is a download failure"
            : "Download: All completed";

        _timer.IsEnabled = HasActive;
        if (!HasItems)
        {
            IsOpen = false;
        }
    }
}
