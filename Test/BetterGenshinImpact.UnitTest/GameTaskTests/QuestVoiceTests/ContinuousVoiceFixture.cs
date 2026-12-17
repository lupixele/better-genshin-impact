using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Threading.Channels;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Port regression verification: ContinuousVoiceFixture. </summary>
internal sealed class ContinuousVoiceFixture : IAsyncDisposable
{
    /// <summary>Port regression verification: Catalog. </summary>
    public RoutingFixture Catalog { get; } = new();
    /// <summary>Port regression verification: Engine. </summary>
    public Speech Engine { get; } = new();
    /// <summary>Port regression verification: Artifacts. </summary>
    public Store Artifacts { get; } = new();
    /// <summary>Port regression verification: Player. </summary>
    public Audio Player { get; } = new();
    /// <summary>Port regression verification: Routing. </summary>
    public Resolver Routing { get; } = new();
    /// <summary>Port regression verification: Events. </summary>
    public ConcurrentQueue<ContinuousVoiceEvent> Events { get; } = new();
    /// <summary>Ported regression verification: events. </summary>
    private readonly ConcurrentDictionary<(ContinuousVoiceEventKind, long), TaskCompletionSource<ContinuousVoiceEvent>> _events = new();
    /// <summary>Port regression verification: Session. </summary>
    public ContinuousVoiceSession Session { get; private set; } = null!;
    /// <summary>Port regression verification: Settings. </summary>
    public AppSettings Settings => new(Catalog.Root, new("http://localhost:19001/"), new(1, 20, 20), Catalog.LegacyVoice,
        new(Path.Combine(Catalog.Root, "audio")), Routing: new(Catalog.CatalogPath));

    /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
    public async Task StartAsync(ITtsEngine? engine = null, IWavProcessor? wav = null, AppSettings? settings = null,
        IAudioPlayer? player = null)
    {
        await Catalog.WriteAsync();
        Session = new(settings ?? Settings, engine ?? Engine, wav ?? new Validator(), Artifacts, player ?? Player, Routing);
        Session.Event += value =>
        {
            Events.Enqueue(value);
            _events.GetOrAdd((value.Kind, value.Revision), _ => NewCompletion<ContinuousVoiceEvent>()).TrySetResult(value);
        };
        await Session.StartAsync();
    }

    /// <summary>Port regression verification: Candidate. </summary>
    public static ContinuousDialogueCandidate Candidate(long revision, string text, string name = "甘雨", long epoch = 0) =>
        new(revision, epoch, revision, TimeSpan.FromMilliseconds(revision), "sha", "dialogue", name, SpeakerNameStatus.Accepted, text);

    /// <summary>Only accept dialogue candidates that have not yet been submitted in the current version and cycle. </summary>
    public void Offer(long revision, string text, string name = "甘雨", long? epoch = null)
    {
        Session.Invalidate(revision);
        Session.Offer(Candidate(revision, text, name, epoch ?? Session.Snapshot.Epoch));
    }

    /// <summary>Port regression verification: EventAsync. </summary>
    public Task<ContinuousVoiceEvent> EventAsync(ContinuousVoiceEventKind kind, long revision) =>
        _events.GetOrAdd((kind, revision), _ => NewCompletion<ContinuousVoiceEvent>()).Task.WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>Play the full WAV in a worker thread using the default shared output, which can be canceled and waits for actual completion. </summary>
    public async Task<Playback> PlayAsync(long revision, string text, string name = "甘雨")
    {
        Offer(revision, text, name);
        var synthesis = await Engine.NextAsync();
        synthesis.Complete();
        return await Player.NextAsync();
    }

    /// <summary>Asynchronously empty all tasks and then release resources in this round. </summary>
    public async ValueTask DisposeAsync()
    {
        Engine.ReleaseAll(); Artifacts.ReleaseAll(); Routing.ReleaseAll(); Player.ReleaseAll();
        if (Session is not null) await Session.DisposeAsync();
        Catalog.Dispose();
    }

