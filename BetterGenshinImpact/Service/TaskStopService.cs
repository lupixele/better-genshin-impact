using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Identifies the reason for the external request to stop the current task.
/// </summary>
public enum TaskStopReason
{
    /// <summary>
    /// The user requests a stop via the stop button or the global stop hotkey.
    /// </summary>
    UserRequested,

    /// <summary>
    /// The game's running environment stops and tasks that depend on that environment must exit.
    /// </summary>
    RuntimeStopped,

    /// <summary>
    /// The application is closing and unfinished tasks must exit.
    /// </summary>
    ApplicationShutdown
}

/// <summary>
/// Forward stop signals between existing execution entries without holding task tokens or executing tasks.
/// </summary>
public sealed class TaskStopService
{
    /// <summary>
    /// Protect the collection of activity stop callbacks.
    /// </summary>
    private readonly object _syncRoot = new();

    /// <summary>
    /// The stop callback is currently still running within its lifetime.
    /// </summary>
    private readonly Dictionary<long, StopRegistration> _registrations = [];

    /// <summary>
    /// Log stop callback exceptions to ensure that a single callback failure does not prevent other tasks from stopping.
    /// </summary>
    private readonly ILogger<TaskStopService> _logger;

    /// <summary>
    /// Generate an in-process unique ID for each stop callback.
    /// </summary>
    private long _nextRegistrationId;

    /// <summary>
    /// Create a stop signal forwarding service.
    /// </summary>
    public TaskStopService(ILogger<TaskStopService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Register a stop callback that is only valid during the current run lifetime.
    /// </summary>
    /// <param name="stopAction">Callback executed when a stop request is received. </param>
    /// <returns>Unregister the callback's registered handle immediately after release. </returns>
    public IDisposable Register(Action<TaskStopReason> stopAction)
    {
        ArgumentNullException.ThrowIfNull(stopAction);

        var id = Interlocked.Increment(ref _nextRegistrationId);
        var registration = new StopRegistration(this, id, stopAction);
        lock (_syncRoot)
        {
            _registrations.Add(id, registration);
        }

        return registration;
    }

    /// <summary>
    /// Send the same stop signal to all currently active runs.
    /// </summary>
    /// <param name="reason">The source of this stop request. </param>
    public void StopAll(TaskStopReason reason)
    {
        StopRegistration[] registrations;
        lock (_syncRoot)
        {
            registrations = [.. _registrations.Values];
        }

        foreach (var registration in registrations)
        {
            try
            {
                registration.Invoke(reason);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "An exception occurred while forwarding the task stop signal: {Message}", ex.Message);
            }
        }
    }

    /// <summary>
    /// Removes completed runs from the active collection.
    /// </summary>
    /// <param name="id">The unique identifier generated during registration. </param>
    private void Unregister(long id)
    {
        lock (_syncRoot)
        {
            _registrations.Remove(id);
        }
    }

    /// <summary>
    /// A releasable registration handle for a single stop callback.
    /// </summary>
    private sealed class StopRegistration : IDisposable
    {
        /// <summary>
        /// It is guaranteed that the stop callback will not be entered after the logout is completed.
        /// </summary>
        private readonly object _invokeGate = new();

        /// <summary>
        /// Register the associated stop signal service.
        /// </summary>
        private readonly TaskStopService _owner;

        /// <summary>
        /// The unique identifier of the current registration.
        /// </summary>
        private readonly long _id;

        /// <summary>
        /// Stop callback provided by the caller.
        /// </summary>
        private readonly Action<TaskStopReason> _stopAction;

        /// <summary>
        /// Prevent repeated release or callback being called again after release.
        /// </summary>
        private int _disposed;

        /// <summary>
        /// Create a stop callback registration handle.
        /// </summary>
        public StopRegistration(TaskStopService owner, long id, Action<TaskStopReason> stopAction)
        {
            _owner = owner;
            _id = id;
            _stopAction = stopAction;
        }

        /// <summary>
        /// Forward stop requests while registration is still valid.
        /// </summary>
        public void Invoke(TaskStopReason reason)
        {
            lock (_invokeGate)
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    _stopAction(reason);
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            lock (_invokeGate)
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    _owner.Unregister(_id);
                }
            }
        }
    }
}
