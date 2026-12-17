using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild.FishRelief;

/// <summary>
/// Fayu Station Request Envelope Construction
/// When going to Fayu Station, the system message only reports the task and each rule key, and the text of the prompt word is reconstructed by the gateway according to the list.
/// The literal form of task id, rule name and key are all data contracts with the gateway manifest. Changes need to be synchronized with the gateway manifests/local
/// </summary>
internal static class FishReliefEnvelope
{
    /// <summary>
    /// The task id of the main tree in the gateway list
    /// </summary>
    public const string TaskMain = "main";

    /// <summary>
    /// The task id in the gateway list
    /// </summary>
    public const string TaskFallback = "fallback";

    /// <summary>
    /// The rule name corresponds to the gateway list rules[].name, which is also the envelope data[].name and the template variable name:
    /// Team rules must be reported, element response rules are optional; each reported key is matched literally by the rule cases[].keys
    /// </summary>
    private const string RuleParty = "party";
    private const string RuleElementalReaction = "elementalReaction";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Build the rendering envelope: task + each rule reporting key. The team key is the character name, and the reaction key is in the shape of "Fire × Water"
    /// The gateway strictly matches the key according to the list of words, and the missed key will cause the whole order to be 400;
    /// Therefore, when there are characters without built-in files in the team, an error will be reported directly, and the names that cannot be rendered will not be sent to the gateway.
    /// </summary>
    public static string Build(string task, List<string> avatarNames)
    {
        var unsupported = avatarNames.Where(name => AvatarProfiles.TryGet(name) == null).ToList();
        if (unsupported.Count > 0)
        {
            throw new Exception($"Fayu Station does not currently support the characters in the current team: {string.Join('、', unsupported)}; please use the custom LLM service instead");
        }

        var data = new List<object>(2)
        {
            new
            {
                name = RuleParty,
                keys = avatarNames,
            },
            new
            {
                name = RuleElementalReaction,
                keys = AvatarProfiles.GetTeamTagPairs(avatarNames).Select(pair => pair.Key).ToList(),
            },
        };

        return JsonSerializer.Serialize(new
        {
            task,
            data,
        }, JsonOptions);
    }
}
