using System;
using BetterGenshinImpact.Core.Plugins.Pluggables;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Static entry with pluggable capabilities is used by business code and plug-ins that have not been created by the service container.
/// For classes created through the service container, you can directly inject the pluggable capability interface into the constructor, and you will get the same proxy.
/// </summary>
/// <remarks>
/// Static class <see cref="Pluggable"/> and attribute class <see cref="PluggableAttribute"/> can coexist:
/// C# only selects types derived from Attribute when parsing [Pluggable].
/// </remarks>
public static class Pluggable
{
    /// <summary>
    /// Main program's pluggable capability registry.
    /// </summary>
    private static PluggableRegistry Registry =>
        App.GetService<PluggableRegistry>() ?? throw new InvalidOperationException("The pluggable mechanism has not been initialized yet.");

    /// <summary>
    /// Get a pluggable capable agent. The proxy is immutable and each call forwarded to the currently selected implementation can be saved in a field.
    /// </summary>
    /// <typeparam name="T">Pluggable capability interface. </typeparam>
    public static T Get<T>() where T : class => Registry.GetProxy<T>();

    /// <summary>
    /// Gets a proxy that always uses the specified implementation; falls back to the default implementation when that implementation is unavailable.
    /// </summary>
    /// <typeparam name="T">Pluggable capability interface. </typeparam>
    /// <param name="implementationId">Complete implementation identifier, such as builtin.ppocr_v6. </param>
    public static T Get<T>(string implementationId) where T : class => Registry.GetProxy<T>(implementationId);

    /// <summary>
    /// Have the current instance released at the end of the ongoing call and recreated on the next call. When the configuration used to implement dependencies changes.
    /// </summary>
    /// <typeparam name="T">Pluggable capability interface. </typeparam>
    public static void Reset<T>() where T : class => Registry.Reset<T>();

    /// <summary>
    /// Create an independent instance according to the currently selected implementation that does not affect the global situation. The caller is responsible for releasing it (when IDisposable is implemented).
    /// </summary>
    /// <typeparam name="T">Pluggable capability interface. </typeparam>
    /// <param name="args"> Supplementary or overridden construction parameters, the remaining parameters are parsed from the service container. </param>
    public static T CreateDetached<T>(params object[] args) where T : class => Registry.CreateDetached<T>(args);
}
