using BetterGenshinImpact.Core.Config;
using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.GameTask.CharacterDevelopment;

/// <summary>
/// Weapon name edit distance matching results.
/// </summary>
/// <param name="Name">The standard weapon name in the item prototype table. </param>
/// <param name="Distance">OCR Levenshtein edit distance of the text from the standard name. </param>
/// <param name="IsReliable"> Whether the match meets the reliability requirements of automatic error correction. </param>
internal sealed record WeaponNameMatch(string Name, int Distance, bool IsReliable);

/// <summary>
/// Corrected weapon name OCR using item icon ONNX companion form.
/// </summary>
/// <remarks>
/// <c>item.csv</c> contains both food, materials, and weapons; only <c>item_class_id</c> ends with <c>weapon:</c>
/// The record at the beginning belongs to weapons. The same weapon usually contains two records: normal/awaken, which are deduplicated by name when loading.
/// </remarks>
internal static class WeaponNameMatcher
{
    private const int MaximumEditDistance = 1;
    private const string WeaponPrototypePath = @"Assets\Model\ItemV2\item.csv";
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> WeaponNamesByType =
        new(LoadWeaponNames);

    /// <summary>
    /// Match OCR text to standard weapon names. The name table is lazy loaded and reused within the process.
    /// </summary>
    public static WeaponNameMatch Match(string ocrText, string weaponType)
    {
        return MatchClosest(ocrText, weaponType, WeaponNamesByType.Value);
    }

    /// <summary>
    /// Select the name with the smallest edit distance in the given name list and determine whether the candidate is trustworthy enough.
    /// </summary>
    internal static WeaponNameMatch MatchClosest(
        string ocrText,
        string weaponType,
        IReadOnlyDictionary<string, IReadOnlyList<string>> weaponNamesByType)
    {
        var normalizedText = NormalizeWeaponName(ocrText.Trim());
        if (string.IsNullOrWhiteSpace(normalizedText))
        {
            throw new InvalidOperationException("Weapon name OCR result is empty.");
        }

        if (string.IsNullOrWhiteSpace(weaponType)
            || !weaponNamesByType.TryGetValue(weaponType, out var weaponNames))
        {
            throw new InvalidDataException($"There is no weapon of type {weaponType} in the weapon name table.");
        }

        if (weaponNames.Count == 0)
        {
            throw new InvalidDataException($"The list of weapons of type {weaponType} in the weapon name table is empty.");
        }

        var candidates = weaponNames
            .Select(name =>
            {
                var normalizedName = NormalizeWeaponName(name);
                var distance = LevenshteinDistance(normalizedText, normalizedName);
                return new
                {
                    Match = new WeaponNameMatch(name, distance, false),
                    IsSameLength = normalizedName.Length == normalizedText.Length
                };
            })
            .OrderBy(candidate => candidate.Match.Distance)
            .ThenBy(candidate => candidate.Match.Name, StringComparer.Ordinal)
            .ToArray();

        var bestSameLength = candidates.FirstOrDefault(candidate => candidate.IsSameLength);
        if (bestSameLength == null)
        {
            return candidates[0].Match;
        }

        return bestSameLength.Match with
        {
            IsReliable = bestSameLength.Match.Distance <= MaximumEditDistance
        };
    }

