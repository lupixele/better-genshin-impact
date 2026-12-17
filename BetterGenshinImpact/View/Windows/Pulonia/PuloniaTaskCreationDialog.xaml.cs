using System;
using System.Collections.Generic;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Pulonia task creation pop-up window; only the temporary status is edited before confirmation, and the task tree is not modified.
/// </summary>
public partial class PuloniaTaskCreationDialog : FluentWindow
{
    /// <summary>
    /// The view model used to create the pop-up window.
    /// </summary>
    public PuloniaTaskCreationDialogViewModel ViewModel { get; }

    /// <summary>
    /// Prevent the window from loading the resource index repeatedly.
    /// </summary>
    private bool _isInitialized;

    /// <summary>
    /// Create a portal using the current capability definition and assignment to create a pop-up window.
    /// </summary>
    public PuloniaTaskCreationDialog(IReadOnlyList<PuloniaTaskDefinition> definitions,
        PuloniaTaskResourceCatalog resourceCatalog, string creationTaskType)
    {
        ViewModel = new PuloniaTaskCreationDialogViewModel(definitions, resourceCatalog, creationTaskType);
        DataContext = ViewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        ViewModel.RequestClose += OnRequestClose;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>
    /// Display the creation popup modally and only return the complete result after successful confirmation.
    /// </summary>
    public static PuloniaTaskCreationResult? Show(IReadOnlyList<PuloniaTaskDefinition> definitions,
        PuloniaTaskResourceCatalog resourceCatalog, string creationTaskType, Window? owner = null)
    {
        var dialog = new PuloniaTaskCreationDialog(definitions, resourceCatalog, creationTaskType)
        {
            Owner = owner ?? Application.Current.MainWindow
        };
        return dialog.ShowDialog() == true ? dialog.ViewModel.Result : null;
    }

    /// <summary>
    /// The resource index is established after the window is displayed for the first time so that the loading state can be presented first.
    /// </summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_isInitialized)
            return;
        _isInitialized = true;
        await ViewModel.InitializeAsync();
    }

    /// <summary>
    /// Responds to the view model's confirmation or cancellation request.
    /// </summary>
    private void OnRequestClose(object? sender, bool result)
    {
        if (result && ViewModel.Result is null)
            return;
        DialogResult = result;
    }

    /// <summary>
    /// Unsubscribe from the event when the window is closed.
    /// </summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        ViewModel.Close();
        ViewModel.RequestClose -= OnRequestClose;
        Loaded -= OnLoaded;
        Closed -= OnClosed;
    }
}
