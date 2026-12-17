using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>Configuration check result; file ready does not equate to verified inference, synthesis, or output device. </summary>
public sealed record QuestVoiceValidation(bool IsValid, string Detail, string RoutingSummary, AppSettings? Settings);
