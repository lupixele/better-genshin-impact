using BetterGenshinImpact.GameTask.Common.Resin;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// Connect the independent task registry to the task plan: tasks with Plan scope in the registry become task planning capabilities, and the task type is written as solo.{TaskId}.
/// Parameters are converted between node JSON and strongly typed parameters according to the SoloTaskJson convention, and the results are mapped to node results as is.
/// </summary>
public sealed class PuloniaSoloTaskExecutor : IPuloniaTaskExecutor
{
    /// <summary>
    /// The type prefix for independent tasks in the task plan.
    /// </summary>
    public const string TaskTypePrefix = "solo.";

    /// <summary>The upper limit of accumulated successful rewards from leader crusade is maintained by the orchestration layer. 0 means no limit. </summary>
    public const string BossTotalRunCountLimitParameter = "total_run_count_limit";

    /// <summary>The accumulated number of times clears the batch; modifying the batch will only take effect after saving the configuration. </summary>
    public const string BossRewardCountResetParameter = "reward_count_reset_id";

    /// <summary>
    /// Independent task registry.
    /// </summary>
    private readonly SoloTaskRegistry _registry;

    /// <summary>
    /// A service container that resolves remaining dependencies when creating a task instance.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    /// Capability definitions indexed by task type.
    /// </summary>
    private readonly Dictionary<string, PuloniaTaskDefinition> _definitions;

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

    /// <summary>
    /// Build the executor and all capabilities definitions from the registry.
    /// </summary>
    /// <param name="registry">Independent task registry. </param>
    /// <param name="services">Service container. </param>
    public PuloniaSoloTaskExecutor(SoloTaskRegistry registry, IServiceProvider services)
    {
        _registry = registry;
        _services = services;
        Definitions = registry.GetByScope(SoloTaskScopes.Plan).Select(BuildDefinition).ToList().AsReadOnly();
        _definitions = Definitions.ToDictionary(d => d.TaskType, StringComparer.Ordinal);
    }

    /// <summary>
    /// Convert the independent task ID to the task type of the task plan.
    /// </summary>
    /// <param name="taskId">Independent task identification. </param>
    /// <returns>Task type. </returns>
    public static string ToTaskType(string taskId) => TaskTypePrefix + taskId;

    /// <summary>
    /// Determine whether the task type is an independent task.
    /// </summary>
    /// <param name="taskType">Task type. </param>
    /// Returns true when <returns>begins with solo. </returns>
    public static bool IsSoloTaskType(string? taskType) => taskType?.StartsWith(TaskTypePrefix, StringComparison.Ordinal) == true;

    /// <summary>
    /// Get the independent task ID from the task type.
    /// </summary>
    /// <param name="taskType">Task type. </param>
    /// <returns>Independent task identifier; returns null if it is not an independent task. </returns>
    public static string? ToTaskId(string? taskType) => IsSoloTaskType(taskType) ? taskType![TaskTypePrefix.Length..] : null;

    /// <summary>
    /// Determine whether the capability has parameters that need to be filled in when creating. Standalone tasks without parameters can be inserted directly, skipping the creation dialog box.
    /// </summary>
    /// <param name="definition">Capability definition. </param>
    /// <returns>Schema Returns true if at least one parameter is declared. </returns>
    public static bool HasEditableParameters(PuloniaTaskDefinition definition)
        => definition.ParameterSchema["properties"] is JObject properties
           && properties.Properties().Any();

