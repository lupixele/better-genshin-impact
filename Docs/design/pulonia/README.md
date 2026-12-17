# Pulonia mission system architecture overview

Status: Design baseline, checked against 2026-10-24 workspace code. The progress and acceptance conclusion are only maintained at [Roadmap](roadmap.md).

Implementation status: Layering, core objects, main processes and key constraints 3, 4, 6 Rewritten according to [Instance, Account and Route CD Overall Design](../instance-account-model.md), the code has been implemented on 2026-11-01 (roadmap step 14), pending user acceptance. See [Overall Design Section 15](../instance-account-model.md#15-实施记录) for implementation location and remaining issues.

Pulonia is BetterGI's new task scheduling system, namespace `BetterGenshinImpact.Pulonia`. Ordinary players use "New One-stop" to configure their daily routine; advanced players use the task tree in "Task Plan" to combine routes, JS, keyboard and mouse recording, independent tasks, Shell and C#; developers submit and query from code through `IPuloniaTaskService`. The two pages share the same planning model, storage and execution semantics, and ultimately replace the old entrances such as configuration groups and old one-stop services.

## Layering

The dependency direction is from top to bottom: UI → Edit Session → Application Service → Execution → Storage. In principle, the lower layer does not reference the upper layer, and the service layer does not produce interface copy for logical judgment; the existing exceptions are listed in [known deviation](#已知偏差).

| Layers | Main Types | Responsibilities |
| --- | --- | --- |
| UI | `PuloniaTaskPlanViewModel` (task planning page), `PuloniaOneDragonViewModel` (new one-stop page), `PuloniaPlanTriggersViewModel` (trigger settings shared by two pages), `PuloniaTaskHistoryViewModel` (execution record), `PuloniaTaskNodeAdvancedSettingsViewModel`; view layer window factory `PuloniaTaskSettingsDialogs` (implementation `IPuloniaTaskSettingsDialogs`) | Selection, menu, pop-up window input and display. Page VM does not read and write files directly |
| Edit session | `PuloniaPlanEditingSession` (DI singleton), `PuloniaTaskPlanDocumentViewModel` (a plan), `PuloniaTaskNodeViewModel` | Document collection shared by two pages, first load, automatic save, plan addition, deletion and import, resource check and run submission; document is responsible for node tree, 30-step undo and valid parameter preview |
| Application Services | `IPuloniaTaskService` / `PuloniaTaskService`, `IPuloniaAccountService` / `PuloniaAccountService`, `PuloniaTaskTriggerHost`, `PuloniaTaskBuilder`, `PuloniaParameterResolver`, `PuloniaTaskRunStateStore`, `PuloniaTaskCreationService`, `PuloniaTaskResourceVersionService`, `PuloniaTaskLegacyImporter` | The submission and serial queue of this instance, snapshot preparation, the only valid parameter analysis, the only writing of the running status of this instance, the scheduled check responsible for this instance, scheduled hotkeys (only in the master instance), one-step delivery to the sub-instance (only for manual "run on"), new task construction, resource version check, old data import; `PuloniaAccountService` Responsible for the account directory, instance current account, account occupancy, pre-switch check, UID comparison and account progress reading and writing |
| Execution | 6 implementations of `PuloniaLocalNodeRunner`, `IPuloniaTaskExecutor`, `PuloniaGameTaskCoordinator` / `PuloniaGameTaskLease`, `PuloniaGenshinAccountSwitcher` | Each node attempts to obtain the game lease, verify the UID (specified account), call the executor; account switching, and read-only, no-key UID reading (`TryReadUidAsync`) |
| Storage | `PuloniaTaskStore` (the account part is split into two partials: `PuloniaTaskStore.Accounts` and `PuloniaTaskStore.AccountProgress`), `ScriptRepositoryStore` | `User/Pulonia` plans, setting plans, account directories, instance settings and instance running status, account progress (completion records, number of times leader awards are received), history; script warehouse registration, retained archives and JS working directory |

Six executors and task types: `PuloniaPathingTaskExecutor` (`pathing`), `PuloniaJavaScriptTaskExecutor` (`javascript`), `PuloniaKeyMouseTaskExecutor` (`keymouse`), `PuloniaSoloTaskExecutor` (`solo.<TaskId>`, independent task), `PuloniaShellTaskExecutor` (`shell`), `PuloniaCSharpTaskExecutor` (`csharp`, currently only `sample.sum` Sample, to be determined R2). `group` Orchestrated by services and does not correspond to executors.

## Core Object

| Object | Type | Description | Save Location |
| --- | --- | --- | --- |
| Plan | `PuloniaTaskPlan` | A task tree (`RootTask`) plus trigger and running account settings (`account_id`, empty means following the current account); `Purpose` distinguishes ordinary plans from one-stop | `plans/<planId>.json` |
| Node | `PuloniaTask` | Group or leaf tasks; nested `Source` (plan/directory reference), `Policy` (timeout and retry); `Settings` (shared settings, propagated downward) and `ProfileId` (hanging scheme), `Parameters` (task parameters, only belong to this task) | Planned |
| Setting scheme | `PuloniaSettingsProfile` | A named collection of shared settings that can be hung on any node of any plan for reuse; setting items are defined by `PuloniaSettingCatalog` in the code | `profiles/<profileId>.json` |
| Trigger | `PuloniaTaskTrigger` | Scheduled or hotkey, embedded in the plan; `instances` of the scheduled trigger is a multi-select execution instance, checked by each execution instance itself; hotkeys are only registered and executed in the main instance, `instances` must be empty | within the plan |
| Account | `PuloniaGenshinAccountProfile` | A Genshin Impact game account: name, UID, server (`server_time_zone`) and optional login information; initially comes with "My Account", which is the only account that allows no UID to be filled in | `accounts.json` |
| Current account of the instance | Instance settings `current_account_id` | The account currently logged in to this instance game set by the user; BetterGI only rewrites it when it switches accounts | `instances/<目录名>/settings.json` |
| Request | `PuloniaTaskRequest` | One submission: plan, scope, trigger information; does not include execution instances (the run always submits its instance execution, recorded in `instance` of the run record), the running account is not determined at the time of submission | within the run record |
| Snapshot | `PuloniaTaskSnapshot` (including `PuloniaTaskPreparedTask` tree) | Fixed expansion tree, valid parameters, strategy, resource version and plan original text at submission | In running record |
| Running record | `PuloniaTaskRunRecord` | The status of a run, execution instance, running account (`account_id`, `account_source`, `uid_check`, `verified_uid`), node results, this completed route (`route_completions`); the interface reads through the read-only package `PuloniaTaskRunView` | Instance running status or `history/` |
| Node results | `PuloniaTaskNodeResult` | An attempt at a certain node address | In the running record |
| Instance running status | `PuloniaTaskState` | This instance's queued requests, active runs, to-be-archived runs, and the cursors of scheduled triggers that this instance is responsible for are recorded by (plan, trigger); do not include completion records | `instances/<目录名>/state.json` (Format version 7) |
| Completion record | `PuloniaRouteCompletion` | The fact that an account successfully executed a route in its most recent complete execution, one for each (account, route), which can be cleared by the user | `accounts/<账户 ID>/route-completions.json` |

See [Model and Configuration](model.md) for field and configuration parsing rules.

## Main process

每个实例（主实例和子实例）都有自己的 Pulonia 协调器和队列，下面的流程在执行实例内完成。页面、定时、热键、命令行 `--pulonia-run` 或 C# 调用都向执行实例提交请求，本实例内的入口是 `IPuloniaTaskService.EnqueueAsync`。定时触发器由执行实例自己检查，到点在本实例提交；计划热键只在主实例注册，按下后在主实例提交；两者都不经过 IPC。只有主实例在界面上选择子实例手动运行（“运行于”）时，经 `pulonia.run.submit` 一步下发；子实例校验计划修订号后放入本实例队列，之后不再依赖主实例。

The service reads the saved plan, expands the grouping rounds, plan references, and directory references with `PuloniaTaskBuilder`, parses the effective parameters of each leaf with `PuloniaParameterResolver`, fixes the resource fingerprint, and generates an immutable snapshot; the request and snapshot are written to `state.json` of this instance through `PuloniaTaskRunStateStore` before entering the serial queue of this instance. Review the trigger configuration and deadline when leaving the team; the operation of game nodes includes `PuloniaAccountService` Determine the running account and obtain the account occupancy: when following the current account, get the latest settings of the current account of the instance and compare the UID, switch as needed when specifying the account and verify the UID, and overwrite the current account of the instance after success. Then depth-first executes the snapshot tree: each leaf first determines the route CD according to the completion record of the running account, and then `PuloniaLocalNodeRunner` obtains the game lease, verifies the UID (specified account), and calls the executor; after the route is completed, the completion record is first written in `.writer.lock`, and then the node result is written to `state.json` of this instance. Available before submission `PreviewAsync` Use the same snapshot rule to predict which nodes will be skipped due to CD. After all nodes are completed, the final status will be determined by `ResolveFinalStatus`. The operation will first enter `pending_archives`, write to the history directory shared by all instances and then move out. The account occupation will be released when the operation is completed. The sub-instance only reports the operations issued by the main instance (`pulonia.run.changed`) to the main instance for display.

```mermaid
flowchart TB
    subgraph UI["UI"]
        PlanVM["PuloniaTaskPlanViewModel"]
        OD["PuloniaOneDragonViewModel"]
        Trig["PuloniaPlanTriggersViewModel"]
        Hist["PuloniaTaskHistoryViewModel"]
    end
    subgraph Edit["编辑会话"]
        Session["PuloniaPlanEditingSession<br/>加载 · 自动保存 · 资源检查 · 运行提交"]
        Doc["PuloniaTaskPlanDocumentViewModel<br/>节点树 · 撤销 · 有效参数预览"]
    end
    subgraph App["应用服务"]
        Host["PuloniaTaskTriggerHost<br/>1 秒检查本实例定时 · 计划热键（只在主实例）· 命令行"]
        Svc["IPuloniaTaskService<br/>PuloniaTaskService：本实例串行队列 · 编排 · 续跑 · 一步下发"]
        Acc["IPuloniaAccountService<br/>PuloniaAccountService：运行账户 · 账户占用 · UID 比对 · 账户进度"]
        Builder["PuloniaTaskBuilder"]
        Resolver["PuloniaParameterResolver"]
        RunState["PuloniaTaskRunStateStore"]
        ResVer["PuloniaTaskResourceVersionService"]
    end
    subgraph Exec["执行"]
        Local["PuloniaLocalNodeRunner"]
        Coord["PuloniaGameTaskCoordinator"]
        Ex["6 个 IPuloniaTaskExecutor"]
        Sw["PuloniaGenshinAccountSwitcher"]
    end
    subgraph Child["子实例（结构相同）"]
        CSvc["IPuloniaTaskService<br/>子实例自己的队列 · 编排 · 本实例定时"]
    end
    subgraph Store["存储"]
        PS["PuloniaTaskStore"]
        RS["ScriptRepositoryStore"]
    end
    PlanVM --> Session
    OD --> Session
    Trig --> Session
    Session --> Doc
    Doc --> Resolver
    Session --> ResVer --> RS
    Session --> PS
    Session --> Svc
    Hist --> Svc
    Trig -. 读取状态 .-> Host
    Host --> Svc
    Svc --> Builder --> Resolver
    Builder --> PS
    Builder --> RS
    Svc --> RunState --> PS
    Svc --> Acc --> PS
    Acc --> Sw
    Svc --> Local
    Local --> Coord
    Local --> Sw
    Local --> Ex
    Ex --> RS
    Svc -. "IPC pulonia.run.submit / cancel（只用于手动运行于）" .-> CSvc
    CSvc -. "IPC pulonia.run.changed" .-> Svc
```

## Key constraints

1. **One copy `PuloniaTaskPlan`, two interfaces. ** The one-stop configuration is the plan of `Purpose=OneDragon`, and the interface follows the old `OneDragonFlowPage` layout; the executor has no purpose branch.
2. **Snapshots are immutable. ** A fixed snapshot when running a read-only commit. Editing, setting plans or resource changes will not affect queued and running requests; the original snapshot will be used for continued runs.
3. **Each instance coordinates itself and runs in parallel between instances. ** Each instance (including sub-instances) has its own queue, snapshot, running account determination, execution, running status and history writing; serial within the same instance, only one activity runs; parallel between different instances, the same account is occupied by the account (`accounts/<账户 ID>/run.lock`) to ensure that they do not run at the same time. The main instance only performs one-step delivery. Disconnecting or exiting does not cancel the operation accepted by the sub-instance.
4. **Instance running status is single writer, and the account progress is read and modified in the write lock. ** `instances/<目录名>/state.json` is only written by `PuloniaTaskRunStateStore` of this instance; the completion record and the number of times the leader receives rewards can be written by any instance, and can be read and rewritten within `.writer.lock`. The completion record is written first and then the node results are written; the configuration file (plan, setting plan, account directory, preference, warehouse registration) only needs atomic replacement and the last writer wins.
5. **Unique parameter analysis. ** Run preparation and interface preview share `PuloniaParameterResolver`, and rules are only written in [Model and Configuration](model.md#有效参数解析规则).
6. **Only CD rules. ** Route CD is currently the only pre-execution resource limit, calculated from the refresh rules (plan settings) and the completion record of the running account, and is not stored separately; the status is only determined by `PuloniaRouteCooldown.GetStatus`, and the daily time zone is taken from the server of the running account. The general quota framework was deleted on 2026-10-24.
7. **Does not introduce Quartz, SQLite, ORM or workflow framework. ** Use .NET timed loop for scheduling and JSON file for storage.

## Document Map

| Documentation | Content |
| --- | --- |
| [Instance, account and route CD overall design](../instance-account-model.md) | The relationship between instance, account, configuration and route CD; running account, account occupation, one-step delivery, trigger execution instance; old data processing (not migrated), implementation sequence and implementation record |
| [User Stories and Boundaries](requirements.md) | 13 stories, scope constraints, boundary classification, complex rule source tracking |
| [Model and Configuration](model.md) | Plans, nodes, shared settings and fields for setting plans, triggers, and running account settings; task tree semantics; the only valid parameter parsing rules |
| [Execution, recovery and API](execution.md) | This example’s serial queue, node execution sequence, game lease, one-step delivery, cancellation, final status, continuation, C# interface |
| [Triggering and Hotkeys](scheduling.md) | Execution examples of timing, supplementary triggering, busy strategy, hotkeys, command line entry, and triggers |
| [Multiple Accounts](accounts.md) | Account directory and "My Account", instance current account, running account settings, switching and UID verification, UID comparison, account occupation, credentials and pictures |
| [Results, CD and storage](results-and-storage.md) | Completion contract, route CD (refresh rules, status, cleanup, run preview), completion record, instance running status, history and file layout |
| [Script warehouse and task resources](repository-resources.md) | Warehouse registration, synchronization and update task resources, retained archives, locks, resource fingerprints |
| [ID and disk path](identifiers-and-paths.md) | Short ID rules, resource directory layout, path length budget |
| [Interface](user-interface.md) | Task planning page, new one-stop page, trigger settings, new tasks and directory addition |
| [Refactoring and Migration](migration.md) | Old code decoupling, old configuration import |
| [Research basis](research.md) | Community issues, JS scripts, ontology and d-v3 code basis |
| [Roadmap](roadmap.md) | Step status, acceptance rules, matters to be decided, 2026-10-24 transformation summary |

Follow-up capabilities (proposal, not implemented): [physical planning](proposals/resin-plan.md), [target hosting](proposals/managed-hosting.md). Realized thematic designs: [shared settings and settings scheme](proposals/shared-settings.md) (independent task binding has not been done), [Route CD: identification, visibility and simplification](proposals/cooldown-visibility.md) (the one-stop list has not been changed). The original text of the process record and the replaced old text can be found in [archive](archive/README.md).

## Known bias

The following is inconsistent with the above layering and still exists in the code and has not yet been scheduled:

- `PuloniaOneDragonViewModel.ImportLegacyAsync` still reads global `ConfigService.Config`.
- `PuloniaTaskPlanViewModel.EditNodeConfiguration` creates `PuloniaTaskNodeSettingsDialog` directly.
- There is still one copy of the session codes for `PuloniaGameTaskCoordinator` and `TaskRunner`, and they are merged into `GameTaskLease`. See step D in [task-contract.md](../task-contract.md).
-Host dependencies of service and execution layer: `PuloniaTaskTriggerHost` Register hotkeys in UI thread with WPF `Dispatcher`, `PuloniaTaskHotkeyValidator` refers to `System.Windows.Input`; `PuloniaGameTaskCoordinator` refers to `BetterGenshinImpact.View` (task mode mask); `PuloniaPathingTaskExecutor` reads `MapPathingViewModel.PathJsonPath` as the root of the route logical path.

## Maintenance method

For new requirements, update [user story](requirements.md) first and register the source in the "Complex Rules → User Story" table, and then modify the corresponding topic; synchronize [roadmap](roadmap.md) when the scope of steps is changed. The baseline document only writes current facts and rules, process records are placed in `archive/`, and unimplemented designs are placed in `proposals/`. The part rewritten according to [Overall design](../instance-account-model.md) has been implemented on 2026-11-01. The "Implementation Status" line of each document only indicates the implementation date and acceptance status. See [Survey basis](research.md) for the code version based on the survey.
