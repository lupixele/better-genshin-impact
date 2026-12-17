using System;
using System.Collections.Generic;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Centralized rules table for route CD: Material names, aliases and category directories → Refresh rules.
/// The data source is Docs/technical/genshin-collectable-respawn.md, and the document is not parsed during runtime; the directory name is maintained according to the actual structure of the official script warehouse.
/// </summary>
internal static class PuloniaRouteRefreshRuleCatalog
{
    /// <summary>
    /// First level refresh rules.
    /// </summary>
    /// <param name="Mode">Rule mode will not be automatically recognized. </param>
    /// <param name="Hours">Rolling hours. </param>
    /// <param name="Days">The number of days between dates. </param>
    /// <param name="IsReference">Documentation indicates reference rules for uncertain data. </param>
    internal readonly record struct Rule(PuloniaRouteRefreshMode Mode, double Hours, int Days, bool IsReference);

    /// <summary>Directory name → Rule; exact matching, no fuzzy or inclusive matching. </summary>
    private static readonly IReadOnlyDictionary<string, Rule> Rules = Create();

    /// <summary>
    /// Exact matching starts from the directory where the file is located, level by level, and stops when the latest level is hit; the material directory is always under the category directory, so the material rules take precedence.
    /// </summary>
    /// <param name="path">File path or file identity; the last segment is regarded as the file name and does not participate in the matching. </param>
    /// The directory name hit by <param name="directoryName">. </param>
    /// Rules for <param name="rule">hits. </param>
    /// Whether <returns> hits. </returns>
    public static bool TryMatch(string path, out string directoryName, out Rule rule)
    {
        var names = path.Replace('\\', '/').Split('/');
        for (var i = names.Length - 2; i >= 0; i--)
        {
            if (!Rules.TryGetValue(names[i], out rule)) continue;
            directoryName = names[i];
            return true;
        }
        directoryName = string.Empty;
        rule = default;
        return false;
    }

    /// <summary>Create explicit content, aliases, and category directories in refresh documents; blending rules do not predict uniform durations. </summary>
    private static Dictionary<string, Rule> Create()
    {
        var rules = new Dictionary<string, Rule>(StringComparer.Ordinal);
        // 1. Specialties and specific plants, ingredients, and organisms: rolling time after collection
        Add(PuloniaRouteRefreshMode.Rolling, 46, 0, false, "Hookberry, fallberry, windmill chrysanthemum, Cecilia flower, Cecilia, small rush grass, wind mushroom, dandelion seeds, dandelion, Dudu lotus, hollow feather moth, glass bag, cloud pepper, stone amber, neon flower, glass lily , Qingxin, Star Snail, Night Stone, Clear Water Jade, Sea Lingzhi, Mingcao, Diploma, Crystallized Bone Marrow, Dendrobium, Crimson Cherry Hydrangea, Tianyun Cao Shi, Coral Pearl, Dark Light Mushroom, Moon Lotus, Tribulation Wave Lotus, Patisalan, Patisalan , Tree King Holy Mushroom, Holy Gold Insect, Red Thought Fruit, Sand Fat Chrysalis, Ten Thousand Phase Stone, Mourning Flower, Soft Light Bell, Iridescent Rose, Cangjing Snail, Sea Dew Flower, Nether Star, Sub-Detection Unit, Lake Lily of the Valley, Source of First Dew, Green Honey Berry, Foam feather gills, fleshy dragon palm, burning chrysanthemum, withered purple flower, shimmering horn fungus, dolomite split leaf, glazed scale stone, frost calendula, portable bearing, moonfall silver, winter grass, pine amber, moondrop teardrop, flock grass, golden fern, frost fairy flower");
        Add(PuloniaRouteRefreshMode.Rolling, 46, 0, true, "Ice mist flower, ice mist flower, flame flower, flame flower stamens, lotus pod");
        Add(PuloniaRouteRefreshMode.Rolling, 12, 0, false, "Sweet flowers, mint, butterfly wings, raspberries, wild boars, birds, ducks, animal meat, poultry meat, catchable fish, fish meat");
        Add(PuloniaRouteRefreshMode.Rolling, 24, 0, false, "Mushrooms, pine cones, apples, sundowners, horsetails, carrots, white radish, wheat, amber, frogs, crabs");
        Add(PuloniaRouteRefreshMode.Rolling, 24, 0, true, "Electric crystal, lizard, lizard tail, luminous marrow");
        // The official repository of fishing routes is located in "Others/Teyvat Fishing Guide"
        Add(PuloniaRouteRefreshMode.Rolling, 72, 0, false, "Fishing, Fishing Spots, Fishing Spots, Teyvat Fishing Guide");
        // 2. Reset at 04:00 every day: Crystal Butterflies and Monsters
        Add(PuloniaRouteRefreshMode.Daily, 0, 0, true, "crystal nucleus, crystal butterfly");
        Add(PuloniaRouteRefreshMode.Daily, 0, 0, false, "Monster, monster, common monster, common monster, elite monster, elite monster, local legend, ground flower, treasure stealing group");
        // Category Catalog: The official warehouse organizes monster routes according to "Enemies and Monsters/<怪物名>" and "Hoe Area/<路线组>". If the monster name is not in the table, the category will be used.
        Add(PuloniaRouteRefreshMode.Daily, 0, 0, false, "Enemies and monsters, hoeing area");
        // 3. Ore: estimated based on server date; the official warehouse directory is called "Magic Crystal Ore"
        Add(PuloniaRouteRefreshMode.CalendarDays, 0, 1, false, "iron block");
        Add(PuloniaRouteRefreshMode.CalendarDays, 0, 2, false, "Tin Iron Block, Star Silver Ore");
        Add(PuloniaRouteRefreshMode.CalendarDays, 0, 3, false, "Crystal block, amethyst block, magic crystal block, magic crystal mine, condensed crystal, rainbow drop crystal");
        // 4. One-time and mixed categories; CD is not checked after mixed category recognition, and is displayed separately from "unrecognized"
        Add(PuloniaRouteRefreshMode.Once, 0, 0, false, "Treasure Chest and Rock Seal Investigation");
        Add(PuloniaRouteRefreshMode.Disabled, 0, 0, false, "Holy Relic, Holy Relic Investigation Point, Timber, Timber Logging Point, Mora Box");
        return rules;

        // The same file of materials is maintained centrally, and the aliases are also matched independently. The entire group of parent directories is not used as a collection record.
        void Add(PuloniaRouteRefreshMode mode, double hours, int days, bool reference, string names)
        {
            foreach (var name in names.Split('、')) rules.Add(name, new Rule(mode, hours, days, reference));
        }
    }
}
