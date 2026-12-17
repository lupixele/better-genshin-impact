using System;
using System.IO;
using BetterGenshinImpact.Core.Config;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary>
/// Resolve combat strategy names or paths into strategy paths available for the mission.
/// The parameters can save both the policy name (task plan, convenient for cross-machine) and the path (JS, old entry).
/// </summary>
public static class CombatStrategyResolver
{
    /// <summary>
    /// Automatically select fixed names for strategies by team.
    /// </summary>
    public const string AutoSelectName = "Automatic selection based on team";

    /// <summary>
    /// Prefix to qualify subdirectories by team matching.
    /// </summary>
    public const string AutoScopePrefix = "auto:";

    /// <summary>The prefix of the keyboard and mouse recording policy. </summary>
    public const string KeyMousePrefix = "keymouse:";

    /// <summary>Resolve policy names or paths; invalid paths, out-of-bounds references, and unreadable files all return non-existent references. </summary>
    public static CombatStrategyRef Parse(string? value)
    {
        var input = string.IsNullOrWhiteSpace(value) ? AutoSelectName : value;
        var kind = CombatStrategyKind.Txt;
        var path = input;
        try
        {
            var fightRoot = System.IO.Path.GetFullPath(Global.Absolute(@"User\AutoFight"));
            var macroRoot = System.IO.Path.GetFullPath(Global.Absolute(@"User\KeyMouseScript"));
            if (input.Equals(AutoFightParam.ComboStrategyName, StringComparison.Ordinal))
                return new(CombatStrategyKind.Combo, input, input, input, true);

            // The prefix must precede path determination; relative references only allow access to the root directory.
            if (input.Equals(AutoSelectName, StringComparison.Ordinal) || input.StartsWith(AutoScopePrefix, StringComparison.OrdinalIgnoreCase))
            {
                kind = CombatStrategyKind.AutoSelect;
                path = System.IO.Path.GetFullPath(System.IO.Path.Combine(fightRoot,
                    input == AutoSelectName ? "" : input[AutoScopePrefix.Length..]));
                if (!IsWithin(path, fightRoot)) return new(kind, input, input, input, false);
            }
            else if (input.StartsWith(KeyMousePrefix, StringComparison.OrdinalIgnoreCase))
            {
                kind = CombatStrategyKind.KeyMouse;
                var relative = input[KeyMousePrefix.Length..];
                path = System.IO.Path.GetFullPath(System.IO.Path.Combine(macroRoot,
                    relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? relative : relative + ".json"));
                if (!IsWithin(path, macroRoot)) return new(kind, input, input, input, false);
            }
            else if (System.IO.Path.IsPathFullyQualified(input))
            {
                // Check existence directly when already a path; root directory takes precedence over content identification, ensuring parsing is idempotent.
                path = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(input));
                kind = Directory.Exists(path) || !System.IO.Path.HasExtension(path)
                    ? CombatStrategyKind.AutoSelect : GetFileKind(path, fightRoot, macroRoot);
            }
            else
            {
                path = System.IO.Path.GetFullPath(System.IO.Path.Combine(fightRoot, input));
                if (!IsWithin(path, fightRoot)) return new(kind, input, input, input, false);
                var extension = System.IO.Path.GetExtension(path);
                if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
                {
                    // Prioritize detection of .json, fallback to .txt if not found, compatible with old policy names.
                    path += File.Exists(path + ".json") ? ".json" : ".txt";
                }
                kind = GetFileKind(path, fightRoot, macroRoot);
            }

            var canonical = path;
            var display = System.IO.Path.GetFileNameWithoutExtension(path);
            if (kind == CombatStrategyKind.AutoSelect && IsWithin(path, fightRoot))
            {
                var relative = System.IO.Path.GetRelativePath(fightRoot, path);
                canonical = relative == "." ? AutoSelectName : AutoScopePrefix + relative;
                display = relative == "." ? "Match by team" : "Match by team ·" + relative.Replace("\\", " / ");
            }
            else if (kind == CombatStrategyKind.KeyMouse && IsWithin(path, macroRoot))
            {
                var relative = System.IO.Path.GetRelativePath(macroRoot, path);
                var withoutExtension = System.IO.Path.ChangeExtension(relative, null);
                // When the file name itself ends in .json, retaining the actual extension allows for unique restoration.
                canonical = KeyMousePrefix + (withoutExtension.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? relative : withoutExtension);
                display = withoutExtension.Replace("\\", " / ");
            }
            else if (kind is CombatStrategyKind.Txt or CombatStrategyKind.Json && IsWithin(path, fightRoot))
            {
                var relative = System.IO.Path.GetRelativePath(fightRoot, path);
                var withoutExtension = System.IO.Path.ChangeExtension(relative, null);
                var nameExtension = System.IO.Path.GetExtension(withoutExtension);
                var requiresExtension = withoutExtension is AutoSelectName or AutoFightParam.ComboStrategyName
                    || nameExtension.Equals(".txt", StringComparison.OrdinalIgnoreCase) || nameExtension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                    || kind == CombatStrategyKind.Txt && File.Exists(System.IO.Path.ChangeExtension(path, ".json"));
                canonical = requiresExtension ? relative : withoutExtension;
                display = withoutExtension.Replace("\\", " / ");
            }

            var exists = kind == CombatStrategyKind.AutoSelect ? Directory.Exists(path)
                : kind != CombatStrategyKind.None && File.Exists(path);
            // When the file/directory type required by the prefix does not match, the original reference is retained to avoid secondary parsing into other types after the constructor writes back the path.
            if (!exists && (File.Exists(path) || Directory.Exists(path)))
                return new(kind, input, input, input, false);
            return new(kind, path, canonical, display, exists);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            return new(kind, path, input, input, false);
        }
    }

    /// <summary>
    /// Parse the policy name or path, and throw an exception if the policy does not exist.
    /// </summary>
    /// <param name="nameOrPath">Policy name or path. </param>
    /// <returns>Resolved policy reference. </returns>
    /// <exception cref="FileNotFoundException">The policy does not exist. </exception>
    public static CombatStrategyRef Resolve(string? nameOrPath)
    {
        var strategy = Parse(nameOrPath);
        return strategy.Exists ? strategy : throw new FileNotFoundException("Combat strategy is non-existent.", strategy.Path);
    }

    /// <summary>Judge ownership according to path boundaries to avoid out-of-bounds prefix directories with the same name and relative references. </summary>
    private static bool IsWithin(string path, string root)
        => path.Equals(root, StringComparison.OrdinalIgnoreCase)
           || path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Distinguish between text, conditional strategies and recording files; external JSON only streams the top-level attribute names. </summary>
    private static CombatStrategyKind GetFileKind(string path, string fightRoot, string macroRoot)
    {
        if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return CombatStrategyKind.Txt;
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return CombatStrategyKind.None;
        if (IsWithin(path, macroRoot)) return CombatStrategyKind.KeyMouse;
        if (IsWithin(path, fightRoot) || !File.Exists(path)) return CombatStrategyKind.Json;

        using var stream = File.OpenText(path);
        using var reader = new JsonTextReader(stream);
        while (reader.Read())
        {
            if (reader.TokenType == JsonToken.PropertyName && reader.Depth == 1
                && string.Equals(reader.Value as string, "macroEvents", StringComparison.Ordinal))
                return CombatStrategyKind.KeyMouse;
            // Attribute values ​​are skipped, and attributes with the same name in nested objects do not participate in type determination.
            if (reader.TokenType == JsonToken.PropertyName && reader.Depth == 1)
            {
                reader.Read();
                reader.Skip();
            }
        }
        return CombatStrategyKind.Json;
    }
}
