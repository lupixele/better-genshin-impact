using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Ported regression verification: ContinuousFrameSessionTests. </summary>
public sealed class ContinuousFrameSessionTests
{
    /// <summary>Synthetic ownership remains valid across visual versions of the same sentence. </summary>
    [Fact] public async Task VisualChangePreservesSameDialogueSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("晚安啦，小可爱");
        var synthesis = await f.Voice.Engine.NextAsync();
        await f.Stable(3, 500, 2);
        Assert.False(synthesis.Token.IsCancellationRequested);
        (await f.Ocr.NextAsync()).Complete("晚安啦，小可爱");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 5);
        Assert.Single(f.Voice.Engine.All);
    }

    /// <summary>A short-term loss of selection will only cause the OCR to expire, and the valid voice will not be discarded. </summary>
    [Fact] public async Task TransientMissingSelectionPreservesSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete();
        var synthesis = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 500, 0);
        Assert.False(synthesis.Token.IsCancellationRequested);
        Assert.Equal(0, f.Session.Snapshot.Epoch);
    }

    /// <summary>A single null recognition does not constitute new semantics or dialogue clearing boundaries. </summary>
    [Fact] public async Task SingleEmptyOcrPreservesSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete();
        var synthesis = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete(" ");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        Assert.False(synthesis.Token.IsCancellationRequested);
        Assert.Single(f.Voice.Engine.All);
    }
    /// <summary>Changes of single words in long sentences are evidenced first; the next real stable frame can be confirmed without waiting for 2 seconds. </summary>
    [Fact] public async Task LongSingleCharacterChangeNeedsFreshOcrEvidence()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("我们今天一起去远方看风景");
        var first = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        Assert.False(first.Token.IsCancellationRequested);
        await f.Frame(5, 2600); var confirmation = await f.Ocr.NextAsync();
        Assert.Equal(5, confirmation.Frame.Sequence);
        confirmation.Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.CandidateAccepted, 5);
        Assert.True(first.Token.IsCancellationRequested);
        Assert.Equal(2, f.Session.Snapshot.SemanticGeneration);
        Assert.Equal(1, f.Session.Snapshot.Revision);
    }

    /// <summary> Comma alternate multiplexing first voice ownership. </summary>
    [Fact] public async Task CommaJitterReusesInFlightSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("晚安啦，小可爱");
        var first = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("晚安啦小可爱");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
        Assert.Single(f.Voice.Engine.All);
    }

    /// <summary>Clearly clear the discarded old unplayed voices; the recovery of the same text belongs to the new turn. </summary>
    [Fact] public async Task ReliableDialogueClearAllowsSameTextInNewOccurrence()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("重复正文");
        var first = await f.Voice.Engine.NextAsync();
        f.Inspect.ClearDialogueEvidence = true;
        await f.Frame(3, 500); Assert.False(first.Token.IsCancellationRequested);
        await f.Frame(4, 700); Assert.True(first.Token.IsCancellationRequested);
        Assert.Contains(f.Events, e => e.Detail == "ConfirmedDialogueClear");
        first.Complete(); f.Inspect.ClearDialogueEvidence = false;
        await f.Stable(5, 800); (await f.Ocr.NextAsync()).Complete("重复正文");
        var second = await f.Voice.Engine.NextAsync();
        Assert.Equal("重复正文", second.Request.Text);
        Assert.Equal(1, f.Voice.Session.Snapshot.Synthesizing!.Candidate.DialogueOccurrence);
    }

    /// <summary>After the visual version changes during the confirmation period, expired OCR cannot accept candidates or cancel old voices. </summary>
    [Fact] public async Task VisualChangeDiscardsPendingTextConfirmationEvidence()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("我们今天一起去远方看风景");
        var first = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        await f.Frame(5, 2600); var stale = await f.Ocr.NextAsync();
        await f.Frame(6, 2700, 2); stale.Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 5);
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
    }
    /// <summary>Variant alternation will trigger up to two additional OCRs and will be automatically accepted regardless of time. </summary>
    [Fact] public async Task TargetedConfirmationBudgetIsBoundedAndNeverAcceptsOnTimeAlone()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("我们今天一起去远方看风景");
        var first = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        await f.Frame(5, 2600); (await f.Ocr.NextAsync()).Complete("我们今天一同去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 5);
        await f.Frame(6, 2800); (await f.Ocr.NextAsync()).Complete("我们明天一起去远方看风景");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 6);
        await f.Frame(7, 3000); await f.Frame(8, 3200);
        Assert.Equal(4, f.Ocr.All.Count);
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
    }

    /// <summary>Reliably clear and retain the old sentences that have been played, and take over after the new words are ready. </summary>
    [Fact] public async Task ReliableDialogueClearPreservesPlayingAudioUntilNewOccurrenceReady()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("重复正文");
        (await f.Voice.Engine.NextAsync()).Complete(); var playing = await f.Voice.Player.NextAsync();
        f.Inspect.ClearDialogueEvidence = true;
        await f.Frame(3, 500); await f.Frame(4, 700);
        Assert.False(playing.Stop.Task.IsCompleted);
        f.Inspect.ClearDialogueEvidence = false;
        await f.Stable(5, 800); (await f.Ocr.NextAsync()).Complete("重复正文");
        var second = await f.Voice.Engine.NextAsync();
        Assert.False(playing.Stop.Task.IsCompleted);
        second.Complete(); await playing.Stop.Task.WaitAsync(TimeSpan.FromSeconds(10));
        playing.Exit.TrySetResult(true); await f.Voice.Player.NextAsync();
        Assert.Equal(2, f.Voice.Engine.All.Count);
    }
    /// <summary>Changing the same canonical alias requires checking the actual route first, and the syntactic sentence being synthesized cannot be discarded. </summary>
    [Fact] public async Task CanonicalAliasChangePreservesInFlightSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("same", "甘雨");
        var first = await f.Voice.Engine.NextAsync();
        var classified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Session.Event += e => { if (e.SourceSequence == 4 && e.Kind is ContinuousFrameEventKind.Discarded
            or ContinuousFrameEventKind.CandidateAccepted) classified.TrySetResult(); };
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("same", "测试别名");
        await classified.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
        Assert.Single(f.Voice.Engine.All);
    }
    /// <summary>The alias pre-check retains the initially accepted sentence-end punctuation, and can still change sentences in time when the actual tone changes later. </summary>
    [Fact] public async Task AliasRouteRecheckDoesNotRewriteAcceptedSentenceEnding()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("你好？", "甘雨");
        var first = await f.Voice.Engine.NextAsync();
        Assert.Single(f.Voice.Engine.All);
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("你好", "测试别名");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        Assert.Single(f.Voice.Engine.All);
        Assert.False(first.Token.IsCancellationRequested);
        await f.Stable(5, 2600, 2);
        (await f.Ocr.NextAsync()).Complete("你好！", "测试别名");
        await f.EventAsync(ContinuousFrameEventKind.CandidateAccepted, 7);
        // The old composition is canceled and completed once by fake, allowing the serial pump to drain and enter the new sentence.
        first.Complete();
        await f.Voice.Engine.NextAsync();
        Assert.Equal(2, f.Voice.Engine.All.Count);
    }
    /// <summary>Positive Rows of an invalid separator cannot replace the only valid separator when Selected. </summary>
    [Fact] public async Task InvalidOtherSeparatorCannotConfirmDialogueClear()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        f.Inspect.InvalidOtherSeparatorEvidence = true;
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("same");
        var first = await f.Voice.Engine.NextAsync();
        f.Inspect.ClearDialogueEvidence = true; f.Inspect.DropSelectedSeparatorEvidence = true;
        await f.Frame(3, 500); await f.Frame(4, 700);
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
        Assert.DoesNotContain(f.Events, e => e.Detail == "ConfirmedDialogueClear");
    }
    /// <summary> Vision can continue to advance after preflight releases publication; delayed routing results must be discarded. </summary>
    [Fact] public async Task DelayedAliasRouteComparisonCannotPublishAfterVisualChange()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("same");
        var first = await f.Voice.Engine.NextAsync(); await f.Voice.Routing.NextAsync();
        f.Voice.Routing.Hold = true;
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete("same", "测试别名");
        var checking = await f.Voice.Routing.NextAsync();
        await f.Frame(5, 2500, 2);
        checking.Release.TrySetResult(true);
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        Assert.False(first.Token.IsCancellationRequested);
        Assert.Equal(1, f.Session.Snapshot.SemanticGeneration);
    }
    /// <summary>Ported regression verification: ObservationReturnsOnlyAfterLeaseAndReservationAreReleased. </summary>
    [Fact] public async Task ObservationReturnsOnlyAfterLeaseAndReservationAreReleased()
    {
        await using var f = new ContinuousFrameFixture();
        ContinuousFrameFixture.ObservingVoice? voice = null;
        await f.StartAsync(wrapVoice: inner => voice = new(inner));
        f.Inspect.Hold = true;
        var observation = f.Frame(0, 0);
        var completedBeforeRelease = false;
        voice!.ObservationEnding = () => completedBeforeRelease = observation.IsCompleted;
        f.Inspect.Release.TrySetResult();
        await observation;
        Assert.False(completedBeforeRelease);
        Assert.Equal(0, f.Voice.Session.Snapshot.ObservationCount);
        await f.Frame(1, 200);
    }
    /// <summary>Ported regression verification: ThrowingOcrCancellationCallbackDoesNotRejectTheNewObservation. </summary>
    [Fact] public async Task ThrowingOcrCancellationCallbackDoesNotRejectTheNewObservation()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); var old = await f.Ocr.NextAsync();
        using var callback = old.Token.Register(() => throw new InvalidOperationException("controlled callback failure"));
        await f.Frame(3, 500, 2);
        Assert.True(old.Token.IsCancellationRequested);
        Assert.Equal(2, f.Session.Snapshot.Revision);
        Assert.Equal(0, f.Voice.Session.Snapshot.Revision);
        old.Complete();
        await f.Session.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
    /// <summary>Ported regression validation: FailedVisualVersionIsStillObservedWithoutRepeatedInvalidation. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedVisualVersionIsStillObservedWithoutRepeatedInvalidation(bool emptyText)
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync(true);
        await f.Stable(0, 0); var failed = await f.Ocr.NextAsync();
        if (emptyText) failed.Complete(" "); else failed.Result.TrySetException(new InvalidOperationException("controlled OCR failure"));
        await f.EventAsync(emptyText ? ContinuousFrameEventKind.Discarded : ContinuousFrameEventKind.Failed, 2);
        await f.Frame(3, 1400);
        var revision = f.Session.Snapshot.Revision;
        await f.Frame(4, 2400);
        var recheck = await f.Ocr.NextAsync();
        if (emptyText) recheck.Complete(" "); else recheck.Result.TrySetException(new InvalidOperationException("same OCR failure"));
        await f.EventAsync(emptyText ? ContinuousFrameEventKind.Discarded : ContinuousFrameEventKind.Failed, 4);
        await f.Session.CompleteAsync();
        Assert.Equal(revision, f.Session.Snapshot.Revision);
        Assert.Equal(2, f.Events.Count(value => value.Kind == ContinuousFrameEventKind.OcrCompleted));
        Assert.DoesNotContain(f.Events, value => value.Kind == ContinuousFrameEventKind.CandidateAccepted);
    }
    /// <summary>Ported regression verification: RecheckAfterNoTextCannotRetryTheSameFailedCandidate. </summary>
    [Fact] public async Task RecheckAfterNoTextCannotRetryTheSameFailedCandidate()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete();
        var attempt = await f.Voice.Engine.NextAsync();
        attempt.Result.TrySetException(new InvalidOperationException("controlled synthesis failure"));
        await f.Voice.EventAsync(ContinuousVoiceEventKind.CandidateFailed, 1);
        await f.Frame(3, 1400); await f.Frame(4, 2400);
        (await f.Ocr.NextAsync()).Complete(" ");
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 4);
        await f.Frame(5, 3400); await f.Frame(6, 4400);
        (await f.Ocr.NextAsync()).Complete();
        await f.EventAsync(ContinuousFrameEventKind.Discarded, 6);
        await f.Session.CompleteAsync();
        Assert.Single(f.Voice.Engine.All);
    }
    /// <summary>Ported regression verification: DisposeBeforeStartIsIdempotentAndSessionCannotRestart. </summary>
    [Fact] public async Task DisposeBeforeStartIsIdempotentAndSessionCannotRestart()
    {
        await using var f = new ContinuousFrameFixture();
        var session = new BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous.ContinuousFrameSession(ContinuousFrameGateTests.Settings, f.Inspect, f.Ocr);
        await session.DisposeAsync(); await session.DisposeAsync();
        await session.StopAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.StartAsync());
    }
    /// <summary>Ported regression verification: CancelledStartCanBeRetriedAndEventCanAsynchronouslyDispose. </summary>
    [Fact] public async Task CancelledStartCanBeRetriedAndEventCanAsynchronouslyDispose()
    {
        await using var f = new ContinuousFrameFixture();
        var session = new BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous.ContinuousFrameSession(ContinuousFrameGateTests.Settings, f.Inspect, f.Ocr);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.StartAsync(cancelled.Token));
        Task? disposal = null;
        session.Event += value => { if (value.Kind == ContinuousFrameEventKind.Started) disposal = session.DisposeAsync().AsTask(); };
        await session.StartAsync();
        Assert.NotNull(disposal);
        await disposal!.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(session.Snapshot.Completed); Assert.True(session.Snapshot.Stopped);
    }
    /// <summary>Ported regression verification: CopiesBeforeAsyncInspectionAndRejectsConcurrentSubmission. </summary>
    [Fact] public async Task CopiesBeforeAsyncInspectionAndRejectsConcurrentSubmission()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync(true); f.Inspect.Hold = true;
        var bytes = new byte[] { 1 }; var task = f.Session.ObserveAsync(0, TimeSpan.Zero, bytes); bytes[0] = 2;
        await f.Inspect.Reached.Task;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Frame(1, 100));
        Assert.Equal(1, f.Inspect.Last!.Bytes.Span[0]);
        f.Inspect.Release.TrySetResult(); await task;
    }
    /// <summary>Port regression verification: LatestPendingWinsAndNoncooperativeOcrCannotPublish. </summary>
    [Fact] public async Task LatestPendingWinsAndNoncooperativeOcrCannotPublish()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); var old = await f.Ocr.NextAsync();
        await f.Stable(3, 500, 2); await f.Stable(6, 1000, 3);
        Assert.True(old.Token.IsCancellationRequested); Assert.Single(f.Ocr.All);
        old.Complete("old"); var latest = await f.Ocr.NextAsync(); Assert.Equal(8, latest.Frame.Sequence);
        latest.Complete("latest"); var tts = await f.Voice.Engine.NextAsync(); Assert.Equal("latest", tts.Request.Text);
        Assert.Single(f.Voice.Engine.All);
    }
    /// <summary>Ported regression verification: RechecksOfSameTextDoNotStarveSlowSynthesis. </summary>
    [Fact] public async Task RechecksOfSameTextDoNotStarveSlowSynthesis()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete(); var tts = await f.Voice.Engine.NextAsync();
        for (var n = 3; n < 12; n++)
        {
            await f.Frame(n, 400 + (n - 2) * 1000);
            if ((n - 2) % 2 == 0) (await f.Ocr.NextAsync()).Complete();
        }
        var completing = f.Session.CompleteAsync();
        Assert.False(tts.Token.IsCancellationRequested); tts.Complete();
        var playing = await f.Voice.Player.NextAsync(); playing.Exit.TrySetResult(true); await completing;
        Assert.Single(f.Voice.Engine.All);
    }
    /// <summary>Ported regression verification: SignatureMissWithDifferentAcceptedTextAdvancesSemanticGeneration. </summary>
    [Fact] public async Task SignatureMissWithDifferentAcceptedTextAdvancesSemanticGeneration()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete("A"); var a = await f.Voice.Engine.NextAsync();
        await f.Frame(3, 1400); await f.Frame(4, 2400); (await f.Ocr.NextAsync()).Complete("B");
        await f.Voice.EventAsync(ContinuousVoiceEventKind.CandidateOffered, 2);
        Assert.True(a.Token.IsCancellationRequested); a.Complete();
        var b = await f.Voice.Engine.NextAsync(); Assert.Equal("B", b.Request.Text);
    }
    /// <summary>Ported regression verification: StopDuringHeldInspectionStopsVoiceImmediatelyAndDrainsInspection. </summary>
    [Fact] public async Task StopDuringHeldInspectionStopsVoiceImmediatelyAndDrainsInspection()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete(); (await f.Voice.Engine.NextAsync()).Complete();
        var a = await f.Voice.Player.NextAsync(); f.Inspect.Hold = true;
        var observation = f.Frame(3, 500, 2); var stop = f.Session.StopAsync();
        await a.Stop.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(stop.IsCompleted);
        a.Exit.TrySetResult(true); f.Inspect.Release.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observation); await stop;
        Assert.Equal(0, f.Voice.Session.Snapshot.ObservationCount);
    }
    /// <summary>Ported regression verification: CompleteUnstableEofDoesNotInventObservations. </summary>
    [Fact] public async Task CompleteUnstableEofDoesNotInventObservations()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync(true);
        await f.Frame(0, 0); await f.Session.CompleteAsync(); Assert.Empty(f.Ocr.All);
        Assert.Contains(f.Events, e => e.Kind == ContinuousFrameEventKind.Completed && e.Detail == "FinalFrameUnstable");
    }
    /// <summary>Port regression verification: RejectionJitterPreservesPlaybackAndSustainedLeavePermitsNewEpoch. </summary>
    [Fact] public async Task RejectionJitterPreservesPlaybackAndConfirmedExitPermitsNewEpoch()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync();
        await f.Stable(0, 0); (await f.Ocr.NextAsync()).Complete(); (await f.Voice.Engine.NextAsync()).Complete();
        var a = await f.Voice.Player.NextAsync();
        await f.Frame(3, 500, 0); Assert.False(a.Stop.Task.IsCompleted);
        await f.Frame(4, 1100, 0); Assert.False(a.Stop.Task.IsCompleted);
        await f.Session.ObserveAsync(5, TimeSpan.FromMilliseconds(1200), new byte[] { 0 }, dialogueExitConfirmed: true);
        await f.Session.ObserveAsync(6, TimeSpan.FromMilliseconds(1500), new byte[] { 0 }, dialogueExitConfirmed: true);
        await f.Session.ObserveAsync(7, TimeSpan.FromMilliseconds(1800), new byte[] { 0 }, dialogueExitConfirmed: true);
        await a.Stop.Task; Assert.Equal(1, f.Session.Snapshot.Epoch);
        await f.Stable(8, 1900); (await f.Ocr.NextAsync()).Complete();
        var second = await f.Voice.Engine.NextAsync(); Assert.Equal("hello", second.Request.Text);
        a.Exit.TrySetResult(true);
    }
    /// <summary>Ported regression verification: OcrOnlyNeverTouchesVoiceAndWaitsForOcrAtEof. </summary>
    [Fact] public async Task OcrOnlyNeverTouchesVoiceAndWaitsForOcrAtEof()
    {
        await using var f = new ContinuousFrameFixture(); await f.StartAsync(true);
        await f.Stable(0, 0); var ocr = await f.Ocr.NextAsync(); var completion = f.Session.CompleteAsync();
        Assert.False(completion.IsCompleted); ocr.Complete(); await completion;
        Assert.Contains(f.Events, e => e.Kind == ContinuousFrameEventKind.CandidateAccepted);
        Assert.Empty(f.Voice.Engine.All);
    }
}
