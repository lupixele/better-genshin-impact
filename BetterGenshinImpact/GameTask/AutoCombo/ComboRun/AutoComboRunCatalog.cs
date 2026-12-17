using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Runtime;
using CsTrees.FluentBuilder;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboRun;

/// <summary>
/// Special directory for combo behavior tree testing
/// Only mounted on AutoComboRunBuilder and does not enter the LLM building vocabulary of AutoComboBuildBuilder
/// </summary>
/// <param name="runtime">The running environment where this operation is located is passed to the node that needs to take a screenshot </param>
/// <param name="config">Configure root </param>
/// <param name="avatars">Team member</param>
public class AutoComboRunCatalog(GameRuntime runtime, AllConfig config, Avatar[] avatars) : IBehaviourCatalog
{
    public CheckFightFinish CheckFightFinish(string name) => new(runtime, config, name, avatars);
}
