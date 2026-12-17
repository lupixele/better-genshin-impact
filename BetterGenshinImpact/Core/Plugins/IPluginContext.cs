using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// The context provided by the main program to the plug-in, one for each plug-in. The implementation in the plugin can inject it in the constructor.
/// </summary>
public interface IPluginContext
{
    /// <summary>
    /// Plugin list.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// Plug-in installation directory, namely Plugins/&lt;Plug-in ID&gt;. Plugin resources (such as model files) are read from here.
    /// </summary>
    string PluginDirectory { get; }

    /// <summary>
    /// The plug-in data directory, i.e. User/PluginData/&lt;Plugin ID&gt;, is created when accessed for the first time. Retained when uninstalling the plugin.
    /// </summary>
    string DataDirectory { get; }

    /// <summary>
    /// The log with the category name Plugin.&lt;plugin identification&gt; is written to the log file of the main program.
    /// </summary>
    ILogger Logger { get; }

    /// <summary>
    /// To read and write plug-in settings, the file is User/PluginData/&lt;Plug-in ID&gt;/settings.json.
    /// </summary>
    IPluginSettingsStore Settings { get; }
}
