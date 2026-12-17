using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Streaming Ready enters the existing continuous dialogue state machine, covering succession, versioning and resource ownership. </summary>
public sealed class StreamingContinuousTests
{
    /// <summary>The first PCM of B is available for playback but the HTTP is not EOF, and it can only take over once after A actually exits. </summary>
    [Fact]
    public async Task FirstPlayableBReplacesAWithoutWaitingForEofOrOverlappingDevices()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var bBody = new StreamingTransportTests.GateBody(StreamingTransportTests.PcmWave()); var posts = 0;
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(
            Interlocked.Increment(ref posts) == 2 ? bBody : new MemoryStream(StreamingTransportTests.PcmWave()))));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            f.Offer(1, "A"); var a = await output.NextAsync();
            f.Offer(2, "B"); await bBody.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await a.Stop.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(f.Events, e => e.Kind == ContinuousVoiceEventKind.SynthesisCompleted && e.Revision == 2);
            Assert.Single(output.All); a.Exit.TrySetResult(true);
            var b = await output.NextAsync(); Assert.Equal(1, output.MaximumActive);
            bBody.Release.TrySetResult(false); await f.EventAsync(ContinuousVoiceEventKind.SynthesisCompleted, 2);
            b.Exit.TrySetResult(true); await f.Session.CompleteAsync();
            Assert.Equal(2, output.All.Count);
        }
        finally { bBody.Release.TrySetResult(false); output.ReleaseAll(); }
    }

    /// <summary>A cannot be stopped if only B header is received; C expires B, and B cannot be released Ready or played if it is late. </summary>
    [Fact]
    public async Task HeaderOnlyBDoesNotStopAAndLateBDoesNotPlayAfterC()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var bBody = new StreamingTransportTests.GateBody(StreamingTransportTests.EmptyHeader(), StreamingTransportTests.PcmWave()[44..]);
        var posts = 0;
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(
            Interlocked.Increment(ref posts) == 2 ? bBody : new MemoryStream(StreamingTransportTests.PcmWave()))));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            f.Offer(1, "A"); var a = await output.NextAsync();
            f.Offer(2, "B"); await bBody.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(a.Token.IsCancellationRequested); Assert.False(a.Stop.Task.IsCompleted);
            f.Offer(3, "C"); Assert.False(bBody.ReadToken.IsCancellationRequested); Assert.Equal(2, posts);
            bBody.Release.TrySetResult(false); await a.Stop.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.DoesNotContain(f.Events, e => e.Kind == ContinuousVoiceEventKind.PlaybackStarted && e.Revision == 2);
            a.Exit.TrySetResult(true); var c = await output.NextAsync();
            c.Exit.TrySetResult(true); await f.Session.CompleteAsync();
            Assert.Contains(f.Events, e => e.Kind == ContinuousVoiceEventKind.PlaybackStarted && e.Revision == 3);
            Assert.Equal(2, output.All.Count);
        }
        finally { bBody.Release.TrySetResult(false); output.ReleaseAll(); }
    }

    /// <summary>When the new B arrives while the current A is still streaming synthesis, A cannot be cut off immediately due to candidate cancellation. </summary>
    [Fact]
    public async Task NewCandidateDoesNotCancelAlreadyPlayingStreamBeforeReplacementReady()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var aBody = new StreamingTransportTests.GateBody(StreamingTransportTests.PcmWave());
        using var bBody = new StreamingTransportTests.GateBody(StreamingTransportTests.EmptyHeader(), StreamingTransportTests.PcmWave()[44..]);
        var posts = 0;
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(
            Interlocked.Increment(ref posts) == 1 ? aBody : bBody)));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            f.Offer(1, "A"); var a = await output.NextAsync();
            await aBody.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10)); f.Offer(2, "B");
            Assert.False(a.Token.IsCancellationRequested); Assert.False(aBody.ReadToken.IsCancellationRequested);
            Assert.Equal(1, posts); aBody.Release.TrySetResult(false);
            await bBody.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(a.Token.IsCancellationRequested);
            using (var reader = a.Source.CreateReader()) Assert.Equal(2, reader.Read(new byte[2], 0, 2));
            bBody.Release.TrySetResult(false); await a.Stop.Task.WaitAsync(TimeSpan.FromSeconds(10));
            a.Exit.TrySetResult(true); var b = await output.NextAsync(); b.Exit.TrySetResult(true);
            await f.Session.CompleteAsync(); Assert.Equal(1, output.MaximumActive);
        }
        finally { aBody.Release.TrySetResult(false); bBody.Release.TrySetResult(false); output.ReleaseAll(); }
    }

    /// <summary>Stop immediately stops the device but still has HTTP until normal EOF, no spool leaks after that. </summary>
    [Fact]
    public async Task StopStopsLocalOutputButWaitsForHttpDrainAndReleasesSpool()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var body = new StreamingTransportTests.GateBody(StreamingTransportTests.PcmWave());
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(body)));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            f.Offer(1, "A"); var a = await output.NextAsync();
            var stopping = f.Session.StopAsync(); Assert.True(a.Token.IsCancellationRequested); Assert.False(stopping.IsCompleted);
            a.Exit.TrySetResult(true); Assert.False(body.ReadToken.IsCancellationRequested);
            body.Release.TrySetResult(false); await stopping.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(f.Session.Snapshot.BackendUnknown);
            Assert.Empty(Directory.GetFiles(f.Settings.Output.AudioDirectory, "*.stream.pcm"));
        }
        finally { body.Release.TrySetResult(false); output.ReleaseAll(); }
    }

    /// <summary>Observation leases prevent new playbacks and streams that complete first cannot bypass the visual version check. </summary>
    [Fact]
    public async Task ObservationLeasePreventsPrematureStreamingPlayback()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(new MemoryStream(StreamingTransportTests.PcmWave()))));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            using var lease = f.Session.BeginObservation();
            f.Offer(1, "A"); await f.EventAsync(ContinuousVoiceEventKind.AudioReady, 1);
            Assert.Empty(output.All);
            f.Offer(2, "B"); await f.EventAsync(ContinuousVoiceEventKind.AudioReady, 2);
            Assert.Empty(output.All); lease.Dispose();
            var b = await output.NextAsync(); b.Exit.TrySetResult(true); await f.Session.CompleteAsync();
            Assert.Single(output.All);
            Assert.DoesNotContain(f.Events, e => e.Kind == ContinuousVoiceEventKind.PlaybackStarted && e.Revision == 1);
        }
        finally { output.ReleaseAll(); }
    }

    /// <summary>Test startup snapshot with streaming enabled; no other dialogue parameters changed. </summary>
    private static AppSettings StreamingSettings(ContinuousVoiceFixture f) => f.Settings with
    { Protocol = new(StreamPlayback: true) };

    /// <summary>After the stream that has started playing is disconnected, this sentence will be stopped and subsequent requests will be frozen, without false alarms, and it will end normally. </summary>
    [Fact]
    public async Task InterruptedPlayingStreamStopsAndBlocksPendingCandidate()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var body = new StreamingTransportTests.GateBody(StreamingTransportTests.PcmWave()); var posts = 0;
        using var engine = StreamingTransportTests.Engine((_, _) =>
        { Interlocked.Increment(ref posts); return Task.FromResult(StreamingTransportTests.Audio(body)); });
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        try
        {
            f.Offer(1, "A"); var a = await output.NextAsync(); f.Offer(2, "B");
            body.Release.TrySetResult(true); await f.EventAsync(ContinuousVoiceEventKind.CandidateFailed, 1);
            await a.Stop.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(f.Session.Snapshot.BackendUnknown); Assert.Null(f.Session.Snapshot.Pending); Assert.Equal(1, posts);
            a.Exit.TrySetResult(true); await f.Session.CompleteAsync();
            Assert.Single(output.All); Assert.Empty(Directory.GetFiles(f.Settings.Output.AudioDirectory, "*.stream.pcm"));
        }
        finally { body.Release.TrySetResult(true); output.ReleaseAll(); }
    }

    /// The new version is submitted synchronously in the <summary>Ready event, and the old stream reference is released immediately without disturbing the HTTP owner in transit. </summary>
    [Fact]
    public async Task ReentrantInvalidationAtStreamingReadyDiscardsOldLeaseWithoutLeaking()
    {
        await using var f = new ContinuousVoiceFixture(); var output = new Output();
        using var engine = StreamingTransportTests.Engine((_, _) => Task.FromResult(StreamingTransportTests.Audio(new MemoryStream(StreamingTransportTests.PcmWave()))));
        await f.StartAsync(engine, new WavProcessor(), StreamingSettings(f), output);
        f.Session.Event += value =>
        {
            if (value.Kind == ContinuousVoiceEventKind.AudioReady && value.Revision == 1) f.Offer(2, "B");
        };
        try
        {
            f.Offer(1, "A"); var b = await output.NextAsync(); b.Exit.TrySetResult(true); await f.Session.CompleteAsync();
            Assert.DoesNotContain(f.Events, e => e.Kind == ContinuousVoiceEventKind.PlaybackStarted && e.Revision == 1);
            Assert.Contains(f.Events, e => e.Kind == ContinuousVoiceEventKind.PlaybackStarted && e.Revision == 2);
            Assert.Single(output.All); Assert.Empty(Directory.GetFiles(f.Settings.Output.AudioDirectory, "*.stream.pcm"));
        }
        finally { output.ReleaseAll(); }
    }

    /// <summary>Once in the device life cycle, cancellation and actual exit can be controlled separately. </summary>
    private sealed record Play(StreamingPcmAudio Source, CancellationToken Token)
    {
        /// <summary>actually outputs the thread exit signal. </summary>
        public TaskCompletionSource<bool> Exit { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
        /// <summary>Received local stop request. </summary>
        public TaskCompletionSource<bool> Stop { get; } = ContinuousVoiceFixture.NewCompletion<bool>();
    }

    /// <summary>Do not open the sound card's controllable single-device player to verify the session schedule itself. </summary>
    private sealed class Output : ContinuousVoiceFixture.Calls<Play>, IStreamingAudioPlayer
    {
        /// <summary>Currently the only device owner. </summary>
        private Play? _current;
        /// <summary>Automatically complete late work when testing exits. </summary>
        private bool _release;
        /// <summary>Detect overlapping playback. </summary>
        private int _active;
        /// <summary>Maximum number of simultaneously active devices. </summary>
        public int MaximumActive { get; private set; }
        /// <summary>Streaming test prohibits silent return to full file playback. </summary>
        public Task PlayAsync(byte[] wav, CancellationToken cancellationToken) => throw new InvalidOperationException("Expected incremental playback");
        /// <summary>Start a single incremental playback, and test the stop request and actual exit separately. </summary>
        public async Task PlayStreamingAsync(StreamingPcmAudio source, CancellationToken cancellationToken)
        {
            var call = new Play(source, cancellationToken); Assert.Null(_current); _current = call;
            MaximumActive = Math.Max(MaximumActive, Interlocked.Increment(ref _active)); Add(call);
            using var registration = cancellationToken.Register(() => call.Stop.TrySetResult(true));
            if (_release) call.Exit.TrySetResult(true);
            try { await call.Exit.Task; }
            finally { _current = null; Interlocked.Decrement(ref _active); }
        }
        /// <summary>Request to stop without pretending to have exited. </summary>
        public void Stop() => _current?.Stop.TrySetResult(true);
        /// <summary>Ensure that failed tests also drain the fixture. </summary>
        public void ReleaseAll() { _release = true; foreach (var call in All) call.Exit.TrySetResult(true); }
    }
}
