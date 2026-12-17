// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Serilog;
using Newtonsoft.Json;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;

/// <summary>ContinuousVoiceSession: Genshin Impact’s automatic dubbing business type. </summary>
public sealed partial class ContinuousVoiceSession
{
    /// <summary>The latest candidates are processed serially, and no new rights-cutting requests are issued until old HTTP requests are drained. </summary>
    private async Task SynthesisPumpAsync()
    {
        try
        {
            while (true)
            {
                ContinuousVoiceWork? work; CancellationToken token = default; Task wake;
                lock (_gate)
                {
                    work = _pending; wake = _changed.Task;
                    if (work is null && !_accepting) return;
                    if (work is not null)
                    {
                        _pending = null; _synthesizing = work;
                        _synthesisCancellation = new(); token = _synthesisCancellation.Token;
                    }
                }
                if (work is null) { await wake.ConfigureAwait(false); continue; }
                await PrepareAsync(work, token).ConfigureAwait(false);
                lock (_gate)
                {
                    _synthesizing = null;
                    _synthesisCancellation!.Dispose(); _synthesisCancellation = null;
                    Pulse();
                }
            }
        }
        finally { lock (_gate) { _synthesisDone = true; Pulse(); } }
    }

    /// <summary>Prepare candidate audio or image tensors in a cancelable background process. </summary>
    private async Task PrepareAsync(ContinuousVoiceWork work, CancellationToken token)
    {
        try
        {
            var resolved = await ResolveAsync(work, token).ConfigureAwait(false);
            DialogueKey key;
            lock (_gate)
            {
                CheckCurrent(work, token);
                work = resolved.Work; _synthesizing = work;
                Emit(ContinuousVoiceEventKind.Routed, work);
                CheckCurrent(work, token);
                key = CreateDialogueKey(work, resolved.Request);
                if (_currentKey == key && _currentPlayed)
                {
                    Emit(ContinuousVoiceEventKind.Duplicate, work); return;
                }
                if (_currentKey != key) { _currentKey = key; _currentPlayed = false; }
                Emit(ContinuousVoiceEventKind.SynthesisStarted, work);
                CheckCurrent(work, token);
            }
            var progress = new PhaseProgress(phase =>
            {
                if (phase != TtsPhase.Draining) return;
                lock (_gate) Emit(ContinuousVoiceEventKind.SynthesisDraining, work);
            });
            var streaming = settings.Protocol?.StreamPlayback == true
                && (engine is not IStreamingTtsEngine selectable || selectable.CanStream(resolved.Request));
            if (streaming && (engine is not IStreamingTtsEngine || player is not IStreamingAudioPlayer))
                throw new VoiceException(VoiceErrorCode.Configuration, "The current dubbing engine or player does not support streaming, please turn off the streaming switch.");
            // The Ready callback only hands over a playback reference, the composition pump still waits for the same HTTP normal EOF.
            // Candidate expiration does not stop old streams that are already playing; it only prohibits new ones from entering the slot.
            void StreamingReady(StreamingPcmAudio source)
            {
                lock (_gate)
                {
                    if (IsDiscarded(work, token)) return;
                    source.Retain();
                    _ready = new(work, key, [], source);
                    _error = null; _errorDetail = null;
                    Emit(ContinuousVoiceEventKind.AudioReady, work, "The first segment of streaming is ready, subsequent audio is being received");
                    Pulse();
                }
            }
            var result = streaming
                ? await ((IStreamingTtsEngine)engine).SynthesizeStreamingAsync(settings, resolved.Request, StreamingReady, progress, token).ConfigureAwait(false)
                : await engine.SynthesizeAsync(settings, resolved.Request, progress, token).ConfigureAwait(false);
            lock (_gate)
            {
                CheckCurrent(work, token);
                Emit(ContinuousVoiceEventKind.SynthesisCompleted, work, streaming ? "Streaming audio received in full" : null);
                CheckCurrent(work, token);
            }
            var audio = wav.ValidateCompletedResponse(result.Wav);
            lock (_gate)
            {
                CheckCurrent(work, token);
                Emit(ContinuousVoiceEventKind.Saving, work);
                CheckCurrent(work, token);
            }
            var path = await artifacts.SaveAsync(settings.Output.AudioDirectory, audio.Bytes, token).ConfigureAwait(false);
            lock (_gate)
            {
                work = work with { ArtifactPath = path };
                CheckCurrent(work, token);
                _error = null; _errorDetail = null;
                if (!streaming)
                {
                    _ready = new(work, key, audio.Bytes);
                    Emit(ContinuousVoiceEventKind.AudioReady, work);
                }
                // Reentrant callbacks may discard _ready. Playback checks revision and observation
                // leases itself before requesting any stop or issuing PlayAsync.
                Pulse();
            }
        }
        catch (OperationCanceledException) when (IsDiscarded(work, token))
        {
            lock (_gate) Emit(ContinuousVoiceEventKind.Discarded, work, "Candidate invalidated before playback");
        }
        catch (Exception exception)
        {
            // Only the file diagnosis exception chain is supplemented. The candidate failure, unknown backend and emptying strategies completely follow the logic below.
            (logger ?? Log.Logger).Warning(exception, "QuestVoice synthesis failed revision={Revision} epoch={Epoch}",
                work.Candidate.Revision, work.Candidate.Epoch);
            lock (_gate)
            {
                // The failure source can no longer replace the old sentence; only the current failed flow will be stopped, and other candidate old voices will not be stopped by mistake.
                if (_ready is { Stream: not null } failedReady && failedReady.Work.Candidate == work.Candidate)
                {
                    _ready = null; failedReady.Stream.Dispose();
                }
                if (_playing is { Stream: not null } failedPlaying && failedPlaying.Work.Candidate == work.Candidate)
                    RequestStop(failedPlaying, "Streaming response failed");
                var voice = exception as VoiceException;
                if (voice?.BackendUnknown != true && IsDiscarded(work, token))
                {
                    Emit(ContinuousVoiceEventKind.Discarded, work, exception.Message, voice?.Code ?? VoiceErrorCode.Internal);
                    return;
                }
                _error = voice?.Code ?? VoiceErrorCode.Internal; _errorDetail = exception.Message;
                if (voice?.BackendUnknown == true)
                {
                    _backendUnknown = true;
                    var pending = _pending; _pending = null;
                    if (pending is not null) Emit(ContinuousVoiceEventKind.Discarded, pending, "Backend state unknown");
                }
                Emit(ContinuousVoiceEventKind.CandidateFailed, work, exception.Message, _error);
                Pulse();
            }
        }
    }

