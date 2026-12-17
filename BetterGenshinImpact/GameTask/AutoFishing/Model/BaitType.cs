using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.AutoFishing.Model;

public enum BaitType
{
    [Description("Fruit stuffed bait")]
    FruitPasteBait,
    [Description("red rice bait")]
    RedrotBait,
    [Description("worm bait")]
    FalseWormBait,
    [Description("fly bait")]
    FakeFlyBait,
    [Description("manna bait")]
    SugardewBait,
    [Description("Sour orange bait")]
    SourBait,
    [Description("Maintenance mechanism strobe bait")]
    FlashingMaintenanceMekBait,
    [Description("Clear crystal fruit bait")]
    SpinelgrainBait,
    [Description("warm fire bait")]
    EmberglowBait,
    [Description("Mosquito bait")]
    BerryBait,
    [Description("innocent bait")]
    RefreshingLakkaBait,
    [Description("flashbait")]
    GlimmeringBait
}