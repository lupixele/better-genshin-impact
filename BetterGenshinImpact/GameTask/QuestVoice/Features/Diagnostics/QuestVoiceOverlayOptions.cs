namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;

/// <summary>Manage release detail centrally; current beta retention phase and body, lifecycle and bugs are always visible. </summary>
public sealed record QuestVoiceOverlayOptions(bool ShowStages = true, bool ShowDialogue = true);
