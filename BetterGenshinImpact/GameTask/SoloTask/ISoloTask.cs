using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Independent Task Contract. An instance is bound to a running environment and only runs once.
/// The constructor only receives GameRuntime and services that can be parsed from DI, and all business parameters are passed in through <typeparamref name="TParam"/>.
/// </summary>
/// <typeparam name="TParam">All business parameters for this run must be JSON round-trip. </typeparam>
/// <typeparam name="TData">Additional result data; use <see cref="NoData"/> if none. </typeparam>
public interface ISoloTask<TParam, TData>
    where TParam : class, new()
    where TData : class
{
    /// <summary>
    /// Run the task. A Failed result is returned when the business fails; OperationCanceledException is thrown when canceled.
    /// </summary>
    /// <param name="param">Business parameters for this run. </param>
    /// <param name="ct">Cancellation token for this run. </param>
    /// <returns>Task result. </returns>
    Task<SoloTaskResult<TData>> RunAsync(TParam param, CancellationToken ct);
}
