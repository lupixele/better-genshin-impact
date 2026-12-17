using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Runtime;
using CsTrees.FluentBuilder;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboRun;

/// <summary>
/// Flow builder for combo behavior tree testing
/// Only used for manual tree expansion, does not participate in LLM tree building tool generation
/// </summary>
public partial class AutoComboRunBuilder : TreeBuilder<AutoComboRunBuilder>
{
    private static readonly CompositesCatalog compositesCatalog = new();

    private readonly AutoComboRunCatalog autoComboRunCatalog;

    /// <summary>
    /// Create builder
    /// </summary>
    /// <param name="runtime">The operating environment where this operation is located</param>
    /// <param name="config">Configure root </param>
    /// <param name="avatars">Team member</param>
    public AutoComboRunBuilder(GameRuntime runtime, AllConfig config, Avatar[] avatars)
    {
        autoComboRunCatalog = new AutoComboRunCatalog(runtime, config, avatars);
    }
}
