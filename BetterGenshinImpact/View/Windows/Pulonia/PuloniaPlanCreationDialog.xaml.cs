using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// New task plan pop-up window: fill in the name and select the setting plan. The plan will not be created before confirmation.
/// </summary>
public partial class PuloniaPlanCreationDialog : FluentWindow
{
    /// <summary>The view model used by the pop-up window. </summary>
    public PuloniaPlanCreationDialogViewModel ViewModel { get; }

    /// <summary>
    /// Create a popup using a view model with a default name and scheme options ready.
    /// </summary>
    /// <param name="viewModel">Create a new task plan view model. </param>
    public PuloniaPlanCreationDialog(PuloniaPlanCreationDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.RequestClose += OnRequestClose;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>
    /// Display the pop-up window modally, and return the name and plan after confirmation.
    /// </summary>
    /// <param name="viewModel">Create a new task plan view model. </param>
    /// The window to which <param name="owner"> belongs; when empty, the main window is used. </param>
    /// <returns>Confirm the result; null when canceling. </returns>
    public static PuloniaPlanCreationResult? Show(PuloniaPlanCreationDialogViewModel viewModel, Window? owner = null)
    {
        var dialog = new PuloniaPlanCreationDialog(viewModel)
        {
            Owner = owner ?? Application.Current.MainWindow
        };
        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    /// <summary>After opening, focus on the name input box and select all pre-filled names to facilitate direct input of new names. </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PlanNameTextBox.Focus();
        PlanNameTextBox.SelectAll();
    }

    /// <summary>Respond to the view model's confirmation or cancellation request. </summary>
    private void OnRequestClose(object? sender, bool result) => DialogResult = result;

    /// <summary>Unsubscribe from the event when the window is closed. </summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.RequestClose -= OnRequestClose;
        Loaded -= OnLoaded;
        Closed -= OnClosed;
    }
}
