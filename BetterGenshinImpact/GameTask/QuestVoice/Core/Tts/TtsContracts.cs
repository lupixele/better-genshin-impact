// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

/// <summary>TtsPhase: Genshin Impact automatic dubbing business type. </summary>
public enum TtsPhase { SwitchingWeights, Synthesizing, Draining }
/// <summary>VoiceState: Genshin Impact’s automatic dubbing business type. </summary>
public enum VoiceState { Ready, Synthesizing, Playing, Draining, Completed, Cancelled, Failed, BackendUnknown, Recognizing, OcrCancelling, OcrCompleted, SelectingScene, SceneRejected, SceneUnknown, NoSpeakableText, Routing, RoutingCancelling }
/// <summary>ReferenceFallback: Genshin Impact automatic dubbing business type. </summary>
public enum ReferenceFallback { None, CharacterHasNoEmotionTags, EmotionNotAvailable }
/// <summary>ReferenceAudio: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record ReferenceAudio(string Path, string PromptText, string? Emotion = null);
/// <summary>VoiceBinding: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record VoiceBinding(string Name, string GptWeightsPath, string SovitsWeightsPath,
    IReadOnlyList<ReferenceAudio> References, TtsProviderSettings? Provider = null);
/// <summary>ReferenceSelection: Genshin Impact automatic dubbing business type. </summary>
public sealed record ReferenceSelection(ReferenceAudio Audio, ReferenceFallback Fallback);
/// <summary>TtsRequest: Genshin Impact automatic dubbing business type. </summary>
public sealed record TtsRequest(string Text, VoiceBinding Voice, string? Emotion = null);
/// <summary>TtsResult: Genshin Impact automatic dubbing business type. </summary>
public sealed record TtsResult(byte[] Wav, double SynthesisSeconds, double TimeToFirstByteSeconds,
    double AudioSeconds, int SampleRate, int Channels, ReferenceFallback ReferenceFallback,
    TtsAudioEncoding SourceEncoding = TtsAudioEncoding.Pcm16Wav);
/// <summary>VoiceStatus: Genshin Impact automatic dubbing business type. </summary>
public sealed record VoiceStatus(VoiceState State, string? Detail = null, string? ArtifactPath = null,
    VoiceErrorCode? Error = null);

/// <summary>IWavProcessor: Genshin Impact automatic dubbing business type. </summary>
public interface IWavProcessor
{
    /// <summary>Verify complete PCM16 WAV header, length, sample rate and non-silent samples. </summary>
    WavAudio ValidateCompletedResponse(byte[] bytes);
}
/// <summary>WavAudio: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record WavAudio(byte[] Bytes, double DurationSeconds, int SampleRate, int Channels);
/// <summary>ITtsEngine: The business type of automatic dubbing for Genshin Impact. </summary>
public interface ITtsEngine
{
    /// <summary> Switch the voice weight serially and read the complete voice response. Discard the result after canceling. </summary>
    Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request,
        IProgress<TtsPhase>? progress, CancellationToken cancellationToken);
    /// <summary>Interrupt local HTTP wait and do not send a shutdown command to the backend. </summary>
    void Shutdown();
}
/// <summary>IAudioArtifactStore: Genshin Impact’s automatic dubbing business type. </summary>
public interface IAudioArtifactStore
{
    /// <summary>Write the complete audio to a temporary file first, and then atomically move it to the current round directory. </summary>
    Task<string> SaveAsync(string directory, byte[] wav, CancellationToken cancellationToken);
}
