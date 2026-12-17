using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.Common.StateMachine;

using static TaskControl;

/// <summary>
/// Status handler base result.
/// </summary>
public enum StateHandlerStatus
{
    Success,
    Wait,
    Retry,
    Fail
}

/// <summary>
/// The state handler returns a result that determines how the state machine handles the current state.
/// You can use SuccessTo to specify the adjacency states allowed to be reached by this action.
/// </summary>
public readonly struct StateHandlerResult
{
    private StateHandlerResult(StateHandlerStatus status, IReadOnlyList<Enum> targetStates)
    {
        Status = status;
        TargetStates = targetStates;
    }

    /// <summary>
    /// Basic processing results.
    /// </summary>
    public StateHandlerStatus Status { get; }

    /// <summary>
    /// The set of target states that this action is allowed to reach.
    /// An empty set means using all adjacency states of the current state.
    /// </summary>
    public IReadOnlyList<Enum> TargetStates { get; }

    public static StateHandlerResult Success { get; } = Create(StateHandlerStatus.Success);

    public static StateHandlerResult Wait { get; } = Create(StateHandlerStatus.Wait);

    public static StateHandlerResult Retry { get; } = Create(StateHandlerStatus.Retry);

    public static StateHandlerResult Fail { get; } = Create(StateHandlerStatus.Fail);

    /// <summary>
    /// Creates a success result and narrows the target to the specified adjacency state in the current state diagram.
    /// </summary>
    public static StateHandlerResult SuccessTo<TState>(params TState[] targetStates)
        where TState : struct, Enum
    {
        if (targetStates == null || targetStates.Length == 0)
        {
            throw new ArgumentException("SuccessTo requires at least one target state", nameof(targetStates));
        }

        var distinctTargets = targetStates
            .Cast<Enum>()
            .Distinct()
            .ToArray();
        return new StateHandlerResult(StateHandlerStatus.Success, Array.AsReadOnly(distinctTargets));
    }

    private static StateHandlerResult Create(StateHandlerStatus status)
    {
        return new StateHandlerResult(status, Array.Empty<Enum>());
    }
}

/// <summary>
/// state handler delegate
/// </summary>
public delegate Task<StateHandlerResult> StateHandlerDelegate<in TContext>(TContext context);

/// <summary>
/// Status detector flag. The detector method signature must be bool Method(ImageRegion ra).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StateDetectorAttribute(object state) : Attribute
{
    public object State { get; } = state;

    /// <summary>
    /// Detection order, the smaller the value, the first it is detected.
    /// </summary>
    public int Order { get; set; }
}

/// <summary>
/// Status handler tag. The handler method signature must be Task&lt;StateHandlerResult&gt; Method(TContext context).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class StateHandlerAttribute(object state) : Attribute
{
    public object State { get; } = state;

    /// <summary>
    /// The upper limit of retries in the current state. If not set, the state machine default value is used.
    /// </summary>
    public int RetryTimes { get; set; } = -1;

    /// <summary>
    /// The upper limit of retry time for the current state (in milliseconds), mutually exclusive with RetryTimes.
    /// </summary>
    public int RetryTimeout { get; set; } = -1;

    /// <summary>
    /// The next loop interval (in milliseconds) after the current state triggers a retry.
    /// </summary>
    public int RetryInterval { get; set; } = -1;

    /// <summary>
    /// After the current state Handler returns Success, how long the source state remains visible before triggering the current state retry (milliseconds).
    /// </summary>
    public int TransitionTimeout { get; set; } = -1;
}

/// <summary>
/// Unknown status handler flag. The handler method signature must be Task&lt;StateHandlerResult&gt; Method(TContext context).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UnknownStateHandlerAttribute : Attribute
{
}

/// <summary>
/// Finite state machine base class
/// 
/// Why use state machines:
/// - Game automation involves a lot of interface switching, and traditional if-else is difficult to maintain
/// - The state machine abstracts each interface into a state, and the state transition relationship is clear and traceable
/// - Closed-loop confirmation mechanism ensures that the operation actually takes effect, rather than blindly clicking
/// 
/// Why use registration mode:
/// - Separate "state diagram" from "state processing logic" to facilitate modification and debugging
/// - The state diagram is defined in one place to avoid being scattered throughout the code and making it difficult to maintain.
/// - Detector registration enables the state machine to automatically select the optimal detection strategy
/// 
/// Why Handler returns StateHandlerResult:
/// - The state machine needs to know the operation results to decide the next action
/// - Success/Wait/Retry/Fail four results cover all scenarios
/// - The state machine handles waiting and retry logic uniformly, and the Handler only focuses on the operation itself.
/// 
/// For detailed usage documentation, see StateMachine/README.md
/// </summary>
public abstract class StateMachineBase<TState, TContext> where TState : struct, Enum
{
    private enum StateTransitionWaitStatus
    {
        ReachedTarget,
        RetryCurrentState,
        IntermediateTimeout
    }

