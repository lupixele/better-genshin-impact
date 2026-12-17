using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BetterGenshinImpact.GameTask.Model.GameUI
{
    public enum GridScreenName
    {
        [Description("arms")]
        Weapons,
        [Description("holy relic")]
        Artifacts,
        [Description("Develop props")]
        CharacterDevelopmentItems,
        [Description("food")]
        Food,
        [Description("Material")]
        Materials,
        [Description("props")]
        Gadget,
        [Description("Task")]
        Quest,
        [Description("valuable props")]
        PreciousItems,
        [Description("decoration")]
        Furnishings,
        [Description("Decomposition of holy relics")]
        ArtifactSalvage,
        [Description("Holy Relic Set Filter")]
        ArtifactSetFilter,
        [Description("synthesis")]
        Crafting,
        /// <summary>
        /// The character avatar grid on the left side of the team configuration quick formation interface.
        /// </summary>
        [Description("Team configuration roles")]
        PartySetupCharacters
    }
}