    /// <summary>
    /// Extract and deduplicate standard weapon names from the item archetype table.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> ExtractWeaponNames(
        IReadOnlyList<string> headers,
        IEnumerable<string[]> rows)
    {
        var itemClassIdIndex = FindRequiredColumn(headers, "item_class_id");
        var itemNameIndex = FindRequiredColumn(headers, "item_name");
        var weaponTypeIndex = FindRequiredColumn(headers, "weapon_type");
        var requiredColumnCount = Math.Max(itemClassIdIndex, Math.Max(itemNameIndex, weaponTypeIndex)) + 1;
        var namesByType = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var columns in rows)
        {
            if (columns.Length < requiredColumnCount)
            {
                throw new InvalidDataException("There are records with insufficient number of columns in the item prototype table.");
            }

            var itemClassId = columns[itemClassIdIndex].Trim();
            if (!itemClassId.StartsWith("weapon:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var weaponType = columns[weaponTypeIndex].Trim();
            if (string.IsNullOrWhiteSpace(weaponType))
            {
                throw new InvalidDataException("The weapon record in the item prototype table is missing weapon_type.");
            }

            var name = columns[itemNameIndex].Trim();
            if (!string.IsNullOrWhiteSpace(name))
            {
                if (!namesByType.TryGetValue(weaponType, out var names))
                {
                    names = new HashSet<string>(StringComparer.Ordinal);
                    namesByType.Add(weaponType, names);
                }

                names.Add(name);
            }
        }

        if (namesByType.Count == 0)
        {
            throw new InvalidDataException("There is no weapon record in the item prototype table whose item_class_id starts with weapon:.");
        }

        return namesByType.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Unify common Traditional Chinese and Japanese variants in OCR into Simplified Chinese characters used in weapon tables.
    /// </summary>
    internal static string NormalizeWeaponName(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            //The prerequisite for comparison is that the weapon type is the same and the weapon name has the same length.
            builder.Append(character switch
            {
                // preventive mapping
                '鉄' or '鐵' => '铁',
                '黒' => '黑',
                '劍' or '剣' => '剑',
                '蝕' => '蚀',
                '鍾' or '鐘' => '钟',
                '銀' => '银',
                '獵' or '猟' => '猎',
                // will actually appear
                '彈' or '弾' => '弹', // Slingshot -> Slingshot
                '釘' => '釭',         // Silver nails -> Silver nails
                _ => character
            });
        }

        return builder.ToString();
    }

    /// <summary>
    /// Calculate the Levenshtein edit distance of two strings.
    /// </summary>
    /// <remarks> Only two rows of dynamic programming state are retained, and the additional space complexity is O(min(m,n)). </remarks>
    internal static int LevenshteinDistance(string source, string target)
    {
        if (source.Length == 0)
        {
            return target.Length;
        }

        if (target.Length == 0)
        {
            return source.Length;
        }

        if (source.Length > target.Length)
        {
            (source, target) = (target, source);
        }

        var previous = new int[source.Length + 1];
        var current = new int[source.Length + 1];
        for (var i = 0; i <= source.Length; i++)
        {
            previous[i] = i;
        }

        for (var targetIndex = 1; targetIndex <= target.Length; targetIndex++)
        {
            current[0] = targetIndex;
            for (var sourceIndex = 1; sourceIndex <= source.Length; sourceIndex++)
            {
                var substitutionCost = source[sourceIndex - 1] == target[targetIndex - 1] ? 0 : 1;
                current[sourceIndex] = Math.Min(
                    Math.Min(current[sourceIndex - 1] + 1, previous[sourceIndex] + 1),
                    previous[sourceIndex - 1] + substitutionCost);
            }

            (previous, current) = (current, previous);
        }

        return previous[source.Length];
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> LoadWeaponNames()
    {
        var path = Global.Absolute(WeaponPrototypePath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Item ONNX companion table not found.", path);
        }

        using var parser = new TextFieldParser(path, Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields()
                      ?? throw new InvalidDataException("The item prototype table is missing a header.");
        var rows = new List<string[]>();
        while (!parser.EndOfData)
        {
            rows.Add(parser.ReadFields()
                     ?? throw new InvalidDataException("There is an unreadable record in the item prototype table."));
        }

        return ExtractWeaponNames(headers, rows);
    }

    private static int FindRequiredColumn(IReadOnlyList<string> headers, string columnName)
    {
        for (var i = 0; i < headers.Count; i++)
        {
            if (string.Equals(headers[i].Trim(), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new InvalidDataException($"Item prototype table is missing required column {columnName}.");
    }
}
