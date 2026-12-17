using BetterGenshinImpact.ViewModel.Pages;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// Key macro page: manage and edit keyboard and mouse macros that cannot read images
/// </summary>
public partial class KeyMacroPage : UserControl
{
    /// <summary>
    /// Page ViewModel
    /// </summary>
    public KeyMacroPageViewModel ViewModel { get; }

    /// <summary>
    /// Create the page, ViewModel is injected by the container
    /// </summary>
    public KeyMacroPage(KeyMacroPageViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
    }
}
