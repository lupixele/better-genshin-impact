using System;
using System.Globalization;
using System.Text;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using Serilog.Events;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

/// <summary>Projects real business events into short summaries; does not participate in OCR, candidate acceptance, or audio scheduling. </summary>
public sealed class QuestVoiceOverlayPresenter(Action<LogEventLevel, string> publish, QuestVoiceOverlayOptions? options = null)
{
    /// <summary> Different business pumps may be notified concurrently, and only small display status is protected; the publishing end must be non-blocking. </summary>
    private readonly object _gate = new();
    /// <summary>Concentrated display of options without relying on floating windows or page life cycles. </summary>
    private readonly QuestVoiceOverlayOptions _options = options ?? new();
    /// <summary>The last sequence number of each of the two independent event streams. </summary>
    private long _frameSequence, _voiceSequence;
    /// <summary>Shared cycle, visual version, and speech generation determination with page status; only semantic updates clean up accepted work identities. </summary>
    private readonly DialogueVersionTracker _versions = new();
    /// <summary>Single-round display life cycle, stop the intention to immediately block late events. </summary>
    private bool _open, _accepting, _started, _inDialogue;
    /// <summary>The current version has shown the stage; review of the stable image cannot regress the stage. </summary>
    private int _stage;
    /// <summary>Keep the current visible stage across visual versions, and version changes themselves do not repeat the same prompts. </summary>
    private string? _lastStage;
    /// <summary>Only retain the business identity and do not additionally cache the entire OCR original text. </summary>
    private (long Revision, long Epoch, long Source)? _accepted;
    /// <summary>The latest concise errors in the current version, repeated errors will not refresh the screen. </summary>
    private string? _lastError;

    /// <summary>The core has drained the old session and prepared for a new round; it shows that it has been started only when the real Started event arrives. </summary>
    public void BeginSession()
    {
        lock (_gate)
        {
            _frameSequence = _voiceSequence = 0;
            _versions.Reset();
            _open = _accepting = true;
            _started = _inDialogue = false;
            _stage = 0; _accepted = null; _lastError = _lastStage = null;
        }
    }

    /// <summary>Only the formally accepted candidates display the text, and Observed/Review/Discard will not pretend to be successfully identified. </summary>
    public void OnFrame(ContinuousFrameEvent value)
    {
        lock (_gate)
        {
            if (!_accepting || value.Sequence <= _frameSequence) return;
            _frameSequence = value.Sequence;
            if (!Advance(value.Revision, value.Epoch, value.SemanticGeneration)) return;
            switch (value.Kind)
            {
                case ContinuousFrameEventKind.Started:
                    if (_started) break;
                    _started = true;
                    publish(LogEventLevel.Information, "Automatic dubbing is started");
                    Stage(1, "waiting for dialogue");
                    break;
                case ContinuousFrameEventKind.Observed when value.Inspection?.Selection.Decision.Kind == SceneDecisionKind.Selected:
                    if (_inDialogue) break;
                    _inDialogue = true;
                    Stage(2, "Dialogue detected");
                    Stage(3, "Wait for the dialogue to stabilize");
                    break;
                case ContinuousFrameEventKind.Invalidated:
                    if (_inDialogue) Stage(3, "Wait for the dialogue to stabilize");
                    break;
                case ContinuousFrameEventKind.OcrStarted:
                    Stage(4, "OCR recognition in progress");
                    break;
                case ContinuousFrameEventKind.CandidateAccepted when value.Ocr is { } ocr && value.SourceSequence is { } source:
                    var identity = (value.Revision, value.Epoch, source);
                    if (_accepted == identity) break;
                    _accepted = identity;
                    _inDialogue = true;
                    _stage = 5;
                    _lastStage = "OCR recognition successful";
                    if (_options.ShowDialogue)
                    {
                        var name = DisplayText(ocr.Speaker, 64);
                        var text = DisplayText(ocr.Dialogue, 800);
                        publish(LogEventLevel.Information, name.Length == 0 ? $"OCR · {text}" : $"OCR · {name}：{text}");
                    }
                    else if (_options.ShowStages) publish(LogEventLevel.Information, "OCR recognition successful");
                    break;
                case ContinuousFrameEventKind.LeftDialogue:
                    _inDialogue = false;
                    Stage(1, "waiting for dialogue");
                    break;
                case ContinuousFrameEventKind.Failed:
                    Error("This recognition failed, please check the file log");
                    break;
            }
        }
    }

