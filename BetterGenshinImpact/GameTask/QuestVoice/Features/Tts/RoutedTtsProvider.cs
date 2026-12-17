using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>The session's own voice dispatcher; the underlying Provider continues to have protocol, drain, and unknown states. </summary>
public sealed class RoutedTtsProvider(Func<VoiceBinding, AppSettings> resolve,
    TtsProviderInfo defaultInfo, Func<string, ITtsProvider>? create = null) : ITtsProvider, IStreamingTtsEngine
{
    /// <summary>Use the same lock for exit and instance creation to avoid missing late instances when exiting. </summary>
    private readonly object _gate = new();
    /// <summary>The connection instance has an independent back-end state, and different voices in the same instance reuse the security cut-off state. </summary>
    private readonly Dictionary<(string Provider, string Instance), ITtsProvider> _providers = [];
    /// <summary>Reject any new requests after exiting. </summary>
    private bool _stopped;
    /// <summary>Release idempotence to avoid repeated processing of the underlying HTTP life cycle. </summary>
    private bool _disposed;
    /// <summary>The default engine is used for general diagnostics only, sentence-by-sentence selection is determined by vocal references. </summary>
    public TtsProviderInfo Info => defaultInfo;
    /// <summary>Dispatch on a sentence-by-sentence basis, without capturing or reinterpreting underlying cancellations and BackendUnknown. </summary>
    public Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = Select(settings, request);
        return Get(selected).SynthesizeAsync(selected, request, progress, cancellationToken);
    }
    /// <summary>Judge actual streaming capabilities on a request-by-request basis. </summary>
    public bool CanStream(TtsRequest request) => TtsProviderRegistry.GetInfo(resolve(request.Voice).Provider!.ProviderId).Capabilities.Streaming;
    /// <summary>Transfer streaming Ready ownership directly to the original implementation. </summary>
    public Task<TtsResult> SynthesizeStreamingAsync(AppSettings settings, TtsRequest request, Action<StreamingPcmAudio> ready,
        IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = Select(settings, request);
        if (Get(selected) is not IStreamingTtsEngine streaming)
            throw new VoiceException(VoiceErrorCode.Configuration, "The selected voice's engine does not support streaming.");
        return streaming.SynthesizeStreamingAsync(selected, request, ready, progress, cancellationToken);
    }
    /// <summary>Verify default configuration. </summary>
    public void Validate(AppSettings settings) => Get(settings).Validate(settings);
    /// <summary>Default engine sound list. </summary>
    public Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token) => Get(settings).GetVoicesAsync(settings, token);
    /// <summary>Read-only default instance probe. </summary>
    public Task<string> ProbeAsync(AppSettings settings, CancellationToken token) => Get(settings).ProbeAsync(settings, token);
    /// <summary>Abort all created instances on exit. </summary>
    public void Shutdown()
    {
        lock (_gate)
        {
            _stopped = true;
            foreach (var provider in _providers.Values) provider.Shutdown();
        }
    }
    /// <summary>Release all instances of this round. </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _stopped = true;
            foreach (var provider in _providers.Values) provider.Dispose();
        }
    }

    /// <summary>The voice snapshot is from the frozen configuration, and the output directory and playback protocol belong to the current session. </summary>
    private AppSettings Select(AppSettings settings, TtsRequest request) => resolve(request.Voice) with
        { Output = settings.Output, Protocol = settings.Protocol };

    /// <summary>The same instance retains the original Provider and does not lose empty/unknown status between sentence-by-sentence synthesis. </summary>
    private ITtsProvider Get(AppSettings settings)
    {
        var reference = settings.Provider ?? new();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_stopped) throw new OperationCanceledException("TTS session closed.");
            var key = (reference.ProviderId, reference.InstanceId);
            if (!_providers.TryGetValue(key, out var provider))
                _providers.Add(key, provider = (create ?? TtsProviderRegistry.Create)(reference.ProviderId));
            provider.Validate(settings);
            return provider;
        }
    }
}
