namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// To read and write plug-in settings, the file is User/PluginData/&lt;Plugin ID&gt;/settings.json, using System.Text.Json (same options as the main configuration).
/// One per plugin, thread safe.
/// </summary>
public interface IPluginSettingsStore
{
    /// <summary>
    /// Read settings. If the file does not exist, a new object is returned; if the file is damaged, it is backed up to settings.json.bak and a new object is returned.
    /// The file will be read every time it is called. Please cache it yourself when used frequently.
    /// </summary>
    /// <typeparam name="T">To set the type, a parameterless constructor is required. </typeparam>
    T Load<T>() where T : class, new();

    /// <summary>
    /// Write the settings immediately, writing the temporary file first and then replacing it. The reader will only see the complete old file or the new file.
    /// </summary>
    /// <typeparam name="T">Set type. </typeparam>
    /// <param name="settings">Settings to save. </param>
    void Save<T>(T settings) where T : class;
}
