using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Added an independent task pop-up window; the exclusive setting interface for independent tasks will be displayed first, and the task plan will not be modified before confirmation.
/// </summary>
public partial class PuloniaSoloTaskCreationDialog : FluentWindow
{
    /// <summary>The view model used by the pop-up window. </summary>
    public PuloniaSoloTaskCreationDialogViewModel ViewModel { get; }

    /// <summary>
    /// Create a pop-up window using a view model with prepared parameters.
    /// </summary>
    /// <param name="viewModel">Added independent task view model. </param>
    public PuloniaSoloTaskCreationDialog(PuloniaSoloTaskCreationDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.RequestClose += OnRequestClose;
        Closed += OnClosed;
    }

    /// <summary>
    /// Display the pop-up window in a modal manner, and return to the task node to be inserted after confirmation.
    /// </summary>
    /// <param name="viewModel">Added independent task view model. </param>
    /// The window to which <param name="owner"> belongs; when empty, the main window is used. </param>
    /// <returns>Confirmed task node; null when cancelled. </returns>
    public static PuloniaTask? Show(PuloniaSoloTaskCreationDialogViewModel viewModel, Window? owner = null)
    {
        var dialog = new PuloniaSoloTaskCreationDialog(viewModel)
        {
            Owner = owner ?? Application.Current.MainWindow
        };
        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    /// <summary>Respond to the view model's confirmation or cancellation request. </summary>
    private void OnRequestClose(object? sender, bool result) => DialogResult = result;

    /// <summary>Unsubscribe from the event when the window is closed. </summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.RequestClose -= OnRequestClose;
        Closed -= OnClosed;
    }
}
