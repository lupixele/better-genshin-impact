using System;

namespace BetterGenshinImpact.Core.Plugins;

/// <summary>
/// Declares an interface language provided by the plugin. Marked on the plug-in entry assembly, a plug-in can declare multiple ones, for example:
/// <c>[assembly: UiLanguage("it", "Italiano")]</c>。
/// When the language code is the same as the built-in language of the main program, the plug-in translation takes priority, and the built-in translation is used for missing entries.
/// </summary>
/// <remarks>See Docs/design/ui-language-plugin.md for the design. </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class UiLanguageAttribute(string code, string displayName) : Attribute
{
    /// <summary>
    /// Language code, saved in the interface language configuration, such as it, pt-BR.
    /// </summary>
    public string Code { get; } = code;

    /// <summary>
    /// The name displayed in the interface language drop-down box, using the self-titled name of the language, such as Italiano.
    /// </summary>
    public string DisplayName { get; } = displayName;

    /// <summary>
    /// The path of the language file relative to the plug-in directory. If it is empty, it will be I18n/&lt;Language Code&gt;.json.
    /// The file format is the same as the language file of the main program: Key is the original Simplified Chinese text, the value is the translation, and the empty string means not translated.
    /// </summary>
    public string? File { get; init; }
}
