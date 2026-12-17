using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// Pluggable Capabilities Registry: Saves all pluggable capabilities, registered implementations, and user selections, and provides a proxy for each pluggable capability.
/// The built-in implementation scans the main assembly for registration at construction time; the plug-in implementation is registered by the PluginManager when the plug-in is enabled and removed when it is deactivated.
/// </summary>
/// <remarks>
/// The internal type of the host does not promise compatibility, and plug-ins should not be used; plug-ins and business codes are operated through <see cref="Pluggable"/>.
/// Any thread can read and call; registration and removal are only performed by the PluginManager in the interface thread.
/// </remarks>
public sealed class PluggableRegistry
{
    /// <summary>
    /// Slot indexed by interface.
    /// </summary>
    private readonly Dictionary<Type, PluggableSlot> _slotsByType = [];

    /// <summary>
    /// Slot indexed by pluggability ID.
    /// </summary>
    private readonly Dictionary<string, PluggableSlot> _slotsById = new(StringComparer.Ordinal);

    /// <summary>
    /// Created proxies, indexed by interface and fixed implementation ID.
    /// </summary>
    private readonly ConcurrentDictionary<(Type Contract, string? ImplementationId), object> _proxies = new();

    /// <summary>
    /// Save the selected configuration.
    /// </summary>
    private readonly PluginConfig _config;

    /// <summary>
    /// log. The registry is created before the service container is built and obtained when it is used for the first time.
    /// </summary>
    private ILogger? _logger;

    /// <summary>
    /// The service container of the main program is obtained when the instance is created for the first time.
    /// </summary>
    private IServiceProvider? _services;

