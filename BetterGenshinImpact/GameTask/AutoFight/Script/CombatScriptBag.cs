using BetterGenshinImpact.GameTask.AutoFight.Model;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

public class CombatScriptBag(List<CombatScript> combatScripts)
{
    private List<CombatScript> CombatScripts { get; set; } = combatScripts;

    public CombatScriptBag(CombatScript combatScript) : this([combatScript])
    {
    }

    public List<CombatCommand> FindCombatScript(ReadOnlyCollection<Avatar> avatars)
    {
        var (combatScript, matchCount) = SelectCombatScript(avatars.Select(avatar => avatar.Name).ToArray());
        if (matchCount == avatars.Count)
        {
            Logger.LogInformation("Matched to battle script: {Name}", combatScript.Name);
        }
        else
        {
            Logger.LogWarning("If the current team is not completely matched, the team with the highest matching degree will be used: {Name}", combatScript.Name);
        }

        return combatScript.CombatCommands;
    }

    internal (CombatScript Script, int MatchCount) SelectCombatScript(IReadOnlyCollection<string> avatarNames)
    {
        CombatScript? bestScript = null;
        var bestMatchCount = 0;

        foreach (var combatScript in CombatScripts)
        {
            var matchCount = 0;
            foreach (var avatarName in avatarNames)
            {
                if (combatScript.AvatarNames.Contains(avatarName))
                {
                    matchCount++;
                }
            }

            if (matchCount == 0)
            {
                continue;
            }

            // First compare the number of matching people; when the number of people is the same, the fewer strategic roles, the higher the matching ratio.
            // Even if the whole team has been covered, the comparison will continue to prevent the general strategy from preemptively overwriting the special strategy.
            if (bestScript == null
                || matchCount > bestMatchCount
                || (matchCount == bestMatchCount && combatScript.AvatarNames.Count < bestScript.AvatarNames.Count))
            {
                bestScript = combatScript;
                bestMatchCount = matchCount;
            }
            // When the two items are the same, the strategy encountered first is retained and the order of the candidate list is not changed.
        }

        if (bestScript == null)
        {
            throw new Exception("No combat scripts were matched");
        }

        return (bestScript, bestMatchCount);
    }
}
