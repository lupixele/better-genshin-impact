using System;
using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Resin;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The resin settings window frame is only responsible for the theme and modal results. </summary>
public partial class ResinSettingsDialog : FluentWindow
{
    /// <summary>Inject into the editor and use the same DataContext for title, summary, checksum, and content templates. </summary>
    public ResinSettingsDialog(IResinSettingsDialogContent content)
    {
        DataContext = content;
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary> Follow the app theme to enable the system background. </summary>
    private void OnSourceInitialized(object? sender, EventArgs e) => WindowHelper.TryApplySystemBackdrop(this);

    /// <summary>Return OK only if the current draft is valid and confirmation is complete. </summary>
    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is IResinSettingsDialogContent { CanConfirm: true }) DialogResult = true;
    }

    /// <summary>Cancel or Esc to discard the entire draft. </summary>
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
