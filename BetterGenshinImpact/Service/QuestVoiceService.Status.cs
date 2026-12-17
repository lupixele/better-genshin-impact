using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service;

/// <summary> Projects core events as page state snapshots; read-only events, does not participate in OCR, candidate acceptance, or audio scheduling. </summary>
public sealed partial class QuestVoiceService
{
    /// <summary>The maximum number of items retained in the recent event list. </summary>
    private const int MaxRecentEvents = 8;
    /// <summary>Protect the display snapshot and progress status of this round. </summary>
    private readonly object _statusGate = new();
    /// <summary>Limited diagnostic lines to avoid independent replication of the log system. </summary>
    private readonly Queue<string> _diagnostics = new();
    /// <summary>The cycle, visual version and voice generation determination shared with the floating summary distinguish the old and new dialogue rounds. </summary>
    private readonly DialogueVersionTracker _versions = new();
    /// <summary>Current officially accepted candidate status (Epoch, Revision, SourceSequence). </summary>
    private (long Epoch, long Revision, long Source)? _acceptedCandidate;
    /// <summary>The currently playing candidate identity (Epoch, Revision, SourceSequence). </summary>
    private (long Epoch, long Revision, long Source)? _playingCandidate;
    /// <summary>Whether you are currently in the dialogue screen and whether audio is being output. </summary>
    private bool _inDialogue, _isPlayingAudio;
    /// <summary>The latest recorded interface event content to avoid repeated screen refreshes for stable images. </summary>
    private string? _lastEventText;
    /// <summary>Only complete snapshots are published between threads. </summary>
    private QuestVoiceStatus _status = new();

    /// <summary>Read a complete snapshot of the true state. </summary>
    public QuestVoiceStatus Status { get { lock (_statusGate) return _status; } }
    /// <summary>The callback may come from a worker thread, and the subscriber must deliver the UI asynchronously. </summary>
    public event Action<QuestVoiceStatus>? Changed;

