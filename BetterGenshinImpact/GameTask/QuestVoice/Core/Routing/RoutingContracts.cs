// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

/// <summary>SpeakerNameStatus: Genshin Impact automatic dubbing business type. </summary>
public enum SpeakerNameStatus { Accepted, Missing, Rejected }
/// <summary>DialogueContext: Genshin Impact’s automatic dubbing business type. </summary>
public enum DialogueContext { Dialogue, Protagonist, Narration }
/// <summary>RoutingLayer: Genshin Impact’s automatic dubbing business type. </summary>
public enum RoutingLayer { Protagonist = 1, Narrator, Canonical, Alias, Correction, Fallback }
/// <summary>SpeakerRoutingInput: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record SpeakerRoutingInput(string? AcceptedName, SpeakerNameStatus NameStatus,
    DialogueContext Context = DialogueContext.Dialogue);
/// <summary>SpeakerRoute: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record SpeakerRoute(RoutingLayer Layer, string CanonicalId, string? VoiceId, string Reason);
/// <summary>VoiceRoutingRequest: Genshin Impact automatic dubbing business type. </summary>
public sealed record VoiceRoutingRequest(RoutingSettings Settings, SpeakerRoutingInput Input, VoiceSettings FallbackVoice);
/// <summary>VoiceRoutingResult: Genshin Impact automatic dubbing business type. </summary>
public sealed record VoiceRoutingResult(SpeakerRoutingInput Input, SpeakerRoute Speaker, string CatalogSha256,
    string? RequestedVoiceId, string VoiceId, VoiceBinding Voice, string? RequestedEmotion, string? FallbackReason,
    string? CanonicalName = null);


/// <summary>IVoiceRoutingService: Genshin Impact’s automatic dubbing service type. </summary>
public interface IVoiceRoutingService
{
    /// <summary>Click to accept the name to analyze the character and actual voice, and keep the reason behind it. </summary>
    Task<VoiceRoutingResult> ResolveAsync(VoiceRoutingRequest request, CancellationToken cancellationToken);
}
