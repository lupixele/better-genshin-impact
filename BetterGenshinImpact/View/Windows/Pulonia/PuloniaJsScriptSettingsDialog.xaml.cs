using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// JS script custom settings pop-up window; after adding a JS task and when editing configuration, press settings_ui to display the form, and the task plan will not be modified before confirmation.
/// </summary>
public partial class PuloniaJsScriptSettingsDialog : FluentWindow
{
    /// <summary>The view model used by the pop-up window. </summary>
    public PuloniaJsScriptSettingsDialogViewModel ViewModel { get; }

    /// <summary>
    /// Create a popup using a view model that has fields ready to be set.
    /// </summary>
    /// <param name="viewModel">Script custom settings view model. </param>
    public PuloniaJsScriptSettingsDialog(PuloniaJsScriptSettingsDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.RequestClose += OnRequestClose;
        Closed += OnClosed;
    }

    /// <summary>
    /// Display the pop-up window modally and return the complete settings object after confirmation.
    /// </summary>
    /// <param name="viewModel">Script custom settings view model. </param>
    /// The window to which <param name="owner"> belongs; when empty, the main window is used. </param>
    /// <returns>Confirmed settings; null when cancelled. </returns>
    public static JObject? Show(PuloniaJsScriptSettingsDialogViewModel viewModel, Window? owner = null)
    {
        var dialog = new PuloniaJsScriptSettingsDialog(viewModel)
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
