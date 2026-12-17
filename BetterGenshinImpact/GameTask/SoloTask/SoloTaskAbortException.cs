using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// End the mission early and with clear results deep inside the mission.
/// Inherit <see cref="NormalEndException"/>: The old entrance (JS, old one-stop service, scheduler) that directly calls RunAsync maintains the original "normal end" semantics;
/// When run through <see cref="SoloTaskExtensions.ExecuteAsync{TParam,TData}"/>, TaskRunner or task scheduler, it will be converted into task results.
/// </summary>
/// <param name="result">The final result of the mission. </param>
public sealed class SoloTaskAbortException(SoloTaskResult result) : NormalEndException(result.Message)
{
    /// <summary>
    /// The end result of the task.
    /// </summary>
    public SoloTaskResult Result { get; } = result;
}
