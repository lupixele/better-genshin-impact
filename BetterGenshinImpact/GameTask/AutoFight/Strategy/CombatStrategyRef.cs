namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary>Parsed combat strategy reference. </summary>
/// <param name="Kind">Single strategy type. </param>
/// <param name="Path">Execution uses an absolute path; automatic combos have fixed names; out-of-bounds or wrong-type references retain the original input. </param>
/// <param name="Value"> uniquely locates the canonical reference value of the policy. </param>
/// <param name="DisplayName">The name for interface display. </param>
/// <param name="Exists"> Whether the file or directory exists; the combo is always true. </param>
public sealed record CombatStrategyRef(
    CombatStrategyKind Kind, string Path, string Value, string DisplayName, bool Exists);
