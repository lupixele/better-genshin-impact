using System;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Task node editing pop-up window: Basic information and task settings can be submitted once after "save", and advanced settings take effect immediately.
/// </summary>
public partial class PuloniaTaskNodeSettingsDialog : FluentWindow
{
    /// <summary>The view model used by the pop-up window. </summary>
    public PuloniaTaskNodeSettingsDialogViewModel ViewModel { get; }

    /// <summary>
    /// Create a pop-up window using the view model of the node to be edited.
    /// </summary>
    /// <param name="viewModel">Node editing view model. </param>
    public PuloniaTaskNodeSettingsDialog(PuloniaTaskNodeSettingsDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.RequestClose += OnRequestClose;
        Closed += OnClosed;
    }

    /// <summary> Respond to save or cancel requests for the view model. </summary>
    private void OnRequestClose(object? sender, bool result) => DialogResult = result;

    /// <summary>Unsubscribe from the event when the window is closed. </summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.Close();
        ViewModel.RequestClose -= OnRequestClose;
        Closed -= OnClosed;
    }
}
