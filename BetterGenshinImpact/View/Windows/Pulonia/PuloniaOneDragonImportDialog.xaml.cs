using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Pulonia.Models;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>Shows the complete import preview and compatibility differences, and does not write the plan before the user confirms. </summary>
public partial class PuloniaOneDragonImportDialog : FluentWindow
{
    /// <summary>The independent preview generated this time. </summary>
    public PuloniaTaskImportResult Result { get; }
    /// <summary>Bind the preview results and create a window. </summary>
    public PuloniaOneDragonImportDialog(PuloniaTaskImportResult result)
    {
        Result = result; DataContext = Result; InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
    /// <summary>Confirm the explicitly displayed data, domain conversion and persistence are handled by the interface wrapping service. </summary>
    private void ConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
