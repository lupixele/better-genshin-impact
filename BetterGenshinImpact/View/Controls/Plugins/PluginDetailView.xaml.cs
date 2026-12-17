using System.Windows;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls.Plugins;

/// <summary>
/// Plug-in details page: DataContext is bound to PluginDetailViewModel by the plug-in page and does not hold state.
/// </summary>
public partial class PluginDetailView : UserControl
{
    /// <summary>
    /// Create a view.
    /// </summary>
    public PluginDetailView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// A new view will be created every time the details are opened (the plug-in page discards the details when closed). The page scroll position inherits the position in the list,
    /// Here, the top of the details is scrolled into the visible area, starting from the "Back" button and the cover. Pure interface behavior, no ViewModel involved.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        BringIntoView(new Rect(0, 0, ActualWidth, 1));
    }
}
