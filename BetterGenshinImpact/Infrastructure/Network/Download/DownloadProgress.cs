using System;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Download status
/// </summary>
public enum DownloadState
{
    /// <summary> Queued for a free download slot </summary>
    Queued,

    /// <summary>Downloading</summary>
    Downloading,

    /// <summary>Verifying size and hash </summary>
    Verifying,

    /// <summary> Completed </summary>
    Completed,

    /// <summary>Failed, the downloaded part is reserved for continued upload (except when verification fails) </summary>
    Failed,

    /// <summary> Canceled, the downloaded part is reserved for continued download </summary>
    Canceled,
}

/// <summary>
/// Download progress snapshot
/// </summary>
/// <param name="State">Status</param>
/// <param name="ReceivedBytes">The number of bytes downloaded, including the existing parts before resuming the download </param>
/// <param name="TotalBytes">Total size, null</param> when unknown
/// <param name="BytesPerSecond">Average speed in the last 3 seconds</param>
/// <param name="Error">Failure reason, only has value </param> when Failed
public sealed record DownloadProgress(DownloadState State, long ReceivedBytes, long? TotalBytes,
    double BytesPerSecond, string? Error = null)
{
    /// <summary>
    /// Initial progress in queue
    /// </summary>
    public static DownloadProgress Queued { get; } = new(DownloadState.Queued, 0, null, 0);

    /// <summary>
    /// Whether it has ended (completed, failed or canceled)
    /// </summary>
    public bool IsFinished => State is DownloadState.Completed or DownloadState.Failed or DownloadState.Canceled;

    /// <summary>
    /// Complete percentage, null if total size is unknown
    /// </summary>
    public double? Percentage => TotalBytes > 0 ? Math.Clamp(ReceivedBytes * 100d / TotalBytes.Value, 0, 100) : null;

    /// <summary>
    /// Estimated remaining time, null if total size or speed is unknown
    /// </summary>
    public TimeSpan? Remaining => TotalBytes > 0 && BytesPerSecond > 0
        ? TimeSpan.FromSeconds(Math.Max(0, TotalBytes.Value - ReceivedBytes) / BytesPerSecond)
        : null;
}
