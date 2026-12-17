using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.SoloTask.Execution;

/// <summary>
/// Manages the only independent task running that is allowed to exist in the current BetterGI process.
/// </summary>
public sealed class SoloTaskExecutionService
{
    /// <summary>
    /// The entrance to actually run a task request, the test can be replaced with a controllable executor.
    /// </summary>
    private readonly Func<SoloTaskStartRequest, CancellationToken, Action, Task<SoloTaskRunResult>> _taskExecutor;

    /// <summary>
    /// Independent task registry, used to verify requests and display task names; can be empty during test construction.
    /// </summary>
    private readonly SoloTaskRegistry? _registry;

    /// <summary>
    /// Run coordinator log.
    /// </summary>
    private readonly ILogger<SoloTaskExecutionService> _logger;

    /// <summary>
    /// Protection active run and recent run identification.
    /// </summary>
    private readonly object _syncRoot = new();

    /// <summary>
    /// Independent tasks occupied by the current instance run.
    /// </summary>
    private ActiveRun? _activeRun;

    /// <summary>
    /// The most recently completed run ID, used to maintain idempotence on late repeated stop requests.
    /// </summary>
    private Guid? _lastCompletedRunId;

    /// <summary>
    /// The most recent state version and optional errors are also retained when idle, ensuring that query results are not regressed.
    /// </summary>
    private SoloTaskStatusSnapshot _idleStatus = SoloTaskStatusSnapshot.Idle();

    /// <summary>
    /// The monotonic version number of the independent task state of this process.
    /// </summary>
    private long _statusVersion;

    /// <summary>
    /// Triggered when the status of the independent task of the current instance changes.
    /// </summary>
    public event EventHandler<SoloTaskStatusChangedEventArgs>? StatusChanged;

    /// <summary>
    /// A run is triggered after the execution layer completes cleanup and distinguishes between normal completion, cancellation, failure, and rejection.
    /// </summary>
    public event EventHandler<SoloTaskRunCompletedEventArgs>? RunCompleted;

    /// <summary>
    /// Create an in-process independent task coordinator using a real task registry.
    /// </summary>
    /// <param name="registry">Independent task registry. </param>
    /// <param name="configService">Configuration service; reads the latest configuration on the disk when the task starts, so that multiple instances can share the same configuration file. </param>
    /// <param name="logger">Log. </param>
    public SoloTaskExecutionService(
        SoloTaskRegistry registry,
        IConfigService configService,
        ILogger<SoloTaskExecutionService> logger)
    {
        _registry = registry;
        _logger = logger;
        _taskExecutor = (request, cancellationToken, markRunning) =>
        {
            // The request carries complete parameters; by default, the default parameter values ​​are used.
            var descriptor = registry.Get(request.TaskId);
            var param = request.Parameters is null
                ? descriptor.CreateDefaultParam()
                : descriptor.DeserializeParam(request.Parameters.ToString());
            return new TaskRunner().RunSoloTaskAsync(descriptor, param, markRunning, configService.Read(),
                cancellationToken);
        };
    }

    /// <summary>
    /// Create a coordinator using a controllable task executor for use by state machine unit tests.
    /// </summary>
    internal SoloTaskExecutionService(
        Func<SoloTaskStartRequest, CancellationToken, Action, Task<SoloTaskRunResult>> taskExecutor,
        ILogger<SoloTaskExecutionService> logger)
    {
        _taskExecutor = taskExecutor;
        _logger = logger;
    }

    /// <summary>
    /// Returns a consistent snapshot of the independent task state of the current instance.
    /// </summary>
    public SoloTaskStatusSnapshot GetStatus()
    {
        lock (_syncRoot)
        {
            return _activeRun?.Status ?? _idleStatus;
        }
    }

    /// <summary>
    /// Atoms occupy the current instance and start independent tasks in the background.
    /// </summary>
    public Task<SoloTaskOperationResponse> StartAsync(SoloTaskStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ActiveRun run;
        SoloTaskStatusSnapshot status;
        lock (_syncRoot)
        {
            if (_activeRun is { } active)
            {
                if (active.Request.RunId == request.RunId)
                {
                    return Task.FromResult(Accept(active.Status));
                }

                return Task.FromResult(Reject(
                    active.Status,
                    $"The current instance is running '{GetDisplayName(active.Request.TaskId)}'"));
            }

            if (request.RunId == Guid.Empty)
            {
                return Task.FromResult(Reject(_idleStatus, "The independent task running ID cannot be empty"));
            }

            if (_registry is not null && !_registry.TryGet(request.TaskId, out _))
            {
                return Task.FromResult(Reject(_idleStatus, $"Unregistered independent tasks {request.TaskId}"));
            }

            status = CreateStatus(request, SoloTaskRunState.Starting);
            run = new ActiveRun(request, status);
            _activeRun = run;
        }

        RaiseStatusChanged(status);
        _ = ExecuteAsync(run);
        return Task.FromResult(Accept(status));
    }

    /// <summary>
    /// Stops only the current independent task matching the run ID.
    /// </summary>
    public Task<SoloTaskOperationResponse> StopAsync(SoloTaskStopRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CancellationTokenSource? cancellation = null;
        SoloTaskStatusSnapshot status;
        lock (_syncRoot)
        {
            if (_activeRun is null)
            {
                return Task.FromResult(request.RunId == _lastCompletedRunId
                    ? Accept(_idleStatus)
                    : Reject(_idleStatus, "The target run has ended or does not exist"));
            }

            if (_activeRun.Request.RunId != request.RunId)
            {
                return Task.FromResult(Reject(_activeRun.Status, "The target operation has changed, please refresh the instance status"));
            }

            if (_activeRun.Status.State == SoloTaskRunState.Stopping)
            {
                return Task.FromResult(Accept(_activeRun.Status));
            }

            status = CreateStatus(_activeRun.Request, SoloTaskRunState.Stopping);
            _activeRun.Status = status;
            cancellation = _activeRun.Cancellation;
        }

        RaiseStatusChanged(status);
        TryCancel(cancellation);
        return Task.FromResult(Accept(status));
    }

