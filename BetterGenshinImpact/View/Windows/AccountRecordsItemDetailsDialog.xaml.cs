using System.Windows.Input;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Controls;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>Read-only viewing window for items and recent source records. </summary>
public partial class AccountRecordsItemDetailsDialog : FluentWindow
{
    /// <summary> Bind the snapshot and apply the theme. </summary>
    public AccountRecordsItemDetailsDialog(AccountRecordsItemDetailsViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
    /// <summary>Esc Close the window. </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) { e.Handled = true; Close(); }
}