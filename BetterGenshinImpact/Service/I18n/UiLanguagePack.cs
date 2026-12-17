using System.Collections.Generic;

namespace BetterGenshinImpact.Service.I18n;

/// <summary>
/// An interface language provided by the plug-in, the translation has been read into the memory.
/// </summary>
/// <param name="Code">Language code, such as it. </param>
/// <param name="DisplayName">Display name, such as Italiano. </param>
/// <param name="Translations">Translation: Key is the original Simplified Chinese text, and the value is the translation. </param>
public sealed record UiLanguagePack(string Code, string DisplayName, IReadOnlyDictionary<string, string> Translations);

/// <summary>
/// An item in the interface language drop-down box.
/// </summary>
/// <param name="Code">Language code. </param>
/// <param name="DisplayName">Display name. </param>
public sealed record UiLanguageOption(string Code, string DisplayName);
