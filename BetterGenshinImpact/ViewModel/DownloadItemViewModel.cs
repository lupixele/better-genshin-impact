using System;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.Network.Download;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// A line in the download center: Convert the progress snapshot of <see cref="DownloadTask"/> into interface text and button status
/// </summary>
public partial class DownloadItemViewModel : ObservableObject
{
    /// <summary>
    /// Create a row. The status is first regarded as queued, and then the download center calls <see cref="Update"/> in order to discover tasks that have failed just after they were created.
    /// </summary>
    /// <param name="task">Download task</param>
    public DownloadItemViewModel(DownloadTask task)
    {
        Source = task;
    }

    /// <summary>
    /// The current corresponding task; replace it with a new task after retrying
    /// </summary>
    public DownloadTask Source { get; private set; }

    /// <summary>
    /// Download name
    /// </summary>
    public string DisplayName => Source.Request.DisplayName;

    /// <summary>
    /// The status when last refreshed, used to determine status changes
    /// </summary>
    public DownloadState State { get; private set; } = DownloadState.Queued;

    /// <summary>
    /// Progress text, such as "612 MB / 1.8 GB · 5.2 MB/s · 4 minutes remaining", or reason on failure
    /// </summary>
    [ObservableProperty]
    private string _statusText = "";

    /// <summary>
    /// progress percentage
    /// </summary>
    [ObservableProperty]
    private double _progressValue;

    /// <summary>
    /// The total size is unknown or is being verified, and the progress bar is displayed as uncertain.
    /// </summary>
    [ObservableProperty]
    private bool _isIndeterminate;

    /// <summary>
    /// Queuing, downloading or verifying
    /// </summary>
    [ObservableProperty]
    private bool _isActive;

    /// <summary>
    /// whether failed
    /// </summary>
    [ObservableProperty]
    private bool _isFailed;

    /// <summary>
    /// Whether it is possible to retry in the download center: failure or cancellation, and there is no need to return to the launch page to try again
    /// </summary>
    [ObservableProperty]
    private bool _canRetry;

    /// <summary>
    /// Whether the folder can be opened: Completed, and the file is directly used by the user
    /// </summary>
    [ObservableProperty]
    private bool _canOpenFolder;

    /// <summary>
    /// Replace with new task after retry
    /// </summary>
    public void Replace(DownloadTask task)
    {
        Source = task;
        OnPropertyChanged(nameof(DisplayName));
        Update();
    }

    /// <summary>
    /// Refresh according to the latest progress of the task, which needs to be called in the interface thread
    /// </summary>
    public void Update()
    {
        var progress = Source.Progress;
        var origin = Source.Request.Origin;
        State = progress.State;
        IsActive = !progress.IsFinished;
        IsFailed = progress.State == DownloadState.Failed;
        IsIndeterminate = progress.State == DownloadState.Verifying || progress.Percentage is null;
        ProgressValue = progress.Percentage ?? 0;
        CanRetry = (progress.State is DownloadState.Failed or DownloadState.Canceled) && origin is null;
        CanOpenFolder = progress.State == DownloadState.Completed && origin is null;
        StatusText = progress.State switch
        {
            DownloadState.Queued => "Queuing",
            DownloadState.Downloading => FormatDownloading(progress),
            DownloadState.Verifying => "Verifying file...",
            DownloadState.Completed => "Completed",
            DownloadState.Failed => origin is null ? progress.Error ?? "Download failed" : $"{progress.Error ?? "Download failed"}. please{origin}Medium retry",
            _ => origin is null ? "Canceled, the downloaded part will be retained" : $"Canceled, the downloaded part will be retained. Please continue in {origin}",
        };
    }

    /// <summary>
    /// Download progress text
    /// </summary>
    private static string FormatDownloading(DownloadProgress progress)
    {
        var size = progress.TotalBytes is { } total
            ? $"{ByteSizeFormatter.Format(progress.ReceivedBytes)} / {ByteSizeFormatter.Format(total)}"
            : ByteSizeFormatter.Format(progress.ReceivedBytes);
        if (progress.BytesPerSecond <= 0)
        {
            return size;
        }

        var text = $"{size} · {ByteSizeFormatter.Format((long)progress.BytesPerSecond)}/s";
        return progress.Remaining is { } remaining ? $"{text} · Remaining {FormatRemaining(remaining)}" : text;
    }

    /// <summary>
    /// Remaining time text: seconds for less than 1 minute, minutes for less than 1 hour, hours and minutes otherwise
    /// </summary>
    private static string FormatRemaining(TimeSpan remaining) => remaining.TotalSeconds switch
    {
        < 60 => $"{Math.Max(1, (int)remaining.TotalSeconds)} seconds",
        < 3600 => $"{(int)Math.Ceiling(remaining.TotalMinutes)} minutes",
        _ => $"{(int)remaining.TotalHours} hours {remaining.Minutes} minutes",
    };
}