    /// <summary>
    /// Execute the tasks that have successfully occupied the instance and release the instance after all cleanup is completed.
    /// </summary>
    private async Task ExecuteAsync(ActiveRun run)
    {
        SoloTaskRunResult result;
        try
        {
            result = await _taskExecutor(
                run.Request,
                run.Cancellation.Token,
                () => MarkRunning(run));
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "An unhandled exception occurred in the multi-instance independent task running coordinator");
            result = new SoloTaskRunResult
            {
                Outcome = SoloTaskRunOutcome.Faulted,
                ErrorMessage = exception.GetBaseException().Message
            };
        }

        Complete(run, result);
    }

    /// <summary>
    /// After the game running environment is prepared, switch the starting status to running.
    /// </summary>
    private void MarkRunning(ActiveRun run)
    {
        SoloTaskStatusSnapshot? changedStatus = null;
        lock (_syncRoot)
        {
            if (ReferenceEquals(_activeRun, run)
                && run.Status.State == SoloTaskRunState.Starting)
            {
                changedStatus = CreateStatus(run.Request, SoloTaskRunState.Running);
                run.Status = changedStatus;
            }
        }

        if (changedStatus is not null)
        {
            RaiseStatusChanged(changedStatus);
        }
    }

    /// <summary>
    /// Publish the final state and release this round's cancellation token and instance occupation. When the task returns a failure result, the reason is also written into the idle state for interface prompts.
    /// </summary>
    private void Complete(ActiveRun run, SoloTaskRunResult result)
    {
        SoloTaskStatusSnapshot? idleStatus = null;
        var errorMessage = result.Outcome is SoloTaskRunOutcome.Faulted or SoloTaskRunOutcome.Rejected
                           || result.TaskResult is { Kind: SoloTaskResultKind.Failed }
            ? result.ErrorMessage ?? result.TaskResult?.Message
            : null;
        lock (_syncRoot)
        {
            if (ReferenceEquals(_activeRun, run))
            {
                _activeRun = null;
                _lastCompletedRunId = run.Request.RunId;
                idleStatus = SoloTaskStatusSnapshot.Idle(errorMessage, ++_statusVersion);
                _idleStatus = idleStatus;
            }
        }

        run.Cancellation.Dispose();
        if (idleStatus is not null)
        {
            RaiseStatusChanged(idleStatus);
            RaiseRunCompleted(run.Request, result);
        }
    }

    /// <summary>
    /// Returns the task display name; returns the ID if the test construct has no registry.
    /// </summary>
    private string GetDisplayName(string taskId) => _registry?.GetDisplayName(taskId) ?? taskId;

    /// <summary>
    /// Create a snapshot of the task state that is still occupying the instance.
    /// </summary>
    private SoloTaskStatusSnapshot CreateStatus(
        SoloTaskStartRequest request,
        SoloTaskRunState state)
    {
        return new SoloTaskStatusSnapshot
        {
            Version = ++_statusVersion,
            RunId = request.RunId,
            TaskId = request.TaskId,
            State = state
        };
    }

    /// <summary>
    /// Create a unified response that accepts the action.
    /// </summary>
    private static SoloTaskOperationResponse Accept(SoloTaskStatusSnapshot status)
    {
        return new SoloTaskOperationResponse { Accepted = true, Status = status };
    }

    /// <summary>
    /// Create a unified response to deny the action.
    /// </summary>
    private static SoloTaskOperationResponse Reject(SoloTaskStatusSnapshot status, string message)
    {
        return new SoloTaskOperationResponse
        {
            Accepted = false,
            Status = status,
            ErrorMessage = message
        };
    }

    /// <summary>
    /// A best-effort cancellation of the run allows the task to finish exactly and release the CTS's concurrency.
    /// </summary>
    private static void TryCancel(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run has completed and resources have been released without needing to be canceled again.
        }
    }

    /// <summary>
    /// Safely publish status changes to avoid UI subscriber exceptions that disrupt task cleanup.
    /// </summary>
    private void RaiseStatusChanged(SoloTaskStatusSnapshot status)
    {
        try
        {
            StatusChanged?.Invoke(this, new SoloTaskStatusChangedEventArgs(status));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to publish independent task status changes");
        }
    }

    /// <summary>
    /// Safely publish the running end event, and subscriber exceptions cannot destroy the background execution thread.
    /// </summary>
    private void RaiseRunCompleted(SoloTaskStartRequest request, SoloTaskRunResult result)
    {
        try
        {
            RunCompleted?.Invoke(
                this,
                new SoloTaskRunCompletedEventArgs(request.RunId, request.TaskId, result));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to publish independent task end event");
        }
    }

    /// <summary>
    /// The mutable runtime context of an active independent task in the current instance.
    /// </summary>
    private sealed class ActiveRun(SoloTaskStartRequest request, SoloTaskStatusSnapshot status)
    {
        /// <summary>
        /// Immutable start request for this round.
        /// </summary>
        public SoloTaskStartRequest Request { get; } = request;

        /// <summary>
        /// Cancellation token source that only belongs to this run.
        /// </summary>
        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>
        /// The current status snapshot released to the outside world.
        /// </summary>
        public SoloTaskStatusSnapshot Status { get; set; } = status;
    }
}
