using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using NAudio.Wave;

namespace BetterGenshinImpact.Service;

/// <summary>Set the audition, sound list and connection test used by the interface; ViewModel only calls here and does not directly access the engine. </summary>
public sealed partial class QuestVoiceService
{
    /// <summary> is only created/released within the operation lock, and the stop command requests cancellation within the capture lock. </summary>
    private CancellationTokenSource? _testCancellation;
    /// <summary>Exit can close the test request; normal cancellation only discards the request and retains GPT emptying. </summary>
    private ITtsProvider? _testProvider;

    /// <summary>Listen to the specified voice line (can be an unsaved draft), which is mutually exclusive with the formal session and shares cancellation and emptying. </summary>
    public async Task TestVoiceAsync(string text, RoutingVoice profile, CancellationToken token = default)
    {
        await _operations.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Status.IsRunning || Status.IsBusy) throw new InvalidOperationException("Please stop automatic dubbing before testing the voice.");
            if (Status.BackendUnknown) throw new InvalidOperationException("The backend status is unknown, please restore and confirm manually first.");
            var settings = _factory.CreateVoiceSettings(profile);
            var reason = await RoutingVoiceAssets.UnavailableAsync(profile, token, _factory.RoutingServerSidePaths).ConfigureAwait(false);
            if (reason is not null) throw new VoiceException(VoiceErrorCode.Configuration, reason);
            settings = settings with { Protocol = settings.Protocol! with { StreamingMode = false, StreamPlayback = false } };
            using var provider = TtsProviderRegistry.Create(settings.Provider!.ProviderId);
            using var player = new WasapiAudioPlayer(() => new WasapiOut());
            lock (_captureGate)
            {
                _testCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                _testProvider = provider;
            }
            Update(s => s with { IsBusy = true, Tts = "Testing synthesis", Error = "" });
            try
            {
                var voice = settings.Voice;
                var request = new TtsRequest(text, new(voice.Name, voice.GptWeightsPath, voice.SovitsWeightsPath,
                    [new(voice.ReferenceAudioPath, voice.PromptText)], settings.Provider));
                // The test portal is played after complete reception; the formal streaming capability is still subject to acceptance by the original session and its Ready mechanism.
                var result = await provider.SynthesizeAsync(settings, request, null, _testCancellation.Token).ConfigureAwait(false);
                Update(s => s with { Tts = $"Synthesis completed: {result.AudioSeconds:F2}s · {result.SampleRate} Hz · {result.SourceEncoding}", Playback = "Test voice is playing" });
                await player.PlayAsync(result.Wav, _testCancellation.Token).ConfigureAwait(false);
                Update(s => s with { Playback = "Test voice playback completed" });
            }
            catch (VoiceException exception)
            {
                Update(s => s with { BackendUnknown = s.BackendUnknown || exception.BackendUnknown,
                    Tts = "Test composition or playback failed", Error = exception.Message });
                throw;
            }
            catch (OperationCanceledException)
            {
                Update(s => s with { Tts = "Test canceled; in-flight request closed", Playback = "Stopped" });
                throw;
            }
            finally
            {
                lock (_captureGate) { _testProvider = null; _testCancellation.Dispose(); _testCancellation = null; }
                Update(s => s with { IsBusy = false });
            }
        }
        finally { _operations.Release(); }
    }

    /// <summary>Cancel test playback immediately; GPT sent requests are still drained by the Provider. </summary>
    public void CancelTestSpeech()
    { lock (_captureGate) _testCancellation?.Cancel(); }

    /// <summary>Read the sound list of the specified engine instance; only server-side engines such as VOICEVOX and VITS will be connected to the Internet. </summary>
    public async Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token = default)
    {
        using var provider = TtsProviderRegistry.Create(settings.Provider!.ProviderId);
        if (!provider.Info.Capabilities.PresetVoices) return Array.Empty<TtsVoiceInfo>();
        return await provider.GetVoicesAsync(settings, token).ConfigureAwait(false);
    }

    /// <summary>Read-only detection service reachability, no synthesis, no weight switching, success does not mean that the backend is idle. </summary>
    public async Task<string> ProbeAsync(AppSettings settings, CancellationToken token = default)
    {
        using var provider = TtsProviderRegistry.Create(settings.Provider!.ProviderId);
        return await provider.ProbeAsync(settings, token).ConfigureAwait(false);
    }
}
