using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// The assembly loading context of a single plug-in is not recyclable. The assemblies that the main program can provide are all given to the default context.
/// Ensure that IOcrService, Mat and other types are the same type between the plug-in and the main program; dependencies that the main program does not have are loaded from the plug-in directory.
/// The reasons for non-recyclability are explained in Section 10.4 of Docs/design/plugin-system.md.
/// </summary>
internal sealed class PluginLoadContext(string pluginId, string entryPath, HostAssemblyResolver host)
    : AssemblyLoadContext($"plugin:{pluginId}", isCollectible: false)
{
    /// <summary>
    /// Resolve private dependencies by plugin's deps.json.
    /// </summary>
    private readonly AssemblyDependencyResolver _resolver = new(entryPath);

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // BetterGI, OpenCvSharp, WPF-UI, etc. return null and are loaded by the default context (loaded from the single-file package when publishing a single file)
        if (host.CanResolve(assemblyName))
        {
            return null;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    /// <inheritdoc />
    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }
}

/// <summary>
/// Determine whether the main program (default loading context) can provide an assembly. Does not rely on disk files: When publishing a single file, the assembly of the main program is in a single file package.
/// </summary>
internal sealed class HostAssemblyResolver
{
    /// <summary>
    /// Cache judgment results by assembly simple name.
    /// </summary>
    private readonly ConcurrentDictionary<string, bool> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the default context can load the assembly.
    /// </summary>
    public bool CanResolve(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not { } name)
        {
            return false;
        }

        return _cache.GetOrAdd(name, static simpleName =>
        {
            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(simpleName));
                return true;
            }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                return false;
            }
        });
    }
}