    /// <summary>Clear the previous round of versions and candidate tags before starting a new session. </summary>
    private void ResetProjection()
    {
        lock (_statusGate)
        {
            _versions.Reset();
            _acceptedCandidate = null;
            _playingCandidate = null;
            _inDialogue = false;
            _isPlayingAudio = false;
            _lastEventText = null;
        }
    }
    /// <summary>OCR status is from actual events, the text only shows officially accepted candidates. </summary>
    private void OnFrameEvent(ContinuousFrameEvent value)
    {
        _overlay.OnFrame(value);
        switch (value.Kind)
        {
            case ContinuousFrameEventKind.Started:
                Update(s => ResetStages(s) with
                {
                    OverallStatus = "waiting for dialogue",
                    OverallStatusState = QuestVoiceStageState.InProgress,
                    DialogueState = "waiting for dialogue",
                    StageSummary = "Current stage: Waiting for Genshin Impact dialogue interface to be detected"
                });
                break;

            case ContinuousFrameEventKind.Observed when value.Inspection is { } inspection:
                var layoutText = inspection.Selection.Decision.LayoutId ?? inspection.Selection.Decision.Reason;
                var isSelected = inspection.Selection.Decision.Kind == SceneDecisionKind.Selected;
                var enteredDialogue = false;
                var hasAcceptedCurrent = false;
                lock (_statusGate)
                {
                    if (!AdvanceVersion(value.Epoch, value.Revision, value.SemanticGeneration)) return;
                    if (isSelected && !_inDialogue)
                    {
                        _inDialogue = true;
                        enteredDialogue = true;
                    }
                    hasAcceptedCurrent = _acceptedCandidate is { } acc
                        && acc.Epoch == value.Epoch;
                }
                if (enteredDialogue) RecordEvent("Conversation interface detected");
                Update(s =>
                {
                    var next = s with { Layout = layoutText };
                    if (isSelected && !hasAcceptedCurrent && next.OcrStage == QuestVoiceStageState.Pending)
                    {
                        next = next with
                        {
                            OverallStatus = string.IsNullOrEmpty(next.Error) ? "Running" : "abnormal",
                            OverallStatusState = string.IsNullOrEmpty(next.Error) ? QuestVoiceStageState.Completed : QuestVoiceStageState.Failed,
                            SceneStage = QuestVoiceStageState.Completed,
                            DialogueState = "Dialogue interface detected (wait for dialogue to stabilize)",
                            StageSummary = "Current stage: The dialogue interface has been detected, waiting for the dialogue to stabilize"
                        };
                    }
                    return next;
                });
                break;

            case ContinuousFrameEventKind.Invalidated:
                var inDialogueNow = false;
                var playingNow = false;
                lock (_statusGate)
                {
                    if (!AdvanceVersion(value.Epoch, value.Revision, value.SemanticGeneration)) return;
                    // Ordinary picture changes only redo observation/OCR, and do not roll back the speech stage that is being synthesized or played.
                    if (_acceptedCandidate is not null) break;
                    inDialogueNow = _inDialogue;
                    playingNow = _isPlayingAudio;
                }
                Update(s => s with
                {
                    SceneStage = inDialogueNow ? QuestVoiceStageState.Completed : QuestVoiceStageState.Pending,
                    OcrStage = QuestVoiceStageState.Pending,
                    SpeakerStage = QuestVoiceStageState.Pending,
                    RoutingStage = QuestVoiceStageState.Pending,
                    TtsStage = QuestVoiceStageState.Pending,
                    PlaybackStage = playingNow ? QuestVoiceStageState.InProgress : QuestVoiceStageState.Pending,
                    DialogueState = inDialogueNow ? "Dialogue updated, waiting for the text to stabilize" : "waiting for dialogue",
                    StageSummary = inDialogueNow ? "Current stage: Dialogue changes detected, waiting for text to stabilize" : "Current stage: Waiting for Genshin Impact dialogue interface to be detected"
                });
                break;

            case ContinuousFrameEventKind.OcrStarted:
                var skipRecheck = false;
                var playingDuringOcr = false;
                lock (_statusGate)
                {
                    if (!AdvanceVersion(value.Epoch, value.Revision, value.SemanticGeneration)) return;
                    _inDialogue = true;
                    playingDuringOcr = _isPlayingAudio;
                    // Accepted voice identities remain valid across visual rechecks and do not roll back process nodes.
                    skipRecheck = _acceptedCandidate is { } acc
                        && acc.Epoch == value.Epoch;
                }
                if (!skipRecheck)
                {
                    Update(s => s with
                    {
                        OverallStatus = string.IsNullOrEmpty(s.Error) ? "Running" : "abnormal",
                        OverallStatusState = string.IsNullOrEmpty(s.Error) ? QuestVoiceStageState.Completed : QuestVoiceStageState.Failed,
                        SceneStage = QuestVoiceStageState.Completed,
                        OcrStage = QuestVoiceStageState.InProgress,
                        SpeakerStage = QuestVoiceStageState.Pending,
                        RoutingStage = QuestVoiceStageState.Pending,
                        TtsStage = QuestVoiceStageState.Pending,
                        PlaybackStage = playingDuringOcr ? QuestVoiceStageState.InProgress : QuestVoiceStageState.Pending,
                        Ocr = "Recognizing",
                        DialogueState = "Recognizing dialogue",
                        StageSummary = "Current stage: OCR recognition in progress"
                    });
                }
                break;

            case ContinuousFrameEventKind.OcrCompleted:
                var isAcceptedRevision = false;
                lock (_statusGate)
                {
                    if (IsStale(value.Epoch, value.Revision)) return;
                    isAcceptedRevision = _acceptedCandidate is { } acc
                        && acc.Epoch == value.Epoch;
                }
                if (value.Detail is not null)
                {
                    Update(s => s with
                    {
                        Ocr = "Recognition failed:" + value.Detail,
                        OcrStage = QuestVoiceStageState.Failed,
                        DialogueState = "OCR recognition exception",
                        StageSummary = "Current stage: OCR recognition failed"
                    });
                }
                else if (!isAcceptedRevision)
                {
                    Update(s => s with { Ocr = "Identification has returned" });
                }
                break;

            case ContinuousFrameEventKind.CandidateAccepted when value.Ocr is { } ocr:
                var sourceSeq = value.SourceSequence ?? -1;
                var playingWhenAccepted = false;
                lock (_statusGate)
                {
                    if (!AdvanceVersion(value.Epoch, value.Revision, value.SemanticGeneration)) return;
                    var identity = (value.Epoch, value.Revision, sourceSeq);
                    if (_acceptedCandidate == identity) return;
                    _acceptedCandidate = identity;
                    _inDialogue = true;
                    playingWhenAccepted = _isPlayingAudio;
                }
                var speakerName = string.IsNullOrWhiteSpace(ocr.Speaker) ? "Unidentified name" : ocr.Speaker.Trim();
                Update(s => s with
                {
                    OverallStatus = "Running",
                    OverallStatusState = QuestVoiceStageState.Completed,
                    SceneStage = QuestVoiceStageState.Completed,
                    OcrStage = QuestVoiceStageState.Completed,
                    SpeakerStage = QuestVoiceStageState.Completed,
                    RoutingStage = QuestVoiceStageState.InProgress,
                    TtsStage = QuestVoiceStageState.Pending,
                    PlaybackStage = playingWhenAccepted ? QuestVoiceStageState.InProgress : QuestVoiceStageState.Pending,
                    DialogueState = "Stable dialogue detected",
                    Ocr = "Accepted stable dialogue",
                    Character = speakerName,
                    Dialogue = ocr.Dialogue,
                    Voice = "Matching voices...",
                    StageSummary = "Current stage: OCR and character recognition completed, voice routing is being matched",
                    Error = ""
                });
                RecordEvent("OCR recognition successful");
                RecordEvent($"Identify role:{speakerName}");
                break;

            case ContinuousFrameEventKind.LeftDialogue:
                HandleLeftDialogue(value.Epoch, value.Revision, value.SemanticGeneration);
                break;

            case ContinuousFrameEventKind.Failed:
                Update(s => s with
                {
                    OverallStatus = "abnormal",
                    OverallStatusState = QuestVoiceStageState.Failed,
                    SceneStage = s.OcrStage == QuestVoiceStageState.InProgress ? s.SceneStage : QuestVoiceStageState.Failed,
                    OcrStage = s.OcrStage == QuestVoiceStageState.InProgress ? QuestVoiceStageState.Failed : s.OcrStage,
                    DialogueState = "Identify anomalies",
                    StageSummary = "Current stage: Screen or OCR recognition failed"
                });
                Diagnose(value.Detail ?? "Frame processing failed");
                break;
        }
    }