    /// <summary> Determine whether the current job has been canceled or expired. </summary>
    private bool IsDiscarded(ContinuousVoiceWork work, CancellationToken token)
    {
        lock (_gate) return token.IsCancellationRequested || !IsCurrent(work.Candidate);
    }

    /// <summary>Click to accept the name to analyze the character and actual voice, and keep the reason behind it. </summary>
    private async Task<(ContinuousVoiceWork Work, TtsRequest Request)> ResolveAsync(ContinuousVoiceWork work, CancellationToken token, bool notify = true)
    {
        lock (_gate) { CheckCurrent(work, token); if (notify) Emit(ContinuousVoiceEventKind.RoutingStarted, work); CheckCurrent(work, token); }
        var candidate = work.Candidate;
        if (settings.Routing is not { } routingSettings)
        {
            var configured = settings.Voice;
            var identity = new ContinuousVoiceIdentity(ContinuousVoiceIdentityKind.FixedVoice, acceptedName: AcceptedName(candidate));
            return (work with { Identity = identity }, new(candidate.Dialogue,
                new(configured.Name, configured.GptWeightsPath, configured.SovitsWeightsPath,
                    [new(configured.ReferenceAudioPath, configured.PromptText, configured.ReferenceEmotion)]), configured.RequestedEmotion));
        }
        if (routing is null) throw new VoiceException(VoiceErrorCode.Configuration, "Routing service unavailable.");
        var result = await routing.ResolveAsync(new(routingSettings,
            new(candidate.AcceptedName, candidate.NameStatus), settings.Voice), token).ConfigureAwait(false);
        lock (_gate) CheckCurrent(work, token);
        var canonical = result.Speaker.CanonicalId;
        var identityKey = StringComparer.OrdinalIgnoreCase.Equals(canonical, "default_npc")
            ? new ContinuousVoiceIdentity(ContinuousVoiceIdentityKind.UnknownSpeaker, canonical, AcceptedName(candidate))
            : new ContinuousVoiceIdentity(ContinuousVoiceIdentityKind.Canonical, canonical);
        return (work with { Identity = identityKey, Routing = result }, new(candidate.Dialogue, result.Voice, result.RequestedEmotion));
    }

