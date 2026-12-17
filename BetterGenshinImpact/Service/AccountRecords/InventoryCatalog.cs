using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BetterGenshinImpact.Core.Config;
using Microsoft.VisualBasic.FileIO;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Load public catalogs according to standard names; missing categories does not prevent quantity reporting. </summary>
public sealed class InventoryCatalog
{
    /// <summary>Chinese CSV displays a common sorting area for text and does not change with the operating system area. </summary>
    /// <remarks>TODO: Access the project i18n followed by the display language; when switching languages, the caller refreshes the Culture and sorting of the collection view. </remarks>
    public CultureInfo TextSortCulture => CultureInfo.GetCultureInfo("zh-CN");

    /// <summary>A text comparator for reuse in non-collection view lists such as classification; not used for equality judgment of storage keys. </summary>
    public StringComparer TextComparer => StringComparer.Create(TextSortCulture, false);

    /// <summary>Resolve the item display name; currently returns the Chinese standard name and does not change the inventory association key. </summary>
    /// <remarks>TODO: For project i18n to access item translation, fallback to standardName when translation is missing; then the parsing results will be used for display, search and name sorting. </remarks>
    public string ResolveItemName(string standardName) => standardName;

    /// <summary>Generate sorted text of item names, ignore the common double quotes and left brackets at the beginning, and retain the text in the brackets and other punctuation. </summary>
    public string GetItemNameSortKey(string standardName)
    {
        var name = ResolveItemName(standardName);
        // Only prefix symbols are skipped, punctuation in the middle of the name is not removed, and qualified text within parentheses is not skipped.
        var start = 0;
        while (start < name.Length && name[start] is '「' or '『' or '"' or '＂' or '“' or '”'
               or '(' or '（' or '[' or '［' or '【' or '〔' or '{' or '｛' or '〈' or '《')
            start++;
        return name[start..];
    }

    /// <summary>The same instance only reads CSV once, and the model is refreshed when the program is restarted. </summary>
    private readonly Lazy<Dictionary<string, string>> _items;

    /// <summary>Use the item catalog from an existing resource pack. </summary>
    public InventoryCatalog() : this(Global.Absolute(@"Assets\Model\ItemV2\item.csv")) { }

    /// <summary>Allow independent directory files to be provided during authentication. </summary>
    public InventoryCatalog(string path) => _items = new(() => Read(path));

    /// <summary>All standard names and categories; an empty string indicates that the model does not provide a category. </summary>
    public IReadOnlyDictionary<string, string> Items => _items.Value;

    /// <summary>Parse CSV and do not load vector data that does not participate in inventory display. </summary>
    private static Dictionary<string, string> Read(string path)
    {
        using var parser = new TextFieldParser(path, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields() ?? throw new InvalidDataException("The built-in item dictionary lacks a header and cannot recognize the name and category columns.");
        var nameIndex = Array.IndexOf(headers, "item_name");
        var categoryIndex = Array.IndexOf(headers, "material_type");
        if (nameIndex < 0 || categoryIndex < 0) throw new InvalidDataException("The built-in item dictionary is missing a name or type column and cannot verify items.");
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields();
            if (fields == null || fields.Length <= Math.Max(nameIndex, categoryIndex)) continue;
            var name = fields[nameIndex].Trim();
            if (name.Length == 0) continue;
            var category = fields[categoryIndex].Trim();
            if (!items.TryGetValue(name, out var current) || current.Length == 0) items[name] = category;
        }
        if (items.Count == 0) throw new InvalidDataException("There are no available entries in the built-in item dictionary, and the inventory name cannot be verified yet.");
        return items;
    }
}
