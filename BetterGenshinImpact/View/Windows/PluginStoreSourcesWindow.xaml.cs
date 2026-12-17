using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Pages.Plugins;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Store source management window: only provides an outer frame, and the content is bound to <see cref="PluginStoreSourcesViewModel"/>.
/// </summary>
public partial class PluginStoreSourcesWindow : FluentWindow
{
    /// <summary>
    /// Create a store source management window.
    /// </summary>
    /// <param name="viewModel">The store source manages the VM as the window's DataContext. </param>
    public PluginStoreSourcesWindow(PluginStoreSourcesViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// Follow the app theme to enable the system background.
    /// </summary>
    private void OnSourceInitialized(object? sender, EventArgs e) => WindowHelper.TryApplySystemBackdrop(this);

    /// <summary>
    /// Close the window. Additions and deletions are saved during operation.
    /// </summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
