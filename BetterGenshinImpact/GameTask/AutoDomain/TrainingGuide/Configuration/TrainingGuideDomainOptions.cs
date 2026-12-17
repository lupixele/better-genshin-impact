using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.Helpers;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>
/// Options for the secret realm cascade selection box: alternative secret realms, and secret realms for the physical plan migration activity (only corresponding types are listed).
/// "Follow the training plan" is the source of the secret realm. It is selected by the single option on the interface and does not appear in the selection box.
/// The option reuses the leaf node of <see cref="DomainCascadingItems.Items"/> and is compatible with existing selected value converters.
/// </summary>
public static class TrainingGuideDomainOptions
{
    /// <summary>Selection box type: Alternative secrets, list all secrets. </summary>
    public const string FallbackPicker = "fallback";

    /// <summary>Selection box type: Shengcai Migong Secret Realm, only Mastery Secret Realm and Martial Arts Secret Realm are listed. </summary>
    public const string MaterialOverflowPicker = "material_overflow";

    /// <summary>Selection box type: Consecrated Yiyong Secret Realm, only the Consecrated Secret Realm is listed. </summary>
    public const string BlessingOverflowPicker = "blessing_overflow";

    /// <summary>
    /// The display text of "Follow the training plan" is used for the execution record of the physical strength plan.
    /// The old version of the selection box used it as an option value, and when reading the secret realm of the Migration event, it was still processed according to the following training plan.
    /// </summary>
    public const string FollowTrainingPlanOption = "Follow the training plan";

    /// <summary>Cache of options for Shengcai Migong Secret Realm. </summary>
    private static IReadOnlyList<ICascadingItem>? _materialOverflowItems;

    /// <summary>The options cache for Consecrated Shifting Rift. </summary>
    private static IReadOnlyList<ICascadingItem>? _blessingOverflowItems;

    /// <summary>Alternative secrets: all secrets grouped by country. </summary>
    public static IReadOnlyList<ICascadingItem> Items => DomainCascadingItems.Items;

    /// <summary>Shengcai Migong Secret Realm: Mastery Secret Realm and Martial Arts Secret Realm grouped by country. </summary>
    public static IReadOnlyList<ICascadingItem> MaterialOverflowItems =>
        _materialOverflowItems ??= BuildTypedItems("MasteryDomain", "ForgeryDomain");

    /// <summary>Consecrated Yiyong Secret Realm: Consecrated Secret Realm grouped by country. </summary>
    public static IReadOnlyList<ICascadingItem> BlessingOverflowItems =>
        _blessingOverflowItems ??= BuildTypedItems("BlessDomain");

    public static IReadOnlyList<string> RewardSelectionIndices { get; } = ["", "1", "2", "3"];

    /// <summary>Return options according to the selection box type; unknown types are processed as alternative secrets. </summary>
    /// <param name="picker">Select box type. </param>
    /// <returns>Cascading options. </returns>
    public static IReadOnlyList<ICascadingItem> ForPicker(string? picker) => picker switch
    {
        MaterialOverflowPicker => MaterialOverflowItems,
        BlessingOverflowPicker => BlessingOverflowItems,
        _ => Items
    };

    /// <summary>Whether the selection box type contains "Secret Realm Source" (Follow the training plan/specify the secret realm): follow the training plan when the secret realm of the migration activity is empty. </summary>
    /// <param name="picker">Select box type. </param>
    /// <returns>The moving secret realm returns true; the alternative secret realm returns false. </returns>
    public static bool HasTrainingPlanSource(string? picker) => picker is MaterialOverflowPicker or BlessingOverflowPicker;

    /// <summary>Find the leaf node corresponding to the parameter value in the option. </summary>
    /// <param name="items">Select box options. </param>
    /// <param name="name">The name of the secret realm saved in the parameter. </param>
    /// <returns>Leaf node; null when there is an empty value or no corresponding option. </returns>
    public static ICascadingItem? Find(IReadOnlyList<ICascadingItem> items, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        foreach (var group in items)
        {
            var found = group.Children?.FirstOrDefault(item => item.Tag as string == name);
            if (found != null)
                return found;
        }

        return null;
    }

    /// <summary>The option to create secret realms containing only specified types of secret realms: only secret realms of the corresponding type will be retained in the country group, and empty groups will not be displayed. </summary>
    /// <param name="types">Reserved secret realm type (type of tp.json). </param>
    /// <returns>Cascading options. </returns>
    private static IReadOnlyList<ICascadingItem> BuildTypedItems(params string[] types)
    {
        var domains = MapLazyAssets.Get().DomainPositionMap;
        var result = new List<ICascadingItem>();
        foreach (var country in DomainCascadingItems.Items)
        {
            if (country.Children == null)
                continue;

            var filtered = country.Children.Where(item => item.Tag is string name
                && domains.TryGetValue(name, out var position) && position.Type is { } type && types.Contains(type)).ToArray();
            if (filtered.Length > 0)
                result.Add(new CascadingItem(country.Label, filtered) { Tag = country.Tag });
        }

        return result;
    }
}
