using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Port regression verification: ContinuousFrameFixture. </summary>
internal sealed class ContinuousFrameFixture : IAsyncDisposable
{
    /// <summary>Port regression verification: Voice. </summary>
    public ContinuousVoiceFixture Voice { get; } = new();
    /// <summary>Port regression verification: Inspect. </summary>
    public Inspector Inspect { get; } = new();
    /// <summary>Port regression verification: Ocr. </summary>
    public Recognizer Ocr { get; } = new();
    /// <summary>Port regression verification: Session. </summary>
    public ContinuousFrameSession Session { get; private set; } = null!;
    /// <summary>Port regression verification: Events. </summary>
    public ConcurrentQueue<ContinuousFrameEvent> Events { get; } = new();
    /// <summary>Ported regression verification: events. </summary>
    private readonly ConcurrentDictionary<(ContinuousFrameEventKind, long), TaskCompletionSource<ContinuousFrameEvent>> _events = new();
    /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
    public async Task StartAsync(bool ocrOnly = false, Func<IContinuousVoiceSession, IContinuousVoiceSession>? wrapVoice = null)
    {
        if (!ocrOnly) await Voice.StartAsync();
        Session = new(ContinuousFrameGateTests.Settings, Inspect, Ocr, ocrOnly ? null : wrapVoice?.Invoke(Voice.Session) ?? Voice.Session);
        Session.Event += value =>
        {
            Events.Enqueue(value);
            if (value.SourceSequence is { } sequence)
                _events.GetOrAdd((value.Kind, sequence), _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(value);
        };
        await Session.StartAsync();
    }
    /// <summary>Port regression verification: Frame. </summary>
    public Task Frame(long sequence, int ms, int content = 1) => Session.ObserveAsync(sequence, TimeSpan.FromMilliseconds(ms), new byte[] { (byte)content });
    /// <summary>Port regression verification: EventAsync. </summary>
    public Task<ContinuousFrameEvent> EventAsync(ContinuousFrameEventKind kind, long sequence) =>
        _events.GetOrAdd((kind, sequence), _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(TimeSpan.FromSeconds(10));
    /// <summary>Port regression verification: Stable. </summary>
    public async Task Stable(long first, int ms, int content = 1)
    { await Frame(first, ms, content); await Frame(first + 1, ms + 200, content); await Frame(first + 2, ms + 400, content); }
    /// <summary>Asynchronously empty all tasks and then release resources in this round. </summary>
    public async ValueTask DisposeAsync()
    {
        Inspect.Release.TrySetResult(); Ocr.ReleaseAll(); Voice.Engine.ReleaseAll(); Voice.Player.ReleaseAll();
        if (Session is not null) await Session.DisposeAsync();
        await Voice.DisposeAsync();
    }
    /// <summary>Port regression verification: Inspector. </summary>
    public sealed class Inspector : IContinuousFrameInspector
    {
        /// <summary>Port regression verification: Hold. </summary>
        public bool Hold { get; set; }
        /// <summary>Injects unknown layout into real frame state machine testing and does not replace playback or candidate logic. </summary>
        public SceneDecisionKind? NonSelectedKind { get; set; }
        /// <summary>Inject reliable clearing evidence from the same key of the real selector. </summary>
        public bool ClearDialogueEvidence { get; set; }
        /// <summary>Simulates that another dividing line has pixels but exceeds the upper limit of thickness. The original Selected is still only valid. </summary>
        public bool InvalidOtherSeparatorEvidence { get; set; }
        /// <summary>Remove the only valid separator line in the clear frame. </summary>
        public bool DropSelectedSeparatorEvidence { get; set; }
        /// <summary>Diagnostic reason for unknown layout. </summary>
        public string UnknownReason { get; set; } = "UnsupportedTextGeometry";
        /// <summary>Port regression verification: Reached. </summary>
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Port regression verification: Release. </summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Port regression verification: Last. </summary>
        public ContinuousFrameSnapshot? Last { get; private set; }
        /// <summary>Read the scene and measure the ink in the dialogue area. </summary>
        public async Task<ContinuousFrameInspection> InspectAsync(ContinuousFrameSnapshot frame, CancellationToken token)
        {
            Last = frame; Reached.TrySetResult();
            if (Hold) await Release.Task;
            var result = ContinuousFrameGateTests.Inspection(identity: frame.Bytes.Span[0].ToString(), selected: frame.Bytes.Span[0] != 0);
            // The evidence for the selected frame comes from the same catalog; clearing only changes the text, retaining trusted names and separators.
            if (result.Selection.Decision.Kind == SceneDecisionKind.Selected || ClearDialogueEvidence)
            {
                var evidence = new Dictionary<string, double> { ["NamePixels"] = 200, ["NameTallComponents"] = 2,
                    ["StandardSeparator.Rows"] = DropSelectedSeparatorEvidence ? 0 : 2, ["StandardSeparator.SideRun"] = 200,
                    ["TitleSeparator.Rows"] = InvalidOtherSeparatorEvidence ? 10 : 0, ["TitleSeparator.SideRun"] = 200,
                    ["TextPixels"] = ClearDialogueEvidence ? 0 : 100, ["TextComponents"] = ClearDialogueEvidence ? 0 : 5 };
                result = result with { Selection = result.Selection with { Decision = result.Selection.Decision with { Evidence = evidence } } };
                if (ClearDialogueEvidence) result = result with { Signature = null, Selection = result.Selection with
                    { Profile = null, Decision = result.Selection.Decision with
                        { Kind = SceneDecisionKind.Rejected, Reason = "NoSupportedDialogueFrame", LayoutId = null } } };
            }
            return NonSelectedKind is { } kind ? result with { Signature = null, Selection = result.Selection with
                { Profile = null, Decision = result.Selection.Decision with { Kind = kind, Reason = UnknownReason } } } : result;
        }
    }
    /// <summary>Port regression verification: Recognition. </summary>
    public sealed record Recognition(ContinuousFrameSnapshot Frame, CancellationToken Token)
    {
        /// <summary>Port regression verification: Result. </summary>
        public TaskCompletionSource<ImageOcrResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Port regression verification: Complete. </summary>
        public void Complete(string text = "hello", string? name = "甘雨") => Result.TrySetResult(new(1920, 1080,
            new(1920, 1080, []), [], name, text, new("model", "controlled"), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
    }
    /// <summary>Ported regression verification: Recognizer. </summary>
    public sealed class Recognizer : ContinuousVoiceFixture.Calls<Recognition>, IContinuousFrameRecognizer
    {
        /// <summary>Port regression verification: release. </summary>
        private bool _release;
        /// <summary>Perform recognition under unchecked and configured constraints. </summary>
        public Task<ImageOcrResult> RecognizeAsync(ContinuousFrameSnapshot frame, ContinuousFrameInspection inspection, CancellationToken token)
        { var call = new Recognition(frame, token); Add(call); if (_release) call.Complete(); return call.Result.Task; }
        /// <summary>Port regression verification: ReleaseAll. </summary>
        public void ReleaseAll() { _release = true; foreach (var call in All) call.Complete(); }
    }
    /// <summary>Port regression verification: ObservingVoice. </summary>
    public sealed class ObservingVoice(IContinuousVoiceSession inner) : IContinuousVoiceSession
    {
        /// <summary>Port regression verification: ObservationEnding. </summary>
        public Action? ObservationEnding { get; set; }
        /// <summary>Read the current immutable state snapshot. </summary>
        public ContinuousVoiceSnapshot Snapshot => inner.Snapshot;
        /// <summary>Business events published in order of occurrence. </summary>
        public event Action<ContinuousVoiceEvent>? Event { add => inner.Event += value; remove => inner.Event -= value; }
        /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
        public Task StartAsync(CancellationToken token = default) => inner.StartAsync(token);
        /// <summary> Increment the visual version and discard old content that has not been played yet. </summary>
        public void Invalidate(long revision) => inner.Invalidate(revision);
        /// <summary>Only accept dialogue candidates that have not yet been submitted in the current version and cycle. </summary>
        public void Offer(ContinuousDialogueCandidate candidate) => inner.Offer(candidate);
        /// <summary>Forward real route pre-check, the wrapper cannot silently degenerate into "a new sentence when the name changes". </summary>
        public Task<bool> MatchesCurrentDialogueAsync(ContinuousDialogueCandidate candidate, CancellationToken token = default)
            => inner.MatchesCurrentDialogueAsync(candidate, token);
        /// <summary> Switch cycles when leaving dialogue, stop playback and wait for it to actually exit. </summary>
        public Task LeaveDialogueAsync(long revision) => inner.LeaveDialogueAsync(revision);
        /// <summary> Obtain the observation lease and prevent new playback until the screen version is determined. </summary>
        public IDisposable BeginObservation() => new Lease(inner.BeginObservation(), () => ObservationEnding?.Invoke());
        /// <summary>After closing the input, the latest valid candidates will be automatically emptied and played. </summary>
        public Task CompleteAsync(CancellationToken token = default) => inner.CompleteAsync(token);
        /// <summary>Reject follow-up work, cancel unbroadcast content, and wait for existing tasks to be cleared. </summary>
        public Task StopAsync(CancellationToken token = default) => inner.StopAsync(token);
        /// <summary>Asynchronously empty all tasks and then release resources in this round. </summary>
        public ValueTask DisposeAsync() => inner.DisposeAsync();
        /// <summary>Port regression verification: Lease. </summary>
        private sealed class Lease(IDisposable inner, Action ending) : IDisposable
        {
            /// <summary>Release local resources owned by this instance. </summary>
            public void Dispose() { try { ending(); } finally { inner.Dispose(); } }
        }
    }
}
