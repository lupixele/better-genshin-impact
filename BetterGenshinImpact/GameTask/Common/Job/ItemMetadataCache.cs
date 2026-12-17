using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.Text;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// item.csv metadata cache: Check the backpack page and sort within the page by item name.
/// When loading fails, an empty cache is returned and existing tasks are not affected.
/// </summary>
public static class ItemMetadataCache
{
    private record struct ItemEntry(GridScreenName Page, int? SortOrder);
    private static readonly ILogger _logger = App.GetLogger<LoggerMarker>();
    private static readonly Dictionary<string, ItemEntry> _entries = LoadEntriesOrEmpty();

    /// <summary>
    /// Placeholder type used only for log classification
    /// </summary>
    private sealed class LoggerMarker { }

    /// <summary>
    /// Check the backpack page where the item belongs.
    /// </summary>
    /// <param name="itemName">Item name. </param>
    /// <param name="page">Hit backpack page. </param>
    /// Returns true if <returns> hits; otherwise false. </returns>
    public static bool TryGetPage(string itemName, out GridScreenName page)
    {
        if (_entries.TryGetValue(itemName, out var entry))
        {
            page = entry.Page;
            return true;
        }
        page = default;
        return false;
    }

    /// <summary>
    /// Check the sorting within the item page; empty/invalid returns false.
    /// </summary>
    /// <param name="itemName">Item name. </param>
    /// In-page sorting of <param name="sortOrder"> hits. </param>
    /// Returns true if <returns> hits and is valid; otherwise false. </returns>
    public static bool TryGetSortOrder(string itemName, out int sortOrder)
    {
        if (_entries.TryGetValue(itemName, out var entry) && entry.SortOrder.HasValue)
        {
            sortOrder = entry.SortOrder.Value;
            return true;
        }
        sortOrder = 0;
        return false;
    }

    /// <summary>
    /// Fault-tolerant loading: log and return an empty dictionary when exceptions occur to avoid affecting process startup.
    /// </summary>
    /// <returns>Item metadata dictionary. </returns>
    private static Dictionary<string, ItemEntry> LoadEntriesOrEmpty()
    {
        try
        {
            return LoadEntries();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to load item metadata, unable to parse and sort backpack pages by item name");
            return new Dictionary<string, ItemEntry>();
        }
    }

    /// <summary>
    /// Read Assets/Model/ItemV2/item.csv, cache page and sort_order by item_name.
    /// </summary>
    /// <returns>Item metadata dictionary. </returns>
    private static Dictionary<string, ItemEntry> LoadEntries()
    {
        var dict = new Dictionary<string, ItemEntry>();
        using var parser = new TextFieldParser(Global.Absolute(@"Assets\Model\ItemV2\item.csv"), Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        var headers = parser.ReadFields()!;
        int nameIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "item_name", StringComparison.OrdinalIgnoreCase));
        int pageIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "page", StringComparison.OrdinalIgnoreCase));
        int sortOrderIndex = Array.FindIndex(headers, h => string.Equals(h?.Trim(), "sort_order", StringComparison.OrdinalIgnoreCase));

        while (!parser.EndOfData)
        {
            var columns = parser.ReadFields()!;
            string name = columns[nameIndex].Trim();
            string pageStr = columns[pageIndex].Trim();
            string sortStr = columns[sortOrderIndex].Trim();

            if (!pageStr.TryGetEnumValueFromDescription(out GridScreenName? pageNullable) || pageNullable == null)
            {
                continue;
            }

            GridScreenName page = pageNullable.Value;
            int? sortOrder = null;
            if (!string.IsNullOrEmpty(sortStr) && int.TryParse(sortStr, out int parsed))
            {
                sortOrder = parsed;
            }

            dict[name] = new ItemEntry(page, sortOrder);
        }
        return dict;
    }
}