    /// <summary>Compares the real route with the current semantic ownership; the new name does not first uncompose or Ready that is still valid. </summary>
    public async Task<bool> MatchesCurrentDialogueAsync(ContinuousDialogueCandidate candidate, CancellationToken cancellationToken = default)
    {
        ContinuousVoiceWork? owner; DialogueKey? previousKey;
        lock (_gate)
        {
            if (!_accepting || !IsCurrent(candidate) || _backendUnknown) return false;
            owner = new[] { _pending, _synthesizing, _ready?.Work, _playing?.Work }
                .FirstOrDefault(work => work is not null && IsCurrent(work.Candidate));
            previousKey = _currentKey;
        }
        if (owner is not null && DialogueTextComparison.Compare(owner.Candidate.Dialogue, candidate.Dialogue)
            != DialogueTextRelation.Equivalent) return false;
        if (owner is null && previousKey is { } previous
            && DialogueTextComparison.Compare(previous.Text, candidate.Dialogue) != DialogueTextRelation.Equivalent) return false;
        // The router only reads the local directory and configuration and does not touch the HTTP/model ownership of the serial synthesis pump.
        var incoming = await ResolveAsync(new(candidate), cancellationToken, notify: false).ConfigureAwait(false);
        DialogueKey? ownedKey = previousKey;
        if (owner is not null)
        {
            if (owner.Identity is null)
            {
                var original = await ResolveAsync(owner, cancellationToken, notify: false).ConfigureAwait(false);
                ownedKey = CreateDialogueKey(original.Work, original.Request);
            }
            else
            {
                ownedKey = CreateOwnedDialogueKey(owner);
            }
        }
        var incomingKey = CreateDialogueKey(incoming.Work, incoming.Request);
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_accepting || !IsCurrent(candidate) || ownedKey is null) return false;
            // Pending may have completed the actual routing during the above await period, and the frozen result is finally reviewed to avoid directory switching race conditions.
            var currentOwner = new[] { _pending, _synthesizing, _ready?.Work, _playing?.Work }
                .FirstOrDefault(work => work is not null && IsCurrent(work.Candidate));
            if (currentOwner is { Identity: not null }) ownedKey = CreateOwnedDialogueKey(currentOwner);
            else if (currentOwner is null && _currentKey is not null && _currentKey != previousKey) ownedKey = _currentKey;
            // Text equivalence is verified by Frame and the original ownership; neither the original text nor the TTS request is rewritten.
            // OCR When one side of a name is missing, the empty name should not negate the same actual voice; when there are accepted names on both sides, they are still distinguished by name.
            return SameOwnership(incomingKey, ownedKey);
        }
    }

    /// <summary>Ownership of the same turn, actual voice and text; only unilaterally missing OCR names are considered ignored. </summary>
    private static bool SameOwnership(DialogueKey incoming, DialogueKey owned)
    {
        if (incoming with { Identity = owned.Identity, Text = owned.Text } != owned) return false;
        if (incoming.Identity.Kind != owned.Identity.Kind
            || !StringComparer.OrdinalIgnoreCase.Equals(incoming.Identity.CanonicalId, owned.Identity.CanonicalId)) return false;
        if (string.IsNullOrEmpty(incoming.Identity.AcceptedName) || string.IsNullOrEmpty(owned.Identity.AcceptedName)) return true;
        return StringComparer.OrdinalIgnoreCase.Equals(incoming.Identity.AcceptedName, owned.Identity.AcceptedName);
    }

    /// <summary>The parsed work uses the actual route that was frozen at the time, and you cannot re-read the directory and then pretend that the old voice line has been switched. </summary>
    private DialogueKey CreateOwnedDialogueKey(ContinuousVoiceWork owner)
    {
        var voice = owner.Routing?.Voice ?? new VoiceBinding(settings.Voice.Name, settings.Voice.GptWeightsPath,
            settings.Voice.SovitsWeightsPath, [new(settings.Voice.ReferenceAudioPath, settings.Voice.PromptText,
                settings.Voice.ReferenceEmotion)]);
        return CreateDialogueKey(owner, new(owner.Candidate.Dialogue, voice,
            owner.Routing is { } routed ? routed.RequestedEmotion : settings.Voice.RequestedEmotion));
    }
    /// <summary>The actual turn, the canonical character, and the final voice parameters collectively identify the speech; regardless of the visual version. </summary>
    private static DialogueKey CreateDialogueKey(ContinuousVoiceWork work, TtsRequest request) => new(
        work.Candidate.Epoch, work.Candidate.DialogueOccurrence, work.Identity!,
        DialogueTextComparison.CreateComparisonKey(work.Candidate.Dialogue), request.Voice.GptWeightsPath,
        request.Voice.SovitsWeightsPath, JsonConvert.SerializeObject(request.Voice.References),
        request.Voice.Provider, request.Emotion);
    /// <summary>Only use names accepted by OCR. </summary>
    private static string AcceptedName(ContinuousDialogueCandidate candidate) =>
        candidate.NameStatus == SpeakerNameStatus.Accepted ? Normalize(candidate.AcceptedName ?? "") : "";
    /// <summary>Perform normalization and edge margin processing without making fuzzy role guessing. </summary>
    private static string Normalize(string value) => value.Trim().Normalize(NormalizationForm.FormC);
    /// <summary>PhaseProgress: Genshin Impact automatic dubbing business type. </summary>
    private sealed class PhaseProgress(Action<TtsPhase> report) : IProgress<TtsPhase>
    {
        /// <summary>Report: Execute the corresponding verification or calculation steps in ContinuousVoiceSession.Synthesis. </summary>
        public void Report(TtsPhase value) => report(value);
    }
}
