using System;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Declare the identification text for one of the game languages ​​provided by the plugin (the language of the Genshin Impact client). Marked on the plug-in entry assembly, a plug-in can declare multiple ones, for example:
/// <c>[assembly: GameLanguage("it", "Italiano")]</c>。
/// Independent from <see cref="UiLanguageAttribute"/>: the same plug-in can provide only one or both.
/// When the language code is the same as the built-in game language of the main program, the text of the plug-in takes precedence. If the entry is missing, the built-in text will be taken. If it is still missing, the text of Simplified Chinese will be taken.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class GameLanguageAttribute(string code, string displayName) : Attribute
{
    /// <summary>
    /// Language code, saved in the game language configuration, such as it, pt-BR. It must be a cultural name that can be recognized by .NET, and scenarios such as identifying numbers will be parsed according to it.
    /// </summary>
    public string Code { get; } = code;

    /// <summary>
    /// The name shown in the game language drop-down box, using the self-titled name of the language, such as Italiano.
    /// </summary>
    public string DisplayName { get; } = displayName;

    /// <summary>
    /// The path of the text file relative to the plug-in directory. If empty, it is GameText/&lt;Language Code&gt;.json.
    /// The file format is the same as GameTask/I18n/*.json of the main program: Key is the semantic identifier in GameTextKeys, and the value is the text or matching pattern in the game client.
    /// </summary>
    public string? File { get; init; }
}
