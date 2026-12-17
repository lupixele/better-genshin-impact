using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace BetterGenshinImpact.GameTask.Common.Reward;

/// <summary>
/// Reward stop data directory: items, recipes and boss files.
/// </summary>
public sealed class TargetItemCatalog
{
    private const string ResourceName = "BetterGenshinImpact.Resources.TargetItem.target-item-data.json";

    private static readonly Lazy<TargetItemCatalog> LazyInstance = new(() => new TargetItemCatalog());
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver()
    };

    private readonly IReadOnlyList<RewardCraftRecipe> _recipes;
    private readonly IReadOnlyDictionary<string, BossProfile> _bossProfiles;
    private readonly IReadOnlyList<TargetItemOption> _domainItems;
    private readonly IReadOnlyDictionary<string, DomainRewardProfile> _domainProfiles;
    private readonly IReadOnlyList<ExpItemOption> _leylineExpItems;
    private readonly string _leylineMoraItemName;

    /// <summary>
    /// Globally unique data directory.
    /// </summary>
    public static TargetItemCatalog Instance => LazyInstance.Value;

    /// <summary>
    /// Rift target item drop-down options (all 168 items, UI filtered by Rift).
    /// </summary>
    public IReadOnlyList<TargetItemOption> DomainItems => _domainItems;

    /// <summary>
    /// The number of files dropped from the secret realm.
    /// </summary>
    public int DomainProfileCount => _domainProfiles.Count;

    /// <summary>
    /// There is already a secret realm name for the dropped file.
    /// </summary>
    public IEnumerable<string> DomainProfileNames => _domainProfiles.Keys;

    /// <summary>
    /// Choose the drop target in this area by the name of the rift (the union of 3 challenges).
    /// </summary>
    /// <returns>Returns true if the file exists; returns false if it has an empty name/Sacred Relic Secret Realm/Unincluded Secret Realm. </returns>
    public bool TryGetDomainItems(string? domainName, out IReadOnlyList<TargetItemOption> items)
    {
        if (string.IsNullOrWhiteSpace(domainName) || !_domainProfiles.TryGetValue(domainName, out var profile))
        {
            items = [];
            return false;
        }

        items = profile.Drops;
        return true;
    }

    /// <summary>
    /// Leyline flower third level experience book.
    /// </summary>
    public IReadOnlyList<ExpItemOption> LeylineExpItems => _leylineExpItems;

    /// <summary>
    /// Mora item name.
    /// </summary>
    public string LeylineMoraItemName => _leylineMoraItemName;

    /// <summary>
    /// The total number of boss, Rift and Leyline items after deduplication.
    /// </summary>
    public int ItemCount { get; }

    /// <summary>
    /// The total number of recipes in the data file.
    /// </summary>
    public int RecipeCount => _recipes.Count;

    /// <summary>
    /// Total number of leader files.
    /// </summary>
    public int BossProfileCount => _bossProfiles.Count;

    private TargetItemCatalog()
    {
        var data = LoadData();
        if (data.SchemaVersion != 3)
        {
            throw new InvalidDataException($"Reward stop data version should be 3, but is actually {data.SchemaVersion}");
        }

        // 1. Leyline: The experience book and Mora are not included in the boss/secret data and are read separately.
        var expItems = data.Leyline.ExpItems
            .Select(x => new ExpItemOption(x.Name, x.ExpValue))
            .OrderBy(x => x.ExpValue)
            .ToList();
        if (expItems.Count != 3)
        {
            throw new InvalidDataException($"The number of reward stop data experience books should be 3, but the actual number is {expItems.Count}");
        }

        foreach (var item in expItems)
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.ExpValue <= 0)
            {
                throw new InvalidDataException($"Reward stop data experience book configuration is invalid: {item.Name}");
            }
        }

        if (expItems.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != expItems.Count)
        {
            throw new InvalidDataException("Rewards stop data experience book name is duplicated");
        }

        var moraName = data.Leyline.Mora;
        if (string.IsNullOrWhiteSpace(moraName))
        {
            throw new InvalidDataException("Rewards stop data missing Mora items");
        }

        var allNames = new HashSet<string>(StringComparer.Ordinal);

        // 2. Secret Realm: Item categories are derived according to domain type, and drop names are collected.
        var domainEntries = new List<(string Name, RewardDomainType Type, List<string> Drops)>();
        foreach (var domain in data.Domains)
        {
            if (string.IsNullOrWhiteSpace(domain.Name) || domainEntries.Any(x => x.Name == domain.Name))
            {
                throw new InvalidDataException($"The reward stop data secret realm name is invalid or duplicate: {domain.Name}");
            }

            if (!Enum.TryParse<RewardDomainType>(domain.Type, true, out var domainType))
            {
                throw new InvalidDataException($"The reward stop data secret realm type is invalid:{domain.Name} / {domain.Type}");
            }

            var drops = new List<string>(domain.Drops.Count);
            var dropSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var drop in domain.Drops)
            {
                if (string.IsNullOrWhiteSpace(drop))
                {
                    throw new InvalidDataException($"Rewards stopped and data secret realm dropped empty: {domain.Name}");
                }

                if (!dropSet.Add(drop))
                {
                    throw new InvalidDataException($"Rewards stop data from falling from secret realms repeatedly:{domain.Name} / {drop}");
                }

                if (!allNames.Add(drop))
                {
                    throw new InvalidDataException($"Reward stop data item duplication: {drop}");
                }

                drops.Add(drop);
            }

            var expectedCount = domainType == RewardDomainType.TalentMaterial ? 9 : 12;
            if (drops.Count != expectedCount)
            {
                throw new InvalidDataException($"The number of rewards stopped data secret realm drops should be{expectedCount}：{domain.Name} / {drops.Count}");
            }

            domainEntries.Add((domain.Name, domainType, drops));
        }

        if (domainEntries.Count != 16)
        {
            throw new InvalidDataException($"The number of reward stop data secret files should be 16, but the actual number is {domainEntries.Count}");
        }

        // 3. Leader: The materials and gem names are added to the item collection, and the gem series names are based on the five-star item names.
        var bossProfiles = new Dictionary<string, BossProfile>(StringComparer.Ordinal);
        foreach (var boss in data.Bosses)
        {
            if (string.IsNullOrWhiteSpace(boss.Name))
            {
                throw new InvalidDataException("There is an empty leader name in the reward stop data.");
            }

            if (string.IsNullOrWhiteSpace(boss.BossMaterial))
            {
                throw new InvalidDataException($"Reward stop data leader material is empty: {boss.Name}");
            }

            allNames.Add(boss.BossMaterial);

            var families = new List<BossGemFamily>(boss.GemFamilies.Count);
            var familyNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var family in boss.GemFamilies)
            {
                var items = family.Items
                    .OrderBy(x => x.Rarity)
                    .Select(x =>
                    {
                        if (string.IsNullOrWhiteSpace(x.Name))
                        {
                            throw new InvalidDataException($"Reward stop data boss gem is empty: {boss.Name}");
                        }

                        allNames.Add(x.Name);
                        return new BossGemRarityItem(x.Rarity, x.Name);
                    })
                    .ToList();

                if (items.Count != 4
                    || items.Select(x => x.Rarity).Distinct().OrderBy(x => x).SequenceEqual([2, 3, 4, 5]) == false)
                {
                    throw new InvalidDataException($"首领宝石系列必须包含 2/3/4/5 星：{boss.Name}");
                }

                var familyName = items.Single(x => x.Rarity == 5).ItemName;
                if (!familyNames.Add(familyName))
                {
                    throw new InvalidDataException($"The boss gem series name is repeated:{boss.Name} / {familyName}");
                }

                families.Add(new BossGemFamily(familyName, items));
            }

            if (families.Count == 0)
            {
                throw new InvalidDataException($"The boss is missing gem series: {boss.Name}");
            }

            if (!bossProfiles.TryAdd(boss.Name, new BossProfile(boss.Name, boss.BossMaterial, families)))
            {
                throw new InvalidDataException($"Duplicate leader file: {boss.Name}");
            }
        }

        // 4. Leyline names are added to the item collection.
        foreach (var item in expItems)
        {
            if (!allNames.Add(item.Name))
            {
                throw new InvalidDataException($"Reward stop data item duplication: {item.Name}");
            }
        }

        if (!allNames.Add(moraName))
        {
            throw new InvalidDataException($"Reward stop data item duplication: {moraName}");
        }

        // 5. Recipe: Both ends must be derived from boss/crypt/leyline data.
        var recipes = new List<RewardCraftRecipe>(data.Recipes.Count);
        var recipeInputs = new HashSet<string>(StringComparer.Ordinal);
        var recipeOutputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var recipe in data.Recipes)
        {
            if (string.IsNullOrWhiteSpace(recipe.Input) || string.IsNullOrWhiteSpace(recipe.Output))
            {
                throw new InvalidDataException("There is an empty recipe item name in the reward stop data.");
            }

            if (!allNames.Contains(recipe.Input) || !allNames.Contains(recipe.Output))
            {
                throw new InvalidDataException($"Reward stop data recipe item does not exist: {recipe.Input} → {recipe.Output}");
            }

            if (recipe.InputCount <= 0 || recipe.OutputCount <= 0)
            {
                throw new InvalidDataException($"Invalid number of reward stop data recipes: {recipe.Input} → {recipe.Output}");
            }

            if (!recipeInputs.Add(recipe.Input) || !recipeOutputs.Add(recipe.Output))
            {
                throw new InvalidDataException($"There is a duplicate recipe in the reward stop data: {recipe.Input} → {recipe.Output}");
            }

            recipes.Add(new RewardCraftRecipe(recipe.Input, recipe.Output, recipe.InputCount, recipe.OutputCount));
        }

        // 6. Domain item drop-down: Talent books are in the front, weapon materials are in the back, and they are sorted by name; domain Drops follow this global order.
        var domainItems = domainEntries
            .Where(x => x.Type == RewardDomainType.TalentMaterial)
            .SelectMany(x => x.Drops)
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => new TargetItemOption(x, $"{CategoryLabel(RewardDomainType.TalentMaterial)}｜{x}"))
            .Concat(domainEntries
                .Where(x => x.Type == RewardDomainType.WeaponMaterial)
                .SelectMany(x => x.Drops)
                .OrderBy(x => x, StringComparer.Ordinal)
                .Select(x => new TargetItemOption(x, $"{CategoryLabel(RewardDomainType.WeaponMaterial)}｜{x}")))
            .ToList();

        var domainProfiles = new Dictionary<string, DomainRewardProfile>(StringComparer.Ordinal);
        foreach (var entry in domainEntries)
        {
            var dropSet = entry.Drops.ToHashSet(StringComparer.Ordinal);
            domainProfiles.Add(entry.Name, new DomainRewardProfile(
                entry.Name,
                entry.Type,
                domainItems.Where(x => dropSet.Contains(x.Name)).ToList()));
        }

        _recipes = recipes;
        _bossProfiles = bossProfiles;
        _domainItems = domainItems;
        _domainProfiles = domainProfiles;
        _leylineExpItems = expItems;
        _leylineMoraItemName = moraName;
        ItemCount = allNames.Count;
    }

    /// <summary>
    /// Get the leader file.
    /// </summary>
    public bool TryGetBossProfile(string bossName, out BossProfile profile)
    {
        return _bossProfiles.TryGetValue(bossName, out profile!);
    }

    /// <summary>
    /// Verify secret realm target: The target must belong to the drop table of the current secret realm area.
    /// </summary>
    /// <param name="domainName">The name of the currently selected secret area. </param>
    /// <param name="targets">Target list. </param>
    public void ValidateDomainTargets(string? domainName, IEnumerable<TargetItem> targets)
    {
        if (string.IsNullOrWhiteSpace(domainName) || !_domainProfiles.TryGetValue(domainName, out var profile))
        {
            throw new TargetItemConfigurationException(
                $"There is currently no drop data in the secret realm:{domainName ?? "<未选择>"}. Holy relic secret realms, automatically selected or unselected fixed secret realms do not support the drop quantity mode.");
        }

        var list = targets?.ToList() ?? [];
        if (list.Count == 0)
        {
            throw new TargetItemConfigurationException("Please configure at least one secret realm target item");
        }

        var allowed = profile.Drops.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in list)
        {
            if (string.IsNullOrWhiteSpace(target.ItemName) || !allowed.Contains(target.ItemName))
            {
                throw new TargetItemConfigurationException(
                    $"The target is not in the current secret realm drop table:{domainName} / {target.ItemName}");
            }

            if (target.TargetCount < 1)
            {
                throw new TargetItemConfigurationException($"The number of secret realm targets must be greater than 0: {target.ItemName}");
            }

            if (!names.Add(target.ItemName))
            {
                throw new TargetItemConfigurationException($"Secret realm target item duplication: {target.ItemName}");
            }
        }
    }

    /// <summary>
    /// Verify boss reward stop configuration: the target must be the material or gem drop of the current boss.
    /// </summary>
    public void ValidateBossSettings(BossProfile profile, IEnumerable<TargetItem> targets)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var list = targets?.ToList() ?? [];
        if (list.Count == 0)
        {
            throw new TargetItemConfigurationException("Please configure at least one boss drop target");
        }

        var allowed = new HashSet<string>(StringComparer.Ordinal) { profile.BossMaterial };
        foreach (var family in profile.GemFamilies)
        {
            foreach (var item in family.Items)
            {
                allowed.Add(item.ItemName);
            }
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in list)
        {
            if (string.IsNullOrWhiteSpace(target.ItemName) || !allowed.Contains(target.ItemName))
            {
                throw new TargetItemConfigurationException($"Drops whose target is not the current boss: {target.ItemName}");
            }

            if (target.TargetCount < 1)
            {
                throw new TargetItemConfigurationException($"The number of targets dropped by the boss must be greater than 0: {target.ItemName}");
            }

            if (!names.Add(target.ItemName))
            {
                throw new TargetItemConfigurationException($"Duplicate target item dropped by boss: {target.ItemName}");
            }
        }
    }

    /// <summary>
    /// The allocation of Leyline Flower rewards has been stopped: the Flower of Hidden Gold only accepts Mora, and the Flower of Revelation only accepts experience books.
    /// </summary>
    public void ValidateLeylineSettings(string leyLineType, IEnumerable<TargetItem> targets)
    {
        if (leyLineType == "Hidden gold flower")
        {
            var list = targets?.ToList() ?? [];
            if (list.Count == 0)
            {
                throw new TargetItemConfigurationException("Please configure at least one Leyline Flower target item");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in list)
            {
                if (string.IsNullOrWhiteSpace(target.ItemName) || target.ItemName != _leylineMoraItemName)
                {
                    throw new TargetItemConfigurationException($"The target of the Hidden Gold Flower must be Mora: {target.ItemName}");
                }

                if (target.TargetCount < 1)
                {
                    throw new TargetItemConfigurationException($"The target number of Leyline Flowers must be greater than 0: {target.ItemName}");
                }

                if (!names.Add(target.ItemName))
                {
                    throw new TargetItemConfigurationException($"Leyline Flower Target Item Duplicate: {target.ItemName}");
                }
            }

            return;
        }

        if (leyLineType != "flower of revelation")
        {
            throw new TargetItemConfigurationException($"Unsupported Leyline Flower Type: {leyLineType}");
        }

        var expList = targets?.ToList() ?? [];
        if (expList.Count == 0)
        {
            throw new TargetItemConfigurationException("Please configure at least one Leyline Flower target item");
        }

        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in _leylineExpItems)
        {
            allowed.Add(item.Name);
        }

        var expNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in expList)
        {
            if (string.IsNullOrWhiteSpace(target.ItemName) || !allowed.Contains(target.ItemName))
            {
                throw new TargetItemConfigurationException($"The target is not a Leyline Flower. Experience reward: {target.ItemName}");
            }

            if (target.TargetCount < 1)
            {
                throw new TargetItemConfigurationException($"The target number of Leyline Flowers must be greater than 0: {target.ItemName}");
            }

            if (!expNames.Add(target.ItemName))
            {
                throw new TargetItemConfigurationException($"Leyline Flower Target Item Duplicate: {target.ItemName}");
            }
        }
    }

    /// <summary>
    /// Calculate secret realm goal progress.
    /// </summary>
    public TargetProgress CalculateDomain(
        IReadOnlyList<TargetItem> targets,
        IReadOnlyDictionary<string, int> totals)
    {
        var specs = targets.Select(x => new TargetItemSpec(x.ItemName, x.TargetCount)).ToList();
        return TargetItemProgressCalculator.Calculate(specs, totals, _recipes);
    }

    /// <summary>
    /// Calculate boss reward progress: there is no formula for boss materials, and the conversion of low-grade gems to high-grade gems is driven by the formula.
    /// </summary>
    public TargetProgress CalculateBoss(
        IReadOnlyList<TargetItem> targets,
        IReadOnlyDictionary<string, int> totals)
    {
        var specs = targets.Select(x => new TargetItemSpec(x.ItemName, x.TargetCount)).ToList();
        return TargetItemProgressCalculator.Calculate(specs, totals, _recipes);
    }

    /// <summary>
    /// Calculate Leyline Flower reward progress: based on the incremental quantity of each target item.
    /// </summary>
    public TargetProgress CalculateLeyline(
        IReadOnlyList<TargetItem> targets,
        IReadOnlyDictionary<string, int> gains)
    {
        var progress = new List<TargetItemProgress>(targets.Count);
        foreach (var target in targets)
        {
            var count = gains.TryGetValue(target.ItemName, out var value) ? Math.Max(0, value) : 0;
            var counted = Math.Min(count, target.TargetCount);
            progress.Add(new TargetItemProgress(
                target.ItemName,
                target.TargetCount,
                counted,
                count >= target.TargetCount));
        }

        return new TargetProgress(progress);
    }

    private static string CategoryLabel(RewardDomainType type)
    {
        return type == RewardDomainType.TalentMaterial ? "Talent book" : "weapon materials";
    }

    private static TargetItemData LoadData()
    {
        using var stream = typeof(TargetItemCatalog).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"Reward stop data resource not found: {ResourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return JsonConvert.DeserializeObject<TargetItemData>(reader.ReadToEnd(), JsonSettings)
               ?? throw new InvalidDataException("Reward stop data is empty");
    }
}

