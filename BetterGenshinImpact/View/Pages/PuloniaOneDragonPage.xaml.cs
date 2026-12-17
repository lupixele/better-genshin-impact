using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.View.Pages;

/// <summary>A new one-stop portal to the Pulonia mission program wrapped in themed cards. </summary>
public partial class PuloniaOneDragonPage : UserControl
{
    /// <summary>Independent interface packaging, sharing the underlying task plan editing session. </summary>
    public PuloniaOneDragonViewModel ViewModel { get; }
    /// <summary>Create a new view and keep the existing task schedule page. </summary>
    public PuloniaOneDragonPage(PuloniaOneDragonViewModel viewModel)
    { ViewModel = viewModel; DataContext = this; InitializeComponent(); }
}
