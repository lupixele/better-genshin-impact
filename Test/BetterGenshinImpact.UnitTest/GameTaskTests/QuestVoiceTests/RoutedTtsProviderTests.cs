using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Verify the true dispatch boundaries and resource ownership of the Provider/instance/voice. </summary>
public sealed class RoutedTtsProviderTests
{
    /// <summary>GPT profile’s Ready reference and EOF must directly use the underlying streaming protocol. </summary>
    [Fact]
    public async Task Streaming_profile_preserves_ready_source_and_waits_for_underlying_completion()
    {
        var root = Path.Combine(Path.GetTempPath(), "RoutedStream", Guid.NewGuid().ToString("N"));
        var backend = new StreamingProvider(root);
        using var routed = new RoutedTtsProvider(binding => Settings(binding.Provider!), TtsProviderRegistry.GetInfo("voicevox"), _ => backend);
        var request = new TtsRequest("流式", new("GPT角色", "", "", [], new("gpt-sovits", "remote", "")));
        StreamingPcmAudio? retained = null;
        Assert.True(routed.CanStream(request));
        var pending = routed.SynthesizeStreamingAsync(Settings(new("voicevox")), request,
            source => { source.Retain(); retained = source; }, null, default);
        await backend.Ready.Task;
        Assert.False(pending.IsCompleted);
        Assert.Same(backend.Source, retained);
        backend.EndOfResponse.SetResult();
        await pending;
        Assert.True(retained!.IsReady);
        retained.Dispose();
        Assert.Empty(Directory.GetFiles(root));
        Directory.Delete(root);
    }

    /// <summary>No cross-talk between different profiles, reusing Provider with the same instance, cancellation and Unknown propagation as they are. </summary>
    [Fact]
    public async Task Dispatch_preserves_voice_instance_cancellation_and_unknown()
    {
        var made = new List<RecordingProvider>();
        var defaults = Settings(new("voicevox", "local", "default"));
        using var routed = new RoutedTtsProvider(binding => Settings(binding.Provider!), TtsProviderRegistry.GetInfo("voicevox"),
            id => { var provider = new RecordingProvider(id); made.Add(provider); return provider; });
        TtsRequest Request(string id, string instance, string voice) => new("你好", new("角色声线", "", "", [], new(id, instance, voice)));
        await routed.SynthesizeAsync(defaults, Request("voicevox", "local", "one"), null, default);
        await routed.SynthesizeAsync(defaults, Request("gpt-sovits", "remote", "two"), null, default);
        await routed.SynthesizeAsync(defaults, Request("voicevox", "local", "three"), null, default);
        Assert.Equal(2, made.Count);
        Assert.Equal(new[] { "one", "three" }, made[0].VoiceIds);
        Assert.Equal("remote", made[1].LastSettings!.Provider!.InstanceId);
        Assert.False(routed.CanStream(Request("voicevox", "local", "one")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => routed.SynthesizeAsync(defaults, Request("voicevox", "local", "one"), null, new(true)));
        made[1].Failure = new VoiceException(VoiceErrorCode.BackendUnknown, "unknown", backendUnknown: true);
        var error = await Assert.ThrowsAsync<VoiceException>(() => routed.SynthesizeAsync(defaults, Request("gpt-sovits", "remote", "two"), null, default));
        Assert.Same(made[1].Failure, error);
        routed.Shutdown();
        Assert.All(made, provider => Assert.True(provider.Stopped));
        routed.Dispose();
        Assert.All(made, provider => Assert.Equal(1, provider.DisposeCount));
    }

    /// <summary>Construct startup snapshots that do not rely on files or networks. </summary>
    private static AppSettings Settings(TtsProviderSettings provider) => new("", new("http://localhost/"), new(1, 1, 1),
        new("voice", "", "", "", ""), new(""), Provider: provider);

    /// <summary>Records the actual received snapshot and does not simulate the behavior of the dispatcher itself. </summary>
    private class RecordingProvider(string id) : ITtsProvider
    {
        /// <summary>The engine represented by this instance. </summary>
        public TtsProviderInfo Info => TtsProviderRegistry.GetInfo(id);
        /// <summary>Received sound identification. </summary>
        public List<string> VoiceIds { get; } = [];
        /// <summary>The most recent complete snapshot. </summary>
        public AppSettings? LastSettings { get; private set; }
        /// <summary>Inject backend state errors to verify not being wrapped or swallowed. </summary>
        public Exception? Failure { get; set; }
        /// <summary>Exit notification has occurred. </summary>
        public bool Stopped { get; private set; }
        /// The <summary> instance is released only once. </summary>
        public int DisposeCount { get; private set; }
        /// <summary>Save actual dispatch parameters, cancel before sending. </summary>
        public Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null) return Task.FromException<TtsResult>(Failure);
            LastSettings = settings; VoiceIds.Add(settings.Provider!.VoiceId);
            return Task.FromResult(new TtsResult([], 0, 0, 0, 24000, 1, ReferenceFallback.None));
        }
        /// <summary>Parameter verification is covered by the actual Provider and additional protocol tests. </summary>
        public void Validate(AppSettings settings) { }
        /// <summary>No remote sound list. </summary>
        public Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token) => Task.FromResult<IReadOnlyList<TtsVoiceInfo>>([]);
        /// <summary>Passive detection. </summary>
        public Task<string> ProbeAsync(AppSettings settings, CancellationToken token) => Task.FromResult("test");
        /// <summary>Record exit. </summary>
        public void Shutdown() => Stopped = true;
        /// <summary>Record the number of releases. </summary>
        public void Dispose() => DisposeCount++;
    }

    /// <summary>Controllable Ready/EOF streaming backend, isolated network only, actual use of production PCM source ownership. </summary>
    private sealed class StreamingProvider(string root) : RecordingProvider("gpt-sovits"), IStreamingTtsEngine
    {
        /// <summary>Notifies the caller that Ready has been received. </summary>
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Normal EOF released by test. </summary>
        public TaskCompletionSource EndOfResponse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>The underlying true PCM source. </summary>
        public StreamingPcmAudio? Source { get; private set; }
        /// <summary>The transfer holds the first reference, and the Ready user retains it individually. </summary>
        public async Task<TtsResult> SynthesizeStreamingAsync(AppSettings settings, TtsRequest request, Action<StreamingPcmAudio> ready,
            IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
        {
            using var source = Source = new StreamingPcmAudio(root, 24000, 1);
            await source.AppendAsync(new byte[] { 1, 0, 255, 255 }, cancellationToken);
            source.Complete(); ready(source); Ready.SetResult();
            await EndOfResponse.Task.WaitAsync(cancellationToken);
            return new(source.ToWav(), 0, 0, .001, 24000, 1, ReferenceFallback.None);
        }
    }
}
