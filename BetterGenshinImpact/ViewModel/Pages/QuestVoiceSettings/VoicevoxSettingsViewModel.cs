using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;

/// <summary>VOICEVOX Standalone instance, style ID and velocity pitch settings. </summary>
public sealed partial class VoicevoxSettingsViewModel : EngineSettingsViewModel
{
    /// <summary>Inherit the host configuration and production service and do not create configuration copies of other engines. </summary>
    public VoicevoxSettingsViewModel(QuestVoiceSettingsViewModel host, QuestVoiceSessionFactory factory, QuestVoiceService service)
        : base("voicevox", host, factory, service) { }

}