using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;

/// <summary>One item in the engine list on the left side of the settings window: engine information, the setting model of the engine, and whether it is the default engine. </summary>
public partial class QuestVoiceEngineEntry(TtsProviderInfo provider, object settings) : ObservableObject
{
    /// <summary>Engine information in the registry. </summary>
    public TtsProviderInfo Provider { get; } = provider;
    /// <summary>The setting model of this engine is displayed by selecting the template by type in the window. </summary>
    public object Settings { get; } = settings;
    /// Whether <summary> is the default engine used for official dubbing, ★ is displayed in the list. </summary>
    [ObservableProperty] private bool _isDefault;
}
