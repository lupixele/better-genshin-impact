namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Plug-in settings pop-up window. The ViewModel only submits the plugin name and settings to the VM, and the window is created by the view layer.
/// </summary>
public interface IPluginSettingsDialogs
{
    /// <summary>
    /// Display plug-in settings in a modal window and return after closing the window. Plug-in settings are saved by the plug-in itself when modified.
    /// </summary>
    /// <param name="pluginName">Plug-in name, used for window title. </param>
    /// <param name="settingsViewModel">Plug-in's settings VM, window matches the view registered by the plug-in by VM type. </param>
    void Show(string pluginName, object settingsViewModel);
}
