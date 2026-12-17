using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Download Monitor: Tasks displayed in the Download Center for this run
/// </summary>
public interface IDownloadMonitor
{
    /// <summary>
    /// Task snapshots, sorted by start time
    /// </summary>
    IReadOnlyList<DownloadTask> Tasks { get; }

    /// <summary>
    /// The increase or decrease of tasks or the change of status are triggered in the background thread. Progress changes are not triggered, read <see cref="DownloadTask.Progress"/> when needed
    /// </summary>
    event EventHandler? Changed;

    /// <summary>
    /// Use the original request to download again, and the downloaded part will be resumed. The new task replaces the original task in the list
    /// </summary>
    /// <exception cref="InvalidOperationException">The task does not exist, has not ended, or the initiator is responsible for retrying</exception>
    DownloadTask Retry(Guid id);

    /// <summary>
    /// Remove completed, failed, and canceled tasks
    /// </summary>
    void ClearFinished();
}
