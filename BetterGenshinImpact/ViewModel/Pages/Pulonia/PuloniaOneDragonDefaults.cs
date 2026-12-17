using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>The default list of one-stop entry; only responsible for creating plan data and not participating in execution. </summary>
internal static class PuloniaOneDragonDefaults
{
    /// <summary>
    /// Create a default manifest in the one-stop sequence declared in the independent task registry, without copying the global task configuration.
    /// </summary>
    /// <param name="name">Plan name. </param>
    /// <param name="definitions">Task capability definition; only take independent tasks that declare a one-stop sequence. </param>
    /// <returns>New one-stop plan. </returns>
    internal static PuloniaTaskPlan CreatePlan(string name, IEnumerable<PuloniaTaskDefinition> definitions) => new()
    {
        Name = name, Purpose = PuloniaTaskPlanPurpose.OneDragon,
        RootTask = new PuloniaTask
        {
            Name = name,
            // OneDragonOrder is 0, which means it is not added by default; the parameters are left blank, and the task default parameters are used when running.
            Children = definitions
                .Where(definition => definition.IsSoloTask && definition.OneDragonOrder > 0)
                .OrderBy(definition => definition.OneDragonOrder)
                .Select(definition => new PuloniaTask { Name = definition.DisplayName, TaskType = definition.TaskType })
                .ToList()
        }
    };
}
