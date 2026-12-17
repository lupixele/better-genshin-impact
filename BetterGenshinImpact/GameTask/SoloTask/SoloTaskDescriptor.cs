using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Description of a registered independent task: identity, parameter and result types, setting interface, and entrance to dynamically create and run tasks based on task ID.
/// The calling delegate is generated during registration, and reflection is no longer used during execution.
/// </summary>
public sealed class SoloTaskDescriptor
{
    /// <summary>
    /// A factory that creates task instances, with the runtime environment (and optionally the configuration root) as explicit parameters, and the rest of the dependencies resolved from DI.
    /// </summary>
    private readonly ObjectFactory _factory;

    /// <summary>
    /// Whether the task constructor receives the configuration root.
    /// </summary>
    private readonly bool _acceptsConfig;

    /// <summary>
    /// A delegate that calls strongly typed RunAsync.
    /// </summary>
    private readonly Func<object, object, CancellationToken, Task<ISoloTaskResult>> _run;

    /// <summary>
    /// Stability task identifier.
    /// </summary>
    public string TaskId { get; }

    /// <summary>
    /// Display name.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Instructions for use.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Menu grouping.
    /// </summary>
    public string Group { get; }

    /// <summary>
    /// Sort within groups.
    /// </summary>
    public int Order { get; }

    /// <summary>
    /// Available running entries.
    /// </summary>
    public SoloTaskScopes Scopes { get; }

    /// <summary>
    /// Whether to wait to enter the main interface when starting the screenshot maker.
    /// </summary>
    public bool WaitForMainUi { get; }

    /// <summary>
    /// The order in the one-stop default list; 0 means not to join by default.
    /// </summary>
    public int OneDragonOrder { get; }

    /// <summary>
    /// Task implementation type.
    /// </summary>
    public Type TaskType { get; }

    /// <summary>
    /// Parameter type.
    /// </summary>
    public Type ParamType { get; }

    /// <summary>
    /// Additional result data type.
    /// </summary>
    public Type DataType { get; }

    /// <summary>
    /// Exclusively sets the view type; null if none.
    /// </summary>
    public Type? SettingsViewType { get; }

    /// <summary>
    /// Exclusively sets the VM type; null if none.
    /// </summary>
    public Type? SettingsViewModelType { get; }

    /// <summary>
    /// Whether the parameter is an empty parameter.
    /// </summary>
    public bool HasParameters => ParamType != typeof(NoParam);

    /// <summary>
    /// Create descriptors by task type and characteristics.
    /// </summary>
    /// <param name="taskType">Task implementation type. </param>
    /// <param name="info">Mission Statement Characteristics. </param>
    /// <param name="paramType">Parameter type. </param>
    /// <param name="dataType">Additional data type. </param>
    /// <param name="settingsView">Exclusive setting interface statement, can be empty. </param>
    /// <param name="constructor">The only public constructor of the task. </param>
    internal SoloTaskDescriptor(Type taskType, SoloTaskInfoAttribute info, Type paramType, Type dataType,
        SoloTaskSettingsViewAttribute? settingsView, ConstructorInfo constructor)
    {
        TaskType = taskType;
        TaskId = info.Id;
        DisplayName = info.DisplayName;
        Description = info.Description;
        Group = info.Group;
        Order = info.Order;
        Scopes = info.Scopes;
        WaitForMainUi = info.WaitForMainUi;
        OneDragonOrder = info.OneDragonOrder;
        ParamType = paramType;
        DataType = dataType;
        SettingsViewType = settingsView?.ViewType;
        SettingsViewModelType = settingsView?.ViewModelType;

        // The running environment must be passed in explicitly; when the constructor receives the configuration root, it must also be passed in explicitly, so that the running service can use the latest configuration on the disk.
        _acceptsConfig = constructor.GetParameters().Any(p => p.ParameterType == typeof(AllConfig));
        Type[] argumentTypes = _acceptsConfig ? [typeof(GameRuntime), typeof(AllConfig)] : [typeof(GameRuntime)];
        _factory = ActivatorUtilities.CreateFactory(taskType, argumentTypes);

        _run = typeof(SoloTaskDescriptor)
            .GetMethod(nameof(RunTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(paramType, dataType)
            .CreateDelegate<Func<object, object, CancellationToken, Task<ISoloTaskResult>>>();
    }

    /// <summary>
    /// Create default parameters.
    /// </summary>
    /// <returns>The parameterless construction result of the parameter class. </returns>
    public object CreateDefaultParam() => Activator.CreateInstance(ParamType)!;

    /// <summary>
    /// Serialize parameters according to unified JSON convention.
    /// </summary>
    /// <param name="param">Parameter object. </param>
    /// <returns>JSON text. </returns>
    public string SerializeParam(object param) => SoloTaskJson.Serialize(param, ParamType);

    /// <summary>
    /// Deserialize parameters according to unified JSON conventions.
    /// </summary>
    /// <param name="json">JSON text. </param>
    /// <returns>Parameter object. </returns>
    public object DeserializeParam(string json) => SoloTaskJson.Deserialize(json, ParamType);

    /// <summary>
    /// Create a task instance after getting the running environment.
    /// </summary>
    /// <param name="services">The service container used to resolve the remaining dependencies. </param>
    /// <param name="runtime">The operating environment of this run. </param>
    /// <param name="config">Configuration root; resolved from the service container when empty. </param>
    /// <returns>Task instance. </returns>
    public object CreateTask(IServiceProvider services, GameRuntime runtime, AllConfig? config = null)
    {
        object?[] arguments = _acceptsConfig
            ? [runtime, config ?? services.GetRequiredService<AllConfig>()]
            : [runtime];
        return _factory(services, arguments);
    }

    /// <summary>
    /// Run the created task instance, and the early termination exception inside the task will be converted into a result.
    /// </summary>
    /// <param name="task">Task instance created by <see cref="CreateTask"/>. </param>
    /// <param name="param">Parameter object, type must be <see cref="ParamType"/>. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Untyped result view. </returns>
    public Task<ISoloTaskResult> RunAsync(object task, object param, CancellationToken ct) => _run(task, param, ct);

    /// <summary>
    /// Create and run tasks. Used by entries that already hold sessions (such as task plans) and do not acquire task locks.
    /// </summary>
    /// <param name="services">The service container used to resolve the remaining dependencies. </param>
    /// <param name="runtime">The operating environment of this run. </param>
    /// <param name="param">Parameter object. </param>
    /// <param name="ct">Cancel token. </param>
    /// <param name="config">Configuration root; resolved from the service container when empty. </param>
    /// <returns>Untyped result view. </returns>
    public Task<ISoloTaskResult> InvokeAsync(IServiceProvider services, GameRuntime runtime, object param,
        CancellationToken ct, AllConfig? config = null)
        => RunAsync(CreateTask(services, runtime, config), param, ct);

    /// <summary>
    /// Call ExecuteAsync on a strongly typed task and convert the result to an untyped view.
    /// </summary>
    private static async Task<ISoloTaskResult> RunTypedAsync<TParam, TData>(object task, object param, CancellationToken ct)
        where TParam : class, new()
        where TData : class
        => await ((ISoloTask<TParam, TData>)task).ExecuteAsync((TParam)param, ct);
}
