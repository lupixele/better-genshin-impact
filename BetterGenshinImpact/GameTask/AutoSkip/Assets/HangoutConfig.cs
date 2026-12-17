using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BetterGenshinImpact.GameTask.AutoSkip.Assets;

public class HangoutConfig : Singleton<HangoutConfig>
{
    /// <summary>
    /// Character -> Ending -> Option keywords for this ending
    /// </summary>
    public Dictionary<string, Dictionary<string, List<string>>> HangoutOptions;

    /// <summary>
    /// All character names
    /// </summary>
    public List<string> HangoutCharacters;

    /// <summary>
    /// Character -> List of ending names for this character
    /// </summary>
    public Dictionary<string, List<string>> HangoutEndings;

    private HangoutConfig()
    {
        // Invite branch options
        string hangoutJson = File.ReadAllText(Global.Absolute(@"GameTask\AutoSkip\Assets\hangout.json"));
        HangoutOptions = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, List<string>>>>(hangoutJson,
            ConfigService.JsonOptions) ?? throw new Exception("hangout.json deserialize failed");
        HangoutCharacters = new List<string>(HangoutOptions.Keys);
        HangoutEndings = HangoutOptions.ToDictionary(pair => pair.Key, pair => new List<string>(pair.Value.Keys));
    }

    public List<string>? GetOptions(string character, string ending)
    {
        if (string.IsNullOrEmpty(character) || string.IsNullOrEmpty(ending))
        {
            return null;
        }

        return HangoutOptions.TryGetValue(character, out var endings)
               && endings.TryGetValue(ending, out var options)
            ? options
            : null;
    }
}
