using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.QuestVoiceSettings;

/// <summary>Independent engine form, inherits the engine setting model passed in the ContentControl template. </summary>
public partial class OpenAiSpeechSettingsView : UserControl
{
    /// <summary>Views only create layouts, interactions are handled by bindings and Behaviors. </summary>
    public OpenAiSpeechSettingsView() => InitializeComponent();
}