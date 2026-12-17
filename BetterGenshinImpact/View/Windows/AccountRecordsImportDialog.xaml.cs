using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>Unified import window for account records. </summary>
public partial class AccountRecordsImportDialog : FluentWindow
{
    /// <summary>Initialize the import window and apply the same theme as the task creation window. </summary>
    public AccountRecordsImportDialog(AccountRecordsImportViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        viewModel.CloseRequested += Close;
        Closed += (_, _) => viewModel.CloseRequested -= Close;
        Closing += (_, e) => e.Cancel = viewModel.IsBusy;
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>Handle window closing commands so that Esc does not rely on the bottom cancel button. </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
