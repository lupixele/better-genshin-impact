using System.Windows.Input;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Controls;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>Dictionary viewing window, public goods directory does not provide file editing entry. </summary>
public partial class AccountRecordsDictionaryDialog : FluentWindow
{
    /// <summary> Bind the view model and apply the theme. </summary>
    public AccountRecordsDictionaryDialog(AccountRecordsDictionaryViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
    /// <summary>Support Esc to close. </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) { e.Handled = true; Close(); }
}