# Independent task contract reconstruction: ISoloTask generic

Status: Version 4 (2026-10-24, checked against current workspace code). **The main work of ISoloTask genericization and portal migration (steps A-C) has been completed**; the unified session lease of step D has not yet been implemented, and steps E and F continue to be reserved. The main text has been revised according to the actual implementation. See Section 13 for the code basis and the results of this verification.

Version record:

- Version 1 is centered around Pulonia, creating additional processing classes and retaining data compatibility. Deprecated.
- Version 2 was changed to directly replace `ISoloTask`, and the naming was changed to `BgiTask`.
- Version 3 (2026-10-22) According to the review comments, the naming remains with `SoloTask` as the theme, and the implementation deviations of steps A-C are recorded.
- Version 4 (this version) updates contracts, parameters, exceptions, settings interfaces, default manifests, and session boundaries against code to distinguish completed work from what's next.

This version follows the review comments:

1. These tasks belong to the original independent task (SoloTask) series. The naming does not occupy `Pulonia`, and keeps `SoloTask` as the theme.
2. Regardless of the historical data compatibility of the Pulonia mission plan, the import mechanism can be rewritten.
3. Directly transform and replace `ISoloTask` without adding processing classes, adaptation layers or compatibility layers; it is better to expand the scope of influence than to keep the logic simple; pay attention to `TaskRunner`.

This article uniformly refers to these functions as "independent tasks", and the code prefix is ​​`SoloTask`.

## 1. Conclusion

- **Contract**: Directly replace existing `ISoloTask` / `ISoloTask<T>` with generic interface `ISoloTask<TParam, TData>`. The task class implements the interface itself, and the `[SoloTaskInfo]` attributes on the class declare the identity, menu position and setting interface. There is no additional processing class.
- **Registry**: `SoloTaskRegistry` The class name is retained, and the content is changed from handwritten switch to startup scanning feature. It replaces three handwritten lists:
  - `SoloTaskRegistry` its own switch, and `SoloTaskType` enum;
  - Pulonia’s two built-in actuators;
  - One-stop default list and setting interface switch.
- **JS**: JS `Dispatcher` is the external API used by community scripts. Explicit methods are retained and only internal calls are changed.
- **Layering**: The dependency direction is entry layer → operation layer → task layer.
  - Task layer: contract, registry, task class;
  - Running layers: `TaskRunner`, `SoloTaskExecutionService`, `PuloniaGameTaskCoordinator` / `PuloniaGameTaskLease`, and the shared `GameTaskSessionScope` nested detection;
  - Entry layer: independent task page, hotkeys, multiple instances, Pulonia, JS, old one-stop service and scheduler.
- **TaskRunner**: `RunSoloTaskAsync` Keep the method name and change it to an overload that both returns `SoloTaskRunResult`; delete `RunSoloTaskWithResultAsync`. Semantic preservation of lock, cancellation, and exception mapping, explained in detail in Section 6.1.
- **Pulonia**: Independent tasks are uniformly executed by `PuloniaSoloTaskExecutor`, connect the registry to `PuloniaTaskService`, and write the task type as `solo.{TaskId}`. The executor is also responsible for programming parameters such as the cumulative number of times the leader has received awards.
- **Minor name change**: Most of the existing `SoloTask*` names are retained, including running services, request and state models, buttons, instance windows and `ManageSoloTask`. These places only replace the enumeration parameters with string IDs.

## 2. Naming

| Concept | Name | Relationship to current situation |
| --- | --- | --- |
| Task interface | `ISoloTask<TParam, TData>` | Replace `ISoloTask`, `ISoloTask<T>`, delete the old interface |
| Declaring Features | `[SoloTaskInfo]`(`SoloTaskInfoAttribute`) | New |
| Set interface characteristics | `[SoloTaskSettingsView]` | New |
| Single result | `SoloTaskResult<TData>`, `SoloTaskResult`, `ISoloTaskResult` | New |
| Result Type | `SoloTaskResultKind` | New |
| Universal reason code | `SoloTaskReasons` | New |
| Parameter JSON Options | `SoloTaskJson` | New |
| Operating range | `SoloTaskScopes` | New |
| Empty parameters, empty data | `NoParam`, `NoData` | New |
| Registry | `SoloTaskRegistry` | Keep class name, change to scan properties |
| Descriptor | `SoloTaskDescriptor` | New |
| Task identification | `public const string TaskId` of each task class | Replacement of `SoloTaskType` enumeration, enumeration deletion |
| Run service | `SoloTaskExecutionService` | Reserved class name |
| Request and state model | `SoloTaskStartRequest`, `SoloTaskStatusSnapshot`, etc. | The class name is retained, and the `TaskType` field is changed to `TaskId` |
| Running results | `SoloTaskRunResult`, `SoloTaskRunOutcome` | Keep the class name and add `TaskResult`; `Failed` is changed to `Faulted` |
| TaskRunner Entry | `RunSoloTaskAsync` | Keep method name, signature changed |
| Set VM base class and factory | `SoloTaskSettingsViewModel`, `SoloTaskSettingsFactory` | Newly added, use `JObject` parameter snapshot instead of `PuloniaOneDragonFixedSettingsViewModel` |
| Interface components | `SoloTaskButton`, `SoloTaskButtonState`, `SoloTaskInstanceWindow` | Reserved class names |
| Pulonia Actuator | `PuloniaSoloTaskExecutor` | Replaces two built-in actuators |
| Pulonia Mission Type | `solo.auto_domain` | Replacement `builtin.auto_domain` |
| Interface terminology | "Independent task" | Consistent with the existing independent task page, this word is also used in the Pulonia submenu |

The declared attribute is not called `[SoloTask]` directly because this name has already been occupied twice:

- namespace `BetterGenshinImpact.GameTask.SoloTask`;
- JS host type `SoloTask` (`Core/Script/Dependence/Model/SoloTask.cs`).

If you add another `SoloTaskAttribute`, when writing `[SoloTask]`, the compiler has to disambiguate between the namespace, ordinary classes and attribute classes, and it is easy for people reading the code to get confused, so use `[SoloTaskInfo]`.

The result type is called `SoloTaskResultKind`, not `SoloTaskOutcome`, in order to distance it from the `SoloTaskRunOutcome` of the running layer:

- `SoloTaskResultKind` Answer “How did you do on the task?”;
- `SoloTaskRunOutcome` Answer “How did this run end?”

For the same reason, the `Failed` of the operation layer is changed to `Faulted`, indicating that an exception was thrown, which is different from the business failure of the task `Failed`.

The above contracts and operation types have been implemented. Please see Section 13 for the source code location.

## 3. Requirements comparison

| Number | Requirements | Implementation | Current status |
| --- | --- | --- | --- |
| R1 | The return value clearly indicates success or failure, the reason for failure, and additional data such as rewards | `SoloTaskResult<TData>` Contains result type, text reason, reason code and strong type data; secret realm and boss return reward summary (5.4) | Implemented |
| R2 | Use generic specifications for incoming and outgoing parameters | `ISoloTask<TParam, TData>`, incoming and outgoing parameters are constrained by the compiler (5.1) | Implemented |
| R3 | Dynamically generate configuration interface for input parameters | Parameter metadata characteristics (5.8) | Reserved |
| R4 | See the bound XAML interface directly on the task definition | `[SoloTaskSettingsView]` Written on the task class (5.7) | Implemented |
| R5 | One-stop and task planning to obtain tasks through discovery; add menu collapse | Add "Independent Tasks ▸" submenu to the registry (7.3) | Implemented |
| R6 | Future support for external plug-in tasks | Registry built per assembly, specifying plug-in ID naming (section 9) | Reserved |

## 4. Layering

```mermaid
flowchart TB
    subgraph Entry["入口层"]
        E1["独立任务页 / 热键"]
        E2["多实例 IPC"]
        E3["Pulonia：新一条龙、任务计划"]
        E4["JS Dispatcher"]
        E5["旧一条龙 / 调度器"]
    end
    subgraph Run["运行层"]
        RS["SoloTaskExecutionService<br/>本实例运行状态"]
        TR["TaskRunner<br/>独立运行：锁、运行环境、停止、通知"]
        PS["PuloniaTaskService / PuloniaLocalNodeRunner<br/>计划节点运行"]
        L["PuloniaGameTaskCoordinator / PuloniaGameTaskLease<br/>计划运行：锁、运行环境、任务模式"]
    end
    subgraph Task["任务层"]
        REG["SoloTaskRegistry"]
        T["任务类 ISoloTask&lt;TParam, TData&gt;"]
    end
    E1 --> RS
    E2 --> RS
    RS --> TR
    E5 --> TR
    E3 --> PS
    PS --> L
    TR --> REG
    PS --> REG
    REG --> T
    E4 --> T
```

