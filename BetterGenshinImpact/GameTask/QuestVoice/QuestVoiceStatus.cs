using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>The single-step node status of the automatic dubbing process. </summary>
public enum QuestVoiceStageState
{
    /// <summary>Not started yet (grey). </summary>
    Pending = 0,
    /// <summary> is being processed (blue). </summary>
    InProgress = 1,
    /// <summary> Completed (green). </summary>
    Completed = 2,
    /// <summary>Exception (red). </summary>
    Failed = 3
}

/// <summary>Immutable display snapshot; updated by actual running events, the page does not infer device readiness. </summary>
public sealed record QuestVoiceStatus
{
    /// <summary>Session is receiving samples. </summary>
    public bool IsRunning { get; init; }
    /// <summary>Start and stop processing. </summary>
    public bool IsBusy { get; init; }
    /// <summary>Uncertain remote requests require the user to restore the backend. </summary>
    public bool BackendUnknown { get; init; }
    /// <summary>Running environment status. </summary>
    public string Game { get; init; } = "The game is not bound; please enable screenshots on the startup page first";
    /// <summary>Session status. </summary>
    public string Session { get; init; } = "Stopped";
    /// <summary>Capture status. </summary>
    public string Capture { get; init; } = "Wait until BetterGI has frame";
    /// <summary>OCR status. </summary>
    public string Ocr { get; init; } = "Not running";
    /// <summary>TTS status. </summary>
    public string Tts { get; init; } = "Not detected";
    /// <summary>Actual playback status. </summary>
    public string Playback { get; init; } = "idle";
    /// <summary>OCR name and canonical role name. </summary>
    public string Character { get; init; } = "—";
    /// <summary>The actual selected sound line and routing hit/reveal the reasons. </summary>
    public string Voice { get; init; } = "—";
    /// <summary>Recently officially accepted text. </summary>
    public string Dialogue { get; init; } = "Stable dialogue not recognized yet";
    /// <summary>The actual selected layout identifier. </summary>
    public string Layout { get; init; } = "Waiting for scene judgment";
    /// <summary>Static configuration check results. </summary>
    public string Validation { get; init; } = "Not yet verified";
    /// <summary>Routing directory summary. </summary>
    public string Routing { get; init; } = "Not read";
    /// <summary>Latest fault. </summary>
    public string Error { get; init; } = "";
    /// <summary>Short diagnostic; full log using BetterGI master log. </summary>
    public string Diagnostics { get; init; } = "For the complete log, see the BetterGI main log (QuestVoice).";

    /// <summary>The overall status displayed in the run control area (stopped/waiting for dialogue/running/abnormal). </summary>
    public string OverallStatus { get; init; } = "Stopped";
    /// <summary>Visual indication classification corresponding to the overall status. </summary>
    public QuestVoiceStageState OverallStatusState { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Current dialogue recognition status. </summary>
    public string DialogueState { get; init; } = "Not running";
    /// <summary>A brief summary of the current phase. </summary>
    public string StageSummary { get; init; } = "Current stage: not started";
    /// <summary>Step 1: Dialog interface detection phase status. </summary>
    public QuestVoiceStageState SceneStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Step 2: OCR recognition stage status. </summary>
    public QuestVoiceStageState OcrStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Step 3: Role identification stage status. </summary>
    public QuestVoiceStageState SpeakerStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Step 4: Sound line routing stage status. </summary>
    public QuestVoiceStageState RoutingStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Step 5: TTS synthesis phase status. </summary>
    public QuestVoiceStageState TtsStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>Step 6: Audio playback stage status. </summary>
    public QuestVoiceStageState PlaybackStage { get; init; } = QuestVoiceStageState.Pending;
    /// <summary>A brief list of recent running events (up to 8 items can be retained). </summary>
    public IReadOnlyList<string> RecentEvents { get; init; } = Array.Empty<string>();

    /// <summary>Step 1 Status text. </summary>
    public string SceneStageText => FormatStage(SceneStage);
    /// <summary>Step 2 status text. </summary>
    public string OcrStageText => FormatStage(OcrStage);
    /// <summary>Step 3 Status text. </summary>
    public string SpeakerStageText => FormatStage(SpeakerStage);
    /// <summary>Step 4 Status text. </summary>
    public string RoutingStageText => FormatStage(RoutingStage);
    /// <summary>Step 5 Status text. </summary>
    public string TtsStageText => FormatStage(TtsStage);
    /// <summary>Step 6 Status text. </summary>
    public string PlaybackStageText => FormatStage(PlaybackStage);
    /// <summary> Whether there is an error message that needs to be displayed. </summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    /// <summary>Are there any recent events? </summary>
    public bool HasRecentEvents => RecentEvents.Count > 0;

    /// <summary>Map stage status enums to short Chinese status labels. </summary>
    public static string FormatStage(QuestVoiceStageState state) => state switch
    {
        QuestVoiceStageState.InProgress => "in progress",
        QuestVoiceStageState.Completed => "Completed",
        QuestVoiceStageState.Failed => "abnormal",
        _ => "Not started"
    };

    /// <summary>Generate actual voice route display text, clearly distinguishing mapping hits, fixed default voice lines, and reasons for hiding. </summary>
    public static string FormatRoutedVoice(VoiceRoutingResult? routing, string defaultVoiceName)
    {
        if (routing is null)
        {
            return $"{defaultVoiceName} (default voice)";
        }
        if (routing.FallbackReason is { } reason)
        {
            return $"{routing.Voice.Name}（Guide: {reason}）";
        }
        var hitKind = routing.Speaker.Layer switch
        {
            RoutingLayer.Protagonist => "traveler map hit",
            RoutingLayer.Narrator => "Narrator mapping hits",
            RoutingLayer.Canonical => "role mapping hit",
            RoutingLayer.Alias => "character alias hit",
            RoutingLayer.Correction => "Character error correction hit",
            _ => "Default voice"
        };
        return $"{routing.Voice.Name}（{hitKind}）";
    }
}
