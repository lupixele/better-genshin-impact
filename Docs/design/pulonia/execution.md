# Pulonia: Execution, recovery and API

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

Explain how a run is queued, executed, canceled, determined, and continued, as well as how to access it from C#. See [Result, CD and Storage](results-and-storage.md) for route CD and placement semantics. 2026-10-24 Check according to current code. Implementation status: Rewritten according to [Instance, Account and Route CD Overall Design](../instance-account-model.md), the code has been implemented on 2026-11-01, pending user acceptance, see [Overall Design Section 15](../instance-account-model.md#15-实施记录).

## Execution structure and resource life cycle

```mermaid
flowchart LR
    Entry["页面 / 定时 / 热键 / 命令行 / C#"] --> Service["PuloniaTaskService<br/>每个实例一份"]
    Service --> Builder["PuloniaTaskBuilder<br/>固定快照"]
    Service --> RunState["PuloniaTaskRunStateStore<br/>本实例 state.json"]
    Service --> Account["PuloniaAccountService<br/>运行账户 · 账户占用 · 完成记录"]
    Service --> Local["PuloniaLocalNodeRunner"]
    Service -. "一步下发 IPC pulonia.run.*（仅主实例 → 子实例）" .-> Child["子实例 PuloniaTaskService"]
    Local --> Coord["PuloniaGameTaskCoordinator"]
    Local --> Executors["IPuloniaTaskExecutor"]
```

