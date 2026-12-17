using Serilog;
using Serilog.Events;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

/// <summary>QuestVoice structured log boundary: detailed events go to the main file, and user summaries go to the suspension. </summary>
public static class QuestVoiceLog
{
    /// <summary>Split traffic by attributes and do not parse the rendered log text. </summary>
    public const string KindProperty = "QuestVoiceLogKind", DiagnosticKind = "Diagnostic", SummaryKind = "Summary";

    /// <summary>Delay reading of the current main Logger to avoid capturing silent Logger before App configuration. </summary>
    public static ILogger Diagnostic => ForDiagnostic(Log.Logger);

    /// <summary>Business diagnosis retains the original level and structure, and is explicitly marked as non-UI content. </summary>
    public static ILogger ForDiagnostic(ILogger logger) => logger.ForContext(KindProperty, DiagnosticKind);

    /// <summary>Summary has no unusual objects, asset paths or internal structures; no additional OCR text is copied to the file. </summary>
    public static void WriteSummary(LogEventLevel level, string message) => Log.ForContext(KindProperty, SummaryKind)
        .Write(level, "{QuestVoiceSummary}", message);

    /// <summary>The file still records the original business events, and the summary is only displayed by the user. </summary>
    public static bool IsSummary(LogEvent value) => value.Properties.TryGetValue(KindProperty, out var kind)
        && kind is ScalarValue { Value: SummaryKind };

    /// <summary>Other modules pass according to the original rules; the structured SourceContext of Service is also the detailed diagnosis boundary. </summary>
    public static bool IsOverlayVisible(LogEvent value)
    {
        if (value.Properties.ContainsKey(KindProperty)) return IsSummary(value);
        return !value.Properties.TryGetValue("SourceContext", out var source)
            || source is not ScalarValue { Value: "BetterGenshinImpact.Service.QuestVoiceService" or "QuestVoice" };
    }
}