| Layers | Responsibilities | What not to do |
| --- | --- | --- |
| Task layer | Define the contract; the task class completes a game operation and returns the result; the registry describes what tasks are there, what are the parameters, and what interface is bound | Does not acquire the task lock, does not start the screenshot, does not read the interface status, and does not rely on Pulonia |
| Run layer | Holds task locks and running environment (session lease); handles stop, timeout, exception to status mapping and notification | Does not understand the business parameters of specific tasks |
| Entry layer | Construct parameters from respective sources (page configuration, plan node JSON, IPC load, script object), select the running mode, and display the results | Obtain the lock directly without bypassing the running layer |

There is a one-to-one correspondence between directories and layers:

- `GameTask/SoloTask/`: Task layer contracts, attributes, results, registries, descriptors and JSON options, namespace `BetterGenshinImpact.GameTask.SoloTask`. This is the directory where `SoloTaskRegistry` is now.
- `GameTask/SoloTask/Execution/`: `SoloTaskExecutionService`, request and status model, `SoloTaskRunResult` of the runtime layer. `TaskRunner` is still on `GameTask/`.
- Task layer files do not reference `Execution`, and the dependency direction can be seen from the directory. Task classes remain in their original directories.

Call boundaries and current limits:

1. **Independent operation and scheduled operation share `TaskControl.TaskSemaphore`, and the acquisition and closing of locks have not yet been merged. ** `TaskRunner` Self-managed and independent, Pulonia uses its own coordinator and leases. The task internally combines the subtask `new` directly and calls `RunAsync`; when it is necessary to convert the early termination exception into a result, use `ExecuteAsync` and no longer enter `TaskRunner`.
2. **The task contract explicitly receives `TParam`, but the global configuration dependency has not been completely eliminated. ** The master instance delivers the constructed parameters; `AllConfig` in the constructor still provides running environment settings, and the default construction and optional configuration fallback of some parameters still read the global configuration, which cannot be regarded as a completely isolated parameter snapshot.
   - `GoToCraftingBenchTask` and `GoToSereniteaPotTask` have been changed to obtain the reserved resin quantity, pot filling method and purchased goods from parameters, and no longer read the `User\OneDragon\*.json` currently selected in the old one-stop.
   - There are two boundaries between retaining the old JS parameter construction semantics and completely eliminating configuration fallback. Currently, only the former and migrated explicit business parameters are completed.

## 5. Task layer

### 5.1 Task interface

```csharp
/// <summary>独立任务合同。一个实例绑定一个运行环境，只运行一次。</summary>
/// <typeparam name="TParam">本次运行的全部业务参数，必须能 JSON 往返。</typeparam>
/// <typeparam name="TData">附加结果数据；没有时用 NoData。</typeparam>
public interface ISoloTask<TParam, TData>
    where TParam : class, new()
    where TData : class
{
    /// <summary>运行任务。业务失败返回 Failed；取消时抛出 OperationCanceledException。</summary>
    Task<SoloTaskResult<TData>> RunAsync(TParam param, CancellationToken ct);
}
```

Agreement:

- The constructor only receives `GameRuntime` and services that can be resolved from DI, such as `AllConfig`, `GameScreenshotService`, `ILogger`.
- Parameters moved from constructor to `RunAsync`. The initialization of dependent parameters (such as parsing combat strategies and reading routes) has also been moved to the beginning of `RunAsync`.
  - This is the most work-intensive part of the migration.
  - In exchange for the input and output parameters determined during compilation: the signature is "`TParam` in, `SoloTaskResult<TData>` out".
- The original `Name` attribute is deleted, and the display name is provided by the attribute.
- Tasks without parameters use `NoParam`, tasks without additional data use `NoData`.

The parameters can also be left in the constructor, so the changes are smaller. But "the constructor must have a `TParam`" can only be checked by reflection at startup, and the compiler cannot take care of it. Put the parameters on the method, the compiler guarantees the type, and the calling method of all entries is exactly the same.

### 5.2 Declaring Features

`[SoloTaskInfo(id, displayName)]` can only be used on classes:

| Properties | Description |
| --- | --- |
| `Id` | Stable flag, lowercase snake_case, will not change after release |
| `DisplayName` | Unified source for display names; `SoloTaskRegistry.GetDisplayName` changed to query descriptors, no longer maintaining hardcoded names |
| `Description` | Instructions for use |
| `Group` / `Order` | Grouping and sorting within groups in the menu |
| `Scopes` | `SoloTaskScopes.Standalone`: Can be run from independent task page, hotkey, and multiple instances; `SoloTaskScopes.Plan`: Appears in task plan and one-stop. Default is both |
| `WaitForMainUi` | Whether to wait to enter the main interface when starting a new screenshot, the default is `true`. Replaces `SoloTaskRegistry.ShouldWaitForMainUi` |
| `OneDragonOrder` | Greater than 0 means it will be added by default when creating a new one-stop configuration, and sorted by this value |

- Each task class exposes `public const string TaskId`. Properties, hotkey codes, and XAML (`{x:Static}`) all reference this constant, no more hand-written strings.
- Classes without attributes can also implement interfaces, but they will not be discovered and are only used for internal composition or specific entries, see Section 8.

### 5.3 Parameters

- **Structure:** The parameter is a class with a public no-argument constructor. The default value is determined by a combination of the property initializer and the constructor; JS exposed parameter types retain the behavior of populating the default value from the global configuration, so the default parameters in the Pulonia capability definition will contain a snapshot of the configuration when the executor was built.
- **Serializable:** The JSON contract for parameters does not contain a delegate, `ScriptObject`, `CancellationToken`, or an in-memory session object. For example:
  - `AutoBossParam.RewardClaimedCallback` is reserved as `internal`, does not participate in serialization, and is injected by the old one-stop or Pulonia executor before running, and is used to update the cumulative number after each successful reward;
  - The behavior tree session of `AutoComboRunTask` is passed in from the constructor, and this class does not add attributes.
- **Serialization library:** System.Text.Json is used uniformly, and the options are concentrated in `SoloTaskJson`: snake_case, enumerations are stored as strings, and public fields are included. Deserialization follows the default behavior of ignoring unknown fields; Pulonia uses the generated Schema to restrict node parameters, which cannot be equated to strictly verifying unknown fields at all entries.
  - The reason is that the parameter class will directly contain or inherit the configuration class (`AutoDomainConfig`, `AutoFightConfig`, etc.) that has been serialized with System.Text.Json under `AllConfig`. According to the warehouse rules, System.Text.Json should be used.
  - Using Newtonsoft instead ignores System.Text.Json attributes on these classes; the current Schema is also generated from the same set of System.Text.Json type metadata.
  - Pulonia and IPC internally use Newtonsoft's `JObject`, which only converts by string at boundaries.
- **JS External Contract:** There are 6 parameter classes that have been exposed to community scripts as JS host types: `AutoDomainParam`, `AutoBossParam`, `AutoFightParam`, `AutoLeyLineOutcropParam`, `AutoStygianOnslaughtParam`, `CountInventoryItemParam`.
  - They act directly as `TParam`.
  - Existing constructors and properties will not be deleted, renamed, or semantics will be changed. Only new parameterless constructors and new properties are allowed.
  - The old resin attributes of Secret Realm, Boss, Netherworld Danger, and Leyline Flower remain as `[JsonIgnore]` compatible attributes, and the actual read and write new attributes are `ResinUsage`; at the same time, the host types `ResinUsage`, `ResinUsageMode`, `OriginalResinTier`, and `ResinKind` are registered, and the new script can directly modify `param.ResinUsage`. See [Unified resin usage settings](resin-usage-settings.md) Section 5.5.
