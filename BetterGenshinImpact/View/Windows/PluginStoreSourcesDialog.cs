using System.Linq;
using System.Windows;
using BetterGenshinImpact.ViewModel.Pages.Plugins;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// View layer entry of the store source management dialog: Create <see cref="PluginStoreSourcesWindow"/> and display it modally.
/// </summary>
public sealed class PluginStoreSourcesDialog : IPluginStoreSourcesDialog
{
    /// <inheritdoc />
    public void Show(PluginStoreSourcesViewModel viewModel)
    {
        var window = new PluginStoreSourcesWindow(viewModel) { Owner = GetOwner() };
        try
        {
            window.ShowDialog();
        }
        finally
        {
            viewModel.Dispose();
        }
    }

    /// <summary>
    /// Prioritize the active window so that the pop-up window is displayed above the window that opens the entrance.
    /// </summary>
    private static Window? GetOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current?.MainWindow;
}
