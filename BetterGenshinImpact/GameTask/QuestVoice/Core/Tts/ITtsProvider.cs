using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

/// <summary>Common capabilities to common backends; streaming is still provided by the optional IStreamingTtsEngine. </summary>
public interface ITtsProvider : ITtsEngine, IDisposable
{
    /// <summary>Engine identity and actual capabilities, excluding WPF objects. </summary>
    TtsProviderInfo Info { get; }
    /// <summary>Only verifies engine parameters, does not run OCR, upload assets or start inference. </summary>
    void Validate(AppSettings settings);
    /// <summary> Returns the stable ID and display name of the optional sound. </summary>
    Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token);
    /// <summary>Read-only probe; success does not mean compositing or backend draining has completed. </summary>
    Task<string> ProbeAsync(AppSettings settings, CancellationToken token);
}

/// <summary>The driver configuration page is displayed to avoid judging based on engine name distribution conditions. </summary>
public sealed record TtsProviderCapabilities(bool ServerConnection = false, bool VoiceAssets = false,
    bool Streaming = false, bool PresetVoices = false, bool RequiresDrain = false,
    bool Rate = false, bool Pitch = false, bool Language = false, bool Model = false, bool ApiKey = false,
    bool AudioFormat = false);

/// <summary>Immutable engine description shared by registry and page. </summary>
public sealed record TtsProviderInfo(string Id, string DisplayName, TtsProviderCapabilities Capabilities,
    string Description);

/// <summary>Provider exclusive sound; not equivalent to GPT weighted paths. </summary>
public sealed record TtsVoiceInfo(string Id, string DisplayName, string Language);

/// <summary>Freeze technology types, connection instances and preset sounds on startup. </summary>
public sealed record TtsProviderSettings(string ProviderId = "gpt-sovits", string InstanceId = "local",
    string VoiceId = "");

/// <summary>The source encoding is explicitly marked, and the player only receives normalized PCM16 WAV. </summary>
public enum TtsAudioEncoding { Pcm16Wav, Mp3, Pcm16 }
