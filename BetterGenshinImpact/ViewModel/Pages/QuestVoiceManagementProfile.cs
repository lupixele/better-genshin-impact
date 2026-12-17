using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>A voice draft decoupled from the character. Ordinary providers do not require filling in GPT-specific assets. </summary>
public partial class QuestVoiceManagementProfile : ObservableObject
{
    /// <summary>Loading identity, used to save migrated characters and back-up references. </summary>
    public string OriginalId { get; }
    /// <summary>The voice has a unique identity. </summary>
    [ObservableProperty] private string _id;
    /// <summary>Voice display name. </summary>
    [ObservableProperty] private string _name;
    /// <summary>The engine identity in the registry. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesGptAssets))]
    private string _providerId;
    /// <summary>Local or remote instance identity. </summary>
    [ObservableProperty] private string _instanceId;
    /// <summary>Provider’s own timbre identity. </summary>
    [ObservableProperty] private string _providerVoiceId;
    /// <summary>GPT weight path. </summary>
    [ObservableProperty] private string _gptWeightsPath;
    /// <summary>SoVITS weight path. </summary>
    [ObservableProperty] private string _sovitsWeightsPath;
    /// <summary>Reference audio path. </summary>
    [ObservableProperty] private string _referenceAudioPath;
    /// <summary>Reference audio verbatim original text. </summary>
    [ObservableProperty] private string _promptText;
    /// <summary>Request sentiment, blank means unspecified. </summary>
    [ObservableProperty] private string _requestedEmotion;
    /// <summary>Reference audio mood, blank means unspecified. </summary>
    [ObservableProperty] private string _referenceEmotion;
    /// <summary> Show GPT fields only for Providers with asset capabilities. </summary>
    public bool UsesGptAssets => TtsProviderRegistry.Providers.FirstOrDefault(x => x.Id == ProviderId)?.Capabilities.VoiceAssets == true;

    /// <summary>Create a draft from an immutable production profile. </summary>
    public QuestVoiceManagementProfile(RoutingVoice voice)
    {
        OriginalId = _id = voice.Id; _name = voice.Name;
        _providerId = voice.ProviderId; _instanceId = voice.InstanceId ?? "";
        _providerVoiceId = voice.ProviderVoiceId ?? "";
        _gptWeightsPath = voice.GptWeightsPath; _sovitsWeightsPath = voice.SovitsWeightsPath;
        _referenceAudioPath = voice.ReferenceAudioPath; _promptText = voice.PromptText;
        _requestedEmotion = voice.RequestedEmotion ?? ""; _referenceEmotion = voice.ReferenceEmotion ?? "";
    }

    /// <summary>Generate independent immutable audition or save objects. </summary>
    public RoutingVoice Build() => new(Id.Trim(), Name.Trim(), GptWeightsPath.Trim(), SovitsWeightsPath.Trim(),
        ReferenceAudioPath.Trim(), PromptText, Optional(RequestedEmotion), Optional(ReferenceEmotion),
        ProviderId, Optional(InstanceId), Optional(ProviderVoiceId));

    /// <summary>Optional fields do not output empty strings. </summary>
    private static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
