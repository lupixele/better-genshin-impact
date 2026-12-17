using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoBoss;

/// <summary>
/// Boss data and route type classification supported by automatic boss crusade.
/// </summary>
public static class AutoBossData
{
    private static IReadOnlyList<string>? _supportedBossNames;

    /// <summary>
    /// List of optional bosses grouped by country, UI cascading dropdown showing only targets configured here.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> CountryToBosses =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["Mond"] = ["frozen tree", "Formless Thunder", "Watcher·Falling Heaven"],
            ["Liyue"] = ["Explosive Tree", "pure water elf", "Ancient rock dragon lizard", "formless rock", "Ruin Serpent", "Hidden Mountain Elephant"],
            ["rice wife"] = ["formless fire", "constant mechanism array", "Lei Yinquan now", "Demon Sword Demon", "formless water"],
            ["Sumeru"] = ["Electrical switch tree", "semi-eternal domination matrix", "Green feather mushroom", "Wind-eroded sandworm", "Grass without form", "Sin Baptizer", "Trillion Eternal Tribulation Dragon Beast"],
            ["Fontaine"] = ["Coppelia's funeral", "The Robbery of Copelius", "Experimental field force generating device", "Golem Warlord", "Millennium Pearl Junlin", "water-shaped phantom", "Ironclad Molten Emperor"],
            ["Nata"] = ["Golden Flame Velvet Winged Dragon Tyrant", "The addict of spiritual hermitage", "Secret Source Mecha·Configuration Machine", "Secret Source Mecha·Controller Weapon", "Lava dragon statue", "Profound imitation of knotted plants", "Gluttonous and Hidden Leaf Dragon Mountain King"],
            ["nordekale"] = ["Yun Guangyue Guards the Palace", "Lord of Dark Nightmare", "Super heavy land cruiser·Mobile battle fortress", "Frost Night Patrolling Spirit Lord", "Yunguang Moon Phantom Butterfly", "punch duck"],
            ["winter"] = ["Immortal derivative creation", "Chimeric Winged Lion", "Yuxue's Blade Guard", "wave anchor"]
        };

    /// <summary>
    /// Flat list of all supported boss names.
    /// </summary>
    public static IReadOnlyList<string> SupportedBossNames =>
        _supportedBossNames ??= CountryToBosses.Values.SelectMany(x => x).ToList();

    /// <summary>
    /// A boss that requires re-interaction after the battle before you can defeat it again.
    /// </summary>
    public static readonly HashSet<string> TalkToStartBosses =
    [
        "Coppelia's funeral",
        "The Robbery of Copelius",
        "pure water elf",
        "punch duck"
    ];

    /// <summary>
    /// The boss in the layered map does not support path tracing.
    /// Temporarily use forced teleportation and keyboard and mouse macro pathfinding.
    /// </summary>
    public static readonly HashSet<string> NoPathingSupportBosses =
    [
        "Yun Guangyue Guards the Palace",
        "Super heavy land cruiser·Mobile battle fortress"
    ];

    /// <summary>
    /// A boss that requires re-executing the entire route after the battle.
    /// </summary>
    public static readonly HashSet<string> RerunRouteBosses =
    [
        "Immortal derivative creation"
    ];

    /// <summary>
    /// Determine whether the boss is in the support list.
    /// </summary>
    /// <param name="bossName">Boss name. </param>
    /// <returns>Returns true if this Boss is supported. </returns>
    public static bool IsSupportedBoss(string bossName)
    {
        return SupportedBossNames.Contains(bossName);
    }

    /// <summary>
    /// Determine whether the boss needs to be re-interacted.
    /// </summary>
    /// <param name="bossName">Boss name. </param>
    /// <returns>Returns true when a quick travel route after the battle needs to be executed. </returns>
    public static bool IsTalkToStartBoss(string bossName)
    {
        return TalkToStartBosses.Contains(bossName);
    }

    /// <summary>
    /// Determine whether the boss does not support map tracking.
    /// </summary>
    /// <param name="bossName">Boss name. </param>
    /// <returns>Return true when forced transmission plus keyboard and mouse macro route is required. </returns>
    public static bool IsNoPathingSupportBoss(string bossName)
    {
        return NoPathingSupportBosses.Contains(bossName);
    }

    /// <summary>
    /// Determine whether the complete route needs to be re-executed after the boss battle.
    /// </summary>
    public static bool ShouldRerunRoute(string bossName)
    {
        return RerunRouteBosses.Contains(bossName);
    }
}
