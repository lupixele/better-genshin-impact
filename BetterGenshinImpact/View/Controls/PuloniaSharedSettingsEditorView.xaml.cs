using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// Shared settings editor view; DataContext is set to PuloniaSharedSettingsEditorViewModel by the host window.
/// </summary>
public partial class PuloniaSharedSettingsEditorView : UserControl
{
    /// <summary>Initialize the view. </summary>
    public PuloniaSharedSettingsEditorView()
    {
        InitializeComponent();
    }
}
