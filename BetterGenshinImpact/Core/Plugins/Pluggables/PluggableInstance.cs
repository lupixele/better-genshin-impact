using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// An instance of an implementation and the number of calls (leases) in progress on it.
/// After the instance is retired, it will no longer accept new leases. The instance will be released when the last lease is returned, ensuring that ongoing calls will not encounter released objects.
/// </summary>
internal sealed class PluggableInstance(PluggableImplDescriptor implementation, object target, ILogger logger)
{
    /// <summary>
    /// Protect lease counts and retirement markers.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// Completed when the instance release is complete, waiting for when deactivating the plugin.
    /// </summary>
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The number of calls in progress.
    /// </summary>
    private int _leases;

    /// <summary>
    /// Whether it has been retired.
    /// </summary>
    private bool _retired;

    /// <summary>
    /// The implementation corresponding to the instance.
    /// </summary>
    public PluggableImplDescriptor Implementation { get; } = implementation;

    /// <summary>
    /// Implement the object itself.
    /// </summary>
    public object Target { get; } = target;

    /// <summary>
    /// The instance releases the completed task.
    /// </summary>
    public Task Released => _released.Task;

    /// <summary>
    /// Apply for a lease; returns null if the instance has been retired.
    /// </summary>
    public PluggableLease? TryAcquire()
    {
        lock (_gate)
        {
            if (_retired)
            {
                return null;
            }

            _leases++;
            return new PluggableLease(this);
        }
    }

    /// <summary>
    /// Returns a lease; releases the instance when it is retired and has no lease. Only called by <see cref="PluggableLease"/>.
    /// </summary>
    public void Release()
    {
        bool dispose;
        lock (_gate)
        {
            _leases--;
            dispose = _retired && _leases == 0;
        }

        if (dispose)
        {
            DisposeTarget();
        }
    }

    /// <summary>
    /// Retirement: no longer accepts new leases, releases immediately when no calls are in progress. Repeated calls have no side effects.
    /// </summary>
    public void Retire()
    {
        bool dispose;
        lock (_gate)
        {
            if (_retired)
            {
                return;
            }

            _retired = true;
            dispose = _leases == 0;
        }

        if (dispose)
        {
            DisposeTarget();
        }
    }

    /// <summary>
    /// Release the implementation object. Release failures are only logged and do not affect the caller.
    /// </summary>
    private void DisposeTarget()
    {
        try
        {
            switch (Target)
            {
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
                case IAsyncDisposable asyncDisposable:
                    // Only instances that implement asynchronous release are released in the background, and are marked as completed after the release is completed.
                    _ = DisposeAsyncCore(asyncDisposable);
                    return;
            }
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to release instance of pluggable implementation {Id}", Implementation.Id);
        }

        _released.TrySetResult();
    }

    /// <summary>
    /// Asynchronously releases the implementation object and marks completion.
    /// </summary>
    private async Task DisposeAsyncCore(IAsyncDisposable asyncDisposable)
    {
        try
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to release instance of pluggable implementation {Id}", Implementation.Id);
        }
        finally
        {
            _released.TrySetResult();
        }
    }
}

/// <summary>
/// The lease held by a call is returned to the instance when released. Repeated release without side effects.
/// </summary>
internal sealed class PluggableLease(PluggableInstance instance) : IDisposable
{
    /// <summary>
    /// Has it been returned?
    /// </summary>
    private int _disposed;

    /// <summary>
    /// The instance used in this call.
    /// </summary>
    public PluggableInstance Instance { get; } = instance;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Instance.Release();
        }
    }
}
