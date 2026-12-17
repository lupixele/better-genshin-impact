using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Pages.Plugins;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// Plug-in page: "Installed" and "Store" tabs and the plug-in details page (function selection is in the details page).
/// </summary>
public partial class PluginsPage : Page
{
    /// <summary>
    /// Page ViewModel.
    /// </summary>
    private PluginsPageViewModel ViewModel { get; }

    /// <summary>
    /// Inject the ViewModel through the constructor and set it as DataContext.
    /// </summary>
    public PluginsPage(PluginsPageViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
    }
}
