using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoFishing.Model;

/// <summary>
/// Multi-attribute enumeration class imitating Java implementation
/// Enumeration of Genshin Impact fish classified by morphological categories
/// </summary>
public class BigFishType
{
    public static readonly BigFishType Medaka = new("medaka", BaitType.FruitPasteBait, "Killifish", 0);
    public static readonly BigFishType LargeMedaka = new("large medaka", BaitType.FruitPasteBait, "giant flower killifish", 1);
    public static readonly BigFishType Stickleback = new("stickleback", BaitType.RedrotBait, "stickleback", 2);
    public static readonly BigFishType Koi = new("koi", BaitType.FakeFlyBait, "fake dragon", 3);
    public static readonly BigFishType KoiHead = new("koi head", BaitType.FakeFlyBait, "fake faucet", 3);
    public static readonly BigFishType Butterflyfish = new("butterflyfish", BaitType.FalseWormBait, "butterfly fish", 4);
    public static readonly BigFishType Pufferfish = new("pufferfish", BaitType.FakeFlyBait, "pufferfish", 5);

    public static readonly BigFishType Ray = new("ray", BaitType.FakeFlyBait, "ray", 6);

    // public static readonly BigFishType FormaloRay = new("formalo ray", "fly bait", "formalo ray");
    // public static readonly BigFishType DivdaRay = new("divda ray", "fly bait", "divda ray");
    public static readonly BigFishType Angler = new("angler", BaitType.SugardewBait, "Cape puffer", 7);
    public static readonly BigFishType AxeMarlin = new("axe marlin", BaitType.SugardewBait, "Marlin", 8);
    public static readonly BigFishType HeartfeatherBass = new("heartfeather bass", BaitType.SourBait, "heart feather bass", 9);
    public static readonly BigFishType MaintenanceMek = new("maintenance mek", BaitType.FlashingMaintenanceMekBait, "maintenance agency", 10);
    public static readonly BigFishType Unihornfish = new("unihornfish", BaitType.SpinelgrainBait, "unicorn fish", 10);
    public static readonly BigFishType Sunfish = new("sunfish", BaitType.SpinelgrainBait, "sunfish", 7);
    public static readonly BigFishType Rapidfish = new("rapidfish", BaitType.SpinelgrainBait, "Fighter Rapids Fish", 9);
    public static readonly BigFishType PhonyUnihornfish = new("phony unihornfish", BaitType.EmberglowBait, "Phlogiston unicornfish", 10);
    public static readonly BigFishType MagmaRapidfish = new("magma rapidfish", BaitType.EmberglowBait, "Blazing Rock Fighter Rapid Fish", 9);
    public static readonly BigFishType SecretSourceScoutSweeper = new ("secret source", BaitType.EmberglowBait, "Secret Source Agency・Patrol Envoy", 9);

    public static readonly BigFishType MaulerShark = new ("mauler shark", BaitType.RefreshingLakkaBait, "Fierce Shark", 9);
    public static readonly BigFishType CrystalEye = new("crystal eye", BaitType.RefreshingLakkaBait, "brighteye fish", 9);
    public static readonly BigFishType AxeheadFish = new ("axehead", BaitType.BerryBait, "giant ax fish", 9);

    // The snow round fin is a spherical shallow fish (a distant relative of the puffer fish), RodNet borrows the parameters of the puffer fish (NetIndex=5)
    public static readonly BigFishType Snowfin = new("snowfin", BaitType.GlimmeringBait, "snowfin", 5);
    // Starfish follows the default RodNet parameters of recently added fish (NetIndex=9)
    public static readonly BigFishType Starbloom = new("starbloom", BaitType.GlimmeringBait, "Star flower fish", 9);

    public static IEnumerable<BigFishType> Values
    {
        get
        {
            yield return Medaka;
            yield return LargeMedaka;
            yield return Stickleback;
            yield return Koi;
            yield return KoiHead;
            yield return Butterflyfish;
            yield return Pufferfish;
            yield return Ray;
            // yield return FormaloRay;
            // yield return DivdaRay;
            yield return Angler;
            yield return AxeMarlin;
            yield return HeartfeatherBass;
            yield return MaintenanceMek;
            yield return Unihornfish;
            yield return Sunfish;
            yield return Rapidfish;
            yield return PhonyUnihornfish;
            yield return MagmaRapidfish;
            yield return SecretSourceScoutSweeper;
            yield return MaulerShark;
            yield return CrystalEye;
            yield return AxeheadFish;
            yield return Snowfin;
            yield return Starbloom;
        }
    }

    public string Name { get; private set; }
    public BaitType BaitType { get; private set; }
    public string ChineseName { get; private set; }

    public int NetIndex { get; private set; }

    private BigFishType(string name, BaitType baitType, string chineseName, int netIndex)
    {
        Name = name;
        BaitType = baitType;
        ChineseName = chineseName;
        NetIndex = netIndex;
    }

    public static BigFishType FromName(string name)
    {
        foreach (var fishType in Values)
        {
            if (fishType.Name == name)
            {
                return fishType;
            }
        }

        throw new KeyNotFoundException($"BigFishType {name} not found");
    }

    public static int GetIndex(BigFishType e)
    {
        return e.NetIndex;
    }
}
