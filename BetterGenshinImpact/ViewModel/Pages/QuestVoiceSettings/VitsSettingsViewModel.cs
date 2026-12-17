using System.Collections.Generic;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;

/// <summary>VITS and BERT-VITS2 composite sound ID settings. </summary>
public sealed partial class VitsSettingsViewModel : EngineSettingsViewModel
{
    /// <summary>Inherit the host configuration and production service and do not create configuration copies of other engines. </summary>
    public VitsSettingsViewModel(QuestVoiceSettingsViewModel host, QuestVoiceSessionFactory factory, QuestVoiceService service)
        : base("vits-simple-api", host, factory, service) { }
    /// <summary>The languages ​​currently supported by the production adapter, do not speculate on the parameters of other models. </summary>
    public IReadOnlyList<string> Languages { get; } = new[] { "auto", "zh", "ja", "en" };
}
