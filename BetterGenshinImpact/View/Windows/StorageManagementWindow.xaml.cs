using System;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Storage space window, the interface is only responsible for the theme and window life cycle
/// </summary>
public partial class StorageManagementWindow : FluentWindow
{
    /// <summary>
    /// Window state injected via constructor
    /// </summary>
    public StorageManagementViewModel ViewModel { get; }

    public StorageManagementWindow(StorageManagementViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        ViewModel.CloseRequested += OnCloseRequested;
    }

    /// <summary>
    /// Enable system background following app theme
    /// </summary>
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>
    /// Respond to ViewModel's close request
    /// </summary>
    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    /// <summary>
    /// Unsubscribe and cancel ongoing statistics when closing window
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        SourceInitialized -= OnSourceInitialized;
        ViewModel.CloseRequested -= OnCloseRequested;
        ViewModel.Dispose();
        base.OnClosed(e);
    }
}
