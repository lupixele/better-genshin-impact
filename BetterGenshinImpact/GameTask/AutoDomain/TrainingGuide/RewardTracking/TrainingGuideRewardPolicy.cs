namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>Grow a universal bonus in inventory verification that allows ignoring quantity recognition failures. </summary>
internal static class TrainingGuideRewardPolicy
{
    public static bool IsCommonReward(string? name) => name is "Mora" or "favorable experience" or "adventure experience";
}
