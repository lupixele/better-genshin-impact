using BetterGenshinImpact.Helpers.Ui;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>The data access holder window of the blue button. </summary>
public partial class AccountRecordsPlaceholderDialog : FluentWindow
{
    /// <summary>Initialize the placeholder content and apply the theme. </summary>
    public AccountRecordsPlaceholderDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>Support Esc to close, no need for bottom close button. </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }
}
