using System.Collections.Generic;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;

/// <summary>OpenAI compatible voice service independent connection and request parameters. </summary>
public sealed partial class OpenAiSpeechSettingsViewModel : EngineSettingsViewModel
{
    /// <summary>Inherit the host configuration and production service and do not create configuration copies of other engines. </summary>
    public OpenAiSpeechSettingsViewModel(QuestVoiceSettingsViewModel host, QuestVoiceSessionFactory factory, QuestVoiceService service)
        : base("openai-speech", host, factory, service) { }
    /// <summary>Formats that the current player has decoding capabilities. </summary>
    public IReadOnlyList<string> AudioFormats { get; } = new[] { "mp3", "wav", "pcm" };
}
