using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace BetterGenshinImpact.GameTask.AutoFight.Config;

[Serializable]
public class CombatAvatar
{

    /// <summary>
    /// unique identifier
    /// </summary>
    public string Id { get; set; } = string.Empty;
    /// <summary>
    /// Character Chinese name
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Character English name
    /// </summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>
    /// Weapon type
    /// </summary>
    public string Weapon { get; set; } = string.Empty;

    /// <summary>
    /// Character elements. Unknown characters and travelers who cannot determine the current element may not be configured.
    /// </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public ElementalType? ElementalType { get; set; }

    /// <summary>
    /// Whether to support element collection through normal attacks.
    /// </summary>
    public bool NormalAttack { get; set; }

    /// <summary>
    /// Whether to support element collection through elemental combat skills.
    /// </summary>
    public bool ElementalSkill { get; set; }

    /// <summary>
    /// Elemental Combat Skills CD
    /// </summary>
    public double SkillCd { get; set; }

    /// <summary>
    /// Long press elemental combat skill CD
    /// </summary>
    public double SkillHoldCd { get; set; }

    /// <summary>
    /// Elemental Burst CD
    /// </summary>
    public double BurstCd { get; set; }

    /// <summary>
    /// Alias
    /// </summary>
    public List<string> Alias { get; set; } = [];

}
