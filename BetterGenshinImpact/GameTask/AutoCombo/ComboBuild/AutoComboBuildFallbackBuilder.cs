using BetterGenshinImpact.GameTask.AutoFight.Model;
using CsTrees.FluentBuilder;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// A thorough attack behavior tree builder
/// Separated from AutoComboBuildBuilder: the vocabulary only contains basic actions and sequences for LLM to build and generate output sequences when all skills are unavailable.
/// </summary>
public partial class AutoComboBuildFallbackBuilder : TreeBuilder<AutoComboBuildFallbackBuilder>
{
    private readonly AutoComboBuildFallbackCatalog fallbackCatalog;

    public AutoComboBuildFallbackBuilder(Avatar[] avatars)
    {
        fallbackCatalog = new AutoComboBuildFallbackCatalog(avatars);
    }
}