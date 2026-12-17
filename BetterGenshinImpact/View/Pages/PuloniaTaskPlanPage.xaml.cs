using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// Pulonia mission plan edit page.
/// </summary>
public partial class PuloniaTaskPlanPage : UserControl
{
    /// <summary>
    /// The task schedule view model used by the page.
    /// </summary>
    public PuloniaTaskPlanViewModel ViewModel { get; }

    /// <summary>
    /// Build the page and use the page itself as the binding root, keeping the ViewModel explicitly accessible.
    /// </summary>
    public PuloniaTaskPlanPage(PuloniaTaskPlanViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
    }
}
