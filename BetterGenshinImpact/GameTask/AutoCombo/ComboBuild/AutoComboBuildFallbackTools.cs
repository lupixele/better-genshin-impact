using CsTrees.MEAI;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Complete attack behavior tree construction tool host
/// The CsTrees.MEAI source builder will be based on the Catalog factory method in AutoComboBuildFallbackBuilder
/// Automatically generate corresponding tool methods (including built-in base class methods such as End/BuildTree/ShowTreeStatus),
/// Aggregated to Tools attribute (Delegate[]) for MEAI Agent registration
/// </summary>
/// <param name="builder">A comprehensive behavior tree builder, through which node factory tools operate the tree</param>
public partial class AutoComboBuildFallbackTools(AutoComboBuildFallbackBuilder builder)
    : BuildToolsBase<AutoComboBuildFallbackBuilder>(builder)
{
}
