// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using Serilog;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;

/// <summary>Owns two bounded pumps, not its injected dependencies. The DI scope must await disposal
/// before releasing the engine/player/logger. Ordinary cancellation never shuts down the backend.</summary>
public sealed partial class ContinuousVoiceSession(AppSettings settings, ITtsEngine engine, IWavProcessor wav,
    IAudioArtifactStore artifacts, IAudioPlayer player, IVoiceRoutingService? routing = null,
    ILogger? logger = null) : IContinuousVoiceSession
{
    /// <summary>A synchronization lock that protects session state. </summary>
    private readonly object _gate = new();
    /// <summary>This round of monotonic clock is not affected by system time adjustment. </summary>
    private readonly Stopwatch _clock = new();
    /// <summary>All owned work completion signals. </summary>
    private readonly TaskCompletionSource _completion = NewSignal();
    /// <summary>Wake up the waiting pipeline pump. </summary>
    private TaskCompletionSource _changed = NewSignal();
    /// <summary>An event queue for sequential delivery. </summary>
    private readonly Queue<ContinuousVoiceEvent> _notifications = new();
    /// <summary> marks the event being delivered to prevent re-entry from disrupting the order of events. </summary>
    private bool _notifying;
    /// <summary>Save the current round status or configuration corresponding to _started, _accepting, _stopping, _completed, _synthesisDone, _backendUnknown and not reuse across sessions. </summary>
    private bool _started, _accepting, _stopping, _completed, _synthesisDone, _backendUnknown;
    /// <summary>Save the current round status or configuration corresponding to _revision, _epoch, _sequence and not reuse across sessions. </summary>
    private long _revision, _epoch, _sequence;
    /// <summary> Candidate semantic generations have been submitted, covering pending, composite, Ready and broadcast ownership. </summary>
    private long? _offeredRevision;
    /// <summary>Observe the number of leases for footage that has not yet been returned, preventing older versions from being played. </summary>
    private int _observations;
    /// <summary>Save the current round status or configuration corresponding to _pending, _synthesizing and not reuse across sessions. </summary>
    private ContinuousVoiceWork? _pending, _synthesizing;
    /// <summary>The cancellation source of the current composition candidate. </summary>
    private CancellationTokenSource? _synthesisCancellation;
    /// <summary>The complete audio may have reached the effective PCM water level and is waiting to be replaced by the old sentence stream. </summary>
    private ReadyAudio? _ready;
    /// <summary>The current playback and its completion signal. </summary>
    private Playback? _playing;
    /// <summary>The canonical identity, text and dialogue cycle combination of the current voice. </summary>
    private DialogueKey? _currentKey;
    /// <summary>Whether the current identity has started playing to prevent repeated reading. </summary>
    private bool _currentPlayed;
    /// <summary>The latest business error code. </summary>
    private VoiceErrorCode? _error;
    /// <summary>Details of the latest business error. </summary>
    private string? _errorDetail;

    /// <summary>Business events published in order of occurrence. </summary>
    public event Action<ContinuousVoiceEvent>? Event;
    /// <summary>Read the current immutable state snapshot. </summary>
    public ContinuousVoiceSnapshot Snapshot
    {
        get
        {
            lock (_gate) return new(_started, _accepting, _stopping, _completed, _revision, _epoch,
                _pending, _synthesizing, _ready?.Work, _playing?.Work, _backendUnknown, _error, _errorDetail, _observations);
        }
    }

    /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_stopping || _completed) throw new InvalidOperationException("The session is single-use.");
            if (_started) return Task.CompletedTask;
            _started = _accepting = true; _clock.Start();
            // Lifetime ownership exists before Started can synchronously call Stop/Dispose.
            _ = FinishAsync(Task.Run(SynthesisPumpAsync), Task.Run(PlaybackPumpAsync));
            Emit(ContinuousVoiceEventKind.Started);
        }
        return Task.CompletedTask;
    }

    /// <summary> Increment the semantic generation and discard old content that has not been played yet. </summary>
    public void Invalidate(long revision)
    {
        lock (_gate)
        {
            RequireStarted();
            if (!_accepting) return;
            InvalidateCore(revision);
        }
    }

    /// <summary>Publish a new semantic generation within the state lock. </summary>
    private void InvalidateCore(long revision)
    {
        if (revision <= _revision) throw new ArgumentOutOfRangeException(nameof(revision), "Revision must increase.");
        _revision = revision;
        var epoch = _epoch;
        DiscardUnplayed("New semantic generation");
        Emit(ContinuousVoiceEventKind.Invalidated, revision: revision, epoch: epoch);
        Pulse();
    }

    /// <summary>Only accept dialogue candidates that have not yet been submitted in the current version and cycle. </summary>
    public void Offer(ContinuousDialogueCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        lock (_gate)
        {
            RequireStarted();
            if (!_accepting || !IsCurrent(candidate) || _backendUnknown || _offeredRevision == candidate.Generation)
            {
                Emit(ContinuousVoiceEventKind.Discarded, new(candidate), "Candidate is stale, repeated, or session unavailable");
                return;
            }
            if (candidate.SourceSequence < 0 || candidate.ObservedAt < TimeSpan.Zero || string.IsNullOrWhiteSpace(candidate.Dialogue))
                throw new ArgumentException("A candidate needs valid source metadata and dialogue.", nameof(candidate));
            _offeredRevision = candidate.Generation;
            _pending = new(candidate);
            Emit(ContinuousVoiceEventKind.CandidateOffered, _pending);
            Pulse();
        }
    }

    /// <summary> Switch cycles when leaving dialogue, stop playback and wait for it to actually exit. </summary>
    public Task LeaveDialogueAsync(long revision)
    {
        lock (_gate)
        {
            RequireStarted();
            if (!_accepting) return _completion.Task;
            if (revision <= _revision) throw new ArgumentOutOfRangeException(nameof(revision), "Revision must increase.");
            _epoch++; _currentKey = null; _currentPlayed = false;
            var epoch = _epoch;
            InvalidateCore(revision);
            var playing = _playing;
            RequestStop(playing, "Left dialogue");
            Emit(ContinuousVoiceEventKind.LeftDialogue, revision: revision, epoch: epoch);
            return playing?.Completion.Task ?? Task.CompletedTask;
        }
    }

    /// <summary> Obtain the observation lease and prevent new playback until the screen version is determined. </summary>
    public IDisposable BeginObservation()
    {
        lock (_gate)
        {
            RequireStarted();
            if (!_accepting) throw new InvalidOperationException("Session no longer accepts observations.");
            _observations++;
            return new ObservationLease(this);
        }
    }

    /// <summary>Return the observation lease and reawaken playback. </summary>
    private void EndObservation()
    {
        lock (_gate) { _observations--; Pulse(); }
    }

    /// <summary>After closing the input, the latest valid candidates will be automatically emptied and played. </summary>
    public Task CompleteAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            RequireStarted();
            if (_accepting)
            {
                _accepting = false;
                Emit(ContinuousVoiceEventKind.Completing);
                Pulse();
            }
            return WaitForCompletion(cancellationToken);
        }
    }

    /// <summary>Reject follow-up work, cancel unbroadcast content, and wait for existing tasks to be cleared. </summary>
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_stopping && !_completed)
            {
                _stopping = true; _accepting = false;
                DiscardUnplayed("Session stopped");
                RequestStop(_playing, "Session stopped");
                Emit(ContinuousVoiceEventKind.Stopping);
                if (!_started) { _completed = true; _completion.TrySetResult(); }
                Pulse();
            }
            return WaitForCompletion(cancellationToken);
        }
    }

    /// <summary>Asynchronously empty all tasks and then release resources in this round. </summary>
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    /// <summary>cancels the caller's wait without relinquishing actual task ownership. </summary>
    private Task WaitForCompletion(CancellationToken token) => token.CanBeCanceled
        ? _completion.Task.WaitAsync(token) : _completion.Task;

    /// <summary>Observe the completion of the two pipeline pumps and release the final state. </summary>
    private async Task FinishAsync(Task synthesis, Task playback)
    {
        try
        {
            await Task.WhenAll(synthesis, playback).ConfigureAwait(false);
            lock (_gate) { _completed = true; Emit(ContinuousVoiceEventKind.Completed); }
            _completion.TrySetResult();
        }
        catch (Exception exception) { _completion.TrySetException(exception); }
    }

    /// <summary>Discard old candidates that are pending composition and are ready but not yet played. </summary>
    private void DiscardUnplayed(string reason)
    {
        var pending = _pending; var ready = _ready;
        _pending = null; _ready = null;
        ready?.Stream?.Dispose();
        CancelSafely(_synthesisCancellation);
        if (pending is not null) Emit(ContinuousVoiceEventKind.Discarded, pending, reason);
        if (ready is not null) Emit(ContinuousVoiceEventKind.Discarded, ready.Work, reason);
    }

    /// <summary> Determine whether the candidate still belongs to the current semantic generation and dialogue cycle. </summary>
    private bool IsCurrent(ContinuousDialogueCandidate candidate) => !_stopping
        && candidate.Generation == _revision && candidate.Epoch == _epoch;
    /// <summary>Also examines cancellation, semantic generation, and dialogue cycles. </summary>
    private void CheckCurrent(ContinuousVoiceWork work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsCurrent(work.Candidate)) throw new OperationCanceledException(token);
    }
    /// <summary>Reject single-round session operations that have not yet been started. </summary>
    private void RequireStarted()
    {
        if (!_started) throw new InvalidOperationException("Start the session first.");
    }
    /// <summary> Create a completion signal for asynchronous execution continuation to avoid running the caller inside a state lock. </summary>
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Wake up the pipeline pump and recheck the executable work. </summary>
    private void Pulse() { var old = _changed; _changed = NewSignal(); old.TrySetResult(); }

    /// <summary>The request is canceled and the callback exception is logged, but ownership continues to be emptied. </summary>
    private void CancelSafely(CancellationTokenSource? cancellation)
    {
        try { cancellation?.Cancel(); }
        catch (AggregateException exception)
        { (logger ?? Log.Logger).Error(exception, "Continuous voice cancellation callback failed; draining owned work"); }
        catch (ObjectDisposedException) { /* Reentrant playback completion already released the source. */ }
    }

    // Subscribers run under the reentrant monitor so revision/stop decisions are immediately visible.
    // Each pipeline boundary rechecks after notification. Await lifecycle tasks asynchronously; never
    // synchronously block a callback waiting for the operation that is publishing that callback.
    private void Emit(ContinuousVoiceEventKind kind, ContinuousVoiceWork? work = null, string? detail = null,
        VoiceErrorCode? error = null, bool playbackSucceeded = false, long? revision = null, long? epoch = null)
    {
        var value = new ContinuousVoiceEvent(++_sequence, _clock.Elapsed, kind, work?.Candidate.Generation ?? revision ?? _revision,
            work?.Candidate.Epoch ?? epoch ?? _epoch, work?.Candidate.SourceSequence, work, detail, error, playbackSucceeded, _backendUnknown);
        _notifications.Enqueue(value);
        if (_notifying) return;
        _notifying = true;
        try
        {
            while (_notifications.TryDequeue(out var next))
            {
                (logger ?? Log.Logger).Information("{Event}: {@ContinuousVoiceEvent}", "ContinuousVoice", next);
                if (Event is not { } handlers) continue;
                foreach (Action<ContinuousVoiceEvent> handler in handlers.GetInvocationList())
                {
                    try { handler(next); }
                    catch (Exception exception) { (logger ?? Log.Logger).Error(exception, "Continuous voice subscriber failed"); }
                }
            }
        }
        finally { _notifying = false; }
    }

    /// <summary>ObservationLease: Genshin Impact automatic dubbing business type. </summary>
    private sealed class ObservationLease(ContinuousVoiceSession session) : IDisposable
    {
        /// <summary>The session reference currently held. </summary>
        private ContinuousVoiceSession? _session = session;
        /// <summary>Release local resources owned by this instance. </summary>
        public void Dispose() => Interlocked.Exchange(ref _session, null)?.EndObservation();
    }
    /// <summary>DialogueKey: Genshin Impact’s automatic dubbing business type. </summary>
    private sealed record DialogueKey(long Epoch, long Occurrence, ContinuousVoiceIdentity Identity, string Text,
        string GptWeights, string SovitsWeights, string References, TtsProviderSettings? Provider, string? Emotion);
    /// <summary>ReadyAudio: Genshin Impact’s automatic dubbing business type. </summary>
    private sealed record ReadyAudio(ContinuousVoiceWork Work, DialogueKey Key, byte[] Bytes, StreamingPcmAudio? Stream = null);
    /// <summary>Playback: Genshin Impact’s automatic dubbing business type. </summary>
    private sealed class Playback(ContinuousVoiceWork work, DialogueKey key, StreamingPcmAudio? stream = null)
    {
        /// <summary>The playback reference handed over by Ready is not bound to the candidate cancellation token. </summary>
        public StreamingPcmAudio? Stream { get; } = stream;
        /// <summary>Work: The configuration, identity, or status value of the current business object. </summary>
        public ContinuousVoiceWork Work { get; } = work;
        /// <summary>Key: Configuration, identity or status value of the current business object. </summary>
        public DialogueKey Key { get; } = key;
        /// <summary>Cancellation: The configuration, identity, or status value of the current business object. </summary>
        public CancellationTokenSource Cancellation { get; } = new();
        /// <summary>Completion: The configuration, identity, or status value of the current business object. </summary>
        public TaskCompletionSource Completion { get; } = NewSignal();
        /// <summary>StopRequested: The configuration, identity, or status value of the current business object. </summary>
        public bool StopRequested { get; set; }
    }
}
