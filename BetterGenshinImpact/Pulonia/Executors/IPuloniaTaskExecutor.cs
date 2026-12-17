using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// A contract for the ability to perform one or more registered Pulonia leaf tasks.
/// </summary>
public interface IPuloniaTaskExecutor
{
    /// <summary>
    /// Description of task types and parameter formats supported by the executor.
    /// </summary>
    IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

    /// <summary>
    /// Execute a node with valid parameters from the snapshot and respond with a cancellation token.
    /// </summary>
    Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct);
}
