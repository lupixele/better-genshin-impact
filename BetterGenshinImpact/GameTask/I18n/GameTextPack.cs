using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.I18n;

/// <summary>
/// A game language provided by the plug-in in which the text is read into memory.
/// </summary>
/// <param name="Code">Language code, such as it. </param>
/// <param name="DisplayName">Display name, such as Italiano. </param>
/// <param name="Table">Game text: Key is the semantic identifier in <see cref="GameTextKeys"/>, and the value is the text or matching pattern in the game client. </param>
public sealed record GameTextPack(string Code, string DisplayName, IReadOnlyDictionary<string, string> Table);

/// <summary>
/// An optional game language, which is an item in the game language drop-down box.
/// </summary>
/// <param name="Code">Language code. </param>
/// <param name="DisplayName">Display name. </param>
public sealed record GameLanguageOption(string Code, string DisplayName);