    private readonly struct StateTransitionWaitResult(StateTransitionWaitStatus status, TState state = default)
    {
        public StateTransitionWaitStatus Status { get; } = status;

        public TState State { get; } = state;
    }

    /// <summary>
    /// Implemented by subclasses to provide Logger
    /// </summary>
    protected abstract ILogger Logger { get; }

    /// <summary>
    /// The running environment to which the state machine belongs, only use it for state detection screenshots and loop waiting.
    /// </summary>
    private readonly GameRuntime _runtime;

    protected CancellationToken _ct;

    /// <summary>
    /// Create a state machine bound to a specified runtime environment
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    protected StateMachineBase(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Current status
    /// </summary>
    public TState CurrentState { get; protected set; }

    /// <summary>
    /// The accumulated number of retries for the current status. It is 0 when the current state Handler is first executed.
    /// </summary>
    protected int CurrentStateRetryCount { get; private set; }

    /// <summary>
    /// The maximum number of retries for the current state. 0 when using time policy.
    /// </summary>
    protected int CurrentStateRetryLimit { get; private set; }

    /// <summary>
    /// Retry timeout for the current state (milliseconds). When null, it indicates the maximum number of times the current state can be used.
    /// </summary>
    protected int? CurrentStateRetryTimeout { get; private set; }

    /// <summary>
    /// Whether the current state uses a retry timeout policy.
    /// </summary>
    protected bool CurrentStateRetryUsesTimeout => CurrentStateRetryTimeout.HasValue;

    /// <summary>
    /// The next loop interval (in milliseconds) after the current state triggers a retry.
    /// </summary>
    protected int CurrentStateRetryInterval { get; private set; }

    /// <summary>
    /// After the current state Handler returns Success, how long the source state remains visible before triggering the current state retry (milliseconds).
    /// </summary>
    protected int CurrentStateTransitionTimeout { get; private set; }

    /// <summary>
    /// State handler registry
    /// </summary>
    private readonly Dictionary<TState, StateHandlerDelegate<TContext>> _stateHandlers = new();

    /// <summary>
    /// State detector registry - one detection function for each state
    /// The detection function receives the screenshot and returns true to indicate a match.
    /// </summary>
    private readonly Dictionary<TState, Func<ImageRegion, bool>> _stateDetectors = new();

    /// <summary>
    /// State adjacency table - records the next state that each state may transition to
    /// Used to optimize state detection: only detect states that the current state may reach
    /// </summary>
    private readonly Dictionary<TState, TState[]> _stateTransitions = new();

    /// <summary>
    /// State retry cap table - uses the default number of retries passed in from the running state machine when not registered
    /// </summary>
    private readonly Dictionary<TState, int> _stateRetryLimits = new();

    /// <summary>
    /// Status retry timeout table - mutually exclusive with retry limit after registration
    /// </summary>
    private readonly Dictionary<TState, int> _stateRetryTimeouts = new();

    /// <summary>
    /// State retry interval table - state machine loop interval used when not registered
    /// </summary>
    private readonly Dictionary<TState, int> _stateRetryIntervals = new();

    /// <summary>
    /// Source state hold timeout table - Use default source state hold timeout when not registered
    /// </summary>
    private readonly Dictionary<TState, int> _stateTransitionTimeouts = new();

    /// <summary>
    /// unknown state handler
    /// </summary>
    private StateHandlerDelegate<TContext>? _unknownStateHandler;

    /// <summary>
    /// Default status detection interval (milliseconds)
    /// </summary>
    protected virtual int DefaultDetectionInterval => 300;

    /// <summary>
    /// Default source state retention timeout (milliseconds)
    /// </summary>
    protected virtual int DefaultTransitionTimeout => 3000;

    /// <summary>
    /// Default intermediate state transition timeout (milliseconds)
    /// </summary>
    protected virtual int DefaultIntermediateTransitionTimeout => 120000;

    /// <summary>
    /// Default maximum number of retries
    /// </summary>
    protected virtual int DefaultMaxRetries => 3;

    /// <summary>
    /// State machine loop interval (milliseconds)
    /// </summary>
    protected virtual int StateMachineLoopInterval => 200;

    #region 状态处理器注册

    /// <summary>
    /// Register status handler
    /// </summary>
    /// <param name="state">Status</param>
    /// <param name="handler">Processor</param>
    protected void RegisterStateHandler(TState state, StateHandlerDelegate<TContext> handler)
    {
        _stateHandlers[state] = handler;
    }

    /// <summary>
    /// Register multiple state handlers
    /// </summary>
    protected void RegisterStateHandlers(params (TState state, StateHandlerDelegate<TContext> handler)[] handlers)
    {
        foreach (var (state, handler) in handlers)
        {
            _stateHandlers[state] = handler;
        }
    }

    /// <summary>
    /// Register unknown status handler (optional)
    /// Called when the Unknown state or the state of an unregistered processor is detected
    /// </summary>
    protected void RegisterUnknownStateHandler(StateHandlerDelegate<TContext> handler)
    {
        _unknownStateHandler = handler;
    }

    /// <summary>
    /// Scan methods with Attribute in the current task class and automatically register state detectors, processors and unknown state handlers.
    /// </summary>
    protected void RegisterStateMethodsByAttribute()
    {
        var methods = GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(method => !method.IsSpecialName)
            .ToArray();

        var detectorStates = new HashSet<TState>();
        var detectors = methods
            .Select(method => (method, attribute: method.GetCustomAttribute<StateDetectorAttribute>()))
            .Where(item => item.attribute != null)
            .OrderBy(item => item.attribute!.Order)
            .ThenBy(item => item.method.Name, StringComparer.Ordinal);

        foreach (var (method, attribute) in detectors)
        {
            var state = ConvertAttributeState(attribute!.State, method);
            if (!detectorStates.Add(state))
            {
                throw new InvalidOperationException($"Status {state} Multiple detectors registered");
            }

            ValidateDetectorMethod(method);
            RegisterStateDetector(state, (Func<ImageRegion, bool>)method.CreateDelegate(typeof(Func<ImageRegion, bool>), this));
        }

        var handlerStates = new HashSet<TState>();
        var handlers = methods
            .Select(method => (method, attribute: method.GetCustomAttribute<StateHandlerAttribute>()))
            .Where(item => item.attribute != null)
            .OrderBy(item => item.method.Name, StringComparer.Ordinal);

        foreach (var (method, attribute) in handlers)
        {
            var state = ConvertAttributeState(attribute!.State, method);
            if (!handlerStates.Add(state))
            {
                throw new InvalidOperationException($"Status {state} Multiple processors registered");
            }

            ValidateHandlerMethod(method);
            RegisterStateHandler(state, (StateHandlerDelegate<TContext>)method.CreateDelegate(typeof(StateHandlerDelegate<TContext>), this));
            RegisterHandlerOptions(state, attribute, method);
        }

        var unknownHandlers = methods
            .Where(method => method.GetCustomAttribute<UnknownStateHandlerAttribute>() != null)
            .ToArray();
        if (unknownHandlers.Length > 1)
        {
            throw new InvalidOperationException("Only one unknown state handler can be registered");
        }

        if (unknownHandlers.Length == 1)
        {
            var method = unknownHandlers[0];
            ValidateHandlerMethod(method);
            RegisterUnknownStateHandler((StateHandlerDelegate<TContext>)method.CreateDelegate(typeof(StateHandlerDelegate<TContext>), this));
        }
    }

    private static TState ConvertAttributeState(object state, MethodInfo method)
    {
        if (state is TState typedState)
        {
            return typedState;
        }

        if (state == null)
        {
            throw new InvalidOperationException($"The status of method {method.Name} cannot be empty");
        }

        var stateTypeName = state.GetType().Name;
        throw new InvalidOperationException($"Method {method.Name}'s state type {stateTypeName} does not match state machine state type {typeof(TState).Name}");
    }

    private static void ValidateDetectorMethod(MethodInfo method)
    {
        var parameters = method.GetParameters();
        if (method.ReturnType != typeof(bool) ||
            parameters.Length != 1 ||
            parameters[0].ParameterType != typeof(ImageRegion))
        {
            throw new InvalidOperationException($"The signature of state detector {method.Name} must be bool {method.Name}(ImageRegion ra)");
        }
    }

    private static void ValidateHandlerMethod(MethodInfo method)
    {
        var parameters = method.GetParameters();
        if (method.ReturnType != typeof(Task<StateHandlerResult>) ||
            parameters.Length != 1 ||
            parameters[0].ParameterType != typeof(TContext))
        {
            throw new InvalidOperationException($"The signature of state handler {method.Name} must be Task<StateHandlerResult> {method.Name}({typeof(TContext).Name} context)");
        }
    }

    private void RegisterHandlerOptions(TState state, StateHandlerAttribute attribute, MethodInfo method)
    {
        if (attribute.RetryTimes == 0)
        {
            throw new InvalidOperationException($"RetryTimes for state handler {method.Name} must be greater than 0");
        }

        if (attribute.RetryTimeout == 0)
        {
            throw new InvalidOperationException($"RetryTimeout for state handler {method.Name} must be greater than 0");
        }

        if (attribute.RetryTimes > 0 && attribute.RetryTimeout > 0)
        {
            throw new InvalidOperationException($"State handler {method.Name} cannot set both RetryTimes and RetryTimeout at the same time");
        }

        if (attribute.RetryTimes > 0)
        {
            RegisterStateRetryLimit(state, attribute.RetryTimes);
        }

        if (attribute.RetryTimeout > 0)
        {
            RegisterStateRetryTimeout(state, attribute.RetryTimeout);
        }

        if (attribute.RetryInterval == 0)
        {
            throw new InvalidOperationException($"The RetryInterval of state handler {method.Name} must be greater than 0");
        }

        if (attribute.RetryInterval > 0)
        {
            RegisterStateRetryInterval(state, attribute.RetryInterval);
        }

        if (attribute.TransitionTimeout == 0)
        {
            throw new InvalidOperationException($"TransitionTimeout for state handler {method.Name} must be greater than 0");
        }

        if (attribute.TransitionTimeout > 0)
        {
            RegisterStateTransitionTimeout(state, attribute.TransitionTimeout);
        }
    }

    #endregion

    #region 状态转换注册【推荐 - 有限状态机核心】

    /// <summary>
    /// Registration status transition relationship [recommended]
    /// This is the core of a finite state machine - defining the next state each state may transition to
    /// 
    /// Advantages:
    /// 1. Status detection only detects adjacency status, greatly improving performance.
    /// 2. The status process is clearly visible and easy to maintain.
    /// 3. Automatically exclude impossible state transitions
    /// </summary>
    /// <param name="fromState">Source status</param>
    /// <param name="toStates">Array of possible target states (adjacency states) </param>
    protected void RegisterStateTransition(TState fromState, params TState[] toStates)
    {
        ValidateStateTransition(fromState, toStates);
        _stateTransitions[fromState] = toStates;
    }

    /// <summary>
    /// Batch registration status transition relationship [recommended]
    /// </summary>
    protected void RegisterStateTransitions(params (TState from, TState[] to)[] transitions)
    {
        foreach (var (from, to) in transitions)
        {
            RegisterStateTransition(from, to);
        }
    }

    private static void ValidateStateTransition(TState fromState, TState[] toStates)
    {
        if (toStates == null || toStates.Length == 0)
        {
            throw new InvalidOperationException($"State {fromState} At least one adjacency state must be registered; if this is the end node, do not register a state transfer");
        }

        if (toStates.Any(state => EqualityComparer<TState>.Default.Equals(state, fromState)))
        {
            throw new InvalidOperationException($"The adjacency state of state {fromState} cannot contain itself");
        }
    }

    /// <summary>
    /// Get a list of states that the current state may transition to
    /// If not registered, return null (indicating that all states need to be detected)
    /// </summary>
    protected TState[]? GetPossibleNextStates()
    {
        return _stateTransitions.TryGetValue(CurrentState, out var states) ? states : null;
    }

    #endregion

    #region 状态重试上限注册

    /// <summary>
    /// Register the retry limit of the specified state, which is used to override the default number of retries passed in when the state machine is running.
    /// </summary>
    protected void RegisterStateRetryLimit(TState state, int maxRetries)
    {
        if (maxRetries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRetries), "Status retry limit must be greater than 0");
        }

