using BetterGenshinImpact.ViewModel.Pages;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages;

/// <summary>
/// Floating window settings page: common switches, appearance, linkage, collection and history, shortcut keys.
/// </summary>
public partial class GuideWindowSettingsPage : Page
{
    /// <summary>
    /// Page ViewModel.
    /// </summary>
    private GuideWindowSettingsPageViewModel ViewModel { get; }

    /// <summary>
    /// Inject the ViewModel through the constructor and set it as DataContext.
    /// </summary>
    public GuideWindowSettingsPage(GuideWindowSettingsPageViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
    }
}
