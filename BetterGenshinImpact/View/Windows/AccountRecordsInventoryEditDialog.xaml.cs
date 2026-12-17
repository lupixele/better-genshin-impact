using System;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Controls;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The inventory editing window is only responsible for the window life cycle. </summary>
public partial class AccountRecordsInventoryEditDialog : FluentWindow
{
    /// <summary>Edit the view model this time. </summary>
    private readonly AccountRecordsInventoryEditViewModel _viewModel;
    /// <summary>Initialize the theme and bind the save completion event. </summary>
    public AccountRecordsInventoryEditDialog(AccountRecordsInventoryEditViewModel viewModel)
    {
        DataContext = _viewModel = viewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        _viewModel.Saved += OnSaved;
        Closed += OnClosed;
    }
    /// <summary>Close the modal window after successful saving. </summary>
    private void OnSaved() { if (IsVisible) DialogResult = true; }
    /// <summary>Release the event subscription to prevent the window from remaining on the view model. </summary>
    private void OnClosed(object? sender, EventArgs e) => _viewModel.Saved -= OnSaved;
}