    /// <summary>
    /// Scans the main assembly for pluggable capabilities and built-in implementations, and reads saved selections.
    /// </summary>
    /// <param name="assemblies">Main assembly. </param>
    /// <param name="config">Plug-in configuration. </param>
    /// <exception cref="InvalidOperationException">Declarations of pluggable capabilities or implementations do not comply with the rules. </exception>
    public PluggableRegistry(IEnumerable<Assembly> assemblies, PluginConfig config)
    {
        _config = config;
        var assemblyList = assemblies.ToList();
        var descriptors = PluggableScanner.ScanContracts(assemblyList);
        var contracts = descriptors.ToDictionary(d => d.ContractType);
        var builtins = assemblyList
            .SelectMany(a => PluggableScanner.ScanImplementations(a, contracts, null, null, null))
            .ToList();
        var saved = config.Selections
            .Where(s => !string.IsNullOrEmpty(s.PluggableId))
            .GroupBy(s => s.PluggableId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().ImplementationId, StringComparer.Ordinal);

        foreach (var descriptor in descriptors)
        {
            var implementations = builtins.Where(i => i.PluggableId == descriptor.Id).ToList();
            var defaultCount = implementations.Count(i => i.IsDefault);
            if (defaultCount != 1)
            {
                throw new InvalidOperationException($"Pluggable capability {descriptor.Id} must have exactly one default implementation, currently there are {defaultCount}.");
            }

            if (implementations.GroupBy(i => i.Id).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
            {
                throw new InvalidOperationException($"Pluggable implementation flag {duplicate.Key} Duplicate.");
            }

            var slot = new PluggableSlot(this, descriptor, implementations, saved.GetValueOrDefault(descriptor.Id));
            _slotsByType[descriptor.ContractType] = slot;
            _slotsById[descriptor.Id] = slot;
        }

        All = descriptors.OrderBy(d => d.Id, StringComparer.Ordinal).ToList().AsReadOnly();
    }

    /// <summary>
    /// All pluggable capabilities, arranged by identification.
    /// </summary>
    public IReadOnlyList<PluggableDescriptor> All { get; }

    /// <summary>
    /// Triggered when the implementation fails, selection changes, instance reconstruction or creation fails, and is called on the thread that initiates the change.
    /// </summary>
    public event EventHandler<PluggableChangedEventArgs>? Changed;

    /// <summary>
    /// Triggered when a binary incompatibility occurs in the plug-in implementation. It is called on the error thread to allow the PluginManager to deactivate the plug-in.
    /// </summary>
    internal event EventHandler<PluggableIncompatibleEventArgs>? Incompatible;

    /// <summary>
    /// log. The log of the main program is taken by default and can be replaced during testing.
    /// </summary>
    internal ILogger Logger
    {
        get => _logger ??= App.GetLogger<PluggableRegistry>();
        set => _logger = value;
    }

    /// <summary>
    /// A service container that parses built-in implementation construction parameters. The service container of the main program is taken by default and can be replaced during testing.
    /// </summary>
    internal IServiceProvider Services
    {
        get => _services ??= App.ServiceProvider;
        set => _services = value;
    }

    /// <summary>
    /// Register each pluggable capability interface as a singleton proxy, and classes in the service container can directly inject the interface.
    /// </summary>
    public void RegisterProxies(IServiceCollection services)
    {
        foreach (var descriptor in All)
        {
            var contract = descriptor.ContractType;
            services.AddSingleton(contract, _ => GetProxy(contract));
        }
    }

    /// <summary>
    /// Get a pluggable capable agent.
    /// </summary>
    public object GetProxy(Type contract) => GetProxy(contract, null);

    /// <summary>
    /// Get a pluggable capable agent.
    /// </summary>
    public T GetProxy<T>() where T : class => (T)GetProxy(typeof(T), null);

    /// <summary>
    /// Gets a proxy that always uses the specified implementation; falls back to the default implementation when that implementation is unavailable.
    /// </summary>
    public T GetProxy<T>(string implementationId) where T : class => (T)GetProxy(typeof(T), implementationId);

    /// <summary>
    /// Currently available implementations: built-ins first, plugin implementations arranged by plugin name.
    /// </summary>
    public IReadOnlyList<PluggableImplDescriptor> GetImplementations(string pluggableId)
        => GetSlot(pluggableId).GetImplementations();

    /// <summary>
    /// The current selection status.
    /// </summary>
    public PluggableSelectionState GetSelection(string pluggableId) => GetSlot(pluggableId).GetSelection();

    /// <summary>
    /// The current selection status.
    /// </summary>
    public PluggableSelectionState GetSelection<T>() where T : class => GetSlot(typeof(T)).GetSelection();

    /// <summary>
    /// Obtains a description of pluggable capabilities by interface for creating selection controls in the function's own settings interface.
    /// </summary>
    public PluggableDescriptor GetDescriptor<T>() where T : class => GetSlot(typeof(T)).Descriptor;

    /// <summary>
    /// Change selections and save to configuration. The next call takes effect and the old instance is released after the ongoing call ends. Should be called on the interface thread.
    /// </summary>
    /// <exception cref="ArgumentException">The implementation is currently not registered. </exception>
    public void Select(string pluggableId, string implementationId)
    {
        var slot = GetSlot(pluggableId);
        if (!slot.Contains(implementationId))
        {
            throw new ArgumentException($"Implementation {implementationId} is currently unavailable.", nameof(implementationId));
        }

        slot.Select(implementationId);
        var existing = _config.Selections.FirstOrDefault(s => s.PluggableId == pluggableId);
        if (existing is null)
        {
            _config.Selections.Add(new PluggableSelection { PluggableId = pluggableId, ImplementationId = implementationId });
        }
        else
        {
            existing.ImplementationId = implementationId;
        }

        Logger.LogInformation("{Pluggable} Use {Implementation} instead", slot.Descriptor.DisplayName, implementationId);
        RaiseChanged(pluggableId);
    }

    /// <summary>
    /// Have the current instance released at the end of the ongoing call and recreated on the next call.
    /// </summary>
    public void Reset<T>() where T : class
    {
        var slot = GetSlot(typeof(T));
        slot.Reset();
        RaiseChanged(slot.Descriptor.Id);
    }

    /// <summary>
    /// Creates an independent instance based on the current selection and the caller is responsible for releasing it.
    /// </summary>
    /// <param name="args">Supplementary or overridden construction parameters. </param>
    public T CreateDetached<T>(object[] args) where T : class => (T)GetSlot(typeof(T)).CreateDetached(args);

    /// <summary>
    /// Scan plug-in assemblies and register their implementations. First verify the entire implementation and then register it. If the verification fails, no implementation will be registered.
    /// </summary>
    /// <param name="pluginId">Plug-in ID, used as the prefix of the implementation ID. </param>
    /// <param name="pluginName">Plug-in name, used to display the source. </param>
    /// <param name="assembly">Plug-in entry assembly. </param>
    /// <param name="services">The service container of the plug-in. </param>
    /// <returns>Registration implementation. </returns>
    /// <exception cref="InvalidOperationException">The implementation statement does not comply with the rules or the identifier is duplicated. </exception>
    internal IReadOnlyList<PluggableImplDescriptor> AddPluginAssembly(string pluginId, string pluginName, Assembly assembly,
        IServiceProvider services)
    {
        var contracts = _slotsByType.ToDictionary(kv => kv.Key, kv => kv.Value.Descriptor);
        var implementations = PluggableScanner.ScanImplementations(assembly, contracts, pluginId, pluginName, services);
        var groups = implementations.GroupBy(i => i.PluggableId).ToList();
        foreach (var implementation in implementations)
        {
            if (implementations.Count(i => i.Id == implementation.Id) > 1 || _slotsById[implementation.PluggableId].Contains(implementation.Id))
            {
                throw new InvalidOperationException($"Pluggable implementation flag {implementation.Id} Duplicate.");
            }
        }

        foreach (var group in groups)
        {
            _slotsById[group.Key].Add(group.ToList());
            RaiseChanged(group.Key);
        }

        return implementations;
    }

    /// <summary>
    /// Remove all implementations of the plug-in, and roll back the affected pluggability capabilities; wait for all calls on instances of these implementations to end and be released.
    /// </summary>
    internal async Task RemovePluginAsync(string pluginId)
    {
        var released = new List<Task>();
        foreach (var slot in _slotsById.Values)
        {
            if (slot.RemovePlugin(pluginId) is { } tasks)
            {
                released.AddRange(tasks);
                RaiseChanged(slot.Descriptor.Id);
            }
        }

        await Task.WhenAll(released);
    }

    /// <summary>
    /// Create an instance of the implementation, and the construction parameters are parsed from the service container corresponding to the implementation, <paramref name="args"/> supplemented or overridden.
    /// </summary>
    internal object CreateInstance(PluggableImplDescriptor implementation, object[] args)
    {
        return ActivatorUtilities.CreateInstance(implementation.Services ?? Services, implementation.ImplementationType, args);
    }

    /// <summary>
    /// The plug-in implementation fails to create an instance: the log is recorded and the interface displays a rollback; when the binary is incompatible, the plug-in is notified to be deactivated.
    /// </summary>
    internal void OnCreateFailed(PluggableImplDescriptor implementation, Exception exception)
    {
        Logger.LogError(exception, "Creation of {Implementation} failed, {Pluggable} temporarily uses the default implementation.",
            implementation.Id, implementation.PluggableId);
        ReportIfIncompatible(implementation, exception);
        RaiseChanged(implementation.PluggableId);
    }

    /// <summary>
    /// Exceptions are thrown when calling the implementation: ordinary exceptions are handled by the caller as usual, and the plug-in is only notified to deactivate when the plug-in is binary incompatible.
    /// </summary>
    internal void OnCallFailed(PluggableImplDescriptor implementation, Exception exception)
        => ReportIfIncompatible(implementation, exception);

    /// <summary>
    /// Triggered when a binary incompatibility occurs in the plug-in implementation <see cref="Incompatible"/>.
    /// </summary>
    private void ReportIfIncompatible(PluggableImplDescriptor implementation, Exception exception)
    {
        if (implementation.PluginId is { } pluginId && BinaryCompatibility.IsIncompatible(exception))
        {
            Logger.LogError(exception, "Plugin {Plugin} is incompatible with the current version of BetterGI", pluginId);
            Incompatible?.Invoke(this, new PluggableIncompatibleEventArgs(pluginId, exception));
        }
    }

    /// <summary>
    /// Get or create a proxy.
    /// </summary>
    private object GetProxy(Type contract, string? implementationId)
    {
        var slot = GetSlot(contract);
        return _proxies.GetOrAdd((contract, implementationId),
            key => PluggableProxy.Create(key.Contract, this, slot, key.ImplementationId));
    }

    /// <summary>
    /// Get slots by interface.
    /// </summary>
    private PluggableSlot GetSlot(Type contract)
        => _slotsByType.TryGetValue(contract, out var slot)
            ? slot
            : throw new InvalidOperationException($"{contract.FullName}It is not a pluggable capability interface and lacks the [Pluggable] feature.");

    /// <summary>
    /// Get the slot by the logo.
    /// </summary>
    private PluggableSlot GetSlot(string pluggableId)
        => _slotsById.TryGetValue(pluggableId, out var slot)
            ? slot
            : throw new KeyNotFoundException($"Plugability capability {pluggableId} not declared.");

    /// <summary>
    /// Trigger <see cref="Changed"/>.
    /// </summary>
    private void RaiseChanged(string pluggableId) => Changed?.Invoke(this, new PluggableChangedEventArgs(pluggableId));
}
