using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Automatic forum establishment prompt word construction: User-defined only for the body (see DefaultXxxBody for the default body), leave it blank to fall back to the default
/// Sections such as "Current Team", "Element Response" and "User-defined Requirements" are fixed and spliced ​​after the main text by the program, and the user does not need to pay attention to any splicing syntax.
/// </summary>
internal static class AutoComboBuildPrompts
{
    /// <summary>
    /// The default text of the system command given by the main tree to LLM (static content, with provider-side prefix cache)
    /// </summary>
    internal const string DefaultMainBody = """You will build a skill strategy behavior tree through tool calls.         What you do is to first analyze and output the design ideas, pseudocode of the construction process, and behavior tree sketches, then build through tool calls, and finally call BuildTree to complete the build.          ## Building specifications         - The scope opened at each layer must be filled with the correct child nodes, and End is used to close it before exiting. BuildTree can be called to build the tree only after all scopes are closed.         - Reduce meaningless nesting of combined nodes         - The result returned by the tool call contains the tree field, which is a complete preview of the current behavior tree, and its indentation indicates the level. Since the system will trim the history, you will only see the tree of the last call         - `--> ...` indicates the location currently being built, and its indent indicates the level         - Multiple tool calls are allowed per response, and you should build as soon as possible when you are confident          ## Terminology description         - The elemental combat skill is the E skill, and the elemental burst is the Q skill. They are collectively called skills.         - Normally, elemental combat skills will enter a cooldown after use, and elemental burst will return to zero charge after use.         - Usually, when elemental combat skills cause damage, they will generate energy, which will accumulate charge for the whole team. Therefore, the interval between bursts is generally longer than that of combat skills.         - You should distinguish whether each skill is a standing skill. Standing skills are a type of skill whose effect is only established when the character appears in the foreground and cannot take effect after being cut off. Generally, it strengthens the character itself, or the character must stay on the field in order to continue to take effect.           If there are additional skills available due to skill effects while standing on the field, you should try to use them instead of basic actions.          ## Tactical requirements         Prioritize the use of combos, followed by the skills of a single character. All skills should have a chance to be used. So use Selector as outer logic and then add the following types of child nodes in order of priority             1. Combo sequence, use Sequence as a sub-node, and internally design the sub-node sequence according to the following rules                 1.1. Combos are used to use elemental reactions or skill effects to increase key damage that can be dealt in a single burst or in a certain short-term state. Therefore, the behavior responsible for paving the way in the sequence comes first, and the bonus behavior comes later.                 1.2. A combo sequence must have at least one skill effect and at most one elemental reaction theme.                 1.3. Elemental reactions in combos should consider elemental consumption. Skills with continuous effects are more suitable to pave the way for sustained critical damage.                 1.4. If there are multiple skills in the combo sequence, first add multiple IsXXXReady in succession. After all checks are completed, use the skills in order: use XXX for non-station skills; use UseXXXIfReadyThenDoActionsByXXX for station skills.                 1.5. Don’t design combos just to trigger elemental reactions, because in fact, the operation of the outer layer is already randomly triggering elemental reactions.             2. Use E skill or Q skill alone                 2.1. Due to the existence of cooling or charging, the next Tick will be intercepted and other sibling nodes will be executed.                 2.2. For each character, the Q skill does not need to be used alone if it already exists in a certain combo sequence, while the E skill must be used alone to ensure that the team is charged.                 2.3. Non-field skills use UseXXXIfReady directly as leaf nodes; field skills use UseXXXIfReadyThenDoActionsByXXX         The basic attack base is constructed separately from the outside. When all skills are temporarily unavailable, it can return Failure as a whole.""";

    /// <summary>
    /// The default text of the system command given to LLM is: the scope of the task is deliberately narrowed - only one character is selected, only basic actions are used, and only one cycle output sequence is produced.
    /// </summary>
    internal const string DefaultFallbackBody = """You will build a back-up attack behavior tree through tool calls: it will be executed during the gap when all skills are unavailable, providing the team with basic output.          ## Building specifications         - The root of the behavior tree (Sequence scope) has been pre-built and opened by the program. You only need to add 1 to 5 basic action sub-nodes to it in sequence.         - After adding all actions, use End once to close the scope, and then call BuildTree to complete the build.         - The skill strategy behavior tree is built independently from the outside, and has taken into account the basic action requirements that may be included in the skill effect.          ## Action Design         - Select the character with the most suitable output from the current team to undertake the all-out attack         - According to the characteristics of the character, generally one basic attack sub-node is enough. If there are special ones, several basic actions will be arranged in sequence.         - The sequence will be ticked, so meaningless repetitions must be avoided in the sequence.""";

