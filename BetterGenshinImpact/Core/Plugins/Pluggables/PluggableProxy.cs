using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// The proxy for the pluggable capability interface is implemented by <see cref="DispatchProxy"/> generating the interface at runtime.
/// Each call applies for a lease to the slot and executes it on the current instance. The lease is returned after the call ends (when Task is returned, the task is completed).
/// </summary>
/// <remarks>
/// DispatchProxy requires that the proxy class is not sealed and has a no-argument constructor.
/// </remarks>
internal class PluggableProxy : DispatchProxy
{
    /// <summary>
    /// Owning registry, used to report call failures.
    /// </summary>
    private PluggableRegistry _registry = null!;

    /// <summary>
    /// Pluggable capability slot.
    /// </summary>
    private PluggableSlot _slot = null!;

    /// <summary>
    /// Fixed implementation identifier, null means selected by user.
    /// </summary>
    private string? _pinnedId;

    /// <summary>
    /// Create a proxy for the pluggable capability interface.
    /// </summary>
    /// <param name="contract">Pluggable capability interface. </param>
    /// <param name="registry"> belongs to the registry. </param>
    /// <param name="slot">Slots for pluggable capabilities. </param>
    /// <param name="pinnedId">Fixed implementation identifier, null means selected by user. </param>
    public static object Create(Type contract, PluggableRegistry registry, PluggableSlot slot, string? pinnedId)
    {
        var proxy = DispatchProxy.Create(contract, typeof(PluggableProxy));
        var dispatcher = (PluggableProxy)proxy;
        dispatcher._registry = registry;
        dispatcher._slot = slot;
        dispatcher._pinnedId = pinnedId;
        return proxy;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var lease = _slot.Acquire(_pinnedId);
        object? result;
        try
        {
            result = targetMethod.Invoke(lease.Instance.Target, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            // After unpacking the reflection, the exception seen by the caller is the same as when calling the implementation directly.
            lease.Dispose();
            _registry.OnCallFailed(lease.Instance.Implementation, e.InnerException);
            ExceptionDispatchInfo.Throw(e.InnerException);
            throw;
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        if (result is Task task)
        {
            // Return the original task object to maintain the return type; return the lease after the task is completed to ensure that the instance is not released during the asynchronous call
            task.ContinueWith(static (completed, state) =>
                {
                    var (registry, completedLease) = ((PluggableRegistry, PluggableLease))state!;
                    completedLease.Dispose();
                    if (completed.Exception?.InnerException is { } inner)
                    {
                        registry.OnCallFailed(completedLease.Instance.Implementation, inner);
                    }
                }, (_registry, lease), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return task;
        }

        lease.Dispose();
        return result;
    }
}
