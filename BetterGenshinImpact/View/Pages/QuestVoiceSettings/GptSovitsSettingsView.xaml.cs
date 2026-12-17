using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.QuestVoiceSettings;

/// <summary>GPT-SoVITS service, streaming and voice settings; DataContext is GptSovitsSettingsViewModel. </summary>
public partial class GptSovitsSettingsView : UserControl
{
    /// <summary>Only creates a view, not a session or audio device. </summary>
    public GptSovitsSettingsView() => InitializeComponent();
}
