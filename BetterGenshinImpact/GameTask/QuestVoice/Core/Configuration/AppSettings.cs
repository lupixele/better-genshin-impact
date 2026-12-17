// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

/// <summary>AppSettings: Genshin Impact automatic dubbing business type. </summary>
public sealed record AppSettings(
    string ConfigurationDirectory,
    Uri TtsServiceUrl,
    TimeoutSettings Timeouts,
    VoiceSettings Voice,
    OutputSettings Output,
    TtsProtocolSettings? Protocol = null, OcrSettings? Ocr = null,
    SceneSettings? Scene = null,
    RoutingSettings? Routing = null, TtsProviderSettings? Provider = null,
    ExtraTtsSettings? Extra = null);

/// <summary>A snapshot of the immutable parameters of a normal engine. Connections and role references are still independent. </summary>
public sealed record ExtraTtsSettings(string Language = "zh", string Model = "", string Format = "wav",
    string ApiKey = "", double Rate = 1, double Pitch = 0)
{
    /// <summary>The diagnostic string must not contain a key. </summary>
    public override string ToString() => $"Language={Language}, Format={Format}, Rate={Rate}, Pitch={Pitch}, ApiKey=[redacted]";
}

/// <summary>TtsProtocolSettings: Genshin Impact automatic dubbing business type. </summary>
public sealed record TtsProtocolSettings(string TextLanguage = "zh", string PromptLanguage = "zh",
    string MediaType = "wav", string TextSplitMethod = "cut5", bool StreamingMode = true, bool StreamPlayback = false);

/// <summary>TimeoutSettings: Genshin Impact automatic dubbing business type. </summary>
public sealed record TimeoutSettings(int ConnectSeconds, int RequestSeconds, int SynthesisSeconds);

/// <summary>VoiceSettings: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record VoiceSettings(
    string Name, string GptWeightsPath, string SovitsWeightsPath,
    string ReferenceAudioPath, string PromptText, string? RequestedEmotion = null, string? ReferenceEmotion = null,
    bool ServerSidePaths = false, TtsProviderSettings? Provider = null);

/// <summary>Temporary audio directory for this session. </summary>
public sealed record OutputSettings(string AudioDirectory);