    /// <summary>Port regression verification: NewCompletion. </summary>
    public static TaskCompletionSource<T> NewCompletion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Ported regression verification: Calls. </summary>
    public abstract class Calls<T>
    {
        /// <summary>Port regression verification: calls. </summary>
        private readonly Channel<T> _calls = Channel.CreateUnbounded<T>();
        /// <summary>Port regression verification: All. </summary>
        public ConcurrentQueue<T> All { get; } = new();
        /// <summary>Port regression verification: Add. </summary>
        protected void Add(T call) { All.Enqueue(call); _calls.Writer.TryWrite(call); }
        /// <summary>Port regression verification: NextAsync. </summary>
        public Task<T> NextAsync() => _calls.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>Transplantation regression verification: Synthesis. </summary>
    internal sealed class Synthesis(TtsRequest request, CancellationToken token)
    {
        /// <summary>Port regression verification: Request. </summary>
        public TtsRequest Request { get; } = request;
        /// <summary>Port regression verification: Token. </summary>
        public CancellationToken Token { get; } = token;
        /// <summary>Port regression verification: Result. </summary>
        public TaskCompletionSource<TtsResult> Result { get; } = NewCompletion<TtsResult>();
        /// <summary>Port regression verification: Complete. </summary>
        public void Complete() => Result.TrySetResult(new(System.Text.Encoding.UTF8.GetBytes(Request.Text), .1, .01, 1, 32000, 1, ReferenceFallback.None));
    }
    /// <summary>Port regression verification: Speech. </summary>
    internal sealed class Speech : Calls<Synthesis>, ITtsEngine
    {
        /// <summary>Port regression verification: Shutdowns. </summary>
        public int Shutdowns { get; private set; }
        /// <summary>Port regression verification: release. </summary>
        private bool _release;
        /// <summary> Switch the voice weight serially and read the complete voice response. Discard the result after canceling. </summary>
        public Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
        {
            var call = new Synthesis(request, cancellationToken); Add(call);
            if (_release) call.Complete();
            return call.Result.Task;
        }
        /// <summary>Port regression verification: ReleaseAll. </summary>
        public void ReleaseAll() { _release = true; foreach (var call in All) call.Complete(); }
        /// <summary>Interrupt local HTTP wait and do not send a shutdown command to the backend. </summary>
        public void Shutdown() => Shutdowns++;
    }
    /// <summary>Port regression verification: Save. </summary>
    internal sealed class Save(byte[] bytes, CancellationToken token)
    {
        /// <summary>Port regression verification: Bytes. </summary>
        public byte[] Bytes { get; } = bytes;
        /// <summary>Port regression verification: Token. </summary>
        public CancellationToken Token { get; } = token;
        /// <summary>Port regression verification: Result. </summary>
        public TaskCompletionSource<string> Result { get; } = NewCompletion<string>();
        /// <summary>Port regression verification: Complete. </summary>
        public void Complete() => Result.TrySetResult("saved.wav");
    }
    /// <summary>Port regression verification: Store. </summary>
    internal sealed class Store : Calls<Save>, IAudioArtifactStore
    {
        /// <summary>Port regression verification: Hold. </summary>
        public bool Hold { get; set; }
        /// <summary>Write the complete audio to a temporary file first, and then atomically move it to the current round directory. </summary>
        public Task<string> SaveAsync(string directory, byte[] wav, CancellationToken cancellationToken)
        {
            var call = new Save(wav, cancellationToken); Add(call);
            if (!Hold) call.Complete();
            return call.Result.Task;
        }
        /// <summary>Port regression verification: ReleaseAll. </summary>
        public void ReleaseAll() { Hold = false; foreach (var call in All) call.Complete(); }
    }
    /// <summary>Port regression verification: Playback. </summary>
    internal sealed class Playback(string text, CancellationToken token)
    {
        /// <summary>Port regression verification: Text. </summary>
        public string Text { get; } = text;
        /// <summary>Port regression verification: Token. </summary>
        public CancellationToken Token { get; } = token;
        /// <summary>Port regression verification: Exit. </summary>
        public TaskCompletionSource<bool> Exit { get; } = NewCompletion<bool>();
        /// <summary>Requests the current output device to stop. </summary>
        public TaskCompletionSource<bool> Stop { get; } = NewCompletion<bool>();
    }
    /// <summary>Port regression verification: Audio. </summary>
    internal sealed class Audio : Calls<Playback>, IAudioPlayer
    {
        /// <summary>Ported regression verification: current. </summary>
        private Playback? _current;
        /// <summary>Port regression verification: release. </summary>
        private bool _release;
        /// <summary>Port regression verification: active. </summary>
        private int _active;
        /// <summary>Port regression verification: MaximumActive. </summary>
        public int MaximumActive { get; private set; }
        /// <summary>Ported regression verification: StopCount. </summary>
        public int StopCount { get; private set; }
        /// <summary>Play the full WAV in a worker thread using the default shared output, which can be canceled and waits for actual completion. </summary>
        public async Task PlayAsync(byte[] wav, CancellationToken cancellationToken)
        {
            var call = new Playback(System.Text.Encoding.UTF8.GetString(wav), cancellationToken);
            Assert.Null(_current);
            _current = call; MaximumActive = Math.Max(MaximumActive, Interlocked.Increment(ref _active)); Add(call);
            if (_release) call.Exit.TrySetResult(true);
            try { await call.Exit.Task; }
            finally { _current = null; Interlocked.Decrement(ref _active); }
        }
        /// <summary>Requests the current output device to stop. </summary>
        public void Stop() { StopCount++; _current?.Stop.TrySetResult(true); }
        /// <summary>Port regression verification: ReleaseAll. </summary>
        public void ReleaseAll() { _release = true; foreach (var call in All) call.Exit.TrySetResult(true); }
    }
    /// <summary>Port regression verification: Resolve. </summary>
    internal sealed class Resolve(VoiceRoutingRequest request, CancellationToken token)
    {
        /// <summary>Port regression verification: Request. </summary>
        public VoiceRoutingRequest Request { get; } = request;
        /// <summary>Port regression verification: Token. </summary>
        public CancellationToken Token { get; } = token;
        /// <summary>Port regression verification: Release. </summary>
        public TaskCompletionSource<bool> Release { get; } = NewCompletion<bool>();
    }
    /// <summary>Port regression verification: Resolver. </summary>
    internal sealed class Resolver : Calls<Resolve>, IVoiceRoutingService
    {
        /// <summary>Port regression verification: Hold. </summary>
        public bool Hold { get; set; }
        /// <summary>Click to accept the name to analyze the character and actual voice, and keep the reason behind it. </summary>
        public async Task<VoiceRoutingResult> ResolveAsync(VoiceRoutingRequest request, CancellationToken cancellationToken)
        {
            var call = new Resolve(request, cancellationToken); Add(call);
            if (Hold) await call.Release.Task;
            return await new VoiceRoutingService(new SpeakerCatalogLoader(), new SpeakerRouter()).ResolveAsync(request, CancellationToken.None);
        }
        /// <summary>Port regression verification: ReleaseAll. </summary>
        public void ReleaseAll() { Hold = false; foreach (var call in All) call.Release.TrySetResult(true); }
    }
    /// <summary>Ported regression verification: Validator. </summary>
    private sealed class Validator : IWavProcessor
    {
        /// <summary>Verify complete PCM16 WAV header, length, sample rate and non-silent samples. </summary>
        public WavAudio ValidateCompletedResponse(byte[] bytes) => new(bytes, 1, 32000, 1);
    }
}
