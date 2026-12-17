using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Call helper methods for independent tasks.
/// </summary>
public static class SoloTaskExtensions
{
    /// <summary>
    /// Run the task and convert the <see cref="SoloTaskAbortException"/> thrown inside the task into the result.
    /// Entries that need to get clear results (TaskRunner, task plan, task internal composition) use it; entries that need to retain the old "normal end" exception semantics call RunAsync directly.
    /// </summary>
    /// <param name="task">The task to run. </param>
    /// <param name="param">Business parameters for this run. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Task result. </returns>
    public static async Task<SoloTaskResult<TData>> ExecuteAsync<TParam, TData>(
        this ISoloTask<TParam, TData> task, TParam param, CancellationToken ct)
        where TParam : class, new()
        where TData : class
    {
        try
        {
            return await task.RunAsync(param, ct);
        }
        catch (SoloTaskAbortException e)
        {
            return e.Result;
        }
    }
}