    /// <summary>Synthesis and playback are displayed independently. Synthesizing the next sentence will not clear the playback status of the old sentence. </summary>
    private void OnVoiceEvent(ContinuousVoiceEvent value)
    {
        _overlay.OnVoice(value);
        if (value.Kind == ContinuousVoiceEventKind.LeftDialogue)
        {
            HandleLeftDialogue(value.Epoch, null, value.Revision);
            return;
        }

        var candidate = value.Work?.Candidate;
        var candidateId = candidate is null
            ? ((long Epoch, long Revision, long Source)?)null
            : (candidate.Epoch, candidate.Revision, candidate.SourceSequence);

        if (value.Kind == ContinuousVoiceEventKind.PlaybackCompleted)
        {
            var isCurrentAccepted = false;
            lock (_statusGate)
            {
                if (candidateId is not null && _playingCandidate == candidateId)
                {
                    _isPlayingAudio = false;
                    _playingCandidate = null;
                }
                isCurrentAccepted = candidateId is not null && _acceptedCandidate == candidateId;
            }
            if (value.Error is not null)
            {
                Update(s => s with
                {
                    OverallStatus = "abnormal",
                    OverallStatusState = QuestVoiceStageState.Failed,
                    PlaybackStage = QuestVoiceStageState.Failed,
                    Playback = "Play failed",
                    StageSummary = "Current stage: audio playback abnormality",
                    Error = value.Detail ?? "Playback device error"
                });
                Diagnose(value.Detail ?? "Playback device error");
            }
            else if (isCurrentAccepted)
            {
                Update(s => s with
                {
                    PlaybackStage = value.PlaybackSucceeded ? QuestVoiceStageState.Completed : QuestVoiceStageState.Pending,
                    Playback = value.PlaybackSucceeded ? "End of play" : "Stopped",
                    StageSummary = value.PlaybackSucceeded ? "Current stage: The dubbing of this sentence has been played, waiting for the next dialogue" : s.StageSummary
                });
            }
            else
            {
                // When the playback of the old sentence ends, if the new sentence has not yet started playing, the playback status will be returned to waiting for audio playback.
                Update(s => s.PlaybackStage == QuestVoiceStageState.InProgress
                    ? s with { PlaybackStage = QuestVoiceStageState.Pending, Playback = "Wait for audio to play" }
                    : s);
            }
            return;
        }

        if (value.Kind == ContinuousVoiceEventKind.PlaybackStopFailed)
        {
            Update(s => s with
            {
                OverallStatus = "abnormal",
                OverallStatusState = QuestVoiceStageState.Failed,
                PlaybackStage = QuestVoiceStageState.Failed,
                Playback = "Play failed",
                StageSummary = "Current stage: Audio playback stops abnormally",
                Error = value.Detail ?? "Playback device error"
            });
            Diagnose(value.Detail ?? "Playback device error");
            return;
        }

        bool isCurrentCandidate;
        bool streamingMode;
        bool routingMode;
        bool playingAudio;
        lock (_statusGate)
        {
            isCurrentCandidate = candidateId is not null && _acceptedCandidate == candidateId;
            streamingMode = _activeStreamingEnabled;
            routingMode = _activeRoutingEnabled;
            playingAudio = _isPlayingAudio;
        }
        if (!isCurrentCandidate) return;

        switch (value.Kind)
        {
            case ContinuousVoiceEventKind.RoutingStarted:
                Update(s => s with
                {
                    RoutingStage = QuestVoiceStageState.InProgress,
                    StageSummary = "Current stage: Analyzing character voice routing"
                });
                break;

            case ContinuousVoiceEventKind.Routed:
                var routing = value.Work?.Routing;
                var characterName = routing?.CanonicalName ?? value.Work?.Candidate.AcceptedName ?? "Default NPC";
                var voiceDisplay = FormatRoutedVoice(routing);
                var voiceShortName = routing?.Voice.Name ?? _activeVoiceName;
                Update(s => s with
                {
                    Character = characterName,
                    Voice = voiceDisplay,
                    SpeakerStage = QuestVoiceStageState.Completed,
                    RoutingStage = QuestVoiceStageState.Completed,
                    StageSummary = $"Current stage: Sound line routing completed ({voiceDisplay})"
                });
                RecordEvent($"Voice routing hits: {voiceShortName}");
                break;

            case ContinuousVoiceEventKind.Duplicate:
                Update(s => s with
                {
                    RoutingStage = QuestVoiceStageState.Completed,
                    TtsStage = QuestVoiceStageState.Completed,
                    PlaybackStage = QuestVoiceStageState.Completed,
                    Tts = "The same sentence has been broadcast, skip the repeated synthesis",
                    StageSummary = "Current stage: The current dialogue has been played, waiting for the next dialogue"
                });
                break;

            case ContinuousVoiceEventKind.SynthesisStarted:
                Update(s => s with
                {
                    RoutingStage = QuestVoiceStageState.Completed,
                    TtsStage = QuestVoiceStageState.InProgress,
                    Tts = streamingMode ? "Streaming synthesis in progress" : "Synthesizing",
                    Playback = playingAudio ? s.Playback : "Wait for audio to play",
                    StageSummary = streamingMode
                        ? "Current stage: Waiting for the first segment of streaming audio to return"
                        : $"Current stage: Requesting {_activeProviderName} synthesized speech"
                });
                RecordEvent($"Start {_activeProviderName} synthesis");
                break;

            case ContinuousVoiceEventKind.SynthesisDraining:
                Update(s => s with
                {
                    TtsStage = QuestVoiceStageState.InProgress,
                    Tts = "Candidate canceled, draining old responses",
                    StageSummary = "Current stage: Draining the previous backend synthetic response"
                });
                break;

            case ContinuousVoiceEventKind.AudioReady:
                var isStreamingReady = value.Detail is not null;
                Update(s => s with
                {
                    // Subsequent audio is still being received while the first segment of the stream is ready, thus keeping TTS composition in progress, allowing overlap with playback.
                    TtsStage = isStreamingReady ? QuestVoiceStageState.InProgress : QuestVoiceStageState.Completed,
                    Tts = value.Detail ?? "Full audio is ready",
                    StageSummary = isStreamingReady
                        ? "Current stage: The first segment of streaming audio is ready, ready to play and continue to receive subsequent audio"
                        : "Current stage: speech synthesis completed, waiting to start playing"
                });
                if (isStreamingReady) RecordEvent("Waiting for streaming audio clip");
                break;

            case ContinuousVoiceEventKind.SynthesisCompleted:
                Update(s => s with
                {
                    TtsStage = QuestVoiceStageState.Completed,
                    Tts = value.Detail ?? "Synthesis completed",
                    StageSummary = s.PlaybackStage == QuestVoiceStageState.InProgress
                        ? "Current stage: Speech synthesis is completed and audio is playing"
                        : "Current stage: Speech synthesis has been completed, waiting for audio to be played"
                });
                break;

            case ContinuousVoiceEventKind.PlaybackStarted:
                lock (_statusGate)
                {
                    _isPlayingAudio = true;
                    _playingCandidate = candidateId;
                }
                Update(s => s with
                {
                    PlaybackStage = QuestVoiceStageState.InProgress,
                    Playback = "Now playing",
                    StageSummary = s.TtsStage == QuestVoiceStageState.InProgress
                        ? "Current stage: Streaming synthesis and audio playback are in progress at the same time"
                        : "Current stage: Audio is playing"
                });
                RecordEvent("Start playing audio");
                break;

            case ContinuousVoiceEventKind.CandidateFailed:
                var unknown = value.BackendUnknown;
                var failedDuringRouting = value.Work?.Routing is null && routingMode;
                Update(s => s with
                {
                    OverallStatus = "abnormal",
                    OverallStatusState = QuestVoiceStageState.Failed,
                    RoutingStage = failedDuringRouting ? QuestVoiceStageState.Failed : s.RoutingStage,
                    TtsStage = failedDuringRouting ? s.TtsStage : QuestVoiceStageState.Failed,
                    Tts = unknown ? "Backend status unknown; please stop and restart backend" : "The synthesis of this sentence failed, waiting for the next sentence",
                    BackendUnknown = s.BackendUnknown || unknown,
                    StageSummary = unknown
                        ? "Current stage: The synthesis service status is unknown, please stop dubbing and check the backend"
                        : "Current stage: Speech synthesis of this sentence failed, waiting for the next sentence",
                    Error = value.Detail ?? "dubbing failed"
                });
                Diagnose(value.Detail ?? "dubbing failed");
                break;
        }
    }

