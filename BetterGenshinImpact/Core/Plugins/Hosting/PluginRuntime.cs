using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Service.I18n;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Runtime information after the plug-in is loaded: loading context, entry assembly, context and service container. The assembly is retained until the process exits.
/// </summary>
/// <param name="LoadContext">The assembly loading context of the plug-in. </param>
/// <param name="Assembly">Entry assembly. </param>
/// <param name="Context">The context provided to the plugin. </param>
/// <param name="Services">The plug-in implements the service container used to parse the construction parameters. </param>
/// <param name="SettingsViewModelType">The setting VM type with <see cref="PluginSettingsViewAttribute"/> is null when there is no setting interface. </param>
/// The interface language declared by the <param name="UiLanguages"> plug-in with <see cref="UiLanguageAttribute"/> has been read into memory. </param>
/// <param name="GameLanguages">The game language declared by the plugin with <see cref="GameLanguageAttribute"/>, the text has been read into memory. </param>
internal sealed record PluginRuntime(
    PluginLoadContext LoadContext,
    Assembly Assembly,
    PluginContext Context,
    IServiceProvider Services,
    Type? SettingsViewModelType,
    IReadOnlyList<UiLanguagePack> UiLanguages,
    IReadOnlyList<GameTextPack> GameLanguages);

/// <summary>
/// Implementation of <see cref="IPluginContext"/>.
/// </summary>
internal sealed class PluginContext : IPluginContext
{
    /// <summary>
    /// Create a plugin context.
    /// </summary>
    /// <param name="manifest">Plug-in list. </param>
    /// <param name="pluginDirectory">Plug-in installation directory. </param>
    /// <param name="logger">Plug-in log. </param>
    public PluginContext(PluginManifest manifest, string pluginDirectory, ILogger logger)
    {
        Manifest = manifest;
        PluginDirectory = pluginDirectory;
        Logger = logger;
        Settings = new PluginSettingsStore(() => DataDirectory, logger);
    }

    /// <inheritdoc />
    public PluginManifest Manifest { get; }

    /// <inheritdoc />
    public string PluginDirectory { get; }

    /// <inheritdoc />
    public string DataDirectory
    {
        get
        {
            var directory = Global.Absolute(Path.Combine("User", "PluginData", Manifest.Id));
            System.IO.Directory.CreateDirectory(directory);
            return directory;
        }
    }

    /// <inheritdoc />
    public ILogger Logger { get; }

    /// <inheritdoc />
    public IPluginSettingsStore Settings { get; }
}

/// <summary>
/// Plug-in's service container: First provide the plug-in's own context, settings and logs, and the rest go to the service container of the main program.
/// There is no compatibility commitment for the main program's internal services, and the main program type injected by the plug-in may change between versions.
/// </summary>
internal sealed class PluginServiceProvider(PluginContext context, IServiceProvider host)
    : IServiceProvider, IServiceProviderIsService
{
    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(IPluginContext))
        {
            return context;
        }

        if (serviceType == typeof(ILogger))
        {
            return context.Logger;
        }

        if (serviceType == typeof(IPluginSettingsStore))
        {
            return context.Settings;
        }

        if (serviceType == typeof(IServiceProvider) || serviceType == typeof(IServiceProviderIsService))
        {
            return this;
        }

        return host.GetService(serviceType);
    }

    /// <inheritdoc />
    public bool IsService(Type serviceType)
        => serviceType == typeof(IPluginContext)
           || serviceType == typeof(ILogger)
           || serviceType == typeof(IPluginSettingsStore)
           || serviceType == typeof(IServiceProvider)
           || host.GetService<IServiceProviderIsService>()?.IsService(serviceType) == true;
}