/// <summary>
/// Reward stop data root object.
/// </summary>
internal sealed class TargetItemData
{
    /// <summary>
    /// Data version.
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>
    /// Leyline flower items.
    /// </summary>
    public LeylineDto Leyline { get; set; } = new();

    /// <summary>
    /// Synthetic recipe list.
    /// </summary>
    public List<RecipeDto> Recipes { get; set; } = [];

    /// <summary>
    /// Leader profile list.
    /// </summary>
    public List<BossDto> Bosses { get; set; } = [];

    /// <summary>
    /// Secret realm drop file list.
    /// </summary>
    public List<DomainDto> Domains { get; set; } = [];
}

/// <summary>
/// Secret realm drop file data.
/// </summary>
internal sealed class DomainDto
{
    /// <summary>
    /// The name of the secret area.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Secret type.
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// A union of drops from 3 challenges in this area.
    /// </summary>
    public List<string> Drops { get; set; } = [];
}

/// <summary>
/// Leyline Flower item data.
/// </summary>
internal sealed class LeylineDto
{
    /// <summary>
    /// Third level experience book.
    /// </summary>
    public List<ExpItemDto> ExpItems { get; set; } = [];

    /// <summary>
    /// Mora item name.
    /// </summary>
    public string Mora { get; set; } = string.Empty;
}

