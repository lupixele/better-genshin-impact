using System.Windows.Input;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Controls;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>Event sourcing window, read-only view will not confirm or delete events. </summary>
public partial class AccountRecordsEventsDialog : FluentWindow
{
    /// <summary>Apply the theme and bind the read-only snapshot. </summary>
    public AccountRecordsEventsDialog(AccountRecordsEventsViewModel viewModel)
    {
        DataContext = viewModel; InitializeComponent();
        Loaded += (_, _) => { if (viewModel.Selected != null) EventList.ScrollIntoView(viewModel.Selected); };
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
    /// <summary>Esc to close. </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) { e.Handled = true; Close(); }
}
