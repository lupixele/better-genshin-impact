using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoPick;

/// <summary>
/// OCR single word fuzzy matching rules in whitelist mode
/// </summary>
/// <param name="Pattern">match pattern, in which 〇 matches exactly one arbitrary word</param>
/// <param name="Text">Accurate name, after picking up the log, press it to output </param>
public sealed record AutoPickFuzzyRule(string Pattern, string Text);

/// <summary>
/// OCR single word fuzzy matcher in whitelist mode.
/// Press the 〇 position to rewrite the OCR text into the search key, and do a hash search again to determine whether it is hit.
/// The cost is only related to the number of different 0 position combinations under the length and has nothing to do with the number of rules. There is no heap allocation during the matching process.
/// Read-only after build, can be used directly on the screenshot thread.
/// </summary>
/// <remarks>
/// Scenarios not yet dealt with:
/// 1. The number of words changes due to misrecognition (one word is split into two, missing words), 〇 only matches exactly one word;
/// 2. When 〇 is at the beginning and end, if OCR recognizes the character as a non-Chinese character, ProcessOcrText will cut it off and will not hit the character after the length changes;
/// 3. Extended area B and other agents compare Chinese characters based on UTF-16 characters. The existing ProcessOcrText only processes Chinese characters in the basic area.
/// </remarks>
public sealed class AutoPickFuzzyMatcher
{
    /// <summary>
    /// Single word wildcard, the game text will not appear
    /// </summary>
    public const char Wildcard = '〇';

    /// <summary>
    /// The maximum length of the rule to ensure that the stackalloc buffer is small enough when matching
    /// </summary>
    public const int MaxLength = 64;

    /// <summary>
    /// Matcher without any rules
    /// </summary>
    public static AutoPickFuzzyMatcher Empty { get; } = new([]);

    /// <summary>
    /// Rule table keyed by matching pattern, searched with span, no string assigned
    /// </summary>
    private readonly FrozenDictionary<string, AutoPickFuzzyRule>.AlternateLookup<ReadOnlySpan<char>> _lookup;

    /// <summary>
    /// The subscript is the length of the text, and the value is the different combinations of 〇 positions under this length, in ascending order of 〇 quantity.
    /// </summary>
    private readonly int[][][] _wildcardPositionsByLength;

    /// <summary>
    /// To build a matcher, the rules must first pass <see cref="Validate"/> verification
    /// </summary>
    /// <param name="rules">Verified rules, if the matching modes are the same, only the first </param> is retained
    public AutoPickFuzzyMatcher(IEnumerable<AutoPickFuzzyRule> rules)
    {
        // 1. Remove duplicates according to the matching pattern and retain the order in the files.
        var uniqueRules = new List<AutoPickFuzzyRule>();
        var patterns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (patterns.Add(rule.Pattern))
            {
                uniqueRules.Add(rule);
            }
        }

        // 2. Collect different 〇 position combinations under each length
        var maxLength = uniqueRules.Count == 0 ? 0 : uniqueRules.Max(rule => rule.Pattern.Length);
        var groupsByLength = new List<int[]>?[maxLength + 1];
        foreach (var rule in uniqueRules)
        {
            var positions = GetWildcardPositions(rule.Pattern);
            var groups = groupsByLength[rule.Pattern.Length] ??= [];
            if (!groups.Any(group => group.AsSpan().SequenceEqual(positions)))
            {
                groups.Add(positions);
            }
        }

        // 3. 〇 The combination with the smallest number is checked first, giving priority to more specific rules; OrderBy is a stable sort, and the order of files is maintained when the numbers are the same.
        _wildcardPositionsByLength = groupsByLength
            .Select(groups => groups is null ? Array.Empty<int[]>() : groups.OrderBy(group => group.Length).ToArray())
            .ToArray();

        _lookup = uniqueRules
            .ToFrozenDictionary(rule => rule.Pattern, StringComparer.Ordinal)
            .GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>
    /// Check a rule
    /// </summary>
    /// <param name="pattern">matches pattern</param>
    /// <param name="text">Exact name</param>
    /// <returns>The reason why it is illegal; if it is legal, return null</returns>
    public static string? Validate(string? pattern, string? text)
    {
        if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(text))
        {
            return "Match pattern and exact name cannot be empty";
        }

        if (pattern.Length != text.Length)
        {
            return "Match pattern and exact name have different word count";
        }

        if (pattern.Length > MaxLength)
        {
            return $"Word count exceeds {MaxLength}";
        }

        // Verbatim check: 〇 The position is arbitrary, the remaining positions must be consistent with the exact name
        var wildcardCount = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (text[i] == Wildcard)
            {
                return $"Exact name cannot contain {Wildcard}";
            }

            if (pattern[i] == Wildcard)
            {
                wildcardCount++;
            }
            else if (pattern[i] != text[i])
            {
                return $"No.{i + 1}Characters are inconsistent with the exact name";
            }
        }

        if (wildcardCount == 0)
        {
            return $"No {Wildcard} in match pattern";
        }

        // All 〇 will match any text with the same number of words.
        if (wildcardCount == pattern.Length)
        {
            return "The matching pattern must retain at least one certain word";
        }

        return null;
    }

    /// <summary>
    /// Try matching OCR text with fuzzy rules
    /// </summary>
    /// <param name="text">OCR text </param> processed by ProcessOcrText
    /// <param name="rule">Rules for Hits</param>
    /// Whether <returns> hits </returns>
    public bool TryMatch(string text, [NotNullWhen(true)] out AutoPickFuzzyRule? rule)
    {
        rule = null;

        // Most text is returned here: the length is out of range, or there is no rule for that length
        if ((uint)text.Length >= (uint)_wildcardPositionsByLength.Length)
        {
            return false;
        }

        var positionGroups = _wildcardPositionsByLength[text.Length];
        if (positionGroups.Length == 0)
        {
            return false;
        }

        // The length does not exceed MaxLength and can be allocated on the stack.
        Span<char> key = stackalloc char[text.Length];
        foreach (var positions in positionGroups)
        {
            // Replace the corresponding position of the OCR text with 0. If the string obtained happens to be the matching pattern of a certain rule, it will be a hit.
            text.AsSpan().CopyTo(key);
            foreach (var position in positions)
            {
                key[position] = Wildcard;
            }

            if (_lookup.TryGetValue(key, out var matchedRule))
            {
                rule = matchedRule;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Get all 0 positions in the matching pattern
    /// </summary>
    private static int[] GetWildcardPositions(string pattern)
    {
        var positions = new List<int>();
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == Wildcard)
            {
                positions.Add(i);
            }
        }

        return positions.ToArray();
    }
}