        _stateRetryLimits[state] = maxRetries;
        _stateRetryTimeouts.Remove(state);
    }

    /// <summary>
    /// Retry limit for batch registration of specified status
    /// </summary>
    protected void RegisterStateRetryLimits(params (TState state, int maxRetries)[] retryLimits)
    {
        foreach (var (state, maxRetries) in retryLimits)
        {
            RegisterStateRetryLimit(state, maxRetries);
        }
    }

    private int GetMaxRetriesForState(TState state, int defaultMaxRetries)
    {
        return _stateRetryLimits.TryGetValue(state, out var maxRetries) ? maxRetries : defaultMaxRetries;
    }

    /// <summary>
    /// Register the retry timeout for the specified state, which is used to replace the upper limit of times.
    /// </summary>
    protected void RegisterStateRetryTimeout(TState state, int timeoutMs)
    {
        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), "Status retry timeout must be greater than 0");
        }

        _stateRetryTimeouts[state] = timeoutMs;
        _stateRetryLimits.Remove(state);
    }

    /// <summary>
    /// Retry timeout for batch registration of specified status
    /// </summary>
    protected void RegisterStateRetryTimeouts(params (TState state, int timeoutMs)[] retryTimeouts)
    {
        foreach (var (state, timeoutMs) in retryTimeouts)
        {
            RegisterStateRetryTimeout(state, timeoutMs);
        }
    }

    /// <summary>
    /// Register the next loop interval after the specified state triggers retry. Use StateMachineLoopInterval when not registered.
    /// </summary>
    protected void RegisterStateRetryInterval(TState state, int intervalMs)
    {
        if (intervalMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalMs), "Status retry interval must be greater than 0");
        }

        _stateRetryIntervals[state] = intervalMs;
    }

    /// <summary>
    /// After registering the specified status Handler and returning Success, how long will the source status remain visible before the current status retry is triggered.
    /// </summary>
    protected void RegisterStateTransitionTimeout(TState state, int timeoutMs)
    {
        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), "The source status retention timeout must be greater than 0");
        }

        _stateTransitionTimeouts[state] = timeoutMs;
    }

    private (bool useTimeout, int value) GetRetryPolicyForState(TState state, int defaultMaxRetries)
    {
        if (_stateRetryTimeouts.TryGetValue(state, out var timeoutMs))
        {
            return (true, timeoutMs);
        }

        return (false, GetMaxRetriesForState(state, defaultMaxRetries));
    }

    private int GetRetryIntervalForState(TState state)
    {
        return _stateRetryIntervals.TryGetValue(state, out var intervalMs) ? intervalMs : StateMachineLoopInterval;
    }

    private int GetTransitionTimeoutForState(TState state)
    {
        return _stateTransitionTimeouts.TryGetValue(state, out var timeoutMs) ? timeoutMs : DefaultTransitionTimeout;
    }

    private void RecordStateRetry(string reason, (bool useTimeout, int value) retryPolicy, Stopwatch stateRetryStopwatch)
    {
        CurrentStateRetryCount++;

        if (retryPolicy.useTimeout)
        {
            var elapsedMilliseconds = stateRetryStopwatch.ElapsedMilliseconds;
            if (elapsedMilliseconds >= retryPolicy.value)
            {
                Logger.LogError("Status {State} {Reason}, the retry timeout reaches the upper limit {Max} ms, and it turns to failure.",
                    CurrentState, reason, retryPolicy.value);
                throw new InvalidOperationException($"Status {CurrentState} Retry timeout reached upper limit {retryPolicy.value} ms");
            }

            Logger.LogWarning("状态 {State} {Reason}，将在重试超时窗口内继续重试（第 {Count} 次，已用 {Elapsed}/{Max} ms）",
                CurrentState, reason, CurrentStateRetryCount, elapsedMilliseconds, retryPolicy.value);
            return;
        }

        if (CurrentStateRetryCount >= retryPolicy.value)
        {
            Logger.LogError("Status {State} {Reason}, the number of retries reaches the upper limit {Max}, and it turns to failure.",
                CurrentState, reason, retryPolicy.value);
            throw new InvalidOperationException($"Status {CurrentState} The number of retries reached the upper limit {retryPolicy.value}");
        }

        Logger.LogWarning("状态 {State} {Reason}，将重试当前状态（第 {Count}/{Max} 次）",
            CurrentState, reason, CurrentStateRetryCount, retryPolicy.value);
    }

    #endregion

    #region 状态机运行

    /// <summary>
    /// Initialize state machine
    /// </summary>
    protected void Initialize(CancellationToken ct, TState initialState = default)
    {
        _ct = ct;
        CurrentState = initialState;
    }

    /// <summary>
    /// Run the state machine until any target state is reached
    /// This is the core method, encapsulating switch-case logic
    /// </summary>
    /// <param name="context">Context object</param>
    /// <param name="targetStates">Target state (stop when reaching any one) </param>
    /// <param name="maxIterations">Maximum number of iterations (to prevent infinite loops) </param>
    /// <param name="maxRetries">The default maximum number of retries for a single state, which can be overridden by RegisterStateRetryLimit for the specified state </param>
    /// <exception cref="InvalidOperationException">Handler throws </exception> when it returns Fail, the retry exceeds the limit, the intermediate state waits for timeout, or the maximum number of iterations is reached.
    protected async Task RunStateMachineUntil(TContext context, TState[] targetStates, int maxIterations = 1000, int maxRetries = 5)
    {
        Logger.LogInformation("========== State machine starts, target state: {Targets} ==========",
            string.Join(", ", targetStates));

        CurrentStateRetryCount = 0;
        CurrentStateRetryLimit = maxRetries;
        CurrentStateRetryTimeout = null;
        CurrentStateRetryInterval = StateMachineLoopInterval;
        CurrentStateTransitionTimeout = DefaultTransitionTimeout;
        TState lastRetryState = default;
        var stateRetryStopwatch = Stopwatch.StartNew();

        for (int iteration = 0; iteration < maxIterations; iteration++)
        {
            _ct.ThrowIfCancellationRequested();

            // Check the current actual status
            RefreshCurrentState();

            // Reset retry count on status change
            if (!EqualityComparer<TState>.Default.Equals(CurrentState, lastRetryState))
            {
                CurrentStateRetryCount = 0;
                lastRetryState = CurrentState;
                stateRetryStopwatch.Restart();
            }

            // Check whether the target state is reached
            if (targetStates.Contains(CurrentState))
            {
                Logger.LogInformation("========== The state machine is completed and reaches the target state: {State} ==========", CurrentState);
                return;
            }

            Logger.LogDebug("State machine iteration {Iteration}, current state: {State}", iteration, CurrentState);
            var retryPolicy = GetRetryPolicyForState(CurrentState, maxRetries);
            var retryInterval = GetRetryIntervalForState(CurrentState);
            var transitionTimeout = GetTransitionTimeoutForState(CurrentState);
            CurrentStateRetryLimit = retryPolicy.useTimeout ? 0 : retryPolicy.value;
            CurrentStateRetryTimeout = retryPolicy.useTimeout ? retryPolicy.value : null;
            CurrentStateRetryInterval = retryInterval;
            CurrentStateTransitionTimeout = transitionTimeout;
            var nextLoopInterval = StateMachineLoopInterval;

            // Execution status handler
            if (_stateHandlers.TryGetValue(CurrentState, out var handler))
            {
                var result = await handler(context);

                switch (result.Status)
                {
                    case StateHandlerStatus.Success:
                        // Success: Wait for the specified target state, or all adjacency states of the current state.
                        var transitionResult = result.TargetStates.Count > 0
                            ? await WaitStateTransitionTo(result.TargetStates, transitionTimeout)
                            : await WaitNextStateTransition(transitionTimeout);
                        switch (transitionResult.Status)
                        {
                            case StateTransitionWaitStatus.ReachedTarget:
                                CurrentStateRetryCount = 0; // Reset retry count after successful conversion
                                stateRetryStopwatch.Restart();
                                break;

                            case StateTransitionWaitStatus.RetryCurrentState:
                                RecordStateRetry("The source state remains visible, triggering a retry in the current state", retryPolicy, stateRetryStopwatch);
                                nextLoopInterval = retryInterval;
                                break;

                            case StateTransitionWaitStatus.IntermediateTimeout:
                                throw new InvalidOperationException($"Status {CurrentState} Timeout waiting for intermediate state transition");
                        }
                        break;

                    case StateHandlerStatus.Wait:
                        // Expected waiting: the state machine continues to loop and recheck the state.
                        Logger.LogDebug("Handler returns to Wait, and the state machine continues to wait.");
                        break;

                    case StateHandlerStatus.Retry:
                        // Unexpected failed retries: Check the number of retries.
                        RecordStateRetry("Handler returns Retry", retryPolicy, stateRetryStopwatch);
                        nextLoopInterval = retryInterval;
                        break;

                    case StateHandlerStatus.Fail:
                        // Failure: throws exception.
                        throw new InvalidOperationException($"Handler with status {CurrentState} returns failed");
                }
            }
            else if (!EqualityComparer<TState>.Default.Equals(CurrentState, default) && _unknownStateHandler != null)
            {
                Logger.LogWarning("Status {State} No registered handler, using unknown status handler", CurrentState);
                await _unknownStateHandler(context);
            }
            else if (_unknownStateHandler != null)
            {
                await _unknownStateHandler(context);
            }
            else
            {
                Logger.LogWarning("Status {State} No registered processor, skip", CurrentState);
            }

            await _runtime.Delay(nextLoopInterval, _ct);
        }

        Logger.LogError("The state machine reaches the maximum number of iterations {Max}, target state: {Targets}, current state: {State}",
            maxIterations, string.Join(", ", targetStates), CurrentState);
        throw new InvalidOperationException($"The state machine reaches the maximum number of iterations {maxIterations}, but does not reach the target state: {string.Join(", ", targetStates)}");
    }

    /// <summary>
    /// Run a state machine until a single target state is reached
    /// </summary>
    protected Task RunStateMachineUntil(TContext context, TState targetState, int maxIterations = 1000)
    {
        return RunStateMachineUntil(context, new[] { targetState }, maxIterations);
    }

    #endregion

    #region 状态检测器注册

    /// <summary>
    /// Register status detector
    /// The detector receives the screenshot area and returns true to indicate that it is currently in this state.
    /// </summary>
    /// <param name="state">Status</param>
    /// <param name="detector"> detection function, receives ImageRegion, returns true to indicate matching </param>
    protected void RegisterStateDetector(TState state, Func<ImageRegion, bool> detector)
    {
        _stateDetectors[state] = detector;
    }

    /// <summary>
    /// Batch registration status detector [recommended]
    /// Note: The order of detection affects performance. It is recommended to put the status of quick detection first.
    /// </summary>
    protected void RegisterStateDetectors(params (TState state, Func<ImageRegion, bool> detector)[] detectors)
    {
        foreach (var (state, detector) in detectors)
        {
            _stateDetectors[state] = detector;
        }
    }

    #endregion

    #region 核心状态检测方法

    /// <summary>
    /// Detect current UI state (complete detection)
    /// Registration-based detectors, iterate over all registered state detectors
    /// Only take a screenshot once and reuse it for all detectors
    /// </summary>
    /// <returns>The detected status, if none of them match, return default</returns>
    protected TState DetectCurrentState()
    {
        using var ra = _runtime.CaptureToRectArea();
        foreach (var (state, detector) in _stateDetectors)
        {
            if (detector(ra))
            {
                return state;
            }
        }
        return default;
    }

    /// <summary>
    /// Detect current state among candidate states
    /// Only detect states in candidateStates and skip other states
    /// Only take a screenshot once and reuse it for all detectors
    /// </summary>
    /// <param name="candidateStates">Candidate status list</param>
    /// <returns>The detected status, if not in the candidate list, returns default</returns>
    protected TState DetectStateAmong(TState[] candidateStates)
    {
        using var ra = _runtime.CaptureToRectArea();
        foreach (var state in candidateStates)
        {
            if (_stateDetectors.TryGetValue(state, out var detector) && detector(ra))
            {
                return state;
            }
        }
        return default;
    }

    /// <summary>
    /// Update current status (pass detection)
    /// Strict mode: only detects adjacency status, does not fall back to full status detection
    /// </summary>
    protected void RefreshCurrentState()
    {
        // If the current state has registered adjacencies, only possible next states are detected
        var possibleStates = GetPossibleNextStates();
        TState detected;

        if (possibleStates != null && possibleStates.Length > 0)
        {
            // Strict FSM: only detects adjacency status
            detected = DetectStateAmong(possibleStates);
        }
        else
        {
            // When there is no adjacency state defined (such as the initial state), fall back to full state detection
            detected = DetectCurrentState();
        }

        if (!EqualityComparer<TState>.Default.Equals(detected, default))
        {
            CurrentState = detected;
        }
    }

    /// <summary>
    /// Wait for any target state to appear (internal method)
    /// </summary>
    /// <param name="observedStates">Observable state array, should contain source state and acceptable target state </param>
    /// <param name="timeoutMs">Timeout (milliseconds) </param>
    /// <returns>Conversion waiting result</returns>
    private async Task<StateTransitionWaitResult> WaitAnyStateTransition(TState[] observedStates, int? timeoutMs = null)
    {
        var timeout = timeoutMs ?? DefaultTransitionTimeout;
        var sourceState = CurrentState;
        var transitionTargetStates = observedStates
            .Where(state => !EqualityComparer<TState>.Default.Equals(state, sourceState))
            .ToArray();

        if (transitionTargetStates.Length == 0)
        {
            Logger.LogWarning("Status {State} No non-self adjacency status to wait for", sourceState);
            return new StateTransitionWaitResult(StateTransitionWaitStatus.RetryCurrentState);
        }

        var sourceVisibleStopwatch = Stopwatch.StartNew();
        var intermediateStopwatch = Stopwatch.StartNew();
        var intermediateTimeout = Math.Max(timeout, DefaultIntermediateTransitionTimeout);

        while (sourceVisibleStopwatch.ElapsedMilliseconds < timeout &&
               intermediateStopwatch.ElapsedMilliseconds < intermediateTimeout)
        {
            _ct.ThrowIfCancellationRequested();

            // Only detect target state and source state
            var currentState = DetectStateAmong(observedStates);
            if (transitionTargetStates.Contains(currentState))
            {
                CurrentState = currentState;
                Logger.LogDebug("Status transition successful: {State}", currentState);
                return new StateTransitionWaitResult(StateTransitionWaitStatus.ReachedTarget, currentState);
            }

            if (EqualityComparer<TState>.Default.Equals(currentState, sourceState))
            {
                intermediateStopwatch.Restart();
            }
            else
            {
                sourceVisibleStopwatch.Restart();
            }

            await _runtime.Delay(DefaultDetectionInterval, _ct);
        }

        if (sourceVisibleStopwatch.ElapsedMilliseconds >= timeout)
        {
            Logger.LogWarning("Source state {State} lasts visible for more than {Timeout} ms, triggers retry with current state, expects either: {Expected}",
                sourceState, timeout, string.Join(",", transitionTargetStates));
            return new StateTransitionWaitResult(StateTransitionWaitStatus.RetryCurrentState);
        }
        else
        {
            Logger.LogWarning("Intermediate state waits for more than {Timeout} ms, expects either: {Expected}",
                intermediateTimeout, string.Join(",", transitionTargetStates));
            return new StateTransitionWaitResult(StateTransitionWaitStatus.IntermediateTimeout);
        }
    }

    /// <summary>
    /// Wait for transition to the set of target states specified by Handler.
    /// </summary>
    private async Task<StateTransitionWaitResult> WaitStateTransitionTo(IReadOnlyList<Enum> targetStates, int? timeoutMs = null)
    {
        var possibleStates = GetPossibleNextStates();
        if (possibleStates == null || possibleStates.Length == 0)
        {
            throw new InvalidOperationException($"Current status {CurrentState} No adjacency status is registered and SuccessTo cannot be used");
        }

        var typedTargetStates = new TState[targetStates.Count];
        for (var i = 0; i < targetStates.Count; i++)
        {
            if (targetStates[i] is not TState typedState)
            {
                throw new InvalidOperationException($"state{CurrentState}The SuccessTo target type{targetStates[i].GetType().Name}and state machine state types{typeof(TState).Name}no match");
            }

            if (!possibleStates.Contains(typedState))
            {
                throw new InvalidOperationException($"SuccessTo target {typedState} in state {CurrentState} is not a legal adjacency state");
            }

            if (!_stateDetectors.ContainsKey(typedState))
            {
                throw new InvalidOperationException($"SuccessTo target {typedState} for status {CurrentState} has no registered status detector");
            }

            typedTargetStates[i] = typedState;
        }

        var observedStates = typedTargetStates
            .Concat(new[] { CurrentState })
            .Distinct()
            .ToArray();
        return await WaitAnyStateTransition(observedStates, timeoutMs);
    }

    /// <summary>
    /// Waiting for transition to adjacency state (using state transition relationship).
    /// Automatically uses the current registered adjacency state as the desired state.
    /// </summary>
    /// <param name="timeoutMs">Timeout (milliseconds) </param>
    /// <returns>Conversion waiting result</returns>
    private async Task<StateTransitionWaitResult> WaitNextStateTransition(int? timeoutMs = null)
    {
        var possibleStates = GetPossibleNextStates();
        if (possibleStates == null || possibleStates.Length == 0)
        {
            Logger.LogWarning("Current status {State} No adjacency status registered, expected status cannot be determined", CurrentState);
            return new StateTransitionWaitResult(StateTransitionWaitStatus.RetryCurrentState);
        }

        var observedStates = possibleStates
            .Concat(new[] { CurrentState })
            .Distinct()
            .ToArray();
        return await WaitAnyStateTransition(observedStates, timeoutMs);
    }

    /// <summary>
    /// Waiting for transition to adjacency state (using state transition relationship)
    /// Automatically use the current registered adjacency state as the desired state
    /// </summary>
    /// <param name="timeoutMs">Timeout (milliseconds) </param>
    /// The state that <returns> is converted to; default</returns> is returned when no adjacent state is registered, the source state remains timed out, or the intermediate state wait times out.
    protected async Task<TState> EnsureNextStateTransition(int? timeoutMs = null)
    {
        var result = await WaitNextStateTransition(timeoutMs);
        return result.Status == StateTransitionWaitStatus.ReachedTarget ? result.State : default;
    }

    #endregion
}
