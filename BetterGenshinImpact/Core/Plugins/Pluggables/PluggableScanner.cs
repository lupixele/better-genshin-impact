using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Plugins.Pluggables;

/// <summary>
/// Scan the assembly for pluggable capabilities and implementations and verify them as per Docs/design/plugin-system.md section 8.6.
/// Verification failure throws <see cref="InvalidOperationException"/>: The main assembly fails directly at startup, and the plug-in only fails to load the plug-in.
/// </summary>
internal static partial class PluggableScanner
{
    /// <summary>
    /// Scan for interfaces with <see cref="PluggableAttribute"/>.
    /// </summary>
    /// <param name="assemblies">Main assembly. </param>
    public static IReadOnlyList<PluggableDescriptor> ScanContracts(IEnumerable<Assembly> assemblies)
    {
        var result = new List<PluggableDescriptor>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in assemblies.SelectMany(a => GetTypes(a, strict: false)))
        {
            if (!type.IsInterface || type.GetCustomAttribute<PluggableAttribute>(inherit: false) is not { } info)
            {
                continue;
            }

            if (!NameRegex().IsMatch(info.Id))
            {
                throw new InvalidOperationException($"Pluggable capability identifier {info.Id} is not lowercase snake_case: {type.FullName}.");
            }

            if (!ids.Add(info.Id))
            {
                throw new InvalidOperationException($"Pluggable capability identifier {info.Id} Duplicate declaration: {type.FullName}.");
            }

            ValidateContract(type);
            result.Add(new PluggableDescriptor(info.Id, info.DisplayName, info.Description, type));
        }

        return result;
    }

    /// <summary>
    /// Scan for implementation classes with <see cref="PluggableImplAttribute"/>.
    /// </summary>
    /// <param name="assembly">Main assembly or plug-in assembly. </param>
    /// <param name="contracts">Known pluggability, indexed by interface. </param>
    /// <param name="pluginId">Plugin ID, main assembly is null. </param>
    /// <param name="pluginName">Plugin name, main assembly is null. </param>
    /// <param name="services">The service container of the plug-in, the main assembly is null. </param>
    public static IReadOnlyList<PluggableImplDescriptor> ScanImplementations(Assembly assembly,
        IReadOnlyDictionary<Type, PluggableDescriptor> contracts, string? pluginId, string? pluginName,
        IServiceProvider? services)
    {
        var result = new List<PluggableImplDescriptor>();
        // If there is a type in the plug-in assembly that fails to load, it means that it is incompatible with the current main program. An error will be reported directly without skipping.
        foreach (var type in GetTypes(assembly, strict: pluginId is not null))
        {
            if (type.GetCustomAttribute<PluggableImplAttribute>(inherit: false) is not { } info)
            {
                continue;
            }

            if (!type.IsClass || type.IsAbstract)
            {
                throw new InvalidOperationException($"Pluggable implementations must be non-abstract classes: {type.FullName}.");
            }

            var implemented = type.GetInterfaces().Where(contracts.ContainsKey).ToList();
            if (implemented.Count != 1)
            {
                throw new InvalidOperationException($"A pluggable implementation must and can only implement one pluggable capability interface, currently there are {implemented.Count}: {type.FullName}.");
            }

            if (!NameRegex().IsMatch(info.Name))
            {
                throw new InvalidOperationException($"Pluggable implementation name {info.Name} is not lowercase snake_case: {type.FullName}.");
            }

            if (pluginId is not null && info.IsDefault)
            {
                throw new InvalidOperationException($"The implementation in the plugin cannot be set as the default implementation: {type.FullName}.");
            }

            if (type.GetConstructors().Length == 0)
            {
                throw new InvalidOperationException($"Pluggable implementations must have public constructor: {type.FullName}.");
            }

            var contract = contracts[implemented[0]];
            result.Add(new PluggableImplDescriptor(
                $"{pluginId ?? "builtin"}.{info.Name}",
                contract.Id,
                info.DisplayName,
                info.Description,
                type,
                info.IsDefault,
                pluginId,
                pluginName) { Services = services });
        }

        return result;
    }

    /// <summary>
    /// Verification interface rules (Section 7.5 Rules 1 and 2): public, only methods, return type cannot be ValueTask or IAsyncEnumerable.
    /// The agent needs to know when each call ends so it can safely release the old instance after the switch.
    /// </summary>
    private static void ValidateContract(Type contract)
    {
        if (!contract.IsVisible || contract.ContainsGenericParameters)
        {
            throw new InvalidOperationException($"Pluggable capabilities must be public non-generic interfaces: {contract.FullName}.");
        }

        foreach (var type in contract.GetInterfaces().Prepend(contract))
        {
            if (type.GetProperties().Length > 0 || type.GetEvents().Length > 0)
            {
                throw new InvalidOperationException($"A pluggable capability interface can only contain methods and cannot have properties or events: {type.FullName}.");
            }

            foreach (var method in type.GetMethods())
            {
                var returnType = method.ReturnType;
                var definition = returnType.IsGenericType ? returnType.GetGenericTypeDefinition() : null;
                if (returnType == typeof(ValueTask) || definition == typeof(ValueTask<>) || definition == typeof(IAsyncEnumerable<>))
                {
                    throw new InvalidOperationException(
                        $"The method of the pluggable capability interface cannot return {returnType.Name}, please use Task or Task<T> instead: {type.FullName}.{method.Name}.");
                }
            }
        }
    }

    /// <summary>
    /// Read the type in the assembly.
    /// </summary>
    /// <param name="assembly">Assembly. </param>
    /// If <param name="strict"> is true, an exception will be thrown if a type fails to load; otherwise, the type that cannot be loaded will be skipped. </param>
    private static IEnumerable<Type> GetTypes(Assembly assembly, bool strict)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            if (strict)
            {
                throw new InvalidOperationException(
                    $"assembly{assembly.GetName().Name}Some types cannot be loaded:{e.LoaderExceptions.FirstOrDefault()?.Message}", e);
            }

            return e.Types.OfType<Type>();
        }
    }

    /// <summary>
    /// Rules for pluggable capability identifiers and implementation names: lowercase snake_case.
    /// </summary>
    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex NameRegex();
}
