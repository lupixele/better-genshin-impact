using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Run the preview window; whether execution is started is recorded by the view model, and the entry that opens it is read after closing.
/// </summary>
public partial class PuloniaTaskRunPreviewWindow : FluentWindow
{
    /// <summary>Create a window using Run Preview. </summary>
    /// <param name="viewModel">Run preview. </param>
    public PuloniaTaskRunPreviewWindow(PuloniaTaskRunPreviewViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        viewModel.CloseRequested += OnCloseRequested;
        Closed += (_, _) => viewModel.CloseRequested -= OnCloseRequested;
    }

    /// <summary>Close the window after view model selection begins execution. </summary>
    private void OnCloseRequested(object? sender, EventArgs e) => Close();

    /// <summary>Close preview and do not start execution. </summary>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
