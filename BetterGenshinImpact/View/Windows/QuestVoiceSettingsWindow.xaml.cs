using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.ViewModel.Pages;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>Automatic dubbing settings window: four pages: engine and voice, role, recognition, and advanced; DataContext is a singleton setting model. </summary>
public partial class QuestVoiceSettingsWindow : FluentWindow
{
    /// <summary>Follow the convention of MusicSettingsWindow: construct the injection model and enable the theme. </summary>
    public QuestVoiceSettingsWindow(QuestVoiceSettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }
}