    /// <summary>Single frame errors are recoverable, and complete exceptions are entered into the host log. </summary>
    private void OnObservationFailed(Exception exception)
    {
        _overlay.ObservationFailed(exception);
        _logger.LogWarning(exception, "QuestVoice single frame processing failed, continue to wait for the next frame");
        Update(s => s with
        {
            OverallStatus = "abnormal",
            OverallStatusState = QuestVoiceStageState.Failed,
            OcrStage = QuestVoiceStageState.Failed,
            DialogueState = "Single frame recognition exception",
            StageSummary = "Current stage: This frame recognizes abnormality, continue to wait for the next frame",
            Ocr = "This frame failed, waiting for the next frame",
            Error = exception.Message
        });
        Diagnose(exception.Message);
    }

    /// <summary>Handle the status reset when confirming leaving the dialogue interface. </summary>
    private void HandleLeftDialogue(long epoch, long? revision, long semanticGeneration)
    {
        var wasInDialogue = false;
        lock (_statusGate)
        {
            if (!_versions.TryLeave(epoch, revision, semanticGeneration)) return;
            wasInDialogue = _inDialogue;
            _inDialogue = false;
            _acceptedCandidate = null;
        }
        Update(s => ResetStages(s) with
        {
            OverallStatus = s.IsRunning && string.IsNullOrEmpty(s.Error) && !s.BackendUnknown ? "waiting for dialogue" : s.OverallStatus,
            OverallStatusState = s.IsRunning && string.IsNullOrEmpty(s.Error) && !s.BackendUnknown
                ? QuestVoiceStageState.InProgress : s.OverallStatusState,
            DialogueState = s.IsRunning ? "waiting for dialogue" : "Not running",
            Ocr = "Dialogue left",
            StageSummary = "Current stage: You have left the dialogue interface and are waiting for the next dialogue."
        });
        if (wasInDialogue) RecordEvent("Have left the conversation interface");
    }

