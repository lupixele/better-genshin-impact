// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using Serilog;
using System.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
/// <summary>ContinuousFrameSession: Genshin Impact’s automatic dubbing business type. </summary>
public sealed partial class ContinuousFrameSession : IAsyncDisposable
{
    /// <summary>Protect ownership of async operations and ensure you stop waiting for issued work. </summary>
    private readonly object _ownership = new();
    /// <summary>Protect the notification queue. Subscriber exceptions will not terminate the pipeline. </summary>
    private readonly object _notificationsGate = new();
    /// <summary>An event queue for sequential delivery. </summary>
    private readonly Queue<ContinuousFrameEvent> _notifications = new();
    /// <summary>Save the current round status or configuration corresponding to _publication, _wake and not reuse across sessions. </summary>
    private readonly SemaphoreSlim _publication = new(1, 1), _wake = new(0, 1);
    /// <summary>Canceling the source of this life cycle. </summary>
    private readonly CancellationTokenSource _lifetime = new();
    /// <summary>This round of monotonic clock is not affected by system time adjustment. </summary>
    private readonly Stopwatch _clock = new();
    /// <summary>A synchronization lock that protects session state. </summary>
    private readonly DialogueFrameGate _gate;
    /// <summary>Screen layout and ink signature viewer. </summary>
    private readonly IContinuousFrameInspector _inspector;
    /// <summary> Stable frame OCR recognition boundaries. </summary>
    private readonly IContinuousFrameRecognizer _recognizer;
    /// <summary>Same wheel dubbing coordinator, owner is responsible for emptying. </summary>
    private readonly IContinuousVoiceSession? _voice;
    /// <summary>Business diagnosis log entry. </summary>
    private readonly ILogger _logger;
    /// <summary> Optional current round counter; does not generate log strings in hot paths. </summary>
    private readonly QuestVoiceMetrics? _metrics;
    /// <summary>Immutable state snapshot for readers to use. </summary>
    private ContinuousFrameState _snapshot = new(0, 0, false, false, false);
    /// <summary>Save the current round status or configuration corresponding to _observation, _ocrTask and not reuse across sessions. </summary>
    private Task _observation = Task.CompletedTask, _ocrTask = Task.CompletedTask;
    /// <summary>Save the current round status or configuration corresponding to _start, _startFinished, _complete, _stop, _dispose and not reuse across sessions. </summary>
    private TaskCompletionSource? _start, _startFinished, _complete, _stop, _dispose;
    /// <summary>Save the current round status or configuration corresponding to _started, _accepting, _observing, _inputEnded and not reuse across sessions. </summary>
    private bool _started, _accepting, _observing, _inputEnded;
    /// <summary> marks the event being delivered to prevent re-entry from disrupting the order of events. </summary>
    private bool _notifying;
    /// <summary>No longer under observation after stopping. </summary>
    private volatile bool _stopped;
    /// <summary>Save the current round status or configuration corresponding to _revision, _epoch, _eventSequence, _lastInputSequence and not reuse across sessions. </summary>
    private long _revision, _epoch, _eventSequence, _lastInputSequence = -1;
    /// <summary>Voice generation is independent of the visual version; it is incremented only when new sentences are accepted, credible clears, or exits. </summary>
    private long _semanticGeneration, _dialogueOccurrence;
    /// <summary>Waiting for subsequent minor changes in independent OCR evidence; only affecting evidence collection scheduling. </summary>
    private TextConfirmation? _confirmation;
    /// <summary>Recently accept credible dialogue anchors corresponding to text, and use existing scene evidence to confirm that the text is cleared. </summary>
    private ContinuousFrameInspection? _dialogueAnchor;
    /// <summary>The starting point of continuous empty text; a single frame or across observation gaps does not constitute a turn boundary. </summary>
    private TimeSpan? _clearAt;
    /// <summary>The number of consecutive and reliable clearing frames, and whether the clearing of this segment has been submitted. </summary>
    private int _clearFrames;
    /// <summary>Clear the evidence and submit it only once. The next turn will be allowed after the text is restored. </summary>
    private bool _clearCommitted;
    /// <summary>The monotonic observation time of the most recently received frame. </summary>
    private TimeSpan? _lastInputTime;
    /// <summary>Save the current round status or configuration corresponding to _pending and do not reuse it across sessions. </summary>
    private OcrWork? _pending;
    /// <summary>Current OCR job cancellation source. </summary>
    private CancellationTokenSource? _activeOcr;
    /// <summary>The most recently officially accepted name and text combination. </summary>
    private AcceptedText? _accepted;

