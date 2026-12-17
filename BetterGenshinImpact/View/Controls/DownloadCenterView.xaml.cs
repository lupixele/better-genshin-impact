using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// The title bar downloads the contents of the center pop-up layer. DataContext is bound by the main window as DownloadCenterViewModel
/// </summary>
public partial class DownloadCenterView : UserControl
{
    public DownloadCenterView()
    {
        InitializeComponent();
    }
}
