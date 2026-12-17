using System.Windows;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows.Pulonia;

/// <summary>
/// Node shares the settings window; the editor is released by the portal that opened it.
/// </summary>
public partial class PuloniaSharedSettingsWindow : FluentWindow
{
    /// <summary>Create a window using the Shared Settings Editor. </summary>
    /// <param name="editor">Node mode editor. </param>
    public PuloniaSharedSettingsWindow(PuloniaSharedSettingsEditorViewModel editor)
    {
        DataContext = editor;
        InitializeComponent();
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>The modification has taken effect immediately. Closing will only end the editing. </summary>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