    /// <summary> Use the original candidate version in the Work to determine late events. You cannot use the new version when the event is delivered to pretend to be the version of the old work. </summary>
    public void OnVoice(ContinuousVoiceEvent value)
    {
        lock (_gate)
        {
            if (!_open || value.Sequence <= _voiceSequence) return;
            _voiceSequence = value.Sequence;
            if (!_accepting)
            {
                // True stop failures in stop must still be notified, but old synthesis/playback stages cannot be resumed running for display.
                if (value.Kind == ContinuousVoiceEventKind.PlaybackStopFailed) Error("Audio playback failed, please check the output device");
                return;
            }
            var candidate = value.Work?.Candidate;
            if (value.Kind == ContinuousVoiceEventKind.LeftDialogue)
            {
                // Revision without Work belongs to the voice generation and cannot be used to promote the visual version.
                if (!Advance(_versions.Revision, value.Epoch, value.Revision)) return;
                _inDialogue = false;
                Stage(1, "waiting for dialogue");
                return;
            }
            if (candidate is null || candidate.Epoch != _versions.Epoch
                || _accepted != (candidate.Revision, candidate.Epoch, candidate.SourceSequence)
                || candidate.SemanticGeneration is { } generation && generation != _versions.SemanticGeneration) return;
            switch (value.Kind)
            {
                case ContinuousVoiceEventKind.SynthesisStarted: Stage(6, "Synthesizing speech"); break;
                case ContinuousVoiceEventKind.PlaybackStarted: Stage(7, "Voice is playing"); break;
                case ContinuousVoiceEventKind.PlaybackCompleted when value.Error is not null:
                case ContinuousVoiceEventKind.PlaybackStopFailed:
                    Error("Audio playback failed, please check the output device");
                    break;
                case ContinuousVoiceEventKind.CandidateFailed when value.Error != VoiceErrorCode.Cancelled:
                    Error(value.Error switch
                    {
                        VoiceErrorCode.Unreachable => "Speech synthesis service connection failed, please check the backend",
                        VoiceErrorCode.Timeout or VoiceErrorCode.InterruptedResponse or VoiceErrorCode.BackendUnknown
                            => "The composition service status is unknown, please stop dubbing and check the backend",
                        VoiceErrorCode.PlaybackDevice => "Audio playback failed, please check the output device",
                        VoiceErrorCode.SaveFailed => "Audio saving failed, please check disk and file logs",
                        _ => "Speech synthesis failed, please check the backend and file logs"
                    });
                    break;
            }
        }
    }

    /// <summary>The host exception only extracts the responsibility category and does not copy the path, request parameters or exception stack to the floating box. </summary>
    public void ObservationFailed(Exception exception)
    {
        lock (_gate)
        {
            if (!_accepting) return;
            Error(exception is OcrException { Code: OcrErrorCode.ModelMissing or OcrErrorCode.ModelInitialization }
                ? "OCR model loading failed, please check the model configuration" : "This recognition failed, please check the file log");
        }
    }

    /// <summary> Failure to start does not create a running status, and detailed exceptions are saved in the original file log. </summary>
    public void StartupFailed()
    {
        lock (_gate)
        {
            if (!_open) return;
            Error("Automatic dubbing failed to start, please check the configuration and file logs");
            _accepting = _open = false;
        }
    }

    /// <summary>It is only displayed when the actual running environment is disconnected, and the game status is not guessed. </summary>
    public void Disconnected()
    {
        lock (_gate) { if (_open) Error("Game connection has been disconnected"); }
    }

    /// <summary>When user or host requests are stopped, old work messages that have not yet arrived are immediately rejected. </summary>
    public void StopRequested()
    {
        lock (_gate) _accepting = false;
    }

    /// <summary>After the real resources are drained, only one stop is displayed, and the host that has not been started will not be notified when it is released. </summary>
    public void Stopped()
    {
        lock (_gate)
        {
            if (!_open) return;
            _accepting = _open = false;
            publish(LogEventLevel.Information, "Automatic dubbing has stopped");
        }
    }

    /// <summary>Draining faults retain necessary notifications and cannot restore rejected old status messages. </summary>
    public void StopFailed()
    {
        lock (_gate) { if (_open) Error("Dubbing stop failed, please check the file log"); }
    }

    /// <summary>Cycles and versions advance monotonically; each new identity allows the same text to be redisplayed. </summary>
    private bool Advance(long revision, long epoch, long semanticGeneration = 0)
    {
        if (!_versions.TryAdvance(epoch, revision, semanticGeneration, out var newIdentity)) return false;
        if (newIdentity) { _accepted = null; _stage = 0; _lastError = null; }
        return true;
    }

    /// <summary>The same version stage only advances, and the periodic OCR review does not return the playing status to recognition. </summary>
    private void Stage(int stage, string text)
    {
        if (stage <= _stage) return;
        _stage = stage;
        if (_lastStage == text) return;
        _lastStage = text;
        if (_options.ShowStages) publish(LogEventLevel.Information, text);
    }

    /// The <summary> error is not affected by the switch in the development stage. The same version and the same fault will only be displayed once. </summary>
    private void Error(string text)
    {
        if (_lastError == text) return;
        _lastError = text;
        publish(LogEventLevel.Warning, text);
    }

    /// <summary>Only press Rune to limit the length when new text needs to be displayed, clean up control/format characters and merge newlines; the original text remains unchanged. </summary>
    private static string DisplayText(string? text, int maximum)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var result = new StringBuilder();
        var count = 0;
        var space = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (count++ >= maximum) { result.Append('…'); break; }
            // XML 1.0 cannot represent these two BMP non-characters; to prevent one OCR text from causing the entire batch of rich text parsing to fail.
            if (rune.Value is 0xFFFE or 0xFFFF) { result.Append('\uFFFD'); space = false; continue; }
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                if (result.Length > 0 && !space) result.Append(' ');
                space = true;
            }
            else { result.Append(rune); space = false; }
        }
        return result.ToString().Trim();
    }
}
