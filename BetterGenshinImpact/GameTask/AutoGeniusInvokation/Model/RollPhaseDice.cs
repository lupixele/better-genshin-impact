using System;
using System.Drawing;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model
{
    /// <summary>
    /// throwing dice during
    /// </summary>
    [Obsolete]
    public class RollPhaseDice
    {
        /// <summary>
        /// element type
        /// </summary>
        public ElementalType Type { get; set; }

        /// <summary>
        /// center point position
        /// </summary>
        public Point CenterPosition { get; set; }

        public RollPhaseDice(ElementalType type, Point centerPosition)
        {
            Type = type;
            CenterPosition = centerPosition;
        }

        public RollPhaseDice()
        {
        }

        public override string ToString()
        {
            return $"Type:{Type},CenterPosition:{CenterPosition}";
        }

        public void Click()
        {
            //MouseUtils.Click(CenterPosition.X, CenterPosition.Y);
        }
    }
}