- **Schedule Parameters:** Pulonia does not offer override parameters by week or skipped weekly schedules (`weekday_overrides`, `weekday_overrides_enabled` removed on 2026-10-26).
  - `PuloniaSoloTaskExecutor` Only adds the cumulative reward parameter for the boss crusade and removes it before deserializing it into a task parameter. The strong type `TParam` of the task is not added.
- **Combat Strategies:** Tasks use shared `CombatStrategyResolver` to resolve strategy names or paths.
  - Parameters continue to use public attribute names such as `CombatStrategyPath`.
  - Existing JS calls pass paths, so the parser also accepts paths.
  - The independent mission page still passes `GetFightStrategy` verification to select and construct parameters; the unified combat entrance is `AutoFightEntryTask`, and the original TXT implementation is still called `AutoFightTask`.

### 5.4 Results

```csharp
/// <summary>任务结果种类。取消不属于结果，以 OperationCanceledException 表示。</summary>
public enum SoloTaskResultKind { Succeeded, Unverified, Partial, Failed, Skipped }

/// <summary>按 Id 动态调用时使用的无类型结果视图。</summary>
public interface ISoloTaskResult
{
    /// <summary>结果种类。</summary>
    SoloTaskResultKind Kind { get; }
    /// <summary>面向用户的原因或摘要。</summary>
    string Message { get; }
    /// <summary>机器可读的原因码，成功时通常为空。</summary>
    string? ReasonCode { get; }
    /// <summary>附加数据。</summary>
    object? Data { get; }
}

/// <summary>任务返回的强类型结果。</summary>
public sealed record SoloTaskResult<TData>(SoloTaskResultKind Kind, string Message, string? ReasonCode, TData? Data)
    : ISoloTaskResult where TData : class
{
    /// <inheritdoc />
    object? ISoloTaskResult.Data => Data;

    /// <summary>不带数据的结果可以直接作为任意 TData 的结果返回。</summary>
    public static implicit operator SoloTaskResult<TData>(SoloTaskResult result)
        => new(result.Kind, result.Message, result.ReasonCode, null);
}

/// <summary>不带数据的结果，以及创建结果的工厂方法。</summary>
public sealed record SoloTaskResult(SoloTaskResultKind Kind, string Message, string? ReasonCode)
{
    /// <summary>成功且已确认。</summary>
    public static SoloTaskResult Success(string message = "") => new(SoloTaskResultKind.Succeeded, message, null);
    /// <summary>成功并附带数据。</summary>
    public static SoloTaskResult<T> Success<T>(T data, string message = "") where T : class
        => new(SoloTaskResultKind.Succeeded, message, null, data);
    /// <summary>流程正常结束，副作用未确认，并附带数据。</summary>
    public static SoloTaskResult<T> Unverified<T>(T data, string message) where T : class
        => new(SoloTaskResultKind.Unverified, message, null, data);
    /// <summary>业务失败。</summary>
    public static SoloTaskResult Failed(string reasonCode, string message) => new(SoloTaskResultKind.Failed, message, reasonCode);
    /// <summary>条件不满足，未执行。</summary>
    public static SoloTaskResult Skipped(string reasonCode, string message) => new(SoloTaskResultKind.Skipped, message, reasonCode);
    // Unverified(message)、Partial(...) 同理，略
}
```

With implicit conversion, any task can write `return SoloTaskResult.Failed(...)` directly without writing generic parameters.

| Result Type | Meaning | Example |
| --- | --- | --- |
| `Succeeded` | Completed, and the completion status has been confirmed | Returned to the main interface; the Seven Saints summons battle is over; the secret realm is brushed according to the resin settings |
| `Unverified` | The process ended normally, but no side effects were confirmed | The secret realm ended early due to insufficient resin; the old JS script returned normally |
| `Partial` | Only some side effects have been confirmed | Reserved |
| `Failed` | Business failed, reason code required | No secret realm selected; Wang Shu Ruiyou not equipped |
| `Skipped` | The conditions are not met and it is not executed | There is not enough resin available at the beginning to claim the prize |

Reason code:

- Use lowercase snake_case, which is fixed once published; `Message` is user-oriented and can be changed at any time.
- Universal reason codes are placed at `SoloTaskReasons`: `resin_exhausted`, `invalid_parameter`, `strategy_not_found`, `page_not_reached`, `runtime_stopped`, `limit_reached`. `not_scheduled_today` will be deleted with the weekly schedule and will no longer be generated. The value in the old history record will remain unchanged.
- Reason codes that belong only to a certain task are defined next to the task class.

Bonus data:

