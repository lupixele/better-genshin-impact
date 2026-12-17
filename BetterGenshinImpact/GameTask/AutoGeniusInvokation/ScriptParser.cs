using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Config;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation;

public class ScriptParser
{
    private static readonly ILogger<ScriptParser> MyLogger = App.GetLogger<ScriptParser>();

    /// <summary>
    /// Parse the strategy text and generate a game bound to this run
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="control">The game controlled object in this run</param>
    /// <param name="script">Strategy text</param>
    public static Duel Parse(GameRuntime runtime, AllConfig config, GeniusInvokationControl control, string script)
    {
        var lines = script.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);
        var result = new List<string>();
        foreach (var line in lines)
        {
            string l = line.Trim();
            result.Add(l);
        }

        return Parse(runtime, config, control, result);
    }

    /// <summary>
    /// Parse the strategy text that has been split by lines and generate the games bound to this run
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="control">The game controlled object in this run</param>
    /// <param name="lines">Each line of policy text</param>
    public static Duel Parse(GameRuntime runtime, AllConfig config, GeniusInvokationControl control, List<string> lines)
    {
        Duel duel = new(runtime, config, control);
        string stage = "";

        int i = 0;
        try
        {
            for (i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Contains(':'))
                {
                    stage = line;
                    continue;
                }

                if (line == "---" || line.StartsWith("//") || string.IsNullOrEmpty(line))
                {
                    continue;
                }

                if (stage == "Role definition:")
                {
                    var character = ParseCharacter(line);
                    duel.Characters[character.Index] = character;
                }
                else if (stage == "Strategy definition:")
                {
                    MyAssert(duel.Characters[3] != null, "role undefined");

                    string[] actionParts = line.Split(" ", StringSplitOptions.RemoveEmptyEntries);
                    MyAssert(actionParts.Length >= 3 && actionParts.Length <= 4, "Action command parsing error in strategy");
                    MyAssert(actionParts[1] == "use", "Action command parsing error in strategy");

                    var actionCommand = new ActionCommand();
                    var action = actionParts[1].ChineseToActionEnum();
                    actionCommand.Action = action;

                    int j = 1;
                    for (j = 1; j <= 3; j++)
                    {
                        var character = duel.Characters[j];
                        if (character != null && character.Name == actionParts[0])
                        {
                            actionCommand.Character = character;
                            break;
                        }
                    }

                    MyAssert(j <= 3, "Action command parsing error in strategy: role name cannot be matched from role definition");

                    int skillNum = int.Parse(RegexHelper.ExcludeNumberRegex().Replace(actionParts[2], ""));
                    MyAssert(skillNum < 5, "Action command parsing error in strategy: Wrong skill number");
                    actionCommand.TargetIndex = skillNum;
                    
                    // Analyze the increase and decrease of dice
                    actionCommand.DiceDelta = 0;
                    if (actionParts.Length >= 4)
                    {
                        if (actionParts[3].StartsWith("Dice increase"))
                        {
                            int delta = int.Parse(RegexHelper.ExcludeNumberRegex().Replace(actionParts[3], ""));
                            actionCommand.DiceDelta = delta;
                        }
                        else if (actionParts[3].StartsWith("Dice decrease"))
                        {
                            int delta = int.Parse(RegexHelper.ExcludeNumberRegex().Replace(actionParts[3], ""));
                            actionCommand.DiceDelta = -delta;
                        }
                        else
                        {
                            MyAssert(false, $"Action command parsing error in strategy: The dice increase and decrease parameter format is incorrect (should be dice increase N or dice decrease N), actual:{actionParts[3]}");
                        }
                    }
                    duel.ActionCommandQueue.Add(actionCommand);
                }
                else
                {
                    throw new System.Exception($"Unknown defined field: {stage}");
                }
            }

            MyAssert(duel.Characters[3] != null, "The role is not defined, please confirm whether the policy text format is UTF-8");
        }
        catch (System.Exception ex)
        {
            MyLogger.LogError($"Parsing script error, line number:{i + 1},error message:{ex}");
            ThemedMessageBox.Error($"Parsing script error, line number:{i + 1},error message:{ex}", "Policy parsing failed");
            return default!;
        }

        return duel;
    }

    /// <summary>
    /// Parsing example
    /// Character 1=Keqing|Lei{技能3消耗=1雷骰子+2任意,技能2消耗=3雷骰子,技能1消耗=4雷骰子}
    /// Character 2=Thor|Thunder{技能3消耗=1雷骰子+2任意,技能2消耗=3雷骰子,技能1消耗=4雷骰子}
    /// Character 3=Gan Yu|Bing{技能4消耗=1冰骰子+2任意,技能3消耗=1冰骰子,技能2消耗=5冰骰子,技能1消耗=3冰骰子}
    /// </summary>
    /// <param name="line"></param>
    /// <returns></returns>
    public static Character ParseCharacter(string line)
    {
        var character = new Character();

        var characterAndSkill = line.Split('{');

        var parts = characterAndSkill[0].Split('=');
        character.Index = int.Parse(RegexHelper.ExcludeNumberRegex().Replace(parts[0].Trim(), ""));
        MyAssert(character.Index >= 1 && character.Index <= 3, "The character number must be between 1-3");

        if (parts[1].Contains('|'))
        {
            var nameAndElement = parts[1].Split('|');
            character.Name = nameAndElement[0];
            character.Element = nameAndElement[1][..1].ChineseToElementalType();

            // Skill
            string skillStr = characterAndSkill[1].Replace("}", "");
            var skillParts = skillStr.Split(',');
            var skills = new Skill[skillParts.Length + 1];
            for (int i = 0; i < skillParts.Length; i++)
            {
                var skill = ParseSkill(skillParts[i]);
                skills[skill.Index] = skill;
            }

            character.Skills = [.. skills];
        }
        else
        {
            // If there is no configuration, use the default configuration directly.
            character.Name = parts[1];
            var standardName = DefaultTcgConfig.CharacterCardMap.Keys.FirstOrDefault(x => x.Equals(character.Name));
            if (string.IsNullOrEmpty(standardName))
            {
                standardName = DefaultAutoFightConfig.AvatarAliasToStandardName(character.Name);
            }

            if (DefaultTcgConfig.CharacterCardMap.TryGetValue(standardName, out var characterCard))
            {
                CharacterCard.CopyCardProperty(character, characterCard);
            }
            else
            {
                throw new System.Exception($"Role [{standardName}] currently has no default card definition configuration. Please define the role yourself.");
            }
        }

        return character;
    }

    /// <summary>
    /// Skill 3 consumption = 1 thunder dice + 2 any
    /// Skill 2 consumption = 3 thunder dice
    /// Skill 1 consumption = 4 thunder dice
    /// </summary>
    /// <param name="oneSkillStr"></param>
    /// <returns></returns>
    public static Skill ParseSkill(string oneSkillStr)
    {
        var skill = new Skill();
        var parts = oneSkillStr.Split('=');
        skill.Index = short.Parse(RegexHelper.ExcludeNumberRegex().Replace(parts[0], ""));
        MyAssert(skill.Index >= 1 && skill.Index <= 5, "The skill number must be between 1-5");
        var costStr = parts[1];
        var costParts = costStr.Split('+');
        skill.SpecificElementCost = int.Parse(costParts[0][..1]);
        skill.Type = costParts[0].Substring(1, 1).ChineseToElementalType();
        // The mixed dice is to the right of the + sign
        if (costParts.Length > 1)
        {
            skill.AnyElementCost = int.Parse(costParts[1][..1]);
        }

        skill.AllCost = skill.SpecificElementCost + skill.AnyElementCost;
        return skill;
    }

    private static void MyAssert(bool b, string msg)
    {
        if (!b)
        {
            throw new System.Exception(msg);
        }
    }
}
