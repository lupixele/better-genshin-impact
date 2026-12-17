namespace BetterGenshinImpact.GameTask.AutoSkip.Audio;

/// <summary>
/// Determination threshold and duration of human voice detection. The detection state machine and the diagnostic panel share the same definition to avoid numerical drift between the two.
/// </summary>
internal static class DialogueOptionVoiceThresholds
{
    /// <summary> Confirm speaking probability threshold </summary>
    public const float SpeechProbability = 0.60f;

    /// <summary>The probability threshold of suspected speaking (weak voice), used to reset the silence timer</summary>
    public const float MaybeSpeechProbability = 0.35f;

    /// <summary>Confirm the continuous duration required to speak (milliseconds) </summary>
    public const int SpeechRiseMilliseconds = 160;

    /// <summary>After confirming speaking, the duration of continuous silence (milliseconds) required to determine the end of the voice </summary>
    public const int SilenceMilliseconds = 1500;
}
