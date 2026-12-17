using System;

namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary> Combat strategy type; the combination value represents the set of types allowed to be used by the entrance or control. </summary>
[Flags]
public enum CombatStrategyKind
{
    /// <summary>None. </summary>
    None = 0,
    /// <summary> Match the text strategy in the directory according to the team. </summary>
    AutoSelect = 1,
    /// <summary>Text combat strategy. </summary>
    Txt = 2,
    /// <summary>JSON conditional combat strategy. </summary>
    Json = 4,
    /// <summary>Auto combo behavior tree. </summary>
    Combo = 8,
    /// <summary>Record macros with keyboard and mouse. </summary>
    KeyMouse = 16,
    /// <summary>All policy types. </summary>
    All = AutoSelect | Txt | Json | Combo | KeyMouse,
    /// <summary>Strategy types allowed by Boss, Netherland, and Leyline Flowers. </summary>
    WithoutCombo = All & ~Combo,
}