- The reward is uniformly `RewardSummary { Items: [{ Name, Count }] }`.
- The `TData` of the four reward-receiving tasks of Secret Realm, Boss, Netherland Danger, and Leyline Flower are unified into `ResinClaimData { Rewards, Resin }`: `Rewards` is the reward summary, and `Resin` is the resin usage report (number of times receiving awards, various types of usage, and reasons for ending). The Pulonia result `Data` corresponds to `rewards.items` and `resin`, and the JS entry converts `Rewards` back to the original dictionary return shape. Crafting concentrated resin returns `CraftCondensedResinData { CraftedCount }`. See Section 6 of [Resin Usage Settings Unification](resin-usage-settings.md) for details.
- The reward is the output observed this time, which is not equal to the completion record in the progress of the Pulonia account (original "ledger", see [Overall Design 5.2](instance-account-model.md#52-完成记录)). The cumulative number of times a leader has received rewards is saved successively by independent internal callbacks and cannot be calculated from the number of reward items.
- JS special tasks `AutoEatTask` and `CountInventoryItem` return `AutoEatData` and `InventoryCountData` respectively; other tasks use `NoData`.

### 5.5 Exception Convention

- For foreseeable business failure, return `Failed` to avoid just recording the error log and returning, causing the caller to misjudge success.
- Throws `OperationCanceledException` on cancellation.
- Early termination of deep business processes uses `SoloTaskAbortException` to carry the result; it inherits `NormalEndException` to preserve the old entry semantics of calling `RunAsync` directly. Corresponding results include:

  | Task | Early termination situation | Result |
  | --- | --- | --- |
  | Automatic Summoning of the Seven Saints | The battle has ended; all instructions in the strategy have been executed | `Succeeded` |
  | Automatic Summoning of the Seven Saints | There are no surviving characters that can be switched | `Failed` |
  | Automatic felling | Please equip the prop "Wang Shu Ruiyou" first; no wood was recognized during the first felling | `Failed` |
  | Automatic secret realm | The end of the secret realm has not been detected, maybe the backpack is full | `Failed` |
  | combo run | battle end | `Succeeded` |

  `SoloTaskExtensions.ExecuteAsync` captures `SoloTaskAbortException` and returns its result. The strongly typed entry and descriptor calls of `TaskRunner` will pass through it; when calling `RunAsync` directly, the exception will still propagate along the old call chain.
- For the remaining `NormalEndException`, `TaskRunner` keep the original mapping: `Cancelled` if cancellation has been requested, `Completed` otherwise, and usually no `TaskResult`. Pulonia maps to `Failed(runtime_stopped)` when cancellation is not requested, and throws `OperationCanceledException` when cancellation is requested.
- Other exceptions are thrown directly and recorded by the runtime layer.

### 5.6 Registry and descriptors

**Scan and Verify**

- `SoloTaskRegistry` is a DI singleton. During construction, classes with `[SoloTaskInfo]` are scanned in the specified assembly. In this period, only the main assembly is scanned.
- Structure verification is performed when the registry is created. If any item fails, an exception will be thrown directly:
  - The ID format is correct and unique;
  - The class is not an abstract class or an open generic, and implements exactly one `ISoloTask<,>`;
  - There is exactly one public constructor with `GameRuntime` parameters;
  - Declared settings for VM types are not reused by multiple tasks.
- Parameter default construction and JSON round-trip are not performed in the registry structure verification; Pulonia only creates default parameters and Schema when establishing the capability definition. The base class check that sets up the VM occurs at `SoloTaskSettingsFactory.Create`, and whether the view can be instantiated and laid out needs to be overridden by WPF validation.
- The calling delegate is generated during registration and reflection is no longer used during execution.

**`SoloTaskDescriptor`’s content**

- All content in the feature, as well as task type, `ParamType`, `DataType`, setting view type and VM type;
- `CreateDefaultParam()`、`SerializeParam(object)`、`DeserializeParam(string)`；
- `InvokeAsync(IServiceProvider services, GameRuntime runtime, object param, CancellationToken ct, AllConfig? config = null)`: Use `ActivatorUtilities` to create an instance and run it, and return `ISoloTaskResult`. `config` Used to override the configuration root in DI, see 6.2.

**Registry Query**

- By Id: used for dynamic entry;
- By CLR type: Provides `FindByType` query; currently the strongly typed overload of `TaskRunner` does not yet use it to get the display name or main interface wait policy.

**Two calling methods**

- The caller of the task type is known at compile time (task internal combination, JS `Dispatcher`, old one-stop): directly `new`, and then call `RunAsync` without going through the descriptor; when you need to receive the early end result, you can call `ExecuteAsync`.
- Entries dynamically called by Id (independent task page, IPC, Pulonia): use `InvokeAsync`.

### 5.7 Set interface binding (R4)

```csharp
[SoloTaskSettingsView(typeof(AutoDomainSettingsView), typeof(AutoDomainSettingsViewModel))]
```

**VM**

- VM inherits the non-generic `SoloTaskSettingsViewModel`, receives the current effective parameter `JObject` during construction, and deep copies it into a `Original` snapshot.
- The subclass maps fields to editable properties, uses `CollectChanges(JObject)` to collect top-level fields that have actually changed relative to the snapshot, and continues to reuse auxiliary methods such as `ReadString` and `WriteString`.
- VM does not rely on Pulonia nodes, the host is responsible for merging, verifying and saving changes; `Edited` events are available for host subscriptions that need immediate saving.
- `EditedParameterNames` Declare the fields covered by the exclusive interface, and the remaining Schema parameters are supplemented by the host as general cards to avoid hiding available settings.

**view**

- The view binds the editable attributes, options, product check and other auxiliary rows of each setting VM; there is no generic `Value` attribute.

**Template Registration**

- When the application starts, register an implicit `DataTemplate` on the UI thread for each task that declares the interface, with the VM type as the key. `ContentControl` on the page is automatically matched by VM type.
- `SoloTaskSettingsTemplates.Register` Register implicit templates in application resources to replace hard-coded templates in the page.
- The host creates VMs based on descriptors through `SoloTaskSettingsFactory` and no longer maintains the setting interface switch by task type.

**Migration and Borders**

- There are currently 7 sets of exclusive setting interfaces, located at `View/Pages/SoloTaskSettings/` and `ViewModel/SoloTaskSettings/`: Synthetic Concentrated Resin, Daily Reward, Dustsong Pot, Secret Realm, Boss, Underworld Danger, Leyline Flower, such as `AutoDomainSettingsView`.
- The resin settings of secret realms, bosses, Netherland Danger, Leyline Flowers, and synthetic concentrated resin are not opened in the exclusive interface. The "Resin Usage" card button (`View/Controls/Resin/ResinSettingsCard`) is used to open the public pop-up window for editing; only one parameter can be edited for the four reward tasks `resin_usage`. See [Resin Usage Settings Unification](resin-usage-settings.md)Section 7.
- This set of interfaces has nothing to do with Pulonia. Independent task pages can also be directly reused in the future, but it is outside the scope of this issue.
- The task layer only references the view type through `typeof` and never creates an interface.

### 5.8 Reserved: Parameter interface metadata (R3, not yet implemented)

- Two characteristics can be added to parameter attributes:
  - `[SoloTaskParam(Title, Description, Order, Group, Minimum, Maximum, Advanced)]`；
  - `[SoloTaskParamChoices(typeof(provider))]`. The provider implements `ISoloTaskParamChoiceProvider` and provides dynamic options such as secret realms, bosses, and combat strategies when the interface is opened.
- The descriptor exposes `ParamType`, and the form generator directly reflects the parameter class without relying on JSON Schema.
- In the future, it will be used to replace two hard-coded logics: the display name dictionary in the Pulonia general card, and the logic of the `PuloniaOneDragonSettingChoices` key name complement option.
- The configuration interface is selected in this order: Custom View → Metadata Generated Form → Existing Schema Universal Card.

### 5.9 Example

The following is a process diagram organized according to the current interface and call boundary, and the actual identification and operation code is omitted.

```csharp
/// <summary>自动秘境：按参数刷取秘境，返回识别到的掉落。</summary>
[SoloTaskInfo(TaskId, "自动秘境", Group = "树脂与战斗", Order = 210, OneDragonOrder = 3)]
[SoloTaskSettingsView(typeof(AutoDomainSettingsView), typeof(AutoDomainSettingsViewModel))]
public partial class AutoDomainTask : ISoloTask<AutoDomainParam, ResinClaimData>
{
    /// <summary>任务标识，特性、热键和 XAML 都引用它。</summary>
    public const string TaskId = "auto_domain";

    /// <summary>只接收运行环境和全局环境配置，业务参数在 RunAsync 中传入。</summary>
    public AutoDomainTask(GameRuntime runtime, AllConfig config) { /* 保存依赖 */ }

    /// <inheritdoc />
    public async Task<SoloTaskResult<ResinClaimData>> RunAsync(AutoDomainParam param, CancellationToken ct)
    {
        // 任务只处理本次收到的业务参数
        if (string.IsNullOrWhiteSpace(param.DomainName))
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "请选择秘境。");
        var strategy = CombatStrategyResolver.Parse(param.CombatStrategyPath);
        if (!strategy.Exists)
            return SoloTaskResult.Failed(SoloTaskReasons.StrategyNotFound, $"战斗策略“{param.CombatStrategyPath}”不存在。");

        // 原 Start 的流程；依赖参数的初始化从构造函数移到这里

        // 按树脂设置刷取完成返回成功，提前结束为“已执行，未核验”，同时带回掉落汇总和树脂使用报告
        return ResinClaimResults.Complete(_selector, _stopReason, "秘境流程已结束", _hasBattled, RewardSummary.From(_rewardSummary));
    }
}

/// <summary>领取每日奖励：组合历练点、冒险家协会和纪行。</summary>
[SoloTaskInfo(TaskId, "领取每日奖励", Group = "日常奖励", Order = 130, OneDragonOrder = 7)]
[SoloTaskSettingsView(typeof(ClaimDailyRewardsSettingsView), typeof(ClaimDailyRewardsSettingsViewModel))]
public class ClaimDailyRewardsTask(GameRuntime runtime, AllConfig config) : ISoloTask<DailyRewardsParam, NoData>
{
    /// <summary>任务标识。</summary>
    public const string TaskId = "claim_daily_rewards";

    /// <inheritdoc />
    public async Task<SoloTaskResult<NoData>> RunAsync(DailyRewardsParam param, CancellationToken ct)
    {
        // 子任务直接组合调用，不经过 TaskRunner
        var points = await new ClaimEncounterPointsRewardsTask(runtime, config).RunAsync(new NoParam(), ct);
        if (points.Kind == SoloTaskResultKind.Failed) return points;
        await new GoToAdventurersGuildTask(runtime, config).Start(param.Country, ct, param.PartyName, onlyDoOnce: true);
        await new ClaimBattlePassRewardsTask(runtime, config).RunAsync(new NoParam(), ct);
        return SoloTaskResult.Unverified("每日奖励领取流程已结束。");
    }
}
```

## 6. Runtime layer

### 6.1 TaskRunner

| Original entry or implementation | Current implementation |
| --- | --- |
| `RunCurrentWithResultAsync(Func<GameRuntime, CancellationToken, Task>)` → `SoloTaskRunResult` | Reserved |
| `RunCurrentAsync`, `RunThreadAsync`, `FireAndForget` | Reserved. Scheduler configuration group, old one-stop, map tracking, recording playback, JS list and other combined operations still use them |
| `RunSoloTaskAsync(Func<GameRuntime, ISoloTask>)` → `Task` | Keep the method name and change it to two overloads, both returning `SoloTaskRunResult` (see below) |
| `RunSoloTaskWithResultAsync(...)` | Removed and merged into the above two overloads |
| Private field `_name`: Never assigned a value, the log always displays "Task started!" | Deleted. The descriptor overload uses the task display name; the delegate version accepts an optional name; the strongly typed overload currently passes in an empty name |

Both overloads share a private implementation, which is very thin:

```csharp
/// <summary>编译期已知类型的入口，例如兑换码、连招运行。是否等待主界面由调用方传入，
/// 默认等待；当前不会从注册表推断显示名或等待策略。</summary>
public Task<SoloTaskRunResult> RunSoloTaskAsync<TParam, TData>(
    Func<GameRuntime, ISoloTask<TParam, TData>> create, TParam param,
    bool waitForMainUi = true, CancellationToken requestToken = default)
    where TParam : class, new() where TData : class;

/// <summary>按描述符运行，供 SoloTaskExecutionService 使用。</summary>
public Task<SoloTaskRunResult> RunSoloTaskAsync(
    SoloTaskDescriptor task, object param, Action? onStarted = null,
    AllConfig? config = null, CancellationToken requestToken = default);
```

`SoloTaskRunResult` Keep the class name and add an attribute:

```csharp
/// <summary>一次独立运行的结果。</summary>
public sealed class SoloTaskRunResult
{
    /// <summary>运行层的结束状态：Completed、Cancelled、Faulted、Rejected。</summary>
    public SoloTaskRunOutcome Outcome { get; init; }
    /// <summary>取消、异常或拒绝的原因。</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>任务自己的结果；通过 RunSoloTaskAsync 正常返回时有值。
    /// 旧 NormalEndException 路径可能以 Completed 结束但没有任务结果。</summary>
    public ISoloTaskResult? TaskResult { get; init; }
}
```

Semantics to note:

1. **Lock. ** Both behaviors are unchanged:
   - `TaskRunner` Immediately reject if the lock cannot be obtained (`WaitAsync(0)` Return `Rejected` if it fails);
   - Pulonia waits for the lock.
2. **Nesting. ** Code already within a session cannot call `TaskRunner`. "Intra-session" includes `TaskRunner`'s delegate, Pulonia node and task.
   - `GameTaskSessionScope` Use `AsyncLocal` to mark the current asynchronous stream. `TaskRunner` If it is found that it is already in the session, `InvalidOperationException` will be thrown before acquiring the lock.
   - Pulonia's `PuloniaLocalNodeRunner` enters the scope during the game node executor call; `PuloniaGameTaskCoordinator.AcquireAsync` also refuses to acquire the lease again within the session.
   - To run tasks within a session, `InvokeAsync` or directly `new` should be used.
3. **Construction timing. ** The task is constructed after getting the running environment, retaining the existing guarantee: the last bound old running environment will not be read during construction.
   - `onStarted` is triggered after construction and before calling `RunAsync`, and the running service switches the status from "Starting" to "Running" accordingly.
   - This is the same timing as now `markRunning`.
4. **Mapping of exceptions and results:**

   | Situation | `Outcome` | Notice |
   | --- | --- | --- |
   | The task returned the result | `Completed`, `TaskResult` are the task results | `TaskError` is sent when the result is `Failed`, the notification contains the failure message and the log record reason code; other results are not sent |
   | throws `OperationCanceledException` | `Cancelled` | not sent, same as now |
   | Throw out `SoloTaskAbortException` carrying business results | `ExecuteAsync` Convert to task results and process according to the above return result rules | Same as return results |
   | Rest `NormalEndException` | `Cancelled` if cancellation requested, `Completed` otherwise; no accompanying task results or error message | `TaskCancel` sent when no cancellation was requested, same as old behavior |
   | Throw other exceptions | `Faulted` (formerly `Failed`) | Send `TaskError`, same as now |
   | Unable to get lock | `Rejected` | Not sending, same as now |

   - All `NormalEndException` are not uniformly changed to `Cancelled`; the difference between the old entry and the clear business results is connected by `SoloTaskAbortException` / `ExecuteAsync`.
   - The `Failed` result is also sent `TaskError`, the reason code is written to the log, and the notification text contains the failure message.
5. **Continuous execution. ** The shared `RunCoreAsync` rethrows `NormalEndException` and `OperationCanceledException` under `RunnerContext.IsContinuousRunGroup`, continuing to terminate the continuous execution chain. `RunSoloTaskAsync` Not used for continuous execution.
6. **Threads. ** Both overloads use `Task.Run` internally, and the task is constructed and run on the thread pool, retaining the original thread behavior of `RunSoloTaskWithResultAsync`. Task code cannot access WPF objects.

### 6.2 Running the service

`SoloTaskExecutionService` Keep the class name and move it to `GameTask/SoloTask/Execution/` with the same behavior:

- Only one activity is running per instance at the same time;
- Press RunId to ensure idempotence, and only the matching run will be stopped when stopping;
- There are events for status changes and run completion.

change:

- **Start Request:** `SoloTaskStartRequest` changed from `{RunId, TaskType: 枚举, Parameters}` to `{RunId, TaskId: 字符串, Parameters}`. The service obtains the descriptor by Id, deserializes the parameters, and then calls the descriptor version `RunSoloTaskAsync`.
- **Other models:** The `TaskType` field of `SoloTaskStatusSnapshot`, `SoloTaskStartDefinition`, `SoloTaskRunCompletedEventArgs` is also changed to `TaskId`.
- **Latest configuration:** The running service reads the latest `AllConfig` on the disk through `IConfigService.Read()`, and then passes the `config` parameter into the task structure. When the request carries parameters, it is directly deserialized, and if not, the default parameters are used; it cannot be considered that the global configuration fallback has been completely eliminated within the task (see Section 4).
- **Failure prompt:** When the task returns `Failed`, the running service writes the reason into `ErrorMessage` in the idle state. The interface prompt is the same as when an exception is thrown and fails now.
- **Complete event:** `RunCompleted` The `SoloTaskRunResult` carried by the event contains the task result.

### 6.3 Session lease merging (step D, not yet implemented)

There are now two nearly identical "enter task session" codes:

- `AcquireRuntimeAsync`, `Init`, `End` of `TaskRunner`;
- `PuloniaGameTaskCoordinator`。

Both do the same thing:

- When entering: get lock, get running environment, `TaskTriggerDispatcher.BeginTask`, clear mask, activate window, clear `RunnerContext`;
- At the end: release the button, close the HTML mask, and release the lock.

Currently, two behaviors have been completed: `PuloniaGameTaskCoordinator` also waits for the automatic update of the subscription script to end before executing the game node; the two running paths use `GameTaskSessionScope` to detect nesting. Coordinator's nested acquisition has been covered by `PuloniaGameTaskCoordinatorTests`. **These additions do not mean that the unified lease has been implemented**, the warehouse still does not have `GameTaskLease`.

Remaining merger options:

- Merged into `GameTaskLease` of the running layer, providing two acquisition methods:
  - `TryAcquireAsync`: Fail immediately if the lock cannot be obtained, for use by `TaskRunner`;
  - `AcquireAsync`: Waiting for lock, for use by Pulonia.
- The following two options are made: wait to enter the main interface when starting the screenshot; wait for the automatic update of the subscription script to end.
  - Pulonia's waiting for script updates has been implemented independently, and this behavior will be maintained when merging; whether to wait for the main interface is still the difference between the two paths.
- The nesting detection in Section 6.1 Item 2 has been implemented through scope, and the entry and release boundaries of the scope will be unified during subsequent merges.
- Delete `PuloniaGameTaskCoordinator` and `PuloniaGameTaskLease`.

This step is independent of the completed task contract migration and still needs to be implemented and accepted separately.

## 7. Entry layer changes

### 7.1 Independent task page, hotkeys, multiple instances

- **Page command:** `ManageSoloTask(SoloTaskType)` is changed to `ManageSoloTask(string taskId)`, and the method name remains unchanged.
  - The key of the button status dictionary is changed to Id;
  - 7 hotkeys use constants such as `AutoWoodTask.TaskId` instead;
  - `SoloTaskButton`, `SoloTaskButtonState`, `SoloTaskInstanceWindow` and their VMs retain their class names and only change the enumeration parameters to strings.
- **Parameter construction:** `BuildSoloTaskDefinitionAsync` Keep the method name and construct the complete `TParam` instead.
  - Use the parameter constructor and configuration copy methods such as `SetAutoBossConfig` and `SetAutoStygianOnslaughtConfig`, and then overlay the temporary values ​​on the page, such as the selected strategy and the redemption code entered in the pop-up window.
  - Sub-instances no longer spell parameters by themselves according to configuration files.
  - The page layout remains unchanged.
- **IPC:** `task.start` payload changed to `{runId, taskId, parameters}` and task field in status snapshot changed to string Id.
  - The main instance and the sub-instance are required to have the same version, so they are not compatible.
  - It is no longer transmitted according to the enumeration sequence number to avoid confusion of task types caused by adjusting the enumeration order.
- **Documentation:** See `multi-instance-ipc.md` for the cross-instance protocol and the current independent task delivery agreement.

### 7.2 JS Dispatcher

- **External API remains unchanged**, including `SoloTask` host type name, `dispatcher.runTask` supported task name, `runAutoDomainTask` and other method signatures and return values.
- **Internal call:** Change to `new` and call `RunAsync` after the task, and then convert the result into the original return shape:
  - Secret realms and bosses return to the dictionary;
  - Backpack count return object;
  - Automatically take medicine and return numbers.
- **Failure handling:** Regular `Failed` results are logged and then converted to the old return shape; calling `RunAsync` directly still retains early termination exception semantics. When the automatic combat strategy does not exist, `RunAutoFightTask` continues to throw `FileNotFoundException`, which cannot be summarized as not throwing an exception for all failures.
- **Parameter source:** In `runTask`, the branch that originally read the strategy path and logging times from `TaskSettingsPageViewModel` was changed to use `_allConfig` to construct parameters. The data source is still the same global configuration and the behavior remains unchanged.
- **Follow-up (not in this issue):** You can add `dispatcher.runSoloTask(id, params)` and return structured results.

### 7.3 Pulonia (new one-stop, mission plan)

**implement**

- Independent tasks are uniformly executed by `PuloniaSoloTaskExecutor`; other task types such as JS and map tracking still have their own executors.
- `Definitions` generated by a task with `Plan` scope in the registry:
  - The task type is `solo.{TaskId}`;
  - Both default parameters and Schema are generated from parameter classes;
  - `RequiresGameSession` is fixed to `true`;
  - Public parameters are all top-level fields.
- Execution process: `JObject` → Cumulative number of leader processing → Remove arrangement field → `TParam` → `InvokeAsync` → `PuloniaTaskOutcome`.
  - The result is mapped as: `Succeeded` → `Succeeded`, `Unverified` → `ExecutedUnverified`, `Partial` → `PartiallySucceeded`, `Failed` → `Failed`, `Skipped` → `Skipped`;
  - `Data` Store rewards and other data;
  - `ReasonCode` Take it out as is.
- When the task throws `NormalEndException` (the running environment stops), the mapping is `Failure(runtime_stopped)`, and the next node will reacquire the running environment, in line with Pulonia's existing convention.
- Added `ReasonCode` fields to `PuloniaTaskOutcome` and `PuloniaTaskNodeResult`.
- Delete `PuloniaBuiltinTaskExecutor`, `PuloniaCombatTaskExecutor` and `PuloniaCombatTaskSettings`.
- Schema is generated from independent `PuloniaSoloTaskSchema` by `SoloTaskJson.Options` type metadata, supports public fields, nested objects, arrays and nullable types, and enumerations are handled as strings. On this basis, the executor adds a cumulative number of times arrangement field for the boss crusade.
- The upper limit of the leader's cumulative successful reward collection and the reset batch are maintained by the orchestration layer: the executor reads the number of completed times and limits the number of runs this time, and it is persisted immediately after each reward is confirmed; cancellation does not lose the recorded times.

**Default List**

- Generated by `OneDragonOrder` of the registry.
- Retain `PuloniaOneDragonDefaults` as the planning data factory; delete the 8 hard-coded items and instead define and sort the ability to filter `IsSoloTask && OneDragonOrder > 0`.

**ADD MENU**

The two pages each hold `AddTaskMenu`, and both are generated by `PuloniaTaskMenuBuilder.Build`: the resource class fixed item, plus an "Independent Task ▸" submenu. Submenus from tasks with `Plan` scope in the registry, sorted by `Order` and segmented on `Group` changes:

```text
添加任务
├─ 独立任务 ▸
│   ├─ 领取邮件 / 合成浓缩树脂 / 领取每日奖励 / 领取尘歌壶奖励 / 领取纪行 / 领取历练点
│   ├─ ─────────
│   ├─ 自动秘境 / 自动首领讨伐 / 自动幽境危战 / 自动地脉花 / 自动战斗
│   ├─ ─────────
│   ├─ 自动伐木 / 自动钓鱼
│   ├─ ─────────
│   └─ 自动分解圣遗物 / 使用兑换码 / 返回主界面
├─ 地图追踪任务… / JS 脚本任务… / 录制回放任务… / Shell 任务… / 进程内 C# 任务…
└─ 插件任务 ▸（预留，没有插件时不显示）
```

- One-stop pages use this menu to replace the original tiled `TaskTypes`.
- On the task planning page, only the "Add built-in task" item is replaced by the "Add independent task ▸" submenu, and the other menu items remain unchanged. This still complies with the "retain the existing UI" set in the interface design on 2026-10-04.

**Create Dialog**

- The specific task type is directly passed into the menu.
- Removed `"builtin"` pseudo-type, `IsBuiltinPicker` and `StartsWith("builtin.")` filters.
- Independent tasks without parameters do not pop up the dialog box and are directly inserted with the display name.

**other**

- **Setting interface:** See 5.7. The options for these tasks in `PuloniaOneDragonSettingChoices` (secret realm, boss, strategy, Leyline Flower country, etc.) have been moved to the corresponding settings VM.
- **Type Display:** `TypeDisplayName` Display "Independent Task" when encountering `solo.` prefix. This prefix is ​​Pulonia's own naming rule, and the constants are defined on the executor.
- **Execution record:** Display the reason code; `rewards.items` in the result data is displayed line by line according to "Name × Quantity", and `resin` is displayed as a "Resin Usage" description.
- **Import:** `PuloniaTaskLegacyImporter` When converting the old one-stop Chinese name, strong type parameters are constructed first and then serialized, and the task type is changed to `solo.*`. Conversion of d-v3 and configuration groups is unchanged.
- **Development data:** In the saved plan during the development phase, the `builtin.*` node will be displayed as "No registered executor" and needs to be deleted and rebuilt, or re-imported.

### 7.4 Old one-stop service and scheduler

- **Call point:** `OneDragonTaskItem.InitAction` and `ScriptGroupProject.Run` (Shell) only change the call point to `new` and call `RunAsync(param, ct)` after the task. They are still executed in the delegate of `TaskRunner.RunThreadAsync`, and the session semantics remain unchanged.
- **Parameter source:** The old one-stop passed the parameters of the reserved resin quantity, pot filling method, and purchased goods in its own configuration to the task. Two tasks no longer read the configuration file of a train.
- **Automatic Leyline Flower:** The logic of temporarily rewriting the global `AutoLeyLineOutcropConfig` and then restoring has been deleted. Instead, parameters are constructed from the global configuration, and then the old one-stop configuration is used to cover fields such as the day's type, region, and operating mode.
- **Cumulative number of successful boss defeats:** Keep internal `RewardClaimedCallback`. The old dragon still increases the cumulative number of times in the configuration after each successful reward. Cancellation will not cancel the accumulated number of times this time. Pulonia uses the same callback to save its own statistics, the callback does not enter the parameter JSON.
- **Exception swallowing:** It turns out that abnormal tasks (such as receiving emails) will be swallowed in `Start`. The old one-stop call point retains try/catch, and the behavior remains unchanged.

### 7.5 Other direct construction points

The following positions are adjusted along with the constructor changes:

- Combo runs for `RedeemCodeManager`, `FeedWindowViewModel` (redeem code) and `TaskSettingsPageViewModel`: use strongly typed `RunSoloTaskAsync` instead.
- `ArtifactOcrDialog`: Only use identification methods.
- `AutoAlbumTask`: `AutoMusicGameTask` is combined internally.
- Unit tests that need to be modified synchronously:
  - `AutoArtifactSalvageTaskTests`；
  - Run service state machine tests;
  - Pulonia one-stop setup testing and editing testing.

The above entry has been migrated to the new contract; when subsequently modifying the task constructor, you still need to retrieve the direct construction point to avoid missing JS and internal combination calls.

## 8. Task migration list

There are currently 25 discoverable tasks (plus features) in the main assembly, of which 16 have `Plan` scope and 7 declare exclusive setting interfaces:

| Task class | TaskId | Parameters | Data | Range | Grouping | One-stop sequence | Description |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `OneDragonTask` | `one_dragon` | `OneDragonParam` | `NoData` | Independent | Daily rewards | — | The old one-stop portal is reused for independent operation and cross-instance distribution, and is not added to the plan list |
| `ClaimMailRewardsTask` | `claim_mail` | `NoParam` | `NoData` | Independent, planned | Daily rewards | 1 | Original `DoOnce` logically becomes `RunAsync` |
| `GoToCraftingBenchTask` | `craft_condensed_resin` | `CraftCondensedResinParam` | `CraftCondensedResinData` | Independent, planned | Daily rewards | 2 | The country and the number of reserved resins are passed in as parameters, and the old one-stop configuration file is no longer read |
| `AutoDomainTask` | `auto_domain` | `AutoDomainParam` | `ResinClaimData` | Independent, Planned | Resin and Combat | 3 | Merged into original `AutoDomainConfig` business fields; resin set to `resin_usage` |
| `AutoBossTask` | `auto_boss` | `AutoBossParam` | `ResinClaimData` | Independent, Planned | Resin and Combat | 4 | Retain the internal reward callback that is not serialized; combat configuration can be passed in with parameters; resin is set to `resin_usage` |
| `AutoStygianOnslaughtTask` | `auto_stygian_onslaught` | `AutoStygianOnslaughtParam` | `ResinClaimData` | Independent, Planned | Resin and Combat | 5 | No waiting for main screen; resin set to `resin_usage` |
| `AutoLeyLineOutcropTask` | `auto_ley_line_outcrop` | `AutoLeyLineOutcropParam` | `ResinClaimData` | Independence, plan | Resin and battle | 6 | The parameters carry this business setting; the resin setting is `resin_usage` |
| `ClaimDailyRewardsTask` | `claim_daily_rewards` | `DailyRewardsParam` | `NoData` | Independent, plan | Daily rewards | 7 | Combination experience points, Adventurers Association, Travel |
| `GoToSereniteaPotTask` | `serenitea_pot_rewards` | `SereniteaPotParam` | `NoData` | Independent, planned | Daily rewards | 8 | How to bring parameters into the pot and purchase goods; return if not completed `Failed(page_not_reached)` |
| `ClaimBattlePassRewardsTask` | `claim_battle_pass` | `NoParam` | `NoData` | Independence, planning | Daily rewards | — | |
| `ClaimEncounterPointsRewardsTask` | `claim_encounter_points` | `NoParam` | `NoData` | Independent, planned | Daily rewards | — | Return if not completed `Failed(page_not_reached)` |
| `ReturnMainUiTask` | `return_main_ui` | `NoParam` | `NoData` | Planning | Tools | — | Back `Succeeded` |
| `AutoFightEntryTask` | `auto_fight` | `AutoFightParam` | `NoData` | Independence, planning | Resin and combat | — | Choose TXT, JSON, combo or keyboard and mouse implementation according to strategy; the original TXT implementation is still called `AutoFightTask` |
| `AutoWoodTask` | `auto_wood` | `WoodTaskParam` | `NoData` | Independence, planning | Collection and life | — | |
| `AutoFishingTask` | `auto_fishing` | `AutoFishingTaskParam` | `NoData` | Independent, planning | Collection and life | — | Screenshot service injected from constructor |
| `AutoArtifactSalvageTask` | `auto_artifact_salvage` | `AutoArtifactSalvageTaskParam` | `NoData` | Standalone, Plan | Tools | — | Languages ​​and localizers moved to constructors |
| `UseRedemptionCodeTask` | `redeem_code` | `UseRedemptionCodeParam` | `NoData` | Independent, plan | Tools | — | Parameter carrying redemption code list |
| `AutoGeniusInvokationTask` | `auto_genius_invokation` | `GeniusInvokationTaskParam` | `NoData` | Independent | Mini-game | — | Don’t wait for the main interface |
| `AutoMusicGameTask` | `auto_music_game` | `AutoMusicGameParam` | `NoData` | Independent | Mini-game | — | Don’t wait for the main interface |
| `AutoAlbumTask` | `auto_album` | `AutoMusicGameParam` | `NoData` | Independent | Mini-game | — | Don’t wait for the main interface |
| `AutoCookTask` | `auto_cook` | `NoParam` | `NoData` | Independent | Collection and Life | — | |
| `AutoComboBuildTask` | `auto_combo_build` | `NoParam` | `NoData` | Standalone | Tools | — | |
| `GetGridIconsTask` | `get_grid_icons` | interface, star suffix, quantity | `NoData` | standalone | debugging | — | parameters moved out of constructor |
| `GridIconsAccuracyTestTask` | `grid_icons_accuracy_test` | Interface, quantity | `NoData` | Standalone | Debugging | — | Parameters moved out of constructor |
| `InventoryCountComparisonTask` | `inventory_count_comparison` | Comparison target | `NoData` | Standalone | Debug | — | |

Tasks that only implement the interface and do not add features:

- `AutoFightTask`(TXT), `AutoFightJsonTask`, `AutoFightKeyMouseTask`: The specific implementation that `AutoFightEntryTask` is dispatched to. `ICombatTaskFactory` returns `ISoloTask<AutoFightParam, NoData>`.
- `AutoComboRunTask`: Constructor receives behavior tree session.
- `AutoEatTask`, `CountInventoryItem`: Currently only JS is used, and the data is packaged as `AutoEatData`, `InventoryCountData` respectively.
- `AutoOpenChestTask`、`ShellTask`。

Keep ordinary classes and do not implement interfaces:

- `GoToAdventurersGuildTask` and other classes that only do sub-steps;
- `CheckRewardsTask`、`WaitForGameReadyTask`、`BlessingOfTheWelkinMoonTask`。

## 9. Plug-in reserved (R6)

I only do three things in this issue:

- The registry's construction parameter is the assembly list. After loading the plug-in in the future, just add the plug-in assembly, and the discovery and verification logic does not need to be changed.
- The ID of the plug-in task must be written as `{pluginId}.{name}`, and the built-in independent task ID does not contain a dot. Pulonia's mission types are unified to `solo.{TaskId}`.
- `GameTask/SoloTask` (excluding `Execution` subdirectory) does not reference View, ViewModel and Pulonia, and can be split into abstract assemblies referenced by plug-ins in the future.

Leave it to the actual implementation of the plug-in:

- **Load Isolation:** Each plugin uses an independent `AssemblyLoadContext` while sharing abstract assemblies and WPF.
- **Host API:** A stable host API is required, and plug-ins should not directly rely on all members of `GameRuntime` and `AllConfig`.
- **Security:** The plug-in DLL runs with the same permissions as the main program, and .NET does not have an in-process sandbox. Therefore plugins must be turned off by default, enabled on a user-by-user basis, and the source and hash displayed.

## 10. Change list

| Original implementation | Current results |
| --- | --- |
| `GameTask/ISoloTask.cs` (`ISoloTask`, `ISoloTask<T>`) | Removed, replaced by `GameTask/SoloTask/ISoloTask.cs` (`ISoloTask<TParam, TData>`) |
| `SoloTaskType` enumeration | Delete, use `TaskId` constant of each task class instead |
| `SoloTaskRegistry` | Keep the class name, handwritten switch to scan characteristics |
| `SoloTaskExecutionService`, `SoloTaskModels.cs` | Keep the class name and move it to `Execution/`; `TaskType` field is changed to string `TaskId` |
| `SoloTaskRunResult`, `SoloTaskRunOutcome` | Keep the class name and move it to `Execution/`; add `TaskResult`; `Failed` be changed to `Faulted` |
| `TaskRunner.RunSoloTaskAsync` | Keep the method name and change it to two overloads that return `SoloTaskRunResult` |
| `TaskRunner.RunSoloTaskWithResultAsync`, `_name` | Delete |
| `SoloTaskButton`, `SoloTaskButtonState`, `SoloTaskInstanceWindow` and their VMs, `ManageSoloTask` | Reserved names, parameters changed from enums to strings |
| `Name` attributes of each task class | Delete, the display name is provided by the attribute |
| Original TXT combat implementation `AutoFightTask` | Keep the original name and add a discoverable unified entrance `AutoFightEntryTask` |
| `AutoBossParam.RewardClaimedCallback` | Reserved as a non-serialized `internal` callback, the old one-stop and Pulonia maintain the cumulative number of times |
| The code for reading the old one-stop configuration file in the two Job tasks | Delete and pass in parameters instead |
| `PuloniaBuiltinTaskExecutor`, `PuloniaCombatTaskExecutor`, `PuloniaCombatTaskSettings` | Removed, replaced by `PuloniaSoloTaskExecutor` |
| `PuloniaOneDragonDefaults` | Reserved as data factory, `OneDragonOrder` generation list defined by capabilities |
| `PuloniaOneDragonFixedSettingsViewModel` and the original exclusive setting interface | changed to non-generic `SoloTaskSettingsViewModel` and `XxxSettingsView` / `XxxSettingsViewModel`. There are currently 7 sets in total, located in the `SoloTaskSettings` directory |
| `PuloniaGameTaskCoordinator`, `PuloniaGameTaskLease` | remain; step D unified to `GameTaskLease` has not yet been implemented |

Left unchanged: JS host type `SoloTask` (`Core/Script/Dependence/Model/SoloTask.cs`), and the visible members of the 6 parameter host types.

## 11. Implementation steps

The following status is checked based on the current workspace on 2026-10-24. "Implemented" means that the code has been implemented. It does not mean that all unit tests have been re-run this time or that the actual game acceptance has been completed.

| Steps | Content | Current Status | Validation Scope |
| --- | --- | --- | --- |
| A. Task layer and independent operation | Generic contract, registry, running service, TaskRunner, IPC, page and hotkey, JS, old one-stop service and scheduler call point; delete old interface and `SoloTaskType` | Implemented | Code retrieval; existing running service state machine test |
| B. One-stop task and Pulonia execution | Job task, `PuloniaSoloTaskExecutor`, structured results, default list and import | Implemented | Code verification; existing parameters/Schema, import and default list test |
| C. Interface | Setting features and 7 sets of exclusive interfaces, common settings VM, menu, creation dialog box, type and result display | Implemented | Existing menu, parameter editing override and dual theme view instantiation/layout testing |
| D. Session lease merging | Use `GameTaskLease` to replace the coordinator and `TaskRunner`'s duplicate session code | Not yet implemented; nesting detection and waiting script updates have been completed | Still needs to be implemented; there is a test of the coordinator rejecting nested acquisition |
| E. Parameter metadata form (reserved) | R3 | Not implemented, continue to be reserved | — |
| F. Plug-in loading (reserved) | R6 | Not implemented, continue to reserve | — |

Step A has directly replaced the old contract, and the current warehouse does not retain the old `ISoloTask` / `ISoloTask<T>` as a transitional compatibility layer.

## 12. Implemented choices and subsequent boundaries

1. **JS API reserved:** Continue to retain `SoloTask` host type name, existing task calling method, public construction and member semantics of 6-parameter host type; internally use new task contract.
2. **Parameter serialization:** System.Text.Json has been used; strict verification of unknown fields is only provided by specific boundaries such as Pulonia Schema, see 5.3.
3. **Cumulative number of bosses:** Internal reward callbacks are retained, and the accumulated times will not be lost when canceled; the original plan to delete callbacks has not been adopted.
4. **Independent task page parameter delivery:** The parameters have been constructed by the main instance and then serialized and delivered; other global configuration dependencies still exist, see Section 4.
5. **How ​​to add tasks without parameters:** The creation dialog box has been skipped on the two pages and inserted directly; tasks with parameters are given priority to display the exclusive setting interface.
6. **Pulonia Interface Terminology:** Menus and type displays use "Independent Tasks".
7. **Follow-up boundaries:** Unified session lease (D), parameter metadata form (E) and plug-in loading (F) cannot be marked as completed; these three items do not affect the judgment that steps A-C have been implemented.

## 13. Code verification and verification records

This time, the current workspace on 2026-10-24 shall prevail, including existing uncommitted changes in the workspace; only this article and the design document index will be updated, and the business code will not be modified. Implementation deviations listed centrally in the 3rd edition have been merged back into the text to avoid inconsistencies between protocols and implementation records.

| Checklist | Current Code Basis |
| --- | --- |
| Generic contracts, structured results, registration and dynamic calls | [`ISoloTask.cs`](../../BetterGenshinImpact/GameTask/SoloTask/ISoloTask.cs), [`SoloTaskRegistry.cs`](../../BetterGenshinImpact/GameTask/SoloTask/SoloTaskRegistry.cs), [`SoloTaskDescriptor.cs`](../../BetterGenshinImpact/GameTask/SoloTask/SoloTaskDescriptor.cs) |
| Independent running, cancellation and completion events | [`TaskRunner.cs`](../../BetterGenshinImpact/GameTask/TaskRunner.cs), [`SoloTaskExecutionService.cs`](../../BetterGenshinImpact/GameTask/SoloTask/Execution/SoloTaskExecutionService.cs) |
| Early termination of abnormal transfer result | [`SoloTaskAbortException.cs`](../../BetterGenshinImpact/GameTask/SoloTask/SoloTaskAbortException.cs), [`SoloTaskExtensions.cs`](../../BetterGenshinImpact/GameTask/SoloTask/SoloTaskExtensions.cs) |
| Pulonia execution, cumulative number of bosses and Schema | [`PuloniaSoloTaskExecutor.cs`](../../BetterGenshinImpact/Pulonia/Executors/PuloniaSoloTaskExecutor.cs), [`PuloniaSoloTaskSchema.cs`](../../BetterGenshinImpact/Pulonia/Services/PuloniaSoloTaskSchema.cs) |
| Default list and menu of registry driver | [`PuloniaOneDragonDefaults.cs`](../../BetterGenshinImpact/ViewModel/Pages/Pulonia/PuloniaOneDragonDefaults.cs), [`PuloniaTaskMenuBuilder.cs`](../../BetterGenshinImpact/ViewModel/Pages/Pulonia/PuloniaTaskMenuBuilder.cs) |
| Non-generic settings VM, factory and global template | [`SoloTaskSettingsViewModel.cs`](../../BetterGenshinImpact/ViewModel/SoloTaskSettings/SoloTaskSettingsViewModel.cs), [`SoloTaskSettingsFactory.cs`](../../BetterGenshinImpact/ViewModel/SoloTaskSettings/SoloTaskSettingsFactory.cs), [`SoloTaskSettingsTemplates.cs`](../../BetterGenshinImpact/ViewModel/SoloTaskSettings/SoloTaskSettingsTemplates.cs) |
| The original TXT implementation is retained and a unified entrance is added | [`AutoFightEntryTask.cs`](../../BetterGenshinImpact/GameTask/AutoFight/AutoFightEntryTask.cs) |
| Sessions are still managed by two paths, and unified lease has not been implemented | [`PuloniaGameTaskCoordinator.cs`](../../BetterGenshinImpact/Pulonia/Services/PuloniaGameTaskCoordinator.cs), [`PuloniaLocalNodeRunner.cs`](../../BetterGenshinImpact/Pulonia/Services/PuloniaLocalNodeRunner.cs), [`GameTaskSessionScope.cs`](../../BetterGenshinImpact/GameTask/GameTaskSessionScope.cs) |

This time, the compilation command agreed upon by the warehouse is executed:

```powershell
dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug -nologo -tl:off -clp:ErrorsOnly
```

Result: **Failed with exit code 1**. WPF compilation reported `BG1002`, missing intermediate product `BetterGenshinImpact/obj/x64/Debug/net10.0-windows10.0.22621.0/View/Windows/SoloTaskInstanceWindow.baml`. Therefore, this time it is not possible to confirm that the entire solution in the current workspace is compiled and passed; nor is it possible to run unit tests or programs. The successful historical construction recorded in the 3rd edition does not serve as the conclusion of this verification.
