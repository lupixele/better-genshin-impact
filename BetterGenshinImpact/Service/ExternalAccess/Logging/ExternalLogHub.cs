using Serilog.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BetterGenshinImpact.Service.ExternalAccess.Logging;

/// <summary>
/// Save limited history logs and distribute real-time logs to multiple WebSocket clients.
/// </summary>
public sealed class ExternalLogHub
{
    /// <summary>
    /// The maximum number of historical logs played back by a new connection.
    /// </summary>
    private const int ReplayCapacity = 200;

    /// <summary>
    /// Protect historical logs and subscription collections.
    /// </summary>
    private readonly object _locker = new();

    /// <summary>
    /// The most recently generated log ring buffer.
    /// </summary>
    private readonly Queue<ExternalLogEvent> _replayBuffer = new();

    /// <summary>
    /// The currently active client subscription.
    /// </summary>
    private readonly Dictionary<Guid, ExternalLogSubscription> _subscriptions = new();

    /// <summary>
    /// In-process log sequence number.
    /// </summary>
    private long _sequence;

    /// <summary>
    /// Writing logs to the replay buffer is delivered non-blockingly to all clients.
    /// </summary>
    /// <param name="timestampUtc">Log UTC time. </param>
    /// <param name="level">Log level. </param>
    /// <param name="source">Log source. </param>
    /// <param name="message">Rendered log text. </param>
    /// <param name="exception">Exception details. </param>
    /// <param name="instance">BetterGI instance ID. </param>
    public void Publish(
        DateTimeOffset timestampUtc,
        LogEventLevel level,
        string? source,
        string message,
        string? exception,
        string instance)
    {
        var logEvent = new ExternalLogEvent
        {
            Sequence = Interlocked.Increment(ref _sequence),
            TimestampUtc = timestampUtc,
            Level = level.ToString(),
            LevelValue = level,
            Source = source,
            Message = message,
            Exception = exception,
            Instance = instance
        };

        lock (_locker)
        {
            _replayBuffer.Enqueue(logEvent);
            while (_replayBuffer.Count > ReplayCapacity)
            {
                _replayBuffer.Dequeue();
            }

            foreach (var subscription in _subscriptions.Values)
            {
                if (level >= subscription.MinimumLevel)
                {
                    subscription.TryPublish(logEvent);
                }
            }
        }
    }

    /// <summary>
    /// Establish a client subscription and obtain historical snapshots in the same critical section to avoid missing boundary logs.
    /// </summary>
    /// <param name="minimumLevel">The minimum log level required by the client. </param>
    /// <returns>Real-time log subscription containing historical snapshots. </returns>
    public ExternalLogSubscription Subscribe(LogEventLevel minimumLevel)
    {
        lock (_locker)
        {
            var id = Guid.NewGuid();
            var snapshot = _replayBuffer.Where(item => item.LevelValue >= minimumLevel).ToArray();
            var subscription = new ExternalLogSubscription(id, minimumLevel, snapshot);
            _subscriptions.Add(id, subscription);
            return subscription;
        }
    }

    /// <summary>
    /// Remove and complete the specified client subscription.
    /// </summary>
    /// <param name="subscriptionId">Subscription unique identifier. </param>
    public void Unsubscribe(Guid subscriptionId)
    {
        ExternalLogSubscription? subscription;
        lock (_locker)
        {
            if (!_subscriptions.Remove(subscriptionId, out subscription))
            {
                return;
            }
        }

        subscription.Complete();
    }
}
