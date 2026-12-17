using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls.Plugins;

/// <summary>
/// Plug-in page "Store" tag: DataContext is bound to PluginStoreViewModel by the plug-in page and does not hold state by itself.
/// </summary>
public partial class PluginStoreView : UserControl
{
    /// <summary>
    /// Create a view.
    /// </summary>
    public PluginStoreView()
    {
        InitializeComponent();
    }
}
