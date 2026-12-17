using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows;
using System;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Yuanyuanshen instance management window, the interface is only responsible for the theme and window life cycle.
/// </summary>
public partial class CloudWebInstanceWindow : FluentWindow
{
    /// <summary>Manage state through constructor-injected instances. </summary>
    public CloudWebInstanceWindowViewModel ViewModel { get; }

    /// <summary>Create compact modal management windows. </summary>
    public CloudWebInstanceWindow(CloudWebInstanceWindowViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        ViewModel.CloseRequested += OnCloseRequested;
    }

    /// <summary> Follow the app theme to enable the system background. </summary>
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>Respond to the ViewModel’s closing request and do not close the running Yungenshin game window. </summary>
    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    /// <summary>Unsubscribe and stop background status refresh when closing the window. </summary>
    protected override void OnClosed(EventArgs e)
    {
        SourceInitialized -= OnSourceInitialized;
        ViewModel.CloseRequested -= OnCloseRequested;
        ViewModel.Dispose();
        base.OnClosed(e);
    }
}
