using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// One-click macro configuration window, edit handwritten macro scripts by role
/// </summary>
public partial class AvatarMacroConfigWindow : FluentWindow
{
    /// <summary>
    /// Window ViewModel
    /// </summary>
    private readonly AvatarMacroConfigViewModel _viewModel;

    /// <summary>
    /// Create a window and throw an exception by ViewModel when the configuration file fails to be read.
    /// </summary>
    public AvatarMacroConfigWindow()
    {
        _viewModel = new AvatarMacroConfigViewModel();
        DataContext = _viewModel;
        InitializeComponent();

        _viewModel.CloseRequested += OnCloseRequested;
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        Closed += (_, _) => _viewModel.CloseRequested -= OnCloseRequested;
    }

    /// <summary>
    /// Respond to ViewModel's close request
    /// </summary>
    /// <param name="dialogResult">Dialog Result</param>
    private void OnCloseRequested(bool? dialogResult)
    {
        DialogResult = dialogResult;
    }
}
