using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Config;

[Serializable]
public class CostItem
{
    /// <summary>
    /// unique id
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Type name
    /// </summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>
    /// unaligned_element colorless element
    /// energy charge
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// How much to consume
    /// </summary>
    public int Count { get; set; }
}

[Serializable]
public class SkillsItem
{
    /// <summary>
    /// 
    /// </summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>
    /// Flowing Sky Shooting Technique
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 
    /// </summary>
    public List<string> SkillTag { get; set; } = [];

    /// <summary>
    /// 
    /// </summary>
    public List<CostItem> Cost { get; set; } = [];
}

[Serializable]
public class CharacterCard
{
    /// <summary>
    /// unique id
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 
    /// </summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>
    /// 
    /// </summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>
    /// Ganyu
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 
    /// </summary>
    public int Hp { get; set; }

    /// <summary>
    /// 
    /// </summary>
    public int Energy { get; set; }

    /// <summary>
    /// ice element
    /// </summary>
    public string Element { get; set; } = string.Empty;

    /// <summary>
    /// bow
    /// </summary>
    public string Weapon { get; set; } = string.Empty;

    /// <summary>
    /// 
    /// </summary>
    public List<SkillsItem> Skills { get; set; } = [];

    public static void CopyCardProperty(Character source, CharacterCard characterCard)
    {
        try
        {
            source.Element = characterCard.Element.Replace("element", "").ChineseToElementalType();
            source.Hp = characterCard.Hp;
            source.Skills = new Skill[characterCard.Skills.Count + 1];

            short skillIndex = 0;
            for (var i = characterCard.Skills.Count - 1; i >= 0; i--)
            {
                var skillsItem = characterCard.Skills[i];
                if (skillsItem.SkillTag.Contains("Passive skills"))
                {
                    continue;
                }

                skillIndex++;

                source.Skills[skillIndex] = GetSkill(skillsItem);
                source.Skills[skillIndex].Index = skillIndex;
            }
        }
        catch (System.Exception e)
        {
            TaskControl.Logger.LogError($"Character [{characterCard.Name}] card configuration analysis failed: {e.Message}");
            throw new System.Exception($"Character [{characterCard.Name}] card configuration analysis failed: {e.Message}. Please define the role yourself", e);
        }
    }

    public static Skill GetSkill(SkillsItem skillsItem)
    {
        Skill skill = new()
        {
            Name = skillsItem.Name
        };
        var specificElementNum = 0;
        foreach (var cost in skillsItem.Cost)
        {
            if (cost.NameEn == "unaligned_element")
            {
                skill.AnyElementCost = cost.Count;
            }
            else if (cost.NameEn == "energy")
            {
                continue;
            }
            else
            {
                skill.SpecificElementCost = cost.Count;
                skill.Type = cost.NameEn.ToElementalType();
                specificElementNum++;
            }
        }

        if (specificElementNum != 1)
        {
            throw new System.Exception($"技能[{skillsItem.Name}]默认技能数据技能解析失败");
        }

        skill.AllCost = skill.SpecificElementCost + skill.AnyElementCost;
        return skill;
    }
}