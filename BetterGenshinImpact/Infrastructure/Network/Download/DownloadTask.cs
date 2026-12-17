using System;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// A download task. Created by <see cref="IDownloadService.Start"/>, progress and results are updated in the background thread
/// </summary>
public sealed class DownloadTask
{
    /// <summary>
    /// Cancel download; linked with the cancellation token passed in by the caller
    /// </summary>
    private readonly CancellationTokenSource _cts;

    /// <summary>
    /// Download results
    /// </summary>
    private readonly TaskCompletionSource<string> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// latest progress
    /// </summary>
    private DownloadProgress _progress = DownloadProgress.Queued;

    /// <param name="request">Download Request</param>
    /// <param name="ct">Caller’s cancellation token </param>
    internal DownloadTask(DownloadRequest request, CancellationToken ct)
    {
        Request = request;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    }

    /// <summary>
    /// Task ID
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Download request
    /// </summary>
    public DownloadRequest Request { get; }

    /// <summary>
    /// latest progress
    /// </summary>
    public DownloadProgress Progress => Volatile.Read(ref _progress);

    /// <summary>
    /// Progress changes, approximately every 150 milliseconds, triggered on a background thread
    /// </summary>
    public event EventHandler<DownloadProgress>? ProgressChanged;

    /// <summary>
    /// Returns the file path on completion; throws an exception on failure or cancellation
    /// </summary>
    public Task<string> Completion => _completion.Task;

    /// <summary>
    /// Completed file path, null if not completed
    /// </summary>
    public string? ResultPath => _completion.Task.IsCompletedSuccessfully ? _completion.Task.Result : null;

    /// <summary>
    /// Download the cancellation token used
    /// </summary>
    internal CancellationToken Token => _cts.Token;

    /// <summary>
    /// Cancel the download, keep the downloaded part and can resume the download
    /// </summary>
    public void Cancel()
    {
        if (_completion.Task.IsCompleted)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The mission just ended
        }
    }

    /// <summary>
    /// Update progress and notify subscribers
    /// </summary>
    internal void Report(DownloadProgress progress)
    {
        Volatile.Write(ref _progress, progress);
        ProgressChanged?.Invoke(this, progress);
    }

    /// <summary>
    /// end with success
    /// </summary>
    internal void Complete(string path, DownloadProgress progress)
    {
        Report(progress);
        _completion.TrySetResult(path);
        _cts.Dispose();
    }

    /// <summary>
    /// End with failure or cancellation
    /// </summary>
    internal void Fail(Exception exception, DownloadProgress progress)
    {
        Report(progress);
        if (exception is OperationCanceledException canceled)
        {
            _completion.TrySetCanceled(canceled.CancellationToken);
        }
        else
        {
            _completion.TrySetException(exception);
        }

        _cts.Dispose();
    }
}
