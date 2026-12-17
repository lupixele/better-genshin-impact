using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Globalization;
using System.Threading;
using System.Windows;

namespace BetterGenshinImpact.GameTask.AutoSkip.Audio;

public partial class DialogueOptionVoiceDiagnosticState : ObservableObject
{
    private int _recordingRequested;

    [ObservableProperty]
    private double _probability;

    [ObservableProperty]
    private string _probabilityText = "--";

    [ObservableProperty]
    private string _rmsText = "--";

    [ObservableProperty]
    private string _peakText = "--";

    [ObservableProperty]
    private string _statusText = "Diagnostics not enabled";

    [ObservableProperty]
    private string _verdictText = "—";

    [ObservableProperty]
    private string _decisionText = "Not waiting for option";

    public string ThresholdText { get; } =
        $"Started {DialogueOptionVoiceThresholds.SpeechProbability:F2} · Suspected {DialogueOptionVoiceThresholds.MaybeSpeechProbability:F2} ·" +
        $"Start broadcast confirmation{DialogueOptionVoiceThresholds.SpeechRiseMilliseconds}ms · end mute{DialogueOptionVoiceThresholds.SilenceMilliseconds / 1000d:F1}s";

    [ObservableProperty]
    private string _recordingButtonText = "Start Recording";

    [ObservableProperty]
    private string _recordingStatusText = "The recording will be saved to log\\VadDiagnostics";

    internal bool IsRecordingRequested => Volatile.Read(ref _recordingRequested) != 0;

    public void ToggleRecording()
    {
        var requested = IsRecordingRequested;
        Interlocked.Exchange(ref _recordingRequested, requested ? 0 : 1);
        RecordingButtonText = requested ? "Start Recording" : "stop and save";
        RecordingStatusText = requested ? "Stopping recording…" : "Wait for audio frames before starting recording...";
    }

    internal void SetRecordingStarted(string filePath)
    {
        Dispatch(() =>
        {
            RecordingButtonText = "stop and save";
            RecordingStatusText = $"Recording: {filePath}";
        });
    }

    internal void SetRecordingStopped(string? filePath)
    {
        Interlocked.Exchange(ref _recordingRequested, 0);
        Dispatch(() =>
        {
            RecordingButtonText = "Start Recording";
            RecordingStatusText = filePath == null
                ? "The recording will be saved to log\\VadDiagnostics"
                : $"Saved:{filePath}";
        });
    }

    internal void SetDisabled()
    {
        Dispatch(() =>
        {
            Probability = 0;
            ProbabilityText = "--";
            RmsText = "--";
            PeakText = "--";
            StatusText = "Diagnostics not enabled";
            VerdictText = "—";
            DecisionText = "Not waiting for option";
        });
    }

    internal void SetWaiting(string statusText, string decisionText)
    {
        Dispatch(() =>
        {
            Probability = 0;
            ProbabilityText = "--";
            RmsText = "--";
            PeakText = "--";
            StatusText = statusText;
            VerdictText = "—";
            DecisionText = decisionText;
        });
    }

    internal void SetSample(DialogueOptionVoiceDetector.VoiceDetectionResult result, string verdictText, string decisionText)
    {
        Dispatch(() =>
        {
            Probability = Math.Clamp(result.Probability, 0f, 1f);
            ProbabilityText = result.Probability.ToString("F6", CultureInfo.InvariantCulture);
            RmsText = result.Rms.ToString("F5", CultureInfo.InvariantCulture);
            PeakText = result.Peak.ToString("F5", CultureInfo.InvariantCulture);
            StatusText = "Continuously testing";
            VerdictText = verdictText;
            DecisionText = decisionText;
        });
    }

    private static void Dispatch(Action update)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            update();
            return;
        }

        dispatcher.BeginInvoke(update);
    }
}
