using System.Windows;
using System.Windows.Media;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Windows;
using Wpf.Ui.Appearance;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Diagnosis and repair panel for desktop clone.
///
/// There are two entrances: Control Center → More → Diagnosis and Repair…, and the Diagnosis button after startup failure.
/// The environment check is only performed after the user actively opens the panel.
/// Inspection and repair are completed in the service layer, which is only responsible for display.
/// </summary>
public partial class ChildSessionDiagnosticsWindow
{
    /// <summary>
    /// Construct the window using the view model.
    /// </summary>
    /// <param name="viewModel">View model of the diagnostic panel. </param>
    public ChildSessionDiagnosticsWindow(ChildSessionDiagnosticsWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);

        // TryApplySystemBackdrop will replace the DynamicResource in XAML with a fixed brush according to the "current" theme.
        // After that, the Background no longer follows the theme. The panel can always be open (for users to change settings and switch themes),
        // So once the topic changes, click on the new topic and refresh again, and cancel the subscription when closing the window.
        ApplicationThemeManager.Changed += OnApplicationThemeChanged;
        Closed += OnClosed;
    }

    private void OnClosed(object? sender, System.EventArgs e)
    {
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        Closed -= OnClosed;
    }

    /// <summary>
    /// The theme has changed: re-apply the background and background material, otherwise the light theme will have a dark background and dark characters.
    /// </summary>
    private void OnApplicationThemeChanged(
        ApplicationTheme currentApplicationTheme,
        Color systemAccent)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => WindowHelper.TryApplySystemBackdrop(this));
            return;
        }

        WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>
    /// Close button: The panel does not save any state, just close it.
    /// </summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
