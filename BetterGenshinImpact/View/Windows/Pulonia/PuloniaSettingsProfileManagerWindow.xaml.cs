using System.ComponentModel;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Set up the project management window; confirm before closing if there are unsaved drafts.
/// </summary>
public partial class PuloniaSettingsProfileManagerWindow : FluentWindow
{
    /// <summary>Window view model. </summary>
    private readonly PuloniaSettingsProfileManagerViewModel _viewModel;

    /// <summary> Use the scheme management view model to build the window. </summary>
    public PuloniaSettingsProfileManagerWindow(PuloniaSettingsProfileManagerViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        Closing += OnClosing;
    }

    /// <summary>Click the Close button. </summary>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>Cancel the shutdown if there are unsaved modifications and the user does not give up. </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_viewModel.ConfirmClose())
            e.Cancel = true;
    }
}
