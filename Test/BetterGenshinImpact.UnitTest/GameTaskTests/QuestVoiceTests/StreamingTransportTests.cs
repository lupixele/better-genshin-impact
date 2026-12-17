using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Real engine and controlled HTTP flow verification, does not call the user's GPT-SoVITS. </summary>
public sealed class StreamingTransportTests
{
    /// <summary>HTTP has been transferred to readable PCM before it ends, and will never wait for the entire section to be streamed again. </summary>
    [Fact]
    public async Task ReadyPrecedesEofAndPlaybackLeaseOutlivesHttp()
    {
        using var fixture = new RoutingFixture(); using var body = new GateBody(PcmWave());
        using var engine = Engine((_, _) => Task.FromResult(Audio(body)));
        var ready = ContinuousVoiceFixture.NewCompletion<StreamingPcmAudio>();
        var synthesis = engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), source =>
        { source.Retain(); ready.TrySetResult(source); }, null, default);
        using var audio = await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await body.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(synthesis.IsCompleted);
        using var reader = audio.CreateReader();
        var bytes = new byte[2]; Assert.Equal(2, reader.Read(bytes, 0, 2));
        Assert.NotEqual(0, bytes[0]);
        body.Release.TrySetResult(false);
        var result = await synthesis;
        Assert.Equal(32000, result.SampleRate);
        Assert.Equal(32000, audio.PcmBytes);
        Assert.Equal(2, reader.Read(bytes, 0, 2));
    }

    /// <summary> Only the file header cannot cut off old sentences; no audio after normal EOF is a recoverable format error. </summary>
    [Fact]
    public async Task HeaderOnlyNeverPublishesReadyAndDoesNotPoisonBackend()
    {
        using var fixture = new RoutingFixture(); var posts = 0; var calls = 0;
        using var engine = Engine((_, _) =>
        {
            calls++; return Task.FromResult(Audio(new MemoryStream(++posts == 1 ? EmptyHeader() : PcmWave())));
        });
        var readyCount = 0;
        var error = await Assert.ThrowsAsync<VoiceException>(() => engine.SynthesizeStreamingAsync(Settings(fixture),
            Request(fixture), _ => readyCount++, null, default));
        Assert.Equal(VoiceErrorCode.InvalidAudio, error.Code); Assert.False(error.BackendUnknown); Assert.Equal(0, readyCount);
        Assert.NotEmpty((await engine.SynthesizeAsync(Settings(fixture), Request(fixture), null, default)).Wav);
        Assert.Equal(2, calls);
    }

    /// <summary>Canceling a request that has not received PCM must wait for EOF, and the next request cannot be cut off first. </summary>
    [Fact]
    public async Task CancellationDrainsIssuedHttpBeforeNextWeightsAndDoesNotPublishLateReady()
    {
        using var fixture = new RoutingFixture(); using var body = new GateBody(EmptyHeader(), PcmWave()[44..]);
        var requests = 0; var posts = 0;
        using var engine = new GptSovitsEngine(_ => new HttpClient(new RoutingTransportTests.Handler((message, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(message.Method == HttpMethod.Get ? RoutingTransportTests.Success()
                : Interlocked.Increment(ref posts) == 1 ? Audio(body) : Audio(new MemoryStream(PcmWave())));
        })), new ReferenceAudioSelector(), new WavProcessor());
        using var cancel = new CancellationTokenSource(); var ready = 0;
        var first = engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), _ => ready++, null, cancel.Token);
        await body.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancel.Cancel();
        var second = engine.SynthesizeAsync(Settings(fixture), Request(fixture), null, default);
        Assert.Equal(3, requests); Assert.False(first.IsCompleted); Assert.False(second.IsCompleted);
        Assert.False(body.ReadToken.IsCancellationRequested);
        body.Release.TrySetResult(false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.NotEmpty((await second).Wav); Assert.Equal(6, requests); Assert.Equal(0, ready);
    }

    /// <summary>The source that has been played does not use the candidate cancellation token and can still receive remaining data for the old voice to continue. </summary>
    [Fact]
    public async Task CancellationAfterReadyKeepsExistingSourceUsableUntilEof()
    {
        using var fixture = new RoutingFixture(); var wave = PcmWave();
        using var body = new GateBody(wave[..16044], wave[16044..]);
        using var engine = Engine((_, _) => Task.FromResult(Audio(body)));
        using var cancel = new CancellationTokenSource();
        var ready = ContinuousVoiceFixture.NewCompletion<StreamingPcmAudio>();
        var task = engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), source =>
        { source.Retain(); ready.TrySetResult(source); }, null, cancel.Token);
        using var audio = await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await body.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancel.Cancel();
        Assert.False(body.ReadToken.IsCancellationRequested); body.Release.TrySetResult(false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        using var reader = audio.CreateReader();
        var received = new byte[32000]; Assert.Equal(received.Length, reader.Read(received, 0, received.Length));
        Assert.Equal(wave[44..], received);
    }

    /// <summary>The transmission failure in the middle remains unknown to the backend; subsequent Read=0 cannot be used as recovery proof. </summary>
    [Fact]
    public async Task InterruptedStreamPoisonsBackendAndFailsPublishedSource()
    {
        using var fixture = new RoutingFixture(); using var body = new GateBody(PcmWave());
        using var engine = Engine((_, _) => Task.FromResult(Audio(body)));
        var ready = ContinuousVoiceFixture.NewCompletion<StreamingPcmAudio>();
        var task = engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), source =>
        { source.Retain(); ready.TrySetResult(source); }, null, default);
        using var audio = await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        body.Release.TrySetResult(true);
        var error = await Assert.ThrowsAsync<VoiceException>(() => task);
        Assert.True(error.BackendUnknown); Assert.Equal(VoiceErrorCode.InterruptedResponse, error.Code);
        using var reader = audio.CreateReader(); Assert.Throws<VoiceException>(() => reader.Read(new byte[2], 0, 2));
        var blocked = await Assert.ThrowsAsync<VoiceException>(() => engine.SynthesizeAsync(Settings(fixture), Request(fixture), null, default));
        Assert.Equal(VoiceErrorCode.BackendUnknown, blocked.Code);
    }

    /// <summary>Headers and undersampled frames across network chunks must not lose PCM. </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4095)]
    public async Task ArbitraryReadBoundariesPreserveExactPcm(int blockSize)
    {
        using var fixture = new RoutingFixture(); var wave = PcmWave();
        using var engine = Engine((_, _) => Task.FromResult(Audio(new FragmentedBody(wave, blockSize))));
        var result = await engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), _ => { }, null, default);
        Assert.Equal(new WavProcessor().ValidateCompletedResponse(wave).Bytes, result.Wav);
    }

    /// <summary> Repeated RIFF header is not audio; still drains to normal EOF after detection. </summary>
    [Fact]
    public async Task RepeatedHeaderIsRejectedWithoutPlayingHeaderBytes()
    {
        using var fixture = new RoutingFixture(); var wave = PcmWave();
        using var engine = Engine((_, _) => Task.FromResult(Audio(new FragmentedBody(wave.Concat(wave).ToArray(), 31))));
        var error = await Assert.ThrowsAsync<VoiceException>(() => engine.SynthesizeStreamingAsync(Settings(fixture), Request(fixture), _ => { }, null, default));
        Assert.Equal(VoiceErrorCode.InvalidAudio, error.Code); Assert.False(error.BackendUnknown);
    }

    /// <summary>All tests use existing small asset fixtures with isolated output directories. </summary>
    internal static AppSettings Settings(RoutingFixture fixture) => new(fixture.Root, new("http://localhost:19001/"),
        new(1, 3, 20), fixture.LegacyVoice, new(fixture.Root));
    /// <summary>The request only references the fixture asset. </summary>
    internal static TtsRequest Request(RoutingFixture fixture) => new("测试对白", new("测试声线",
        fixture.LegacyVoice.GptWeightsPath, fixture.LegacyVoice.SovitsWeightsPath,
        [new(fixture.LegacyVoice.ReferenceAudioPath, fixture.LegacyVoice.PromptText)]));
    /// <summary>Make a half-second PCM with non-zero samples. </summary>
    internal static byte[] PcmWave() => WavAndReferenceTests.Wave(32000,
        Enumerable.Range(0, 16000).Select(i => (short)(i % 2 == 0 ? 300 : -300)).ToArray());
    /// <summary>Empty data length header for native streaming protocol. </summary>
    internal static byte[] EmptyHeader() => WavAndReferenceTests.Wave(32000, []);
    /// <summary>The weight switch returns success, and only tts enters the controlled response. </summary>
    internal static GptSovitsEngine Engine(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) =>
        new(_ => new HttpClient(new RoutingTransportTests.Handler((message, token) => message.Method == HttpMethod.Get
            ? Task.FromResult(RoutingTransportTests.Success()) : handler(message, token))), new ReferenceAudioSelector(), new WavProcessor());
    /// <summary>Simulate audio HTTP responses. </summary>
    internal static HttpResponseMessage Audio(Stream stream)
    {
        var content = new StreamContent(stream); content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        return new(HttpStatusCode.OK) { Content = content };
    }

    /// <summary>Pause after first paragraph to verify Ready/Cancel/Ownership of next request. </summary>
    internal sealed class GateBody(byte[] initial, byte[]? remainder = null) : MemoryStream(initial)
    {
        /// <summary>Sent request is waiting for the next network block. </summary>
        public TaskCompletionSource<bool> Waiting { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
        /// <summary>true simulates current interruption, false sends the remaining PCM and EOF normally. </summary>
        public TaskCompletionSource<bool> Release { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
        /// <summary>The HTTP read token has been sent, which is used to confirm that candidate cancellation will not disconnect the connection. </summary>
        public CancellationToken ReadToken { get; private set; }
        /// <summary>Remaining PCM reading position. </summary>
        private int _remaining;
        /// <summary>Provides true asynchronous segmented network reading. </summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length) return await base.ReadAsync(buffer, cancellationToken);
            ReadToken = cancellationToken; Waiting.TrySetResult(true);
            if (await Release.Task.WaitAsync(cancellationToken)) throw new IOException("Controlled midstream failure");
            var bytes = remainder ?? []; var count = Math.Min(buffer.Length, bytes.Length - _remaining);
            bytes.AsMemory(_remaining, count).CopyTo(buffer); _remaining += count; return count;
        }
    }

    /// <summary>Network Read boundaries have absolutely nothing to do with WAV headers/PCM frames. </summary>
    private sealed class FragmentedBody(byte[] bytes, int blockSize) : MemoryStream(bytes)
    {
        /// <summary>Limit each asynchronous read to the specified size. </summary>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(buffer.Length, blockSize)], cancellationToken);
    }
}
