// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using System.Text;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;

/// <summary>ContinuousFrameSession: Genshin Impact’s automatic dubbing business type. </summary>
public sealed partial class ContinuousFrameSession
{
    /// <summary>Process the latest stable frame and discard out-of-date OCR results. </summary>
    private async Task OcrPumpAsync()
    {
        while (true)
        {
            await _wake.WaitAsync().ConfigureAwait(false);
            OcrWork? work;
            CancellationTokenSource? cancellation;
            await _publication.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_stopped) return;
                work = _pending; _pending = null;
                if (work is null) { if (_inputEnded) return; else continue; }
                cancellation = _activeOcr = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                _metrics?.Record(QuestVoiceMetric.OcrQueue, Stopwatch.GetTimestamp() - work.QueuedAt);
                EmitWork(ContinuousFrameEventKind.OcrStarted, work);
            }
            finally { _publication.Release(); }
            ImageOcrResult? result = null;
            Exception? error = null;
            var batchStart = Stopwatch.GetTimestamp();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                result = await _recognizer.RecognizeAsync(work.Frame, work.Inspection, cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                error = exception;
                // The original event only carries the message; the diagnostic file also retains the exception chain and does not change the subsequent acceptance/cancellation judgment.
                if (exception is not OperationCanceledException)
                    _logger.Warning(exception, "QuestVoice OCR batch failed seq={Sequence} revision={Revision} epoch={Epoch}",
                        work.Frame.Sequence, work.Revision, work.Epoch);
            }
            _metrics?.Record(QuestVoiceMetric.OcrBatch, Stopwatch.GetTimestamp() - batchStart);
            // The name variant is first read-only to check the real voice; it does not occupy the publication while waiting, and the OCR can still be discarded in the next frame.
            long? checkedGeneration = null;
            var sameRoute = false;
            ContinuousDialogueCandidate? routeCheck = null;
            await _publication.WaitAsync().ConfigureAwait(false);
            try
            {
                if (error is null && result is not null && _voice is not null && !_stopped
                    && work.Revision == _revision && work.Epoch == _epoch && !cancellation.IsCancellationRequested
                    && _accepted is { } previous)
                {
                    var incoming = ReadText(result);
                    if (!SameSpeaker(previous, incoming)
                        && DialogueTextComparison.Compare(previous.Text, incoming.Text) == DialogueTextRelation.Equivalent)
                    {
                        checkedGeneration = _semanticGeneration;
                        routeCheck = new(_revision, _epoch, work.Frame.Sequence, work.Frame.ObservedAt, work.Frame.Sha256,
                            work.Inspection.Selection.Decision.LayoutId!, incoming.Name, incoming.Status, result.Dialogue,
                            _semanticGeneration, _dialogueOccurrence);
                    }
                }
            }
            finally { _publication.Release(); }
            if (routeCheck is not null)
            {
                try { sameRoute = await _voice!.MatchesCurrentDialogueAsync(routeCheck, cancellation.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* The final version check is responsible for discarding, and the expired preflight cannot be allowed to accept new sentences. */ }
                catch (Exception exception)
                { _logger.Warning(exception, "QuestVoice routing comparison failed; accepting current OCR through normal routing"); }
            }
            await _publication.WaitAsync().ConfigureAwait(false);
            try
            {
                var current = !_stopped && work.Revision == _revision && work.Epoch == _epoch && !cancellation.IsCancellationRequested && (checkedGeneration is null || checkedGeneration == _semanticGeneration);
                _activeOcr = null;
                EmitWork(ContinuousFrameEventKind.OcrCompleted, work, error?.Message, result);
                if (!current || _stopped) EmitWork(ContinuousFrameEventKind.Discarded, work, "StaleOrCancelledOcr", result);
                else if (error is not null)
                {
                    _confirmation = null; EmitWork(ContinuousFrameEventKind.Failed, work, error.Message);
                }
                else if (result is not null) Publish(work, result, sameRoute);
                UpdateSnapshot();
                if (_pending is not null || _inputEnded || _stopped) Pulse();
            }
            finally { cancellation.Dispose(); _publication.Release(); }
        }
    }
    /// <summary>Current visual evidence only advances independent voice generation when new content is confirmed. </summary>
    private void Publish(OcrWork work, ImageOcrResult result, bool sameRoute)
    {
        if (!result.Dialogue.EnumerateRunes().Any(Rune.IsLetterOrDigit))
        {
            _confirmation = null;
            EmitWork(ContinuousFrameEventKind.Discarded, work, "NoSpeakableText", result); return;
        }
        var name = string.IsNullOrWhiteSpace(result.Speaker) ? null : result.Speaker;
        var incoming = ReadText(result); var status = incoming.Status;
        if (sameRoute)
        {
            // The alias only updates the name/status, retaining the originally accepted text; otherwise, after overwriting it with a variant that lacks the punctuation at the end of the sentence,
            // The subsequent pairwise judgment of A?/A! is incorrectly relaxed to "one side is missing".
            _accepted = _accepted is { } previousAlias ? incoming with { Text = previousAlias.Text } : incoming;
            _dialogueAnchor = work.Inspection; _confirmation = null;
            EmitWork(ContinuousFrameEventKind.Discarded, work, "SameAcceptedRouteRecheck", result); return;
        }
        var sameSpeaker = _accepted is { } previous && SameSpeaker(previous, incoming);
        var relation = sameSpeaker ? DialogueTextComparison.Compare(_accepted!.Text, incoming.Text)
            : DialogueTextRelation.Different;
        if (sameSpeaker && relation == DialogueTextRelation.Equivalent)
        {
            _confirmation = null;
            EmitWork(ContinuousFrameEventKind.Discarded, work, "SameAcceptedRecheck", result); return;
        }
        var needsConfirmation = (sameSpeaker && relation == DialogueTextRelation.NeedsConfirmation)
            || (_accepted is null && DialogueTextComparison.RequiresInitialConfirmation(incoming.Text));
        if (needsConfirmation)
        {
            // The same variant is only accepted if OCR supports the same variant on at least two different frames; time itself is not evidence.
            var confirmed = _confirmation is { } confirmation && ConfirmationIsCurrent(confirmation)
                && work.Frame.Sequence != confirmation.SourceSequence && SameSpeaker(confirmation.Text, incoming)
                && DialogueTextComparison.CreateComparisonKey(confirmation.Text.Text)
                    == DialogueTextComparison.CreateComparisonKey(incoming.Text);
            if (!confirmed)
            {
                // Variant dithering does not reset the additional OCR budget and avoids intensive retry storms caused by noise.
                var attempts = _confirmation is { } pending && ConfirmationIsCurrent(pending) ? pending.Attempts : 0;
                _confirmation = new(incoming, _revision, _epoch, _semanticGeneration, work.Frame.Sequence,
                    work.Frame.ObservedAt, attempts);
                EmitWork(ContinuousFrameEventKind.Discarded, work, "AwaitingTextConfirmation", result); return;
            }
        }
        _confirmation = null;
        if (_stopped) return;
        _accepted = incoming; _dialogueAnchor = work.Inspection; _clearCommitted = false;
        _semanticGeneration++;
        _voice?.Invalidate(_semanticGeneration);
        var candidate = new ContinuousDialogueCandidate(_revision, _epoch, work.Frame.Sequence, work.Frame.ObservedAt,
            work.Frame.Sha256, work.Inspection.Selection.Decision.LayoutId!, name, status, result.Dialogue,
            _semanticGeneration, _dialogueOccurrence);
        Emit(ContinuousFrameEventKind.CandidateAccepted, work.Frame, inspection: work.Inspection, ocr: result);
        if (!_stopped) _voice?.Offer(candidate);
    }

    /// <summary>The original text is separated from the accepted name status; only the name follows the existing canonical rules. </summary>
    private static AcceptedText ReadText(ImageOcrResult result)
    {
        var name = string.IsNullOrWhiteSpace(result.Speaker) ? null : Normalize(result.Speaker);
        var status = name is not null ? SpeakerNameStatus.Accepted
            : result.Regions.Any(r => r.Region.Kind == OcrRegionKind.Speaker && r.RejectionReason == OcrRejectionReason.LowConfidence)
                ? SpeakerNameStatus.Rejected : SpeakerNameStatus.Missing;
        return new(name, status, result.Dialogue);
    }
    /// <summary>Name status must be consistent; rejected names are not treated as trusted role identities. </summary>
    private static bool SameSpeaker(AcceptedText first, AcceptedText second) => first.Status == second.Status
        && StringComparer.OrdinalIgnoreCase.Equals(first.Name, second.Name);

    /// <summary>Confirmed to only belong to the current visual version, epoch and voice generation. </summary>
    private bool ConfirmationIsCurrent(TextConfirmation confirmation) => confirmation.Revision == _revision
        && confirmation.Epoch == _epoch && confirmation.Generation == _semanticGeneration;

    /// <summary>Only arrange up to two additional OCRs on demand in the next real stable frame; the period remains unchanged at 2 seconds. </summary>
    private bool ShouldConfirm(ContinuousFrameSnapshot frame, FrameGateDecision decision) => !decision.Recognize
        && _gate.Stable && _activeOcr is null && _pending is null && _confirmation is { Attempts: < 2 } confirmation
        && ConfirmationIsCurrent(confirmation) && frame.Sequence != confirmation.SourceSequence
        && frame.ObservedAt - confirmation.LastRequestedAt >= TimeSpan.FromMilliseconds(200);

    /// <summary>Contiguous frames in which the names and separators are still credible and the text is completely free of ink constitute the real evidence of erasure. </summary>
    private void ObserveDialogueClear(ContinuousFrameSnapshot frame, ContinuousFrameInspection inspection, FrameGateDecision decision)
    {
        if (decision.Reason == "ObservationGap" || !HasDialogueClearEvidence(inspection))
        { _clearAt = null; _clearFrames = 0; return; }
        if (_clearCommitted) return;
        _clearAt ??= frame.ObservedAt; _clearFrames++;
        if (_clearFrames < 2 || frame.ObservedAt - _clearAt.Value < TimeSpan.FromMilliseconds(200)) return;
        _clearCommitted = true; _accepted = null; _confirmation = null; _dialogueOccurrence++;
        // Clearing does not allow the old Ready to be played later; the old sentences that have been played still end according to the Ready after replacement rule.
        _semanticGeneration++;
        _voice?.Invalidate(_semanticGeneration);
        Emit(ContinuousFrameEventKind.Invalidated, frame, "ConfirmedDialogueClear", inspection);
    }

    /// <summary>Reuse recently Selected evidence from the same directory as conservative anchors, without duplicating the scenario algorithm or its configurable thresholds. </summary>
    private bool HasDialogueClearEvidence(ContinuousFrameInspection inspection)
    {
        if (_dialogueAnchor is not { } anchor || inspection.Selection.Decision is not
            { Kind: SceneDecisionKind.Rejected, Reason: "NoSupportedDialogueFrame" } decision
            || decision.CatalogSha256 != anchor.Selection.Decision.CatalogSha256
            || decision.AlgorithmVersion != anchor.Selection.Decision.AlgorithmVersion
            || inspection.Source.Width != anchor.Source.Width || inspection.Source.Height != anchor.Source.Height) return false;
        var evidence = decision.Evidence; var accepted = anchor.Selection.Decision.Evidence;
        bool AtLeastAnchor(string key) => accepted.TryGetValue(key, out var minimum) && minimum > 0
            && evidence.TryGetValue(key, out var value) && value >= minimum;
        // Selected anchors guarantee that exactly one separator qualifies. Both types of Rows must be retained as they are to prove that the only qualified person is still there;
        // Another noise dividing line that exceeds MaximumThickness but Rows>0 cannot be mistaken as new positive evidence.
        bool SameRows(string prefix) => evidence.GetValueOrDefault(prefix + ".Rows")
            == accepted.GetValueOrDefault(prefix + ".Rows");
        bool SamePositiveRows(string prefix) => accepted.TryGetValue(prefix + ".Rows", out var rows) && rows > 0
            && evidence.TryGetValue(prefix + ".Rows", out var currentRows) && currentRows == rows
            && AtLeastAnchor(prefix + ".SideRun");
        return evidence.TryGetValue("TextPixels", out var pixels) && pixels == 0
            && evidence.TryGetValue("TextComponents", out var components) && components == 0
            && AtLeastAnchor("NamePixels") && AtLeastAnchor("NameTallComponents")
            && SameRows("StandardSeparator") && SameRows("TitleSeparator")
            && (SamePositiveRows("StandardSeparator") || SamePositiveRows("TitleSeparator"));
    }
    /// <summary>Perform normalization and edge margin processing without making fuzzy role guessing. </summary>
    private static string? Normalize(string? text) => text?.Trim().Normalize(NormalizationForm.FormC);
    /// <summary>Publish events with version information for owned OCR jobs. </summary>
    private void EmitWork(ContinuousFrameEventKind kind, OcrWork work, string? detail = null, ImageOcrResult? ocr = null) =>
        Emit(kind, work.Frame, detail, work.Inspection, ocr, work.Revision, work.Epoch);
    /// <summary> Queue and deliver orderly diagnostic events and isolate subscriber exceptions. </summary>
    private void Emit(ContinuousFrameEventKind kind, ContinuousFrameSnapshot? frame = null, string? detail = null,
        ContinuousFrameInspection? inspection = null, ImageOcrResult? ocr = null, long? revision = null, long? epoch = null)
    {
        lock (_notificationsGate)
        {
            var value = new ContinuousFrameEvent(++_eventSequence, _clock.Elapsed, kind,
                revision ?? _revision, epoch ?? _epoch, frame?.Sequence, frame?.ObservedAt, frame?.Sha256, detail, inspection, ocr, _semanticGeneration);
            _notifications.Enqueue(value);
            if (_notifying) return;
            _notifying = true;
            try
            {
                while (_notifications.TryDequeue(out var next))
                {
                    // The host master log does not expand the 10,000-level ink grid of each frame; it retains versions, official text, and fault diagnosis.
                    if (next.Kind != ContinuousFrameEventKind.Observed)
                        _logger.Debug("QuestVoice frame {Kind} seq={Sequence} revision={Revision} epoch={Epoch} speaker={Speaker} text={Text} detail={Detail}",
                            next.Kind, next.SourceSequence, next.Revision, next.Epoch, next.Ocr?.Speaker, next.Ocr?.Dialogue, next.Detail);
                    if (Event is not { } handlers) continue;
                    foreach (Action<ContinuousFrameEvent> handler in handlers.GetInvocationList())
                        try { handler(next); } catch (Exception exception) { _logger.Error(exception, "Continuous frame subscriber failed"); }
                }
            }
            finally { _notifying = false; }
        }
    }
}