| Section | Responsibilities |
| --- | --- |
| `PuloniaTaskService` | Unified entrance (implementation `IPuloniaTaskService`), serial queue of this instance, admission review, determination of running account, snapshot tree arrangement, route CD determination, run preview, retry, final status, archiving, and continuation. Each instance has a copy, which is the coordinator, and checks the timing triggers that this instance is responsible for; the main instance is also responsible for planning hot keys and one-step delivery to sub-instances. It is composed of partials such as `.Accounts`, `.RouteCooldown`, `.RunState`, `.Scheduling`; `RunState` is its internal variable operating state. The one-step sending and receiving is at `Pulonia/Remote/`: `PuloniaRunDispatcher` for the main instance, `PuloniaRunDispatchHost` for the sub-instance |
| `PuloniaAccountService` | Implements `IPuloniaAccountService`, which belongs to the application service layer: read and write account directory, instance current account, account occupancy, pre-switch check, UID comparison and account progress (completion record, number of leader awards). Storage is still responsible for `PuloniaTaskStore`, and the account-related part is split into two partials: `PuloniaTaskStore.Accounts` and `PuloniaTaskStore.AccountProgress`. `PuloniaTaskService` It determines the operating account, judgment and writing completion record through it, and no longer directly holds the ledger |
| `PuloniaTaskRunStateStore` | The memory copy and the only write entry of this instance `User/Pulonia/instances/<目录名>/state.json` are only written by this instance. When the writing fails, the circuit fuse is blown, see [storage](results-and-storage.md#实例运行状态). Completion records no longer included |
| `PuloniaLocalNodeRunner` | This process performs a node attempt or an account preparation; each instance holds one copy with the same code |
| `PuloniaGameTaskCoordinator` | Issue game task lease `PuloniaGameTaskLease` |
| `IPuloniaTaskExecutor` | 6 specific executors, registered according to the task type declared by `Definitions`, and an error will be reported when the type is registered repeatedly |
| `PuloniaTaskTriggerHost` | Backend hosting service, each instance runs: a scheduled check is called every second, and only the scheduled triggers responsible for this instance are processed; the command line `--pulonia-run` is submitted locally on the instance where the startup parameters are located; only this service of the main instance registers the scheduled hotkey. See[Triggers and Hotkeys](scheduling.md) |

Whether the ability is required by the game is declared by `PuloniaTaskDefinition.RequiresGameSession`: Route, JS, keyboard and mouse, and independent tasks are required, Shell and C# are not required. Nodes that are not needed for the game do not take leases and do not start the screenshotter.

### Game mission lease

The order of `PuloniaGameTaskCoordinator.AcquireAsync`:

1. When you are currently in a task session (`GameTaskSessionScope.IsActive`), an error message "Currently in a task session, you cannot acquire the game task lease again" is reported directly. Nested acquisition will not deadlock.
2. Waiting for global task lock `TaskControl.TaskSemaphore`, mutually exclusive with independent tasks and old configuration groups.
3. `GameRuntimeService.StartAsync` Prepare the running environment on demand; an error will be reported if the environment is empty or is stopping.
4. Wait for the automatic update of the subscription script to end, up to 10 minutes. An error will be reported after timeout and this node will not be executed.
5. Enter task mode (trigger scheduling, masking, window activation) and return the lease.

When the lease is released, all `InputHub` keys are released, the mask is cleared and the task lock is returned, and the game session is retained for reuse by the next node. If any step fails, the lock will be cleaned up and then returned. `PuloniaGameTaskCoordinator` and `TaskRunner` still have a session code each, merged into a unified `GameTaskLease` See [task-contract.md](../task-contract.md) step D, which has not been implemented yet.

## Queue and execution order

Each instance has its own serial queue, and only one run of this instance is executed at a time. The queues of different instances are parallel, and the same account is guaranteed not to run at the same time by [account occupied](../instance-account-model.md#45-账户占用). the main instance in one step. The consumption cycle is awakened by the `SemaphoreSlim` signal. Each time the request triggered by the "Stop Current" policy is selected, priority is given, and the others are in order of submission time.

One run sequence:

1. **Admission review** (only trigger requests, when the execution instance is dequeued): re-read the plan. If the trigger is deleted, disabled, the configuration version changes, or the plan's running account settings change, it will be recorded as "cancelled"; if the deadline is exceeded, it will be recorded as "expired"; if the plan cannot be read, it will be recorded as "pending".
2. **Determine the running account** (executed when the plan contains enabled game nodes, the ordinary plan is the same as one-stop; only the plans for Shell and C# nodes do not determine the running account). The current account of the instance reads the latest settings at this time, rather than at submission: the previous run in the queue switches accounts, and subsequent runs with the current account are executed for the switched account. See [General Design 4.4](../instance-account-model.md#44-运行开始时确定运行账户) for rules:
   - **Follow current account** (Plan `account_id` is empty): The running account is the current account of this instance; when the current account is "Undetermined", it enters pending processing and is prompted to set the current account of this instance first. After obtaining the account occupation, do UID comparison: the current account has filled in the UID and the UID is read once when the game is stopped on the main interface. Only screenshots are taken, no keys are pressed, and it takes about 3 seconds at most. In case of inconsistency, the mask log will warn and notify, and the operation will proceed as usual, and the progress will still be recorded under the current account name of the instance; if it cannot be read or the current account does not have a UID, it will be recorded as unmatched and no prompt will be given. The UID is no longer read in node execution.
   - **Specified account** (`account_id` is `acc_…`): Obtain the occupation of the target account first. If the acquisition fails, it will directly enter the pending process without switching. Then use the existing number switcher and return to the main interface to read the UID. If it is equal to the UID of the target account, it will not switch. When not equal, only the local PC official server window (main instance or desktop clone) and the target account has login information will be switched. Do [Check before switching](../instance-account-model.md#46-切换前检查) before switching: When the current account of another online instance is the target account, the interface of this instance will prompt for confirmation when running manually. Trigger submission and main instance delivery will not switch and will be pending. The UID read after switching must be consistent with the target account. If the Yuanyuanshen instance or the target account does not have login information, it cannot be switched, and it will enter pending processing: "The person logged in in the game is not B, and this instance cannot be switched to B." After the verification is successful, change the current account of the instance to the target account. The verification results and the "Switch Account" node results are placed together before the business node is executed. When the switch fails midway (for example, you have logged out or stopped at the login interface), the current account of the instance is changed to "Undetermined". Please see [Multiple Accounts](accounts.md) for number cutting and verification details.
   - When the account occupation fails, it will be processed and will not be queued to wait.
   - Run log writes `account_id`, `account_source` (`instance_current` or `specified`), `verified_uid` (only has value when specifying account) and `uid_check` (only has value when following current account: `matched`, `mismatched` Also note the UID read, or `skipped`); route CD The server offset is written as `server_time_zone` for the running account.
   - When the running account cannot be determined (the current account is not determined, occupancy conflicts, cannot be switched, switching or verification fails), the entire run will be pending and the business node will not be executed.
3. **Depth-first traversal of the snapshot tree**, for each leaf:
   1. Nodes that are disabled or confirmed to be completed during continuation are recorded as skipped;
   2. The map tracking node determines the route CD based on the completion record of the running account (compare the file modification time before determination, and re-read if there is any change). If it is still in the CD or has been completed once, it will be skipped (reason code `pathing.cooldown_active` / `pathing.cooldown_completed`, and the current node message will be updated) and continue with subsequent nodes;
   3. Each attempt: when the game is needed, get the game lease from `PuloniaLocalNodeRunner`; specify the account to run and then verify the UID, and then call the executor;
   4. The node results are placed on the disk. When the map tracking is successful, write two places in a fixed order: first write the completion record to `accounts/<账户 ID>/route-completions.json` of the running account within `.writer.lock`, and then trigger `AccountProgressChanged` after writing; then write the node results and the completed route to the state.json of this instance. When the crash occurs between the two steps, the completion record already exists, and the run will become "interrupted" after restarting. If you continue or run the next time, you will press CD to skip this route. When the completion of record writing fails, the fuse will be blown according to the existing rules and the automatic operation of this instance will be stopped. Other nodes only write state.json. See [Overall Design 5.4](../instance-account-model.md#54-写入顺序);
   5. If failed, press `max_retries` and `retry_delay_seconds` to try again, and when exhausted, press `failure_behavior` to arrange.
4. **Final state**: After all executors exit, it will be judged by `ResolveFinalStatus` once.
5. **Archive**: Run `pending_archives` that enters the state.json of this instance first, writes the immutable history of the shared history directory, and then moves it out.

Lease retrieval is completed within each attempt and is not held across retries: after the running environment is stopped, it will be prepared again for the next attempt. If the lease fails, it will be retried as a normal node failure. CD determines that the nodes in CD will not occupy the game before taking the lease. For the operation of the specified account, each node that needs the game will verify the UID again according to the existing rules after obtaining the input (whether it will be changed to only verify after preparation and recovery is pending D7); if the verification fails, throw `PuloniaGenshinAccountException`, do not enter the node and try again, and the entire run will be pending. No node verification will be performed following the operation of the current account.

The address of the current execution node is only updated in the memory and is not written to disk separately; continuation and interruption recovery only rely on the results of the snapshot and the node that has been placed on the disk.

### Running status and final judgment

Running status `PuloniaTaskRunStatus`: Queued, Running, Canceling, Succeeded, Failed, Cancelled, TimedOut, Interrupted, NeedsAttention, Expired. Node status `PuloniaTaskNodeStatus`: Skipped, Succeeded, Failed, Cancelled, TimedOut, NeedsAttention. The degree of completion returned by the executor `PuloniaTaskOutcomeKind`: Succeeded, ExecutedUnverified, PartiallySucceeded, Failed, Cancelled, Skipped, NeedsAttention (the merger of the two sets of node enumerations is pending).

The judgment order of `ResolveFinalStatus`:

1. The run token is canceled and the process ends with cancellation: TimedOut when the total time limit expires without explicit stop, otherwise Cancelled.
2. The running account cannot be determined (including account occupation conflicts), or the UID verification fails: NeedsAttention.
3. Other exceptions: NeedsAttention when the key status write has been blown, otherwise it is Failed (execution infrastructure fails).
4. The plan is completed: When a node fails after exhausting retries, it is Failed, otherwise it is Succeeded.

The judgment only looks at the execution results and exceptions, and does not compare the progress text.

## Cross-instance execution (one-step delivery)

This section replaces the original "Cross-instance dispatch" section. The original anchor point `#跨实例派发` no longer exists, and the reference should be changed to this section. See [Overall Design 6.2](../instance-account-model.md#62-每个实例自己协调运行) and [6.3](../instance-account-model.md#63-一步下发) for rules.

rule:

- **Each instance coordinates itself. ** Runs submitted by the sub-instance from its own interface, its own timed trigger or command line `--pulonia-run` are executed in this instance without going through IPC. It can also run when the main instance is not online.
- **Execution instances** are identified by instance keys: main instance `primary`, desktop clone `child_session`, and Yuanshen instance `webview:<小写实例名>`. The instance key of the desktop clone does not have a session number; the original `PuloniaTaskExecutionTarget` has been deleted.
- **The main instance is only delivered in one go. ** One-step delivery is only used for manual running on the main instance interface ("Run on" selects the sub-instance), use the following operations:

| Operation | Direction | Content |
| --- | --- | --- |
| `pulonia.run.submit` | Main → Sub | Plan ID, plan revision number, execution scope (`target_task_id`) |
| `pulonia.run.cancel` | Main → Sub | Run ID |
| `pulonia.run.changed` | Child → Master | Run ID, status, current node message. Only the runs issued by the main instance are reported |

- The child instance reads the shared plan after receiving `pulonia.run.submit`. If the revision numbers are inconsistent, it will be rejected and the prompt "The plan has changed, please rerun" will be prompted; if they are consistent, a snapshot will be generated, placed in the queue of this instance, and the running ID will be restored immediately.
- Subsequent determination of the running account, snapshot tree arrangement, route CD determination, node results, running status and history are all completed and placed on the sub-instance. The running account is determined by the sub-instance in Step 2 of [queue and execution order](#队列与执行顺序), using the current account of the sub-instance.
- "Run on" can be multiple-selected, and each execution instance will be issued once; only one execution instance can be selected for the plan of the specified account. Before submitting, press [Account Occupancy](../instance-account-model.md#45-账户占用) to check whether the current account of each instance is duplicated.
- "Run on" only lists online child instances.
- Accepted runs by child instances are not canceled when the master instance crashes or loses IPC. During the disconnection period, the main instance page displays these runs as "Connection disconnected, status unknown" and cannot be stopped remotely. It needs to be stopped on the sub-instance interface. After the sub-instance reconnects to the main instance, it will reissue the unfinished running status issued by the main instance. Normal exit of the master instance is still subject to exit protection (Design A2).
- **Stop**: Each instance can only stop the running of its own instance; the master instance can also use `pulonia.run.cancel` to stop the running of its own. The stop hotkey of the main instance only affects the local running of the main instance. The running on the sub-instance is stopped locally on the sub-instance (page, stop hotkey, screenshot stop, application close); the running delivered by the main instance can also be stopped on the main instance page.
- **Execution Record**: The running record is increased by `instance`. The history directory `User/Pulonia/history/` is shared by all instances, and each instance only writes its own runs. The execution record page of any instance displays the running of all instances: completed reading from the history directory, queued and running read-only state.json of each instance.
- The direction rules remain unchanged: sub-instances cannot deliver operations to the main instance or other sub-instances.
- Neither timing nor hotkeys go through IPC: the timing trigger is checked by the execution instance itself, and is submitted locally to this instance when it reaches the point, and enters the queue of this instance. The main instance does not check the timing for the sub-instance, nor does it issue it for it; the scheduled hotkey is only registered in the main instance, and is only executed in the main instance. See [统筹设计 6.4](../instance-account-model.md#64-触发器) and [触发与热键](scheduling.md#运行边界).
- `pulonia.node.start`, `pulonia.node.cancel`, `pulonia.node.finished`, as well as `PuloniaRemoteExecutionBroker` and `PuloniaRemoteNodeHost` have been removed, and the ~900 KB dispatch load cap is no longer required. `pulonia.node.report`, execution channel, and `remote_active_runs` were previously deleted.

```mermaid
sequenceDiagram
    participant P as 主实例
    participant C as 云原神 A
    participant S as User/Pulonia（共享文件）
    P->>C: pulonia.run.submit(计划, 修订号)
    C->>S: 读取计划，校验修订号
    C-->>P: 已接受，运行 ID
    Note over C: 本实例队列 → 读取当前账户 → 取得账户占用 → UID 比对 → 执行
    C->>S: 写完成记录（账户目录）
    C->>S: 写运行状态与历史（实例目录、历史目录）
    C-->>P: pulonia.run.changed（只用于显示）
    Note over P,C: 主实例断开不影响 C 的运行
```

See [Multi-instance Named Pipe Protocol](../multi-instance-ipc.md) for protocol details. The sub-instance will be written `User/Pulonia` (original pending D15 conclusion), `.writer.lock` and the revision number of the account directory is retained.

## Cancellation, time limits and threads

- Each run has an independent `CancellationTokenSource`, which is associated with the total time limit and application shutdown; when the node times out, a new associated token is created. When the run starts, register a cancellation callback with `TaskStopService` of the instance executing it, and log out when it ends; each instance only registers the run executed by this instance.
- Canceling the request does not mean that the request is stopped and completed: the status first changes to Canceling. After the executor exits and the keys and resources are released, it is determined to be Canceled and the next item in the queue of this instance is released.
- When the master instance cancels the runtime issued by itself, it sends `pulonia.run.cancel`. The sub-instance cancels it according to the same process, and the status is reported by `pulonia.run.changed`. Disconnecting or exiting from the master instance does not cancel the run that the child instance has accepted.
- No total time limit is established when requested `TimeoutSeconds` is null (default); pages and triggers do not provide total time limit input. The requested `DeadlineUtc` only controls whether it can be started, and is separate from the total running time.
- The "Stop Current" busy policy only takes effect on trigger requests and applies to this instance: after successfully enqueueing disk writing in the queue of this instance, calling `TaskStopService.StopAll` of this instance will stop all registered runs of this instance, not just the same plan; the running of other instances will not be affected (limiting the scope or deleting this policy is pending D8).
- Shell reads the output asynchronously and records the exit code; when it times out or cancels, it ends the process tree it owns and confirms the exit.
- WPF windows, hooks, and objects that rely on the message loop are created and released in the UI thread; execution, scanning, and indexing are in the background, and the service layer does not depend on `Dispatcher`.

## Exception recovery

Roadmap step 8 (Bounded Recovery) is on hold, the following is the design direction and is **not yet implemented**. In the current implementation, account preparation and verification failures and critical status writing failures will be pending; other exceptions will be handled as node failures. According to the overall design, "account preparation and verification failure" is expanded to include the running account cannot be determined (including account occupation conflicts) and UID verification failure.

| Scenario | Recommended Behavior |
| --- | --- |
| Loading, short-term network fluctuations | Wait for the target status within the timeout budget, retry a limited number of times to avoid continuous clicks |
| Known sun and moon cards and known reward pop-ups | Processed by a dedicated processor, confirm that the interface is stable before continuing |
| Enter the known plot/menu | Press the clear identification result to exit; the mission is re-prepared to the starting state |
| The account has been jacked, verification code is required, and the UID does not match | Stop the automatic execution of the account, enter the pending process, and do not log in infinitely to grab the account |
| The game exits and screenshots are invalid | Rebuild the session according to the configuration and recheck the UID and game status |
| Insufficient backpack space and insufficient resources required for the task | Return with a clear reason and exit this ability without automatically destroying items |
| Version update or unknown interface | Save diagnostic screenshots and steps; limited recovery is still unknown and pending |

Recovery actions cannot send input at the same time as business actions; task internal retries share the total duration and total number of times budget with public recovery. After game input, you must wait for a response before recognizing it, and old frames cannot be used to determine success. We do not promise that "all unknown interfaces will automatically recover", we only try within a clear budget and provide a continuation position.

## Continue running

`ResumeAsync(runId, startTaskAddress?, allowUncertainReplay)` Create a new run using the original snapshot of the historical run, and the new run `resumed_from_run_id` points to the original run:

- **Continue from last time**: Skip the node address that has been confirmed to be successful (node ​​Succeeded and completion level Succeeded) in the original run, and execute the remaining nodes; "Executed, unverified" nodes are not considered completed.
- **Start from this node**: The node before the explicit starting point is considered completed, and the nodes after the starting point are re-executed (confirmed success may also be repeated, and the interface will ask for confirmation).
- When the original run is pending, or the last result of any node is uncertain (NeedsAttention or ExecutedUnverified), `allowUncertainReplay=true` must be passed; the interface will only pass it after user confirmation.
- Review the resources in the snapshot before continuing: warehouse resources recalculate fingerprints from the retained archive of the original confirmed version, and local resources recalculate file or JS fingerprints; if they are inconsistent or unavailable, refuse to continue and prompt to rerun with a new version.
- The resumption is executed in the instance that initiated the resumption, and the original running account and route CD server offset are used. See [Design 4.4](../instance-account-model.md#44-运行开始时确定运行账户) for the rules:
  - The original run is for a specified account. Verify the original `verified_uid` according to the rules of the specified account. Use the current credentials of the account when logging in.
  - The original running account follows the current account. It is required that the current account of this instance is the same as the original running account. If they are different, you will be prompted to modify them first; if they are the same, do the UID comparison as usual.

Only node-level continuation is supported and does not require any JS, Shell or C# to resume from a certain line.

## C# interface

In-process interface, `IPuloniaTaskService` and `IPuloniaAccountService` are registered in the DI of each instance. External process clients (named pipes or HTTP) are not in the current scope; there are only [One-step delivery](#跨实例执行一步下发) of `pulonia.run.*` between instances.

```csharp
namespace BetterGenshinImpact.Pulonia.Services;

public interface IPuloniaTaskService
{
    IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }
    string? RecoveryNotice { get; }                       // 启动恢复提示：备份回退、中断运行、跳过的坏历史等
    event EventHandler<PuloniaTaskRunChangedEventArgs>? RunChanged;

    Task<string> EnqueueAsync(PuloniaTaskRequest request, CancellationToken ct = default);   // 返回运行 ID
    // 子实例接受 pulonia.run.submit：修订号不一致时拒绝，一致时与本地提交相同地入队
    Task<string> EnqueueDispatchedAsync(string planId, long planRevision, string? targetTaskId,
        CancellationToken ct = default);
    Task<PuloniaTaskRunView> GetRunAsync(string runId, CancellationToken ct = default);
    Task<IReadOnlyList<PuloniaTaskRunView>> ListRunsAsync(CancellationToken ct = default);
    Task<PuloniaTaskRunView> WaitForCompletionAsync(string runId, CancellationToken ct = default);
    Task CancelAsync(string runId, CancellationToken ct = default);
    // 只发出取消、不等待执行器退出，供 pulonia.run.cancel 使用
    Task RequestCancelAsync(string runId, CancellationToken ct = default);
    Task<string> ResumeAsync(string runId, string? startTaskAddress = null,
        bool allowUncertainReplay = false, CancellationToken ct = default);
    // accountId 为界面临时查看的账户；为空时按计划的运行账户设置选择
    Task<PuloniaTaskRunPreview> PreviewAsync(PuloniaTaskRequest request, string? accountId = null,
        CancellationToken ct = default);

    // 定时检查：每个实例都调用，只处理本实例负责的定时触发器
    Task CheckTriggersAsync(IReadOnlyList<PuloniaTaskPlan> plans,
        IReadOnlyCollection<string>? unreadablePlanIds = null, CancellationToken ct = default);
    // 计划热键：只在主实例调用
    Task FireHotkeyAsync(string planId, string triggerId, CancellationToken ct = default);
    // 只含本实例处理过的触发器：本实例负责的定时，主实例另含计划热键
    IReadOnlyList<PuloniaTaskTriggerStatus> GetTriggerStatuses();
}
```

```csharp
namespace BetterGenshinImpact.Pulonia.Services;

public interface IPuloniaAccountService
{
    // 账户目录 User/Pulonia/accounts.json；狛荷屋也从这里读取 UID 列表、订阅账户变化
    Task<PuloniaGenshinAccountSettings> LoadAccountsAsync(CancellationToken ct = default);
    event EventHandler? AccountsChanged;

    // 实例当前账户：instances/<目录名>/settings.json 的 current_account_id；null 表示“未确定”
    Task<string?> GetCurrentAccountIdAsync(string instanceKey, CancellationToken ct = default);
    Task SetCurrentAccountAsync(string instanceKey, string? accountId, CancellationToken ct = default);

    // 账户进度：完成记录 accounts/<账户 ID>/route-completions.json
    Task<IReadOnlyList<PuloniaRouteCompletion>> ListRouteCompletionsAsync(string accountId,
        CancellationToken ct = default);
    Task<int> ClearRouteCompletionsAsync(string accountId, IReadOnlyCollection<string> routes,
        CancellationToken ct = default);                  // routes 为路线身份，返回删除的条数
    event EventHandler<PuloniaAccountProgressChangedEventArgs>? AccountProgressChanged;
}
```

`IPuloniaAccountService` Only main members are listed. Three members of the route CD are named by [Overall Design 5.7](../instance-account-model.md#57-命名与代码对照), and the remaining members are named by code `Pulonia/Services/IPuloniaAccountService.cs`. Members such as account directory saving, number of leader rewards, online judgment and UID comparison results are not listed here.

```csharp
namespace BetterGenshinImpact.Pulonia.Executors;

public interface IPuloniaTaskExecutor
{
    IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

    Task<PuloniaTaskOutcome> ExecuteAsync(PuloniaTaskPreparedTask task,
        PuloniaTaskExecutionContext context, CancellationToken ct);
}
```

Calling instructions:

```csharp
// 返回运行 ID（run_yyyyMMdd-HHmmss-xxxx）；排队时不要求游戏或截图器已启动。
var runId = await puloniaTasks.EnqueueAsync(new PuloniaTaskRequest { PlanId = planId }, ct);
var view = await puloniaTasks.WaitForCompletionAsync(runId, ct);
```

- The request ID and run ID are combined into one. The caller's `ct` only controls the submission or wait itself and does not cancel the submitted run; cancellation must call `CancelAsync`.
- Each instance of `IPuloniaTaskService` accepts local submissions and runs on this instance.
- The requested `ServerUtcOffsetMinutes` is no longer filled in when joining the team. Instead, it is filled in according to the `server_time_zone` of the running account when the running account is determined at the beginning of the run. The original run will be used for continued runs.
- Requests no longer include account IDs. The running account is only determined by the planned running account settings and the current account of the executing instance. The continued running is determined by the original running.
- Route CD read, clear and change notifications moved from `IPuloniaTaskService` to `IPuloniaAccountService`: `ListLedgerAsync`, `ClearCollectionCooldownAsync`, `LedgerChanged` to `ListRouteCompletionsAsync`, `ClearRouteCompletionsAsync`, `AccountProgressChanged` by account. `AccountProgressChanged` is triggered immediately after this process writes the completion record; writing of other instances is based on file modification time comparison and it is found that reading and writing of account progress does not go through IPC.
- `PuloniaTaskExecutionContext` provides `RunId`, `Snapshot`, `Attempt`, `TaskAddress` and `Runtime` of this lease to the executor; the executor uses `TryGetRuntime` to get the running environment. When it is empty or stopped, the node fails.
- The result is expressed only by the returned `PuloniaTaskOutcome` (`Kind`, `Message`, `Data`, `Evidence`, `ReasonCode`). Generic completion event reporting has been removed with the credit framework.
- C# capabilities provided by compiled DI-registered executors or explicit delegates in `PuloniaCSharpTaskRegistry` without assembly scanning or reflective guessing methods; reported as unsupported when importing old `MethodPath`.
- Directions not yet implemented: sub-call entry within the same run (inherited cancellation, input ownership and accounting, no longer entered into the global queue), and structured results of JS bridging.
