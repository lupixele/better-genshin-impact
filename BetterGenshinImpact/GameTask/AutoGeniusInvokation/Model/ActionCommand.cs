using System;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model
{
    public class ActionCommand
    {
        /// <summary>
        ///  Role
        /// </summary>
        public Character Character { get; set; } = default!;

        public ActionEnum Action { get; set; }

        /// <summary>
        /// Target number (skill number, from right to left)
        /// </summary>
        public int TargetIndex { get; set; }
        
        /// <summary>
        /// Flexibly change the number of dice (because the actual number of dice required increases or decreases in different card games or character skills)
        /// </summary>
        public int DiceDelta { get; set; } = 0;

        public override string? ToString()
        {
            if (Action == ActionEnum.UseSkill)
            {
                if (string.IsNullOrEmpty(Character.Skills[TargetIndex].Name))
                {
                    return $"【{Character.Name}】Use【Skill{TargetIndex}】{(DiceDelta != 0 ? $"(dice{(DiceDelta > 0 ? "Increase" : "reduce")}{Math.Abs(DiceDelta)})" : "")}";
                }
                else
                {
                    return $"【{Character.Name}】use【{Character.Skills[TargetIndex].Name}】{(DiceDelta != 0 ? $"(dice{(DiceDelta > 0 ? "Increase" : "reduce")}{Math.Abs(DiceDelta)})" : "")}";
                }
            }
            else if (Action == ActionEnum.SwitchLater)
            {
                return $"【{Character.Name}】switch to【Character{TargetIndex}】";
            }
            else
            {
                return base.ToString();
            }
        }


        public int GetSpecificElementDiceUseCount()
        {
            if (Action == ActionEnum.UseSkill)
            {
                return Character.Skills[TargetIndex].SpecificElementCost;
            }
            else
            {
                throw new ArgumentException("unknown action");
            }
        }

        public int GetAllDiceUseCount()
        {
            if (Action == ActionEnum.UseSkill)
            {
                return Character.Skills[TargetIndex].AllCost;
            }
            else
            {
                throw new ArgumentException("unknown action");
            }
        }

        public ElementalType GetDiceUseElementType()
        {
            if (Action == ActionEnum.UseSkill)
            {
                return Character.Element;
            }
            else
            {
                throw new ArgumentException("unknown action");
            }
        }

        /// <summary>
        /// Switch to the character in the command
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        public bool SwitchLater(GeniusInvokationControl control)
        {
            return Character.SwitchLater(control);
        }

        /// <summary>
        /// Use the skills in the command
        /// </summary>
        /// <param name="control">The game controlled object in this game</param>
        /// <param name="duel">Play against </param>
        public bool UseSkill(GeniusInvokationControl control, Duel duel)
        {
            return Character.UseSkill(control, TargetIndex, duel);
        }
    }
}