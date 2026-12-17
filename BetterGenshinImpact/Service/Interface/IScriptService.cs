using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.Service.Interface;

public interface IScriptService
{
    /// <summary>
    /// Use the running environment and cancellation token of the top-level task to execute the configuration group project.
    /// </summary>
    /// <param name="runtime">The running environment used by the top-level task </param>
    /// <param name="projectList">Items to be executed</param>
    /// <param name="groupName">Configuration group name</param>
    /// Cancellation token </param> of the top-level task to which <param name="ct"> belongs
    Task RunMulti(GameRuntime runtime, IEnumerable<ScriptGroupProject> projectList, string? groupName, CancellationToken ct);
}
