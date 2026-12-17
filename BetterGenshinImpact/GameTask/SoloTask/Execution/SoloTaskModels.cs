using Newtonsoft.Json.Linq;
using System;

namespace BetterGenshinImpact.GameTask.SoloTask.Execution;

/// <summary>
/// The running status of independent tasks within an instance.
/// </summary>
public enum SoloTaskRunState
{
    Idle,
    Starting,
    Running,
    Stopping
}

/// <summary>
/// The reason for the end of independent tasks running in the runtime layer. See <see cref="SoloTaskRunResult.TaskResult"/> for the task’s own business results.
/// </summary>
public enum SoloTaskRunOutcome
{
    /// <summary>
    /// The run ends normally; the TaskResult is the task result when run through RunSoloTaskAsync.
    /// </summary>
    Completed,

    /// <summary>
    /// The run was canceled or the run environment stopped.
    /// </summary>
    Cancelled,

    /// <summary>
    /// An unhandled exception was thrown during operation.
    /// </summary>
    Faulted,

    /// <summary>
    /// There is already a task running on the current instance, and it was rejected this time.
    /// </summary>
    Rejected
}

/// <summary>
/// Task parameters that are fixed when creating multi-instance running requests.
/// </summary>
public sealed class SoloTaskStartDefinition
{
    /// <summary>
    /// The ID of the independent task to run.
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// Complete task parameters serialized according to SoloTaskJson convention; when empty, the parameter default value is used.
    /// </summary>
    public JObject? Parameters { get; init; }

    /// <summary>
    /// Create a launch request with an independent running identity for an instance.
    /// </summary>
    public SoloTaskStartRequest CreateRequest()
    {
        return new SoloTaskStartRequest
        {
            RunId = Guid.NewGuid(),
            TaskId = TaskId,
            Parameters = Parameters is null ? null : (JObject)Parameters.DeepClone()
        };
    }
}

/// <summary>
/// An independent task launch request sent to the target instance.
/// </summary>
public sealed class SoloTaskStartRequest
{
    /// <summary>
    /// Globally unique identifier for this run, used to start and stop idempotence.
    /// </summary>
    public Guid RunId { get; init; }

    /// <summary>
    /// The ID of the independent task to run.
    /// </summary>
    public string TaskId { get; init; } = string.Empty;

    /// <summary>
    /// Complete task parameters serialized according to SoloTaskJson convention; when empty, the parameter default value is used.
    /// </summary>
    public JObject? Parameters { get; init; }
}

/// <summary>
/// A request to stop a target instance from running a specified independent task.
/// </summary>
public sealed class SoloTaskStopRequest
{
    /// <summary>
    /// Identification of the run that needs to be stopped.
    /// </summary>
    public Guid RunId { get; init; }
}

/// <summary>
/// An immutable snapshot of the current independent task state of an instance.
/// </summary>
public sealed class SoloTaskStatusSnapshot
{
    /// <summary>
    /// A monotonically increasing version of the state within the current process, used to reject old states arriving out of order.
    /// </summary>
    public long Version { get; init; }

    /// <summary>
    /// Current running ID; null when idle.
    /// </summary>
    public Guid? RunId { get; init; }

    /// <summary>
    /// Current task ID; null when idle.
    /// </summary>
    public string? TaskId { get; init; }

    /// <summary>
    /// Current running status.
    /// </summary>
    public SoloTaskRunState State { get; init; }

    /// <summary>
    /// A brief error message for the most recent failed run.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Whether the current instance is still occupied by an independent task.
    /// </summary>
    public bool IsActive => State != SoloTaskRunState.Idle && RunId is not null && TaskId is not null;

    /// <summary>
    /// Create an idle state snapshot.
    /// </summary>
    public static SoloTaskStatusSnapshot Idle(string? errorMessage = null, long version = 0)
    {
        return new SoloTaskStatusSnapshot
        {
            Version = version,
            State = SoloTaskRunState.Idle,
            ErrorMessage = errorMessage
        };
    }
}

/// <summary>
/// Independent tasks start or stop the processing results of the request.
/// </summary>
public sealed class SoloTaskOperationResponse
{
    /// <summary>
    /// Whether the request has been accepted by the target instance.
    /// </summary>
    public bool Accepted { get; init; }

    /// <summary>
    /// The target instance status after request processing.
    /// </summary>
    public SoloTaskStatusSnapshot Status { get; init; } = SoloTaskStatusSnapshot.Idle();

    /// <summary>
    /// The reason for the UI to display when the request is rejected.
    /// </summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Event parameters when the status of an independent task changes.
/// </summary>
public sealed class SoloTaskStatusChangedEventArgs(SoloTaskStatusSnapshot status) : EventArgs
{
    /// <summary>
    /// A snapshot of the changed state.
    /// </summary>
    public SoloTaskStatusSnapshot Status { get; } = status;
}

/// <summary>
/// Event parameters when an independent task is completed, canceled, failed, or rejected by the execution layer.
/// </summary>
public sealed class SoloTaskRunCompletedEventArgs(
    Guid runId,
    string taskId,
    SoloTaskRunResult result) : EventArgs
{
    /// <summary>
    /// Unique identifier of the completed run.
    /// </summary>
    public Guid RunId { get; } = runId;

    /// <summary>
    /// Completed task ID.
    /// </summary>
    public string TaskId { get; } = taskId;

    /// <summary>
    /// A clear reason for ending this run.
    /// </summary>
    public SoloTaskRunResult Result { get; } = result;
}

/// <summary>
/// The result of an independent run returned by TaskRunner.
/// </summary>
public sealed class SoloTaskRunResult
{
    /// <summary>
    /// Reason for ending the runtime layer.
    /// </summary>
    public SoloTaskRunOutcome Outcome { get; init; }

    /// <summary>
    /// The reason for cancellation, exception, or rejection; the reason for failure when the task returns a failed result.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// The result of the task itself; only has a value if run via RunSoloTaskAsync and the end reason is Completed.
    /// </summary>
    public ISoloTaskResult? TaskResult { get; init; }
}
