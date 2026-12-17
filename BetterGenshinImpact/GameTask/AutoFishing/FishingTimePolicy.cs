using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    public enum FishingTimePolicy
    {
        [Description("all day")]
        All,
        [Description("daytime")]
        Daytime,
        [Description("night")]
        Nighttime,
        [Description("Out of tune")]
        DontChange
    }
}
