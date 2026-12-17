using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Plug-in settings window: only provides an outer frame, the content is the plug-in settings VM, and the view of matching plug-in registration by VM type.
/// </summary>
public partial class PluginSettingsWindow : FluentWindow
{
    /// <summary>
    /// Create a plug-in settings window.
    /// </summary>
    /// <param name="title">Window title. </param>
    /// <param name="settingsViewModel">Plug-in settings VM, as the window's DataContext. </param>
    public PluginSettingsWindow(string title, object settingsViewModel)
    {
        Title = title;
        DataContext = settingsViewModel;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// Follow the app theme to enable the system background.
    /// </summary>
    private void OnSourceInitialized(object? sender, EventArgs e) => WindowHelper.TryApplySystemBackdrop(this);

    /// <summary>
    /// Close the window. Settings are saved when modified.
    /// </summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
