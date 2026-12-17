using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Independent task registry. At startup, the program set is scanned for classes with <see cref="SoloTaskInfoAttribute"/>, and descriptors are generated after verification.
/// Independent task pages, multiple instances, task plans and one-stop tasks are all obtained from here.
/// </summary>
public sealed partial class SoloTaskRegistry
{
    /// <summary>
    /// Descriptor indexed by task ID.
    /// </summary>
    private readonly Dictionary<string, SoloTaskDescriptor> _byId = new(StringComparer.Ordinal);

    /// <summary>
    /// Descriptor indexed by task implementation type.
    /// </summary>
    private readonly Dictionary<Type, SoloTaskDescriptor> _byType = [];

    /// <summary>
    /// All registered tasks, arranged by Order.
    /// </summary>
    public IReadOnlyList<SoloTaskDescriptor> All { get; }

    /// <summary>
    /// Scan the specified assembly and create a registry. When loading plug-ins in the future, just append the plug-in assembly to the list.
    /// </summary>
    /// <param name="assemblies">The assembly to be scanned. </param>
    /// <exception cref="InvalidOperationException">The mission statement does not comply with the contract. </exception>
    public SoloTaskRegistry(IEnumerable<Assembly> assemblies)
    {
        var settingsViewModels = new HashSet<Type>();
        foreach (var type in assemblies.SelectMany(GetLoadableTypes))
        {
            var info = type.GetCustomAttribute<SoloTaskInfoAttribute>();
            if (info is null)
            {
                continue;
            }

            var descriptor = CreateDescriptor(type, info);
            if (!_byId.TryAdd(descriptor.TaskId, descriptor))
            {
                throw new InvalidOperationException($"Independent task ID {descriptor.TaskId} Duplicate registration: {type.FullName}.");
            }

            if (descriptor.SettingsViewModelType is { } vmType && !settingsViewModels.Add(vmType))
            {
                throw new InvalidOperationException($"Set up VM {vmType.Name} to be bound by multiple independent tasks.");
            }

            _byType[type] = descriptor;
        }

        // Order also determines the order of grouping (agreed to group by hundreds), and the menu is segmented in this order.
        All = _byId.Values
            .OrderBy(d => d.Order)
            .ThenBy(d => d.TaskId, StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// Get descriptors by task ID.
    /// </summary>
    /// <param name="taskId">Task ID. </param>
    /// <returns>Descriptor. </returns>
    /// <exception cref="KeyNotFoundException">The task is not registered. </exception>
    public SoloTaskDescriptor Get(string taskId)
        => _byId.TryGetValue(taskId, out var descriptor)
            ? descriptor
            : throw new KeyNotFoundException($"Unregistered independent tasks {taskId}.");

    /// <summary>
    /// Try to get the descriptor by task ID.
    /// </summary>
    /// <param name="taskId">Task ID. </param>
    /// <param name="descriptor">The descriptor found. </param>
    /// <returns> Found or not. </returns>
    public bool TryGet(string? taskId, out SoloTaskDescriptor descriptor)
    {
        if (taskId is not null && _byId.TryGetValue(taskId, out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    /// <summary>
    /// Find descriptors by task implementation type; returns null for unattributed classes.
    /// </summary>
    /// <param name="taskType">Task implementation type. </param>
    /// <returns> descriptor or null. </returns>
    public SoloTaskDescriptor? FindByType(Type taskType) => _byType.GetValueOrDefault(taskType);

    /// <summary>
    /// Returns the task display name; returns the identity itself if not registered.
    /// </summary>
    /// <param name="taskId">Task ID. </param>
    /// <returns>Display name. </returns>
    public string GetDisplayName(string? taskId)
        => TryGet(taskId, out var descriptor) ? descriptor.DisplayName : taskId ?? string.Empty;

    /// <summary>
    /// Returns the tasks available for the specified entry.
    /// </summary>
    /// <param name="scope">Run the portal. </param>
    /// <returns>Descriptors arranged in groups and order. </returns>
    public IEnumerable<SoloTaskDescriptor> GetByScope(SoloTaskScopes scope) => All.Where(d => d.Scopes.HasFlag(scope));

    /// <summary>
    /// Verify task type and create descriptor.
    /// </summary>
    private static SoloTaskDescriptor CreateDescriptor(Type type, SoloTaskInfoAttribute info)
    {
        if (!TaskIdRegex().IsMatch(info.Id))
        {
            throw new InvalidOperationException($"Standalone task ID {info.Id} does not comply with snake_case rule: {type.FullName}.");
        }

        if (type.IsAbstract || type.IsGenericTypeDefinition)
        {
            throw new InvalidOperationException($"Standalone task {info.Id} cannot be an abstract class or open generic: {type.FullName}.");
        }

        var contracts = type.GetInterfaces()
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISoloTask<,>))
            .ToArray();
        if (contracts.Length != 1)
        {
            throw new InvalidOperationException($"Independent task {info.Id} must implement exactly one ISoloTask <TParam, TData>: {type.FullName}.");
        }

        var constructors = type.GetConstructors();
        if (constructors.Length != 1 || constructors[0].GetParameters().All(p => p.ParameterType != typeof(GameRuntime)))
        {
            throw new InvalidOperationException($"Standalone task {info.Id} must have only one public constructor that accepts a GameRuntime: {type.FullName}.");
        }

        var arguments = contracts[0].GetGenericArguments();
        return new SoloTaskDescriptor(type, info, arguments[0], arguments[1],
            type.GetCustomAttribute<SoloTaskSettingsViewAttribute>(), constructors[0]);
    }

    /// <summary>
    /// Read the loadable types in the assembly and skip some types if they fail to load.
    /// </summary>
    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.OfType<Type>();
        }
    }

    /// <summary>
    /// Task identification rules: lowercase snake_case; plug-in tasks are {pluginId}.{name}.
    /// </summary>
    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)?$")]
    private static partial Regex TaskIdRegex();
}
