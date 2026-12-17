using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// The global Pulonia execution record entry does not rely on the plan editor, only the running records are displayed; the route CD is uniformly viewed on the account page.
/// </summary>
public partial class PuloniaTaskHistoryPage : UserControl
{
    /// <summary>
    /// Shared history view model.
    /// </summary>
    public PuloniaTaskHistoryViewModel ViewModel { get; }

    /// <summary>
    /// Create the page through dependency injection, using the page itself as the binding root.
    /// </summary>
    public PuloniaTaskHistoryPage(PuloniaTaskHistoryViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
    }
}