/// <summary>
/// Experience book data.
/// </summary>
internal sealed class ExpItemDto
{
    /// <summary>
    /// Experience book name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Single experience value.
    /// </summary>
    public int ExpValue { get; set; }
}

/// <summary>
/// Synthetic recipe data.
/// </summary>
internal sealed class RecipeDto
{
    /// <summary>
    /// Enter the item name.
    /// </summary>
    public string Input { get; set; } = string.Empty;

    /// <summary>
    /// Output the item name.
    /// </summary>
    public string Output { get; set; } = string.Empty;

    /// <summary>
    /// Enter the quantity.
    /// </summary>
    public int InputCount { get; set; }

    /// <summary>
    /// Output quantity.
    /// </summary>
    public int OutputCount { get; set; }
}

/// <summary>
/// Leader profile data.
/// </summary>
internal sealed class BossDto
{
    /// <summary>
    /// Leader name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Leader material name.
    /// </summary>
    public string BossMaterial { get; set; } = string.Empty;

    /// <summary>
    /// List of gemstone series.
    /// </summary>
    public List<GemFamilyDto> GemFamilies { get; set; } = [];
}

/// <summary>
/// Boss gem series data.
/// </summary>
internal sealed class GemFamilyDto
{
    /// <summary>
    /// Tier 4 gem items.
    /// </summary>
    public List<GemItemDto> Items { get; set; } = [];
}

/// <summary>
/// Gem series single level items.
/// </summary>
internal sealed class GemItemDto
{
    /// <summary>
    /// Rarity.
    /// </summary>
    public int Rarity { get; set; }

    /// <summary>
    /// Item name.
    /// </summary>
    public string Name { get; set; } = string.Empty;
}
