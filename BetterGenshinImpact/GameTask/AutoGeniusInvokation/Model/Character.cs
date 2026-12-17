using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System.Collections.Generic;
using System.Text;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model
{
    public class Character
    {
        private readonly ILogger _logger = App.GetLogger<Character>();

        /// <summary>
        /// 1-3 have the same array subscripts
        /// </summary>
        public int Index { get; set; }

        public string Name { get; set; } = default!;
        public ElementalType Element { get; set; }
        public Skill[] Skills { get; set; } = default!;


        /// <summary>
        /// whether to be defeated
        /// </summary>
        public bool IsDefeated { get; set; }

        /// <summary>
        /// charging point
        /// </summary>
        public int Energy { get; set; }

        /// <summary>
        /// hp
        /// -2 not recognized
        /// </summary>
        public int Hp { get; set; } = -2;


        /// <summary>
        /// Charging points come from image recognition
        /// </summary>
        public int EnergyByRecognition { get; set; }

        /// <summary>
        /// Negative status of the character
        /// </summary>
        public List<CharacterStatusEnum> StatusList { get; set; } = [];

        /// <summary>
        /// character area
        /// </summary>
        public Rect Area { get; set; }

        /// <summary>
        /// The area above the blood volume is used to determine whether to go into battle.
        /// </summary>
        public Rect HpUpperArea { get; set; }

        public override string ToString()
        {
            StringBuilder sb = new();
            sb.Append($"Role{Index},");
            if (Hp != -2)
            {
                sb.Append($"HP={Hp}，");
            }
            sb.Append($"Charge={EnergyByRecognition},");
            if (StatusList?.Count > 0)
            {
                sb.Append($"Status:{string.Join(',', StatusList)}");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Select this character as the first character to play
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        public void ChooseFirst(GeniusInvokationControl control)
        {
            ClickExtension.Move(control.MakeOffset(Area.GetCenterPoint()))
                .LeftButtonClick()
                .Sleep(200)
                .LeftButtonClick();
        }

        /// <summary>
        /// Switch to this role
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        public bool SwitchLater(GeniusInvokationControl control)
        {
            control.ClickGameWindowCenter();
            control.Sleep(800);
            var p = control.MakeOffset(Area.GetCenterPoint());
            // Select role
            p.Click();

            // Click the cut button
            control.ActionPhasePressSwitchButton();
            return true;
        }

        /// <summary>
        /// When a character is defeated, double-click the character card to re-enter the battle.
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        /// <returns></returns>
        public void SwitchWhenTakenOut(GeniusInvokationControl control)
        {
            _logger.LogInformation("A character has been defeated. Currently, {Name} is selected to fight.", Name);
            var p = control.MakeOffset(Area.GetCenterPoint());
            // Select role
            p.Click();
            // Double click to cut people
            control.Sleep(500);
            p.Click();
            control.Sleep(300);
        }

        /// <summary>
        /// Use skills to automatically burn cards when there are not enough elemental dice.
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        /// <param name="skillIndex">Skill number</param>
        /// <param name="duel">Play against </param>
        public bool UseSkill(GeniusInvokationControl control, int skillIndex, Duel duel)
        {
            var res = control.ActionPhaseAutoUseSkill(skillIndex, Skills[skillIndex].SpecificElementCost, Skills[skillIndex].Type, duel);
            if (res)
            {
                return true;
            }
            else
            {
                _logger.LogWarning("Not enough hand cards or elemental dice to cast skill");
                return false;
            }
        }
    }
}