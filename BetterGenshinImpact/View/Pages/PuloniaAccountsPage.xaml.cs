using System.Windows.Controls;
using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// Pulonia account page: The current account, account list and account details of this example replace the original account management window.
/// </summary>
public partial class PuloniaAccountsPage : UserControl
{
    /// The account page view model used by the <summary> page. </summary>
    public PuloniaAccountsPageViewModel ViewModel { get; }

    /// <summary>
    /// Create a page and use the page itself as the binding root, consistent with other Pulonia pages.
    /// </summary>
    /// <param name="viewModel">Account page view model</param>
    public PuloniaAccountsPage(PuloniaAccountsPageViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;
        InitializeComponent();
    }
}
