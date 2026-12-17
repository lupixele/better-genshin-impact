using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls.Plugins;

/// <summary>
/// The "Installed" label of the plug-in page: DataContext inherits the PluginsPageViewModel of the plug-in page and does not hold state by itself.
/// </summary>
public partial class InstalledPluginsView : UserControl
{
    /// <summary>
    /// Create a view.
    /// </summary>
    public InstalledPluginsView()
    {
        InitializeComponent();
    }
}
