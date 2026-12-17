using BetterGenshinImpact.GameTask.I18n;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage
{
    /// <summary>
    /// Holy relics entry
    /// </summary>
    public class ArtifactAffix(ArtifactAffixType type, float value, bool isUnactivated)
    {
        public ArtifactAffix(ArtifactAffixType type, float value) : this(type, value, false)
        {
        }

        public ArtifactAffixType Type { get; private set; } = type;
        public float Value { get; private set; } = value;
        public bool IsUnactivated { get; private set; } = isUnactivated;

        /// <summary>
        /// Entry type → game text key (<see cref="GameTextKeys.Artifact.Affix"/>), percentage and fixed value entries share the same name
        /// </summary>
        public static FrozenDictionary<ArtifactAffixType, string> GameTextKeyDic { get; } = new Dictionary<ArtifactAffixType, string>() {
            { ArtifactAffixType.ATK, GameTextKeys.Artifact.Affix.ATK },
            { ArtifactAffixType.ATKPercent, GameTextKeys.Artifact.Affix.ATK },
            { ArtifactAffixType.DEF, GameTextKeys.Artifact.Affix.DEF },
            { ArtifactAffixType.DEFPercent, GameTextKeys.Artifact.Affix.DEF },
            { ArtifactAffixType.HP, GameTextKeys.Artifact.Affix.HP },
            { ArtifactAffixType.HPPercent, GameTextKeys.Artifact.Affix.HP },
            { ArtifactAffixType.CRITRate, GameTextKeys.Artifact.Affix.CRITRate },
            { ArtifactAffixType.CRITDMG, GameTextKeys.Artifact.Affix.CRITDMG },
            { ArtifactAffixType.ElementalMastery, GameTextKeys.Artifact.Affix.ElementalMastery },
            { ArtifactAffixType.EnergyRecharge, GameTextKeys.Artifact.Affix.EnergyRecharge },
            { ArtifactAffixType.HealingBonus, GameTextKeys.Artifact.Affix.HealingBonus },
            { ArtifactAffixType.PhysicalDMGBonus, GameTextKeys.Artifact.Affix.PhysicalDMGBonus },
            { ArtifactAffixType.PyroDMGBonus, GameTextKeys.Artifact.Affix.PyroDMGBonus },
            { ArtifactAffixType.HydroDMGBonus, GameTextKeys.Artifact.Affix.HydroDMGBonus },
            { ArtifactAffixType.DendroDMGBonus, GameTextKeys.Artifact.Affix.DendroDMGBonus },
            { ArtifactAffixType.ElectroDMGBonus, GameTextKeys.Artifact.Affix.ElectroDMGBonus },
            { ArtifactAffixType.AnemoDMGBonus, GameTextKeys.Artifact.Affix.AnemoDMGBonus },
            { ArtifactAffixType.CryoDMGBonus, GameTextKeys.Artifact.Affix.CryoDMGBonus },
            { ArtifactAffixType.GeoDMGBonus, GameTextKeys.Artifact.Affix.GeoDMGBonus }
        }.ToFrozenDictionary();
    }

    public enum ArtifactAffixType
    {
        ATK,
        ATKPercent,
        DEF,
        DEFPercent,
        HP,
        HPPercent,
        CRITRate,
        CRITDMG,
        ElementalMastery,
        EnergyRecharge,
        HealingBonus,
        PhysicalDMGBonus,
        /// <summary>
        /// fire
        /// </summary>
        PyroDMGBonus,
        /// <summary>
        /// water
        /// </summary>
        HydroDMGBonus,
        /// <summary>
        /// Grass
        /// </summary>
        DendroDMGBonus,
        /// <summary>
        /// thunder
        /// </summary>
        ElectroDMGBonus,
        /// <summary>
        /// wind
        /// </summary>
        AnemoDMGBonus,
        /// <summary>
        /// ice
        /// </summary>
        CryoDMGBonus,
        /// <summary>
        /// rock
        /// </summary>
        GeoDMGBonus,
    }
}