    /// <inheritdoc />
    public async Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task, PuloniaTaskExecutionContext context,
        CancellationToken ct)
    {
        if (!_registry.TryGet(ToTaskId(task.TaskType), out var descriptor)
            || !_definitions.ContainsKey(task.TaskType))
        {
            return PuloniaTaskOutcome.Failure($"Unregistered independent tasks {task.TaskType}.");
        }

        // 1. The task only uses the running environment recorded by the lease of this node; it has stopped when the current node fails
        if (!context.TryGetRuntime(out var runtime, out var runtimeError))
        {
            return PuloniaTaskOutcome.Failure(runtimeError, reasonCode: SoloTaskReasons.RuntimeStopped);
        }

        // 2. Node JSON → Strongly typed parameters → Run task; only modify the copy and do not change the parameters in the snapshot
        var values = (JObject)task.Parameters.DeepClone();
        // Cumulative statistics belong to the orchestration layer and do not pass in the business parameters of independent tasks.
        var totalLimit = values.Value<int?>(BossTotalRunCountLimitParameter) ?? 0;
        var resetId = values.Value<string>(BossRewardCountResetParameter) ?? string.Empty;
        values.Remove(BossTotalRunCountLimitParameter);
        values.Remove(BossRewardCountResetParameter);
        var param = descriptor.DeserializeParam(values.ToString(Formatting.None));
        if (param is AutoBossParam boss)
        {
            // The number of times you receive rewards belongs to the progress of the running account (accounts/<账户 ID>/boss-rewards.json); the running account must be determined for the game node to run.
            if (context.AccountId is not { } accountId)
                return PuloniaTaskOutcome.Failure("There is no running account determined for this run, the number of times the leader has received rewards cannot be recorded by account, and the crusade has not been started.");
            var accounts = _services.GetRequiredService<IPuloniaAccountService>();
            var completed = await accounts.GetBossRewardCountAsync(accountId, task.PlanId, task.SourceTaskId, resetId, ct)
                .ConfigureAwait(false);
            if (!ApplyBossRewardLimit(boss, totalLimit, completed))
                return new PuloniaTaskOutcome(PuloniaTaskOutcomeKind.Skipped,
                    $"The total number of rewards successfully received by the leader has reached the upper limit ({completed}/{totalLimit}）。");
            // The callback comes from the task thread, and is persisted immediately every time the reward is successfully received; the number of times just confirmed must also be retained when canceling.
            boss.RewardClaimedCallback = () => accounts.IncrementBossRewardCountAsync(accountId, task.PlanId, task.SourceTaskId,
                resetId).GetAwaiter().GetResult();
        }
        ISoloTaskResult result;
        try
        {
            result = await descriptor.InvokeAsync(_services, runtime, param, ct).ConfigureAwait(false);
        }
        catch (NormalEndException e) when (!ct.IsCancellationRequested)
        {
            // Normal end caused by the stop of the running environment: the current node fails, and the next node re-prepares the running environment.
            return PuloniaTaskOutcome.Failure(e.Message, reasonCode: SoloTaskReasons.RuntimeStopped);
        }
        catch (NormalEndException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }

        ct.ThrowIfCancellationRequested();
        return ToOutcome(result);
    }

    /// <summary>Use the accumulated remaining balance as the upper limit for this award; replace the settings as a whole after copying, and retain the allowed resin and replenishment switches. </summary>
    internal static bool ApplyBossRewardLimit(AutoBossParam boss, int totalLimit, int completed)
    {
        if (totalLimit <= 0) return true;
        var remaining = Math.Max(0, totalLimit - completed);
        if (remaining == 0) return false;
        var usage = boss.ResinUsage.Clone();
        if (usage.Mode == ResinUsageMode.Exhaust)
        {
            usage.Mode = ResinUsageMode.RunCount;
            usage.RunCount = remaining;
        }
        else if (usage.Mode == ResinUsageMode.RunCount)
        {
            usage.RunCount = Math.Min(usage.RunCount, remaining);
        }
        boss.ResinUsage = usage;
        return true;
    }

    /// <summary>
    /// Map independent task results to node results, and additional data is written to Data according to the SoloTaskJson convention.
    /// </summary>
    /// <param name="result">Independent task results. </param>
    /// <returns>Node result. </returns>
    private static PuloniaTaskOutcome ToOutcome(ISoloTaskResult result)
    {
        var kind = result.Kind switch
        {
            SoloTaskResultKind.Succeeded => PuloniaTaskOutcomeKind.Succeeded,
            SoloTaskResultKind.Unverified => PuloniaTaskOutcomeKind.ExecutedUnverified,
            SoloTaskResultKind.Partial => PuloniaTaskOutcomeKind.PartiallySucceeded,
            SoloTaskResultKind.Skipped => PuloniaTaskOutcomeKind.Skipped,
            _ => PuloniaTaskOutcomeKind.Failed
        };
        var data = result.Data is null or NoData
            ? null
            : PuloniaTaskJson.Read<JObject>(SoloTaskJson.Serialize(result.Data, result.Data.GetType()));
        var message = string.IsNullOrEmpty(result.Message) ? kind.ToString() : result.Message;
        return new PuloniaTaskOutcome(kind, message, data, reasonCode: result.ReasonCode);
    }

    /// <summary>
    /// Establish capability definitions from independent task descriptors: default parameters come from the parameterless construction of the parameter class, and the Schema is generated according to the parameter JSON contract.
    /// </summary>
    /// <param name="descriptor">Independent task descriptor. </param>
    /// <returns>Capability definition. </returns>
    private static PuloniaTaskDefinition BuildDefinition(SoloTaskDescriptor descriptor)
    {
        var defaults = PuloniaTaskJson.Read<JObject>(descriptor.SerializeParam(descriptor.CreateDefaultParam()));
        // The material target is an exclusive setting for the independent mission page. The mission plan node does not inherit the global configuration to avoid target mismatch after the node changes the leader or secret realm.
        if (defaults["target_items"] is not null)
        {
            defaults["target_items"] = new JArray();
        }

        var schema = PuloniaSoloTaskSchema.Create(descriptor.ParamType);
        var properties = schema["properties"] as JObject ?? new JObject();
        if (descriptor.TaskId == AutoBossTask.TaskId)
        {
            properties[BossTotalRunCountLimitParameter] = new JObject { ["type"] = "integer", ["minimum"] = 0 };
            properties[BossRewardCountResetParameter] = new JObject { ["type"] = "string" };
        }
        schema["properties"] = properties;
        schema["additionalProperties"] = false;
        return new PuloniaTaskDefinition
        {
            TaskType = ToTaskType(descriptor.TaskId),
            DisplayName = descriptor.DisplayName,
            Description = string.IsNullOrWhiteSpace(descriptor.Description)
                ? $"Execute independent task '{descriptor.DisplayName}'."
                : descriptor.Description,
            RequiresGameSession = true,
            DefaultParameters = defaults,
            ParameterSchema = schema,
            // The first batch of independent tasks will not be allowed to participate in shared settings, and the parameters will only belong to this task.
            IsSoloTask = true,
            Group = descriptor.Group,
            Order = descriptor.Order,
            OneDragonOrder = descriptor.OneDragonOrder
        };
    }
}
