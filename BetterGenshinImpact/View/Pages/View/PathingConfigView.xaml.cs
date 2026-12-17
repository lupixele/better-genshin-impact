using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Pages.View;

namespace BetterGenshinImpact.View.Pages.View;

/// <summary>
/// Interaction logic of PathingConfigView.xaml
/// </summary>
public partial class PathingConfigView
{
    private PathingConfigViewModel ViewModel { get; }

    public PathingConfigView(PathingConfigViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(this);
    }
}