    /// <summary>Generate actual voice route display text, clearly distinguishing mapping hits, fixed default voice lines, and reasons for hiding. </summary>
    private string FormatRoutedVoice(VoiceRoutingResult? routing) =>
        QuestVoiceStatus.FormatRoutedVoice(routing, _activeVoiceName);

    /// <summary> Checks if the event is earlier than the currently advanced dialogue cycle and visual version. </summary>
    private bool IsStale(long epoch, long revision) => _versions.IsStale(epoch, revision);

    /// <summary>Promote the cycle and visual version; if you enter a new version, clean up the candidate marks of the previous version. </summary>
    private bool AdvanceVersion(long epoch, long revision, long semanticGeneration)
    {
        if (!_versions.TryAdvance(epoch, revision, semanticGeneration, out var newIdentity)) return false;
        if (newIdentity) _acceptedCandidate = null;
        return true;
    }

    /// <summary>Reset the six stage nodes to the state of not yet started. </summary>
    private static QuestVoiceStatus ResetStages(QuestVoiceStatus status) => status with
    {
        SceneStage = QuestVoiceStageState.Pending,
        OcrStage = QuestVoiceStageState.Pending,
        SpeakerStage = QuestVoiceStageState.Pending,
        RoutingStage = QuestVoiceStageState.Pending,
        TtsStage = QuestVoiceStageState.Pending,
        PlaybackStage = QuestVoiceStageState.Pending
    };

