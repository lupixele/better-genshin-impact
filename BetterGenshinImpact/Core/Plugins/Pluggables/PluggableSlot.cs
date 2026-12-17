using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// A "slot" for pluggable capabilities: records registered implementations, user selections, failed implementations, and surviving instances.
/// When switching implementations, the old instance is decommissioned and in-progress calls are completed on the old instance before it is released.
/// </summary>
internal sealed class PluggableSlot
{
    /// <summary>
    /// Owning registry, used to create instances and report failures.
    /// </summary>
    private readonly PluggableRegistry _registry;

    /// <summary>
    /// Protect all states below. Only performs memory operations and does not create or release instances within the lock.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// Serialized instance creation: Only one model is loaded at the same time, and concurrent calls wait for the same instance.
    /// </summary>
    private readonly object _createGate = new();

    /// <summary>
    /// Registered implementations, built-in implementations are added when constructed, plug-in implementations are added when enabled.
    /// </summary>
    private readonly List<PluggableImplDescriptor> _implementations;

    /// <summary>
    /// Surviving instances, indexed by implementation ID.
    /// </summary>
    private readonly Dictionary<string, PluggableInstance> _instances = new(StringComparer.Ordinal);

    /// <summary>
    /// Implementation that fails when creating an instance. No more attempts are made until the user reselects or re-enables the plugin, and the default implementation is used instead.
    /// </summary>
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);

    /// <summary>
    /// The selection saved by the user, or null if not saved.
    /// </summary>
    private string? _selectedId;

    /// <summary>
    /// An agent with an unfixed implementation uses the most recently used implementation, and retires its instances when another implementation is used.
    /// </summary>
    private string? _activeId;

    /// <summary>
    /// Status version number. When the status changes during instance creation, the new instance is discarded and parsed again.
    /// </summary>
    private int _version;

    /// <summary>
    /// Create a slot.
    /// </summary>
    /// <param name="registry"> belongs to the registry. </param>
    /// <param name="descriptor">Pluggable capability. </param>
    /// <param name="builtins">Built-in implementations, exactly one is the default implementation. </param>
    /// <param name="selectedId">Save selections in configuration. </param>
    public PluggableSlot(PluggableRegistry registry, PluggableDescriptor descriptor,
        IReadOnlyList<PluggableImplDescriptor> builtins, string? selectedId)
    {
        _registry = registry;
        Descriptor = descriptor;
        _implementations = builtins.ToList();
        Default = _implementations.Single(i => i.IsDefault);
        _selectedId = string.IsNullOrEmpty(selectedId) ? null : selectedId;
    }

    /// <summary>
    /// Plugability.
    /// </summary>
    public PluggableDescriptor Descriptor { get; }

    /// <summary>
    /// Default implementation.
    /// </summary>
    public PluggableImplDescriptor Default { get; }

    /// <summary>
    /// Currently available implementations: built-ins first (default implementation first), plug-in implementations arranged by plug-in name.
    /// </summary>
    public IReadOnlyList<PluggableImplDescriptor> GetImplementations()
    {
        lock (_gate)
        {
            return _implementations
                .OrderBy(i => i.IsBuiltin ? 0 : 1)
                .ThenBy(i => i.IsDefault ? 0 : 1)
                .ThenBy(i => i.PluginName, StringComparer.CurrentCulture)
                .ThenBy(i => i.DisplayName, StringComparer.CurrentCulture)
                .ToList();
        }
    }

    /// <summary>
    /// Whether the specified implementation has been registered.
    /// </summary>
    public bool Contains(string implementationId)
    {
        lock (_gate)
        {
            return FindLocked(implementationId) is not null;
        }
    }

    /// <summary>
    /// The current selection status.
    /// </summary>
    public PluggableSelectionState GetSelection()
    {
        lock (_gate)
        {
            var saved = _selectedId is null ? null : FindLocked(_selectedId);
            var effective = ResolveLocked(null);
            return new PluggableSelectionState(
                Descriptor,
                _selectedId,
                saved,
                effective,
                _selectedId is not null && effective.Id != _selectedId,
                saved is not null && _failed.Contains(saved.Id));
        }
    }

    /// <summary>
    /// Change the selection and clear the failure record for this implementation. It takes effect the next time it is called.
    /// </summary>
    public void Select(string implementationId)
    {
        lock (_gate)
        {
            _failed.Remove(implementationId);
            _selectedId = implementationId;
            _version++;
        }
    }

    /// <summary>
    /// All instances are retired and recreated on the next call.
    /// </summary>
    public void Reset()
    {
        List<PluggableInstance> retired;
        lock (_gate)
        {
            retired = _instances.Values.ToList();
            _instances.Clear();
            _activeId = null;
            _version++;
        }

        foreach (var instance in retired)
        {
            instance.Retire();
        }
    }

    /// <summary>
    /// Registers plugin-provided implementations and clears their previous failure records. The caller has checked that the identifiers are not duplicated.
    /// </summary>
    public void Add(IReadOnlyList<PluggableImplDescriptor> implementations)
    {
        lock (_gate)
        {
            _implementations.AddRange(implementations);
            foreach (var implementation in implementations)
            {
                _failed.Remove(implementation.Id);
            }

            _version++;
        }
    }

    /// <summary>
    /// Removes all implementations of the specified plugins and retires their instances.
    /// </summary>
    /// <returns>Returns null if there is no implementation of the plug-in; otherwise, returns the completed tasks released by each instance. </returns>
    public IReadOnlyList<Task>? RemovePlugin(string pluginId)
    {
        List<PluggableInstance> retired = [];
        lock (_gate)
        {
            var removed = _implementations.RemoveAll(i => i.PluginId == pluginId);
            foreach (var (id, instance) in _instances.ToList())
            {
                if (instance.Implementation.PluginId == pluginId)
                {
                    _instances.Remove(id);
                    retired.Add(instance);
                }
            }

            if (removed == 0 && retired.Count == 0)
            {
                return null;
            }

            _failed.RemoveWhere(id => id.StartsWith(pluginId + ".", StringComparison.Ordinal));
            _version++;
        }

        foreach (var instance in retired)
        {
            instance.Retire();
        }

        return retired.Select(i => i.Released).ToList();
    }

    /// <summary>
    /// Apply for a lease for a call: Determine the implementation by selection, create an instance if there is no instance.
    /// If the plug-in implementation fails to be created, it will be recorded as a failure and the default implementation will be used instead; if the default implementation fails to be created, the exception will be thrown as usual.
    /// </summary>
    /// <param name="pinnedId">Fixed implementation identifier, null means selected by user. </param>
    public PluggableLease Acquire(string? pinnedId)
    {
        while (true)
        {
            // 1. Analyze and implement within the lock, and obtain the lease directly when there is an instance
            PluggableImplDescriptor implementation;
            PluggableInstance? replaced = null;
            PluggableLease? lease = null;
            int version;
            lock (_gate)
            {
                implementation = ResolveLocked(pinnedId);
                if (pinnedId is null && _activeId != implementation.Id)
                {
                    // Switched to a new implementation: the instance of the previous implementation is retired and released after the ongoing call ends
                    if (_activeId is not null && _instances.Remove(_activeId, out var previous))
                    {
                        replaced = previous;
                    }

                    _activeId = implementation.Id;
                }

                if (_instances.TryGetValue(implementation.Id, out var existing))
                {
                    lease = existing.TryAcquire();
                }

                version = _version;
            }

            replaced?.Retire();
            if (lease is not null)
            {
                return lease;
            }

            // 2. Create instances serially. Creation may take time (loading the model), and no state lock is held during this period
            Exception? failure = null;
            lock (_createGate)
            {
                lock (_gate)
                {
                    if (_version != version)
                    {
                        continue;
                    }

                    // While waiting for the lock to be created, other calls may have already created the instance.
                    if (_instances.TryGetValue(implementation.Id, out var created) && created.TryAcquire() is { } createdLease)
                    {
                        return createdLease;
                    }
                }

                PluggableInstance? instance = null;
                try
                {
                    instance = new PluggableInstance(implementation, _registry.CreateInstance(implementation, []), _registry.Logger);
                }
                catch (Exception e) when (!implementation.IsDefault)
                {
                    lock (_gate)
                    {
                        _failed.Add(implementation.Id);
                        _version++;
                    }

                    failure = e;
                }

                if (instance is not null)
                {
                    lock (_gate)
                    {
                        if (_version == version && ResolveLocked(pinnedId).Id == implementation.Id)
                        {
                            _instances[implementation.Id] = instance;
                            return instance.TryAcquire()!;
                        }
                    }

                    // Implementation removed or selection changed during creation: discard new instance, reparse
                    instance.Retire();
                }
            }

            // 3. Report failure outside the lock (will trigger interface refresh), and then press the selection after fallback to try again
            if (failure is not null)
            {
                _registry.OnCreateFailed(implementation, failure);
            }
        }
    }

    /// <summary>
    /// Creates a standalone instance based on the current selection, without registering it to a slot. When the creation fails, the exception is thrown as usual and does not affect the global selection.
    /// </summary>
    /// <param name="args">Supplementary or overridden construction parameters. </param>
    public object CreateDetached(object[] args)
    {
        PluggableImplDescriptor implementation;
        lock (_gate)
        {
            implementation = ResolveLocked(null);
        }

        try
        {
            return _registry.CreateInstance(implementation, args);
        }
        catch (Exception e)
        {
            _registry.OnCallFailed(implementation, e);
            throw;
        }
    }

    /// <summary>
    /// Resolve the actual implementation used: use the specified or saved implementation if it is available and does not fail, otherwise use the default implementation.
    /// </summary>
    private PluggableImplDescriptor ResolveLocked(string? requestedId)
    {
        var id = requestedId ?? _selectedId;
        if (id is not null && !_failed.Contains(id) && FindLocked(id) is { } found)
        {
            return found;
        }

        return Default;
    }

    /// <summary>
    /// Find registered implementations by identifier.
    /// </summary>
    private PluggableImplDescriptor? FindLocked(string implementationId)
        => _implementations.FirstOrDefault(i => i.Id == implementationId);
}
