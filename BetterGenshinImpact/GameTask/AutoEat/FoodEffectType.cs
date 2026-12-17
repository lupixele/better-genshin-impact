using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BetterGenshinImpact.GameTask.AutoEat
{
    public enum FoodEffectType
    {
        [Description("Recovery cuisine")]
        RecoveryDish,
        [Description("Offensive cuisine")]
        ATKBoostingDish,
        [Description("Adventure cuisine")]
        AdventurersDish,
        [Description("Defense cuisine")]
        DEFBoostingDish,
        [Description("Potion")]
        Potion,
        [Description("other")]
        Other
    }
}