    /// <summary>Establish the business dependencies and initial state of ContinuousFrameSession. </summary>
    public ContinuousFrameSession(ContinuousSettings settings, IContinuousFrameInspector inspector,
        IContinuousFrameRecognizer recognizer, IContinuousVoiceSession? voice = null, ILogger? logger = null, QuestVoiceMetrics? metrics = null)
    { _gate = new(settings); _inspector = inspector; _recognizer = recognizer; _voice = voice; _logger = logger ?? Log.Logger; _metrics = metrics; }
    /// <summary>Business events published in order of occurrence. </summary>
    public event Action<ContinuousFrameEvent>? Event;
    /// <summary>Read the current immutable state snapshot. </summary>
    public ContinuousFrameState Snapshot => Volatile.Read(ref _snapshot);
    /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
    public Task StartAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        TaskCompletionSource completion;
        lock (_ownership)
        {
            if (_stopped) throw new InvalidOperationException("Session is single-use.");
            if (_start is not null) return _start.Task.WaitAsync(token);
            completion = _start = NewSignal();
            _startFinished = NewSignal();
            _started = true; _clock.Start();
            _ocrTask = Task.Run(OcrPumpAsync);
        }
        _ = StartOwnedAsync(completion, token);
        return completion.Task;
    }
    /// <summary>StartOwnedAsync: Execute the corresponding verification or calculation steps in ContinuousFrameSession. </summary>
    private async Task StartOwnedAsync(TaskCompletionSource completion, CancellationToken token)
    {
        try
        {
            if (_voice is not null) await _voice.StartAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (_ownership)
            {
                if (_stopped) throw new InvalidOperationException("Session stopped during start.");
                _accepting = _complete is null;
            }
            Emit(ContinuousFrameEventKind.Started);
            completion.TrySetResult();
        }
        catch (Exception exception)
        {
            // Stop owns draining; awaiting it here would cycle through _startFinished.
            _ = StopAsync();
            completion.TrySetException(exception);
        }
        finally { _startFinished!.TrySetResult(); }
    }
    // A synchronous reservation and copy precede the first asynchronous boundary.
    public Task ObserveAsync(long sequence, TimeSpan observedAt, ReadOnlyMemory<byte> bytes, CancellationToken token = default, bool dialogueExitConfirmed = false)
    {
        TaskCompletionSource completion;
        lock (_ownership)
        {
            if (!_accepting || _stopped) return Task.FromException(new InvalidOperationException("Session no longer accepts frames."));
            if (_observing) return Task.FromException(new InvalidOperationException("Concurrent observations are not queued."));
            if (sequence < 0 || sequence <= _lastInputSequence || observedAt < TimeSpan.Zero || observedAt <= _lastInputTime)
                return Task.FromException(new ArgumentException("Frame sequence/time must strictly increase."));
            _lastInputSequence = sequence; _lastInputTime = observedAt; _observing = true;
            completion = NewSignal(); _observation = completion.Task;
        }
        IDisposable? lease = null;
        try
        {
            lease = _voice?.BeginObservation();
            var frame = new ContinuousFrameSnapshot(sequence, observedAt, bytes, dialogueExitConfirmed);
            _ = ObserveOwnedAsync(frame, lease, completion, token);
        }
        catch (Exception exception)
        {
            FinishObservation(lease, completion, exception);
        }
        return completion.Task;
    }
    /// <summary>Process reserved observation work and return ownership at the end. </summary>
    private async Task ObserveOwnedAsync(ContinuousFrameSnapshot frame, IDisposable? lease, TaskCompletionSource completion, CancellationToken token)
    {
        Exception? failure = null;
        try
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            var inspectionStart = Stopwatch.GetTimestamp();
            ContinuousFrameInspection inspection;
            try { inspection = await _inspector.InspectAsync(frame, cancellation.Token).ConfigureAwait(false); }
            finally { _metrics?.Record(QuestVoiceMetric.Inspection, Stopwatch.GetTimestamp() - inspectionStart); }
            await _publication.WaitAsync().ConfigureAwait(false);
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var decision = _gate.Observe(frame, inspection);
                Emit(ContinuousFrameEventKind.Observed, frame, decision.Reason, inspection);
                if (_stopped) throw new OperationCanceledException(_lifetime.Token);
                if (decision.Invalidate)
                {
                    Invalidate(frame, decision.Reason, decision.Leave);
                }
                ObserveDialogueClear(frame, inspection, decision);
                UpdateSnapshot();
                var targeted = ShouldConfirm(frame, decision);
                if ((decision.Recognize || targeted) && !_stopped)
                {
                    if (_pending is { } previous) EmitWork(ContinuousFrameEventKind.Discarded, previous, "LatestPendingReplaced");
                    _pending = new(frame, inspection, _revision, _epoch, Stopwatch.GetTimestamp());
                    if (targeted && _confirmation is { } confirmation)
                        _confirmation = confirmation with { Attempts = confirmation.Attempts + 1, LastRequestedAt = frame.ObservedAt };
                    EmitWork(ContinuousFrameEventKind.OcrQueued, _pending, targeted ? "TargetedTextConfirmation" : null); Pulse();
                }
            }
            finally { _publication.Release(); }
        }
        catch (Exception exception)
        {
            failure = exception;
            try
            {
                await _publication.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (!_stopped) { _gate.Reset(); Invalidate(frame, "InspectionFailedOrCancelled"); }
                    Emit(ContinuousFrameEventKind.Failed, frame, exception.Message); UpdateSnapshot();
                }
                finally { _publication.Release(); }
            }
            catch (Exception reportingFailure)
            { failure = new AggregateException(exception, reportingFailure); }
        }
        finally { FinishObservation(lease, completion, failure); }
    }
    /// <summary>Return the lease and concurrent reservation first, and then notify the caller of completion. </summary>
    private void FinishObservation(IDisposable? lease, TaskCompletionSource completion, Exception? failure)
    {
        try { lease?.Dispose(); }
        catch (Exception exception) { failure = failure is null ? exception : new AggregateException(failure, exception); }
        // A caller awaiting this task may submit the next frame immediately. Publish completion only
        // after both the voice publication barrier and our synchronous reservation have been released.
        lock (_ownership) _observing = false;
        if (failure is null) completion.TrySetResult(); else completion.TrySetException(failure);
    }
    /// <summary>The visual version only discards screenshots/OCR; voice ownership ends only after trusted departure. </summary>
    private void Invalidate(ContinuousFrameSnapshot frame, string reason, bool leave = false)
    {
        _revision++;
        CancelSafely(_activeOcr);
        if (_pending is { } pending) EmitWork(ContinuousFrameEventKind.Discarded, pending, reason);
        _pending = null; _confirmation = null;
        _clearAt = null; _clearFrames = 0;
        if (leave)
        {
            _epoch++; _accepted = null; _dialogueAnchor = null; _clearCommitted = false;
            // The voice session owns this playback wait. Its pumps are drained by our terminal path.
            _semanticGeneration++;
            if (_voice is not null) _ = _voice.LeaveDialogueAsync(_semanticGeneration);
            Emit(ContinuousFrameEventKind.LeftDialogue, frame, reason);
        }
        Emit(ContinuousFrameEventKind.Invalidated, frame, reason);
    }
    /// <summary>The request is canceled and the callback exception is logged, but ownership continues to be emptied. </summary>
    private void CancelSafely(CancellationTokenSource? cancellation)
    {
        try { cancellation?.Cancel(); }
        catch (AggregateException exception) { _logger.Error(exception, "Continuous frame cancellation callback failed; draining owned work"); }
        catch (ObjectDisposedException) { /* Completion already released the cancellation source. */ }
    }
    /// <summary>Wake up the pipeline pump and recheck the executable work. </summary>
    private void Pulse() { if (_wake.CurrentCount == 0) try { _wake.Release(); } catch (SemaphoreFullException) { } }
    /// <summary>Publish an immutable snapshot for other threads to read. </summary>
    private void UpdateSnapshot(bool completed = false) => Volatile.Write(ref _snapshot, new(_revision, _epoch, _gate.Stable, completed, _stopped, _semanticGeneration));
    /// <summary> Create a completion signal for asynchronous execution continuation to avoid running the caller inside a state lock. </summary>
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>OcrWork: The business type of automatic dubbing for Genshin Impact. </summary>
    private sealed record OcrWork(ContinuousFrameSnapshot Frame, ContinuousFrameInspection Inspection, long Revision, long Epoch, long QueuedAt);
    /// <summary>Bounded forensic state; no timer is used to create and accept evidence. </summary>
    private sealed record TextConfirmation(AcceptedText Text, long Revision, long Epoch, long Generation,
        long SourceSequence, TimeSpan LastRequestedAt, int Attempts = 0);
    /// <summary>AcceptedText: Genshin Impact automatic dubbing business type. </summary>
    private sealed record AcceptedText(string? Name, Core.Routing.SpeakerNameStatus Status, string Text);
}
