using System;
using System.Diagnostics.CodeAnalysis;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// A subtask of physical plan scheduling: whether to participate in this plan, and the parameters passed to the task.
/// Fields determined by the stamina schedule such as resin usage are overridden at runtime, and the values ​​saved here are only used as a source for the rest of the settings.
/// </summary>
/// <typeparam name="TParam">The parameter type of the subtask. </typeparam>
public sealed class ResinPlanSubTask<TParam> where TParam : class, new()
{
    /// <summary> Create a default value when the parameter is missing; use the no-argument constructor of the parameter class when it is null. Deserialization uses no-parameter construction, and parameters in JSON take precedence. </summary>
    private readonly Func<TParam>? _createDefault;

    /// <summary>Subtask parameters; the default value is created only when it is read for the first time to avoid repeated construction during deserialization. </summary>
    private TParam? _param;

    /// <summary>A subtask that uses parameter class defaults; deserialization uses this construct. </summary>
    public ResinPlanSubTask()
    {
    }

    /// <summary>Specify the default parameters in the physical plan. For example, the leader will only attack once by default. </summary>
    /// <param name="createDefault">Create default parameters. </param>
    public ResinPlanSubTask(Func<TParam> createDefault) => _createDefault = createDefault;

    /// <summary> Whether to perform this task in the physical plan. </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Subtask parameters; fallback to default value when JSON is null. </summary>
    [AllowNull]
    public TParam Param
    {
        get => _param ??= _createDefault?.Invoke() ?? new TParam();
        set => _param = value;
    }
}
