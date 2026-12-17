using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Service.I18n;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Read <see cref="UiLanguageAttribute"/> (interface language) and <see cref="GameLanguageAttribute"/> (game language) on the plug-in assembly, and read the language file after verification.
/// Called when the plug-in is loaded for the first time, an exception is thrown when the verification fails, and the plug-in enters "loading failure". The verification rules of the two languages ​​are the same. The game language additionally requires that the code be a cultural name that can be recognized by .NET.
/// </summary>
internal static partial class PluginLanguageReader
{
    /// <summary>
    /// Language code: 2 to 3 lowercase letters, followed by several sub-tags separated by hyphens, such as it, pt-BR, zh-Hant.
    /// </summary>
    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageCodeRegex();

    /// <summary>
    /// Read all interface languages ​​declared by the plug-in.
    /// </summary>
    /// <param name="assembly">Plug-in entry assembly. </param>
    /// <param name="pluginDirectory">The absolute path to the plugin directory. </param>
    /// <returns>The interface language provided by the plug-in. If not declared, it will be empty. </returns>
    /// <exception cref="InvalidOperationException">The statement is illegal, or the language file does not exist and cannot be parsed. </exception>
    public static IReadOnlyList<UiLanguagePack> ReadUiLanguages(Assembly assembly, string pluginDirectory)
    {
        var packs = new List<UiLanguagePack>();
        foreach (var info in assembly.GetCustomAttributes<UiLanguageAttribute>())
        {
            const string kind = "interface language";
            Validate(kind, info.Code, info.DisplayName, packs.Select(p => p.Code));
            var filePath = ResolveFile(kind, info.Code, info.File, "I18n", pluginDirectory);
            var translations = ReadFile(kind, info.Code, filePath, I18nService.ReadTranslationFile);
            packs.Add(new UiLanguagePack(info.Code, info.DisplayName, translations));
        }

        return packs;
    }

    /// <summary>
    /// Read all game languages ​​declared by the plugin.
    /// </summary>
    /// <param name="assembly">Plug-in entry assembly. </param>
    /// <param name="pluginDirectory">The absolute path to the plugin directory. </param>
    /// <returns>The game language provided by the plug-in. If not declared, it will be empty. </returns>
    /// <exception cref="InvalidOperationException">The statement is illegal, or the text file does not exist and cannot be parsed. </exception>
    public static IReadOnlyList<GameTextPack> ReadGameLanguages(Assembly assembly, string pluginDirectory)
    {
        var packs = new List<GameTextPack>();
        foreach (var info in assembly.GetCustomAttributes<GameLanguageAttribute>())
        {
            const string kind = "game language";
            Validate(kind, info.Code, info.DisplayName, packs.Select(p => p.Code));

            // The task will create CultureInfo according to the game language, parse numbers, etc., the code must be recognized by .NET
            try
            {
                _ = CultureInfo.GetCultureInfo(info.Code);
            }
            catch (CultureNotFoundException)
            {
                throw new InvalidOperationException($"The game language code is not a recognized cultural name: {info.Code}.");
            }

            var filePath = ResolveFile(kind, info.Code, info.File, "GameText", pluginDirectory);
            // No error will be reported for unknown keys: the plug-in may be newer than the main program, and the extra entries are just not used.
            var table = ReadFile(kind, info.Code, filePath, GameTextService.ReadTableFile);
            packs.Add(new GameTextPack(info.Code, info.DisplayName, table));
        }

        return packs;
    }

    /// <summary>
    /// Verify that the code format, display name, and codes in the same language within the same plug-in are not repeated.
    /// </summary>
    /// <param name="kind">Language category, used for error messages. </param>
    /// <param name="code">Language code. </param>
    /// <param name="displayName">Display name. </param>
    /// <param name="existingCodes">The same language code that has been read. </param>
    private static void Validate(string kind, string code, string displayName, IEnumerable<string> existingCodes)
    {
        if (!LanguageCodeRegex().IsMatch(code))
        {
            throw new InvalidOperationException($"{kind}Illegal code: {code}.");
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new InvalidOperationException($"{kind} {code} Missing display name.");
        }

        if (existingCodes.Any(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{kind} {code} Repeat statement.");
        }
    }

    /// <summary>
    /// Determine the absolute path of the language file: it must be a relative path within the plug-in directory, and the file exists.
    /// </summary>
    /// <param name="kind">Language category, used for error messages. </param>
    /// <param name="code">Language code. </param>
    /// The relative path specified in the <param name="file"> attribute, when empty, is &lt;Default Directory&gt;/&lt;Language Code&gt;.json. </param>
    /// <param name="defaultDirectory">Default directory, relative to the plug-in directory. </param>
    /// <param name="pluginDirectory">The absolute path to the plugin directory. </param>
    private static string ResolveFile(string kind, string code, string? file, string defaultDirectory, string pluginDirectory)
    {
        var relativePath = string.IsNullOrWhiteSpace(file) ? Path.Combine(defaultDirectory, $"{code}.json") : file;
        if (Path.IsPathRooted(relativePath) || relativePath.Split('/', '\\').Contains(".."))
        {
            throw new InvalidOperationException($"The file paths of {kind} and {code} must be relative paths within the plug-in directory: {relativePath}.");
        }

        var filePath = Path.GetFullPath(Path.Combine(pluginDirectory, relativePath));
        if (!File.Exists(filePath))
        {
            throw new InvalidOperationException($"The file for {kind} {code} does not exist: {relativePath}.");
        }

        return filePath;
    }

    /// <summary>
    /// Read the language file and turn it into an exception with language information when parsing fails.
    /// </summary>
    /// <param name="kind">Language category, used for error messages. </param>
    /// <param name="code">Language code. </param>
    /// <param name="filePath">The absolute path of the file. </param>
    /// <param name="read">File reading method. </param>
    private static IReadOnlyDictionary<string, string> ReadFile(string kind, string code, string filePath,
        Func<string, IReadOnlyDictionary<string, string>> read)
    {
        try
        {
            return read(filePath);
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"Files {kind} {code} cannot be parsed: {Path.GetFileName(filePath)}, {e.Message}", e);
        }
    }
}
