using Serilog.Events;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace BetterGenshinImpact.Service.ExternalAccess.Logging;

/// <summary>
/// A bounded, non-blocking subscription to a WebSocket logging client.
/// </summary>
public sealed class ExternalLogSubscription
{
    /// <summary>
    /// Single client real-time log queue capacity.
    /// </summary>
    private const int QueueCapacity = 512;

    /// <summary>
    /// Protect queues, completion status, and drop counts.
    /// </summary>
    private readonly object _locker = new();

    /// <summary>
    /// Waiting real-time log queue.
    /// </summary>
    private readonly Queue<ExternalLogEvent> _queue = new();

    /// <summary>
    /// An asynchronous semaphore representing the current number of logs that can be read.
    /// </summary>
    private readonly SemaphoreSlim _available = new(0);

    /// <summary>
    /// The number of logs discarded since the last notification.
    /// </summary>
    private long _droppedCount;

    /// <summary>
    /// Whether the subscription has ended.
    /// </summary>
    private bool _completed;

    /// <summary>
    /// Create a log client subscription.
    /// </summary>
    /// <param name="id">Subscription unique identifier. </param>
    /// <param name="minimumLevel">The minimum log level required by the client. </param>
    /// <param name="snapshot">Historical log snapshot when the subscription was established. </param>
    internal ExternalLogSubscription(Guid id, LogEventLevel minimumLevel, IReadOnlyList<ExternalLogEvent> snapshot)
    {
        Id = id;
        MinimumLevel = minimumLevel;
        Snapshot = snapshot;
    }

    /// <summary>
    /// Subscription unique identifier.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The minimum log level required by the client.
    /// </summary>
    public LogEventLevel MinimumLevel { get; }

    /// <summary>
    /// The historical log snapshot needs to be sent first when establishing a subscription.
    /// </summary>
    public IReadOnlyList<ExternalLogEvent> Snapshot { get; }

    /// <summary>
    /// Non-blocking writes to real-time log; removes oldest items when queue is full.
    /// </summary>
    /// <param name="logEvent">Log events to be written. </param>
    internal void TryPublish(ExternalLogEvent logEvent)
    {
        lock (_locker)
        {
            if (_completed)
            {
                return;
            }

            var shouldRelease = _queue.Count < QueueCapacity;
            if (!shouldRelease)
            {
                _queue.Dequeue();
                _droppedCount++;
            }

            _queue.Enqueue(logEvent);
            if (shouldRelease)
            {
                _available.Release();
            }
        }
    }

    /// <summary>
    /// Read the real-time log asynchronously until the subscription completes or the request is cancelled.
    /// </summary>
    /// <param name="cancellationToken">Cancel the read token. </param>
    /// <returns>Real-time log asynchronous sequence. </returns>
    public async IAsyncEnumerable<ExternalLogEvent> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            await _available.WaitAsync(cancellationToken).ConfigureAwait(false);

            ExternalLogEvent? logEvent;
            lock (_locker)
            {
                if (_queue.Count > 0)
                {
                    logEvent = _queue.Dequeue();
                }
                else if (_completed)
                {
                    yield break;
                }
                else
                {
                    continue;
                }
            }

            yield return logEvent;
        }
    }

    /// <summary>
    /// Read and clear the number of drops that have not yet been notified to the client.
    /// </summary>
    /// <returns>The cumulative number of discards. </returns>
    public long TakeDroppedCount()
    {
        lock (_locker)
        {
            var droppedCount = _droppedCount;
            _droppedCount = 0;
            return droppedCount;
        }
    }

    /// <summary>
    /// Complete the subscription and wake up waiting readers.
    /// </summary>
    internal void Complete()
    {
        lock (_locker)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _available.Release();
        }
    }
}
