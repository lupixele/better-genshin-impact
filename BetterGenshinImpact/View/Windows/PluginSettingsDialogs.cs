using System.Linq;
using System.Windows;
using BetterGenshinImpact.ViewModel.Pages.Plugins;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// The view layer entry of the plug-in settings pop-up window: Create <see cref="PluginSettingsWindow"/> and display it modally.
/// </summary>
public sealed class PluginSettingsDialogs : IPluginSettingsDialogs
{
    /// <inheritdoc />
    public void Show(string pluginName, object settingsViewModel)
    {
        var window = new PluginSettingsWindow($"{pluginName} Settings", settingsViewModel) { Owner = GetOwner() };
        window.ShowDialog();
    }

    /// <summary>
    /// Prioritize the active window so that the pop-up window is displayed above the window that opens the entrance.
    /// </summary>
    private static Window? GetOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current?.MainWindow;
}
