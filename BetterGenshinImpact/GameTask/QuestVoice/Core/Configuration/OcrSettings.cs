// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

/// <summary>OCR acceptance threshold; models and devices follow BetterGI global OCR settings, and the threshold is calibrated according to the confidence of PP-OCRv6. </summary>
public sealed record OcrSettings(double NameConfidence = .9, double DialogueConfidence = .8);
