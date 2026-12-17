using BetterGenshinImpact.ViewModel.Pages;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages;

/// <summary>The "Komakariya" page of the account record carries inventory management and demand, and event calendar placeholder paging. </summary>
public partial class AccountRecordsPage : UserControl
{
    /// The account record view model used by the <summary> page. </summary>
    public AccountRecordsPageViewModel ViewModel { get; }

    /// <summary>Inject the view model and initialize the page. </summary>
    public AccountRecordsPage(AccountRecordsPageViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
    }
}