    /// <summary>
    /// System command to build the main tree: when the text is left blank, the built-in default text is used, otherwise the custom text is used
    /// Fixed adding "Current Team" and "Elemental Reaction" sections; only expand the cross-description related to the current team tag, and omit the entire paragraph if there is no matching content.
    /// </summary>
    public static string BuildMain(List<string> avatarNames, AutoComboBuildConfig config, ILogger logger)
    {
        var body = string.IsNullOrWhiteSpace(config.MainPrompt) ? DefaultMainBody : config.MainPrompt;
        var overrides = config.AvatarDescriptionOverrides.ToList();
        var sections = new List<string>
        {
            $"## Current team\n{BuildTeamSection(avatarNames, logger, overrides)}",
        };

        // Only expand the cross-description related to the current team tag, and omit the entire paragraph if there is no matching content.
        var tagPairSection = BuildTagPairSection(avatarNames);
        if (!string.IsNullOrEmpty(tagPairSection))
        {
            sections.Add($"## Elemental reaction\n{tagPairSection}");
        }

        if (!string.IsNullOrWhiteSpace(config.ExtraPrompt))
        {
            sections.Add($"## User-defined requirements\n{config.ExtraPrompt.Trim()}");
        }

        return body + "\n\n" + string.Join("\n\n", sections);
    }

    /// <summary>
    /// System command to build a complete system: when the text is left blank, use the built-in default text, otherwise use a custom text
    /// Fixed adding "Current Team" section
    /// </summary>
    public static string BuildFallback(List<string> avatarNames, AutoComboBuildConfig config, ILogger logger)
    {
        var body = string.IsNullOrWhiteSpace(config.FallbackPrompt) ? DefaultFallbackBody : config.FallbackPrompt;
        return $"{body}\n\n## Current team \n{BuildTeamSection(avatarNames, logger, config.AvatarDescriptionOverrides.ToList())}";
    }

    /// <summary>
    /// Expand the team into the "current team" paragraph of the prompt word
    /// Characters with files are expanded to "name: X element character, moon sign character, etc. (connected with a comma), description"; characters with missing files only have their names listed and recorded in the log
    /// </summary>
    private static string BuildTeamSection(List<string> avatarNames, ILogger logger, List<AvatarProfile>? descriptionOverrides = null)
    {
        var lines = new List<string>();
        foreach (var name in avatarNames)
        {
            var profile = AvatarProfiles.TryGet(name, descriptionOverrides);
            if (profile != null)
            {
                // The element tag is restored to "X Element Character", and the other tags (Moon Omen/Star Wedge) are added with the suffix "Character" and connected with a comma.
                var element = profile.Tags.FirstOrDefault(t => t.EndsWith("element"));
                var others = profile.Tags.Where(t => !t.EndsWith("element")).Select(t => $"{t}Character").ToList();
                if (element != null)
                {
                    others.Insert(0, $"{element}Character");
                }
                var head = string.Join("、", others);
                lines.Add($"- {name}：{head}，{AvatarProfiles.GetAdaptedDescription(profile)}");
            }
            else
            {
                logger.LogWarning("Character {Name} has no built-in tactical description, and only the name will be listed in the prompt word", name);
                lines.Add($"- {name}");
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Expand the pairwise cross descriptions of tags in the team into prompt word paragraphs
    /// Sparse: Only the entered tag pairs are expanded, and unentered combinations are not output.
    /// </summary>
    private static string BuildTagPairSection(List<string> avatarNames)
    {
        var lines = AvatarProfiles.GetTeamTagPairs(avatarNames).Select(pair => $"- {pair.Key}：{pair.Description}");
        return string.Join("\n", lines);
    }
}
