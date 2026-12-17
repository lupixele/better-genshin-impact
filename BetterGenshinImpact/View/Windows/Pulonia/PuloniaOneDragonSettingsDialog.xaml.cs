using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>New one-stop step-by-step advanced settings window, modify and write shared documents instantly. </summary>
public partial class PuloniaOneDragonSettingsDialog : FluentWindow
{
    /// <summary>The window-specific view model only serves the opening steps. </summary>
    public PuloniaOneDragonSettingsDialogViewModel ViewModel { get; }

    /// <summary>The configuration window only binds the explicitly selected nodes and does not create another running configuration. </summary>
    /// <param name="viewModel">Step advanced settings for the view model; released by the caller when the window is closed. </param>
    public PuloniaOneDragonSettingsDialog(PuloniaOneDragonSettingsDialogViewModel viewModel)
    {
        ViewModel = viewModel; DataContext = ViewModel; InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
}
