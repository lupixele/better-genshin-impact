using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoBoss;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Automatic boss defeating Boss cascading drop-down data source.
/// </summary>
public static class AutoBossCascadingItems
{
    private static IReadOnlyList<ICascadingItem>? _items;

    /// <summary>
    /// Collection of Boss cascading options grouped by country.
    /// </summary>
    public static IReadOnlyList<ICascadingItem> Items =>
        _items ??= BuildItems();

    /// <summary>
    /// Convert AutoBoss support data to Violeta cascading dropdown options and save Boss name to child Tag.
    /// </summary>
    /// <returns>A collection of options that can be bound by the cascading drop-down. </returns>
    private static IReadOnlyList<ICascadingItem> BuildItems()
    {
        return AutoBossData.CountryToBosses
            .Select(country => (ICascadingItem)new CascadingItem(
                country.Key,
                country.Value.Select(boss => (ICascadingItem)new CascadingItem(boss)
                {
                    Tag = boss
                })))
            .ToList();
    }
}
