using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Ported regression verification: ContinuousFrameLifetimeTests. </summary>
public sealed class ContinuousFrameLifetimeTests
{
    /// <summary>Ported regression verification: CompleteDuringStartWaitsForStartAndDoesNotReopenInput. </summary>
    [Fact]
    public async Task CompleteDuringStartWaitsForStartAndDoesNotReopenInput()
    {
        await using var fixture = new ContinuousFrameFixture();
        await fixture.Voice.StartAsync();
        var voice = new HeldStart(fixture.Voice.Session);
        await using var session = new ContinuousFrameSession(ContinuousFrameGateTests.Settings, fixture.Inspect, fixture.Ocr, voice);
        var start = session.StartAsync();
        var completion = session.CompleteAsync();
        Assert.False(completion.IsCompleted);
        voice.Release.TrySetResult();
        await start; await completion.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ObserveAsync(0, TimeSpan.Zero, new byte[] { 1 }));
        Assert.True(session.Snapshot.Completed);
    }

    /// <summary>Ported regression verification: DisposeDuringStartWaitsForTheActualStartExit. </summary>
    [Fact]
    public async Task DisposeDuringStartWaitsForTheActualStartExit()
    {
        await using var fixture = new ContinuousFrameFixture();
        await fixture.Voice.StartAsync();
        var voice = new HeldStart(fixture.Voice.Session);
        var session = new ContinuousFrameSession(ContinuousFrameGateTests.Settings, fixture.Inspect, fixture.Ocr, voice);
        var start = session.StartAsync();
        var dispose = session.DisposeAsync().AsTask();
        Assert.False(dispose.IsCompleted);
        voice.Release.TrySetResult();
        await Assert.ThrowsAsync<InvalidOperationException>(() => start);
        await dispose.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(session.Snapshot.Stopped);
    }

    /// <summary>Ported regression validation: EmptyFirstRecognitionCanAdvanceWhenRecheckConfirmsNewText. </summary>
    [Fact]
    public async Task EmptyFirstRecognitionCanAdvanceWhenRecheckConfirmsNewText()
    {
        await using var fixture = new ContinuousFrameFixture(); await fixture.StartAsync(true);
        await fixture.Stable(0, 0); (await fixture.Ocr.NextAsync()).Complete(" ");
        await fixture.EventAsync(ContinuousFrameEventKind.Discarded, 2);
        var generation = fixture.Session.Snapshot.SemanticGeneration;
        await fixture.Frame(3, 1400); await fixture.Frame(4, 2400);
        (await fixture.Ocr.NextAsync()).Complete("new text");
        await fixture.EventAsync(ContinuousFrameEventKind.CandidateAccepted, 4);
        await fixture.Session.CompleteAsync();
        Assert.True(fixture.Session.Snapshot.SemanticGeneration > generation);
        Assert.Single(fixture.Events, value => value.Kind == ContinuousFrameEventKind.CandidateAccepted);
    }

    /// <summary>Port regression verification: HeldStart. </summary>
    private sealed class HeldStart(IContinuousVoiceSession inner) : IContinuousVoiceSession
    {
        /// <summary>Port regression verification: Release. </summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Start the current single-round pipeline; repeated calls will use the existing startup task. </summary>
        public async Task StartAsync(CancellationToken token = default) { await Release.Task; }
        /// <summary>Read the current immutable state snapshot. </summary>
        public ContinuousVoiceSnapshot Snapshot => inner.Snapshot;
        /// <summary>Business events published in order of occurrence. </summary>
        public event Action<ContinuousVoiceEvent>? Event { add => inner.Event += value; remove => inner.Event -= value; }
        /// <summary> Increment the visual version and discard old content that has not been played yet. </summary>
        public void Invalidate(long revision) => inner.Invalidate(revision);
        /// <summary>Only accept dialogue candidates that have not yet been submitted in the current version and cycle. </summary>
        public void Offer(ContinuousDialogueCandidate candidate) => inner.Offer(candidate);
        /// <summary>Forward real route pre-check, test wrapper cannot silently skip the same sentence ownership judgment. </summary>
        public Task<bool> MatchesCurrentDialogueAsync(ContinuousDialogueCandidate candidate, CancellationToken token = default)
            => inner.MatchesCurrentDialogueAsync(candidate, token);
        /// <summary> Switch cycles when leaving dialogue, stop playback and wait for it to actually exit. </summary>
        public Task LeaveDialogueAsync(long revision) => inner.LeaveDialogueAsync(revision);
        /// <summary> Obtain the observation lease and prevent new playback until the screen version is determined. </summary>
        public IDisposable BeginObservation() => inner.BeginObservation();
        /// <summary>After closing the input, the latest valid candidates will be automatically emptied and played. </summary>
        public Task CompleteAsync(CancellationToken token = default) => inner.CompleteAsync(token);
        /// <summary>Reject follow-up work, cancel unbroadcast content, and wait for existing tasks to be cleared. </summary>
        public Task StopAsync(CancellationToken token = default) => inner.StopAsync(token);
        /// <summary>Asynchronously empty all tasks and then release resources in this round. </summary>
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
