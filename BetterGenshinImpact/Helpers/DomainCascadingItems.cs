using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Helpers;

/// <summary>
/// Options for the secret realm cascade selection box: the first level is the country, and the second level is the secret realm of the country (displays "Secret Realm Name | Reward", Tag is the secret realm name).
/// Only real secret realms are listed; "Follow the training plan" belongs to the source of secret realms and is selected separately from the single option on the interface and is not placed here.
/// </summary>
public static class DomainCascadingItems
{
    private static IReadOnlyList<ICascadingItem>? _items;

    public static IReadOnlyList<ICascadingItem> Items =>
        _items ??= BuildItems();

    private static readonly Dictionary<string, (int Order, string Text)> TalentRewardDisplays = new()
    {
        ["The philosophy of 'freedom'"] = (1, "「自由」(1/4)"),
        ["The philosophy of 'resistance'"] = (2, "「抗争」(2/5)"),
        ["The philosophy of 'poetry'"] = (3, "「诗文」(3/6)"),
        ["The philosophy of 'prosperity'"] = (1, "「繁荣」(1/4)"),
        ["The philosophy of 'hard work'"] = (2, "「勤劳」(2/5)"),
        ["The philosophy of 'gold'"] = (3, "「黄金」(3/6)"),
        ["The philosophy of 'floating world'"] = (1, "「浮世」(1/4)"),
        ["The philosophy of 'elegance'"] = (2, "「风雅」(2/5)"),
        ["The philosophy of 'Tianguang'"] = (3, "「天光」(3/6)"),
        ["The philosophy of 'Criticism'"] = (1, "「诤言」(1/4)"),
        ["The philosophy of 'ingenuity'"] = (2, "「巧思」(2/5)"),
        ["The philosophy of 'practice diligently'"] = (3, "「笃行」(3/6)"),
        ["The philosophy of 'fairness'"] = (1, "「公平」(1/4)"),
        ["The philosophy of 'justice'"] = (2, "「正义」(2/5)"),
        ["The philosophy of 'order'"] = (3, "「秩序」(3/6)"),
        ["The philosophy of 'competition'"] = (1, "「角逐」(1/4)"),
        ["The philosophy of 'burning'"] = (2, "「焚燔」(2/5)"),
        ["The Philosophy of 'Strife'"] = (3, "「纷争」(3/6)"),
        ["The philosophy of 'Moonlight'"] = (1, "「月光」(1/4)"),
        ["The philosophy of 'Paradise'"] = (2, "「乐园」(2/5)"),
        ["The philosophy of 'wandering'"] = (3, "「浪迹」(3/6)"),
        ["The philosophy of 'loving kindness'"] = (1, "「慈爱」(1/4)"),
        ["The philosophy of “perseverance”"] = (2, "「坚忍」(2/5)"),
        ["The philosophy of 'Glory'"] = (3, "「荣光」(3/6)")
    };

    private static IReadOnlyList<ICascadingItem> BuildItems()
    {
        var items = MapLazyAssets.Get().CountryToDomains.Keys
            .Reverse()
            .Select(country => (ICascadingItem)new CascadingItem(
                country,
                MapLazyAssets.Get().CountryToDomains[country]
                    .AsEnumerable()
                    .Reverse()
                    .Select(d => (ICascadingItem)new CascadingItem(
                        d.Name! + " | " + FormatRewards(d.Rewards))
                    {
                        Tag = d.Name
                    })
            ))
            .ToList();
        return items;
    }

    private static string FormatRewards(IEnumerable<string> rewards)
    {
        return string.Join(" ", rewards
            .Select((reward, index) => TalentRewardDisplays.TryGetValue(reward, out var display)
                ? (display.Order, Index: index, display.Text)
                : (Order: int.MaxValue, Index: index, Text: reward))
            .OrderBy(reward => reward.Order)
            .ThenBy(reward => reward.Index)
            .Select(reward => reward.Text));
    }
}