    /// <summary>Does not wait for UI in core lock; subscribers only receive immutable snapshots. </summary>
    private void Update(Func<QuestVoiceStatus, QuestVoiceStatus> change)
    {
        QuestVoiceStatus status;
        lock (_statusGate) { status = change(_status); if (status == _status) return; _status = status; }
        Changed?.Invoke(status);
    }

    /// <summary>Record short interface feedback events (up to 8 items are retained), and do not write to the host file log repeatedly. </summary>
    private void RecordEvent(string message)
    {
        string lines;
        string[] snapshot;
        lock (_statusGate)
        {
            if (_lastEventText == message) return;
            _lastEventText = message;
            _diagnostics.Enqueue($"{DateTime.Now:HH:mm:ss}  {message}");
            while (_diagnostics.Count > MaxRecentEvents) _diagnostics.Dequeue();
            snapshot = _diagnostics.ToArray();
            lines = string.Join(Environment.NewLine, snapshot);
        }
        Update(s => s with { Diagnostics = lines, RecentEvents = snapshot });
    }

    /// <summary>Retain up to eight short diagnoses and write important life cycles or faults to the host log synchronously. </summary>
    private void Diagnose(string message)
    {
        RecordEvent(message);
        _logger.LogInformation("QuestVoice：{Message}", message);
    }

}
