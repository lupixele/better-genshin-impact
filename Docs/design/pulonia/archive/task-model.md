# Pulonia: entities, task trees and configurations

> Archived on 2026-10-24: Original `task-model.md` (contains step 1 type list and obsolete class names), replaced by [model and configuration](../model.md). The following is the original text and does not represent the current implementation; only the relative link path has been corrected.

[Return to Overview](../../automation-system.md) · [User Stories](../requirements.md) · [Development and Acceptance Plan](development-plan.md)

Define Pulonia naming, entity relationships, JSON tree format, and configuration priorities. Step 1 was accepted on 2026-10-02, and an independent read-only execution node is used during runtime; the edit page always wraps and modifies the configuration model, and does not write the running status back to the configuration tree.

## First look at the responsibilities and relationships of the current type

When reading the code, first grasp three user concepts: **plans, tasks, and optional shared presets**. The plan contains a task tree, and nodes in the tree can optionally use shared presets. Other types provide nested configurations, capability descriptions, operational readiness data, and technical assistance.

The following description corresponds to the existing type of prototype for step 1; the complete entity table below also includes the design of the subsequent execution, scheduling and hosting phases. The current implementation has 16 public types: 7 configuration models, 1 capability description, 3 run preparation data types, 4 technical assistance types, and 1 location exception, plus a private `BuildContext`. Exposure scope is a current implementation choice and does not require all types to become official APIs. Currently, the only independently saved configurations are plans and presets, and nested fields do not correspond to independent files, warehousing, services or management pages.

Charts use short names for easy reading: `Plan` corresponds to `PuloniaTaskPlan`, `Task` corresponds to `PuloniaTask`; other short names are added in front of `PuloniaTask` to obtain the current complete class name. `BuildContext` is a private type inside Builder and does not follow this abbreviation rule.

### User configuration relationship

```mermaid
flowchart TD
    P["Plan：一份计划"] -->|RootTask| T["Task：一个任务节点"]
    T -->|Children| T
    P -->|Accounts| A["AccountBinding：账号绑定"]
    T -->|Policy| Y["Policy：执行策略"]
    T -->|Source| S["Source：引用来源"]
    T -->|ParameterOverrides| O["ParameterOverride：分组公共参数"]
    T -.->|PresetId| R["Preset：共享参数"]
    S -.->|PlanId 指向其他计划| P
```

This is the containment and reference relationship between types. `Source → Plan` in the figure means referencing other plans; the actual plan still prohibits self-reference and indirect loops.

These types belong to the **Configuration Model Layer**. Currently used by Store and Builder, and subsequently edited by ViewModel wrapper, the page will not be responsible for file storage or execution of orchestration.

| Type | Responsibility | User | Necessity judgment |
| --- | --- | --- | --- |
| [Plan](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskPlan.cs) | Plan name, revision number, root task and account binding | Store, Builder; subsequent plan editing ViewModel | Required, represents a plan |
| [Task](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTask.cs) | Grouping, route, JS and other tree nodes; `TaskType` distinguishes structure or capability, `Source` represents optional external sources; the grouping itself can configure the number of executions | Store, Builder; subsequent tree editing ViewModel | Required, is the core of the task tree; no need to create task types for plan reference, fixed repetition and other configurations |
| [Preset](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskPreset.cs) | A set of parameters that are saved independently and can be reused by multiple nodes | Store, Builder; subsequent parameter editing ViewModel | Required for the shared default function, not required for normal plans |
| [Policy](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskPolicy.cs) | Put timeout, failure behavior and retry settings together | Embed Task, parsed by Builder; read by subsequent execution services | Value object, worth keeping; not managed separately |
| [Source](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskSource.cs) | Specifies which directory or other plan the node refers to | Embedded Task, read by the Checksum Builder | Required for reference functionality, as a nested field of the node |
| [ParameterOverride](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskParameterOverride.cs) | Specify which capabilities are grouped and which scripts cover which parameters | Embed Task, parsed by Builder | Scope inheritance required, as nested fields of nodes |
| [AccountBinding](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskAccountBinding.cs) | Accounts associated with the plan and their node preset selections | Embedded in the Plan, read by the checksum Builder; subsequent multiple account executions | Required for multiple accounts; currently only identity references and preset selections are retained, which does not mean that account switching has been implemented |

The fields of `Preset` and `ParameterOverride` are similar, but their life cycle and scope are different:

- `Preset` is an independently saved set of shared parameters, such as "Collection Team Configuration"; it can affect multiple users after modification. It only reuses parameters, not node structures, execution sequences, or plan references, and limits the scope of compatibility by task type, optional resource ID, and parameter format version.
- `ParameterOverride` is an override within a certain group, such as "This group uses Yelan Team uniformly"; it only belongs to this position in the task tree.

`Policy`, `Source`, `ParameterOverride`, `AccountBinding` are all small nested objects. Grouping fields by meaning helps reading. Being separated into classes does not mean being separated into a business module. Whether to separate files can be adjusted according to the project's rules for small classes.

### Relationship between run preparation

**The existing prototype has ended at the snapshot and has not yet executed the task. ** The arrows in the figure below represent data generation and auxiliary calls, and `Snapshot → PreparedTask` is an inclusion relationship.

```mermaid
flowchart TD
    I["Plan + BuildOptions"] --> B["Builder：展开引用、解析配置、固定版本"]
    B --> S["Snapshot：一次准备的整体结果"]
    S -->|包含根节点| N["PreparedTask：只读节点"]
    N -->|Children| N

    B -->|读取引用计划和预设| F["Store：文件存储"]
    F --> D["计划 / 预设 JSON"]
    B -.使用.-> H["Json / Validator：技术辅助"]
    F -.使用.-> H
```

The following four types belong to the **capability description and operation preparation layer** and do not constitute a new user configuration module:

| Type | Responsibility | User | Necessity judgment |
| --- | --- | --- | --- |
| [Definition](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskDefinition.cs) | Default parameters describing capabilities, parameter formats, and common parameters that allow cross-plan coverage | Current Builder reads; designed to be provided by executor registration or resource list | Capability description is necessary and does not require independent management services; currently provided by the caller in a prototype manner |
| [BuildOptions](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskBuildOptions.cs) | Carrying explicit input such as path variables, accounts, temporary coverage and expansion restrictions | Currently passed in by the C# caller, used by Builder | Can be retained as internal preparation input; currently mixed in `Definitions`, the responsibilities are too wide, see the closing suggestions later |
| [PreparedTask](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskPreparedTask.cs) | Save expansion address, valid parameters, resource version, source and child nodes | Builder output; subsequent executor reading | Required when selecting a read-only execution tree scheme, which is an internal running representation, and the specific form is still subject to model acceptance |
| [Snapshot](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskSnapshot.cs) | Packaging the overall result of a preparation, including preparation tree and source configuration | Builder output, currently serializable display; subsequent running status and history preservation | Snapshot concept is required; the scope and representation of execution data and source archives need to be clear |

`Snapshot` and `PreparedTask` represent the whole and its nodes respectively, which is similar to the relationship between `Plan` and `Task`. Their life cycle is to prepare or run once, while edit models are saved for a long time and allow users to modify them.

For example, if a group containing the same route is configured to execute two rounds, the editing tree still only has one group and one route node; the preparation tree needs to distinguish between `#1/路线` and `#2/路线` so that the results can be recorded and the positioning can be continued separately. Generating run addresses, fixing parameters, and isolating subsequent edits are practical uses for additional run representations. The current prototype has not yet been bound to an executor, nor has it completed strongly typed capability parameters and snapshot recovery, so it cannot be regarded as an accepted final execution contract.

### Responsibilities of technical assistance

The following types fall under **Technical Assistance and Document Storage Responsibilities**. They are auxiliary codes that are called directly, not four-level serial scheduling.

| Type | Responsibility | User | Necessity judgment |
| --- | --- | --- | --- |
| [Builder](../../../../BetterGenshinImpact/Pulonia/Services/PuloniaTaskBuilder.cs) | Centrally complete expansion, parameter parsing, checksum version fixing | Current C# calling end; subsequently called by the unified task service | It is worth retaining a centralized entrance; no more Factory, Converter or Runner to forward it |
| [Store](../../../../BetterGenshinImpact/Pulonia/Services/PuloniaTaskStore.cs) | File reading and writing, revision conflict checking, complete replacement and backup | Current Builder, C# caller; subsequent editing ViewModel and task service | Required, as a storage entry bypass to support the main execution chain |
| [Json](../../../../BetterGenshinImpact/Pulonia/Services/PuloniaTaskJson.cs) | Serialization, deserialization and copy assistance | Parameter/strategy reading and calling examples of the current Store, Builder, and preparation models | Function needs, the disclosure scope can be narrowed; dependencies in the preparation model can be seen in the closing suggestions |
| [Validator](../../../../BetterGenshinImpact/Pulonia/Services/PuloniaTaskValidator.cs) | Check whether trees, references, parameters and strategies are legal | Json, Store, Builder | Functional needs, as shared auxiliary; no independent scheduling or life cycle management required |
| [ValidationException](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskValidationException.cs) | Carrying the error location for the caller to locate the node or parameter | The verification and saving/preparation process throws, the caller displays | Lightweight and clear purpose; belongs to the diagnosis type, not a business entity |
| [PlanCatalog](../../../../BetterGenshinImpact/Pulonia/Models/PuloniaTaskPlanCatalog.cs) | Only saves the stable ID order of the editor plan list | Store reading and writing, drag and drop sorting on the task plan page | Belongs to the interface directory metadata and does not participate in task execution, plan revision or reference semantics |

There is also private `BuildContext` in Builder, which only saves the plans/presets/resource caches, expansion counters and cancellation tokens prepared this time. They are already limited to Builder and do not need to be public types or user concepts.

### Judgment of simplicity and closing suggestions

The core concept complies with the design boundary of "complexity must come from a source", and the existing preparation process does not add a layer-by-layer forwarding scheduling chain. However, the exposure scope and operational data processing in step 1 are heavy and should be converged in subsequent implementations. **The following are closing suggestions to be implemented. It does not mean that the code has been adjusted, nor does it mean that step 1 has been accepted. **

1. **Make running data reading more direct. ** Currently `PreparedTask` stores parameters and strategies as JSON strings, and deserializes them each time they are read to ensure that an independent copy is returned. This increases the cost of repeated parsing and understanding, and also makes running the model dependent on `Services.PuloniaTaskJson`. Copying, freezing and serialization should be handled centrally, and the running data should express the parsed content; after adjustment, it must still be ensured that modifying the edited model or taking out parameters will not overwrite the existing snapshot.
2. **Described by host management capabilities. ** Currently `BuildOptions` requires the caller to pass in `Definitions`, which is suitable for demonstration and preparation of prototypes. Formal entries should be obtained by the host from the executor registration or resource list capability description, page and ordinary C# calls mainly submit targets, accounts and temporary overrides to avoid assembling a set of definitions for each entry. There is no need to build an independent layer of capability definition management services for this purpose.
3. **Distinguish configurations, capability descriptions, operating data and diagnostic types to narrow the scope of disclosure. ** Currently they are mixed in `Models` and all public; should be organized by usage and decide which ones remain visible internally based on real calling needs. The expanded tree in the snapshot is used for execution, and the original plan/preset archive is used for traceability. Their respective uses and storage scopes must be clearly defined, and the required version traceability and continuation semantics must be maintained.

It is recommended to retain the configuration model and a centralized preparation entrance, converge the above boundaries first, and then advance to the interface stage. The subsequent main line continues to revolve around **Plan, Task, unified task service, type executor and Store**. Other types only appear within the corresponding functions. The execution structure is shown in [Execution Design](../execution.md#执行结构与资源生命周期), and the implementation status and acceptance conclusion are uniformly maintained in [Development Plan](development-plan.md).

## Entities and naming

Using the `BetterGenshinImpact.Pulonia` namespace, task-related types are uniformly named with `PuloniaTask` to distinguish them from the old `ScriptGroup`, `OneDragonFlow`, and `TaskRunner`.

`PuloniaTask` directly represents a node in the task tree, and `TaskType` is used to distinguish groups, scripts, routes, built-in functions, etc.; plan references are groupings with plan sources and do not occupy capability types. There will no longer be another synonym for `PuloniaTaskNode`. `PuloniaTaskPlan` Save plan meta-information and `RootTask`; `Purpose` (General=0 / OneDragon=1) only mark the interface ownership, the ordinary plan is General, and the one-stop configuration is OneDragon, without changing the plan structure, storage or execution semantics. `PuloniaTaskDefinition` It is only a type description provided by code registration or resource manifest, and is no longer an independent entity that must be referenced for each execution.

The running records are divided into `PuloniaTaskPlanRun` (a planned run) and `PuloniaTaskRun` (an execution attempt of a task in the tree). Accounts, status snapshots, and training goals use the `Pulonia` prefix and are named `PuloniaAccountProfile`, `PuloniaPlayerSnapshot`, and `PuloniaDevelopmentGoal` respectively.

The user interface still uses Chinese characters such as "task plan", "task" and "configuration preset", without exposing internal terminology.

### First stage model

| Concepts / Naming | Key Fields | Responsibilities and Boundaries |
| --- | --- | --- |
| Task plan `PuloniaTaskPlan` | `Id`, `SchemaVersion`, `Revision`, `Name`, `Description`, `Purpose`, `RootTask`, `Triggers`, `Accounts` | A plan file, including task tree, trigger configuration and account binding; `Purpose` only distinguishes interface ownership (General / OneDragon, old JSON parsed by General by default), OneDragon configuration is not another plan type or view |
| Tree node `PuloniaTask` | `Id`, `Name`, `TaskType`, `Path`, `IsEnabled`, `RepeatCount?`, `Parameters`, `ParameterOverrides`, `Children`, `PresetId?`, `Policy`, `Source?` | Inherited The persistence shape of d-v3; grouping can configure the number of complete executions of sub-items; fixed snapshots before running can centrally build read-only execution nodes without writing the execution status back to the editing model |
| Type description `PuloniaTaskDefinition` | `TaskType`, `ParameterSchema`, `Requirements`, `CompletionContract` | Provided by built-in registration or resource list, not stored separately, no management service; executor registration dictionary is searched by `TaskType`; general `AvailabilityRules` was deleted on 2026-10-24 |
| Configuration preset `PuloniaTaskPreset` | `Id`, `TaskType`, `ResourceId?`, `SchemaVersion`, `Values` | Optional; script-specific presets bind resources and parameter versions at the same time to avoid the mixing of parameters with the same name in different JS |
| Trigger `PuloniaTaskTrigger` | `Id`, `TargetTaskId?`, `Kind`, `Schedule/Hotkey`, `TimeZoneId`, `AdmissionPolicy` | Embed plan, timing or hotkey; the global trigger page is just a summary of the triggers of each plan |
| Game account `PuloniaAccountProfile` | `Id`, `Uid`, `Server`, `LoginProfileRef`, `Preferences` | Game identity and account preference; not a BGI process instance, do not write the password directly into the plan |
| Plan account binding `PuloniaTaskAccountBinding` | `AccountId`, `Enabled`, `PresetSelections` | Embed plan, the list order is the account order; not persisted separately |
| Requests to be executed `PuloniaTaskRequest` | `Id`, `PlanId`, `AccountId?`, `Source`, `IdempotencyKey`, `NotBefore`, `ExpiresAt`, `Status`, `BatchId?` | Queue items in the running status file; no independent request warehouse |
| Planned run `PuloniaTaskPlanRun` | `Id`, `RequestId`, `Snapshot`, `Status`, `StartedAt`, `EndedAt`, `ResumedFromPlanRunId?` | Record an actual execution, holding an immutable plan, resource version, and effective configuration snapshot |
| Node attempt `PuloniaTaskRun` | `Id`, `PlanRunId`, `TaskAddress`, `Attempt`, `Status`, `Outcome`, `Evidence`, `Checkpoint?` | Record an attempt at a certain location; failure, skip, and retry can all be located |
| Activity ledger item `PuloniaTaskLedgerEntry` | `EventKey`, `ScopeKey`, `EffectKey`, `WindowKey`, `State`, `Units`, `OccurredAt`, `NextEligibleAt?`, `TaskRunId?` | CD records in running status (currently written by file-level collection CD), retain valid completion basis; no new ledger service is added |
| Running status `PuloniaTaskState` | `SchemaVersion`, `Sequence`, `PendingRequests`, `ActiveRun`, `PendingArchives`, `Ledger`, `TriggerCursors` | A file uniformly saves the execution status that affects each other, replacing database transaction requirements |

There are only five types of truly independently saved business objects: plan, preset, account information, running status, and running history. `PuloniaTaskPlanCatalog` It is just the interface metadata of the plan list sequence, not the sixth type of business object, and there is no independent service or menu. The remaining types are nested records or type descriptions and do not correspond to independent files, repositories, services, or menus. The naming is reserved to express business meaning, not to increase the calling level.

`Policy`, `Requirements`, `Outcome`, `Evidence`, and `Checkpoint` are all value objects and are no longer introduced into the entity management page respectively.

### Configuration and status of the hosting phase

The following is the design to be implemented. 2026-10-12 Confirm that the physical plan is bound to the existing task plan first, and only the fields selected to follow are adjusted; automatic generation of task plans is not available yet. See [physical plan ER diagram](../proposals/resin-plan.md#36-er-图保存配置状态观测与单次运行) and [class diagram](../proposals/resin-plan.md#37-类图模型与职责) for detailed relationships and planned new types.

| Entity | Main content |
| --- | --- |
| `PuloniaPlayerSnapshot` | Account status snapshot: characters, weapons, items, resin, etc. Each field records the observation time, source, and credibility; unidentified is not equal to 0 |
| `PuloniaDevelopmentGoal` | Character or item target, target caliber (training/inventory reached/new within the cycle), target level/quantity; characters in the physical plan are of the same level by default, and the priority in training is saved by the plan |
| `PuloniaResinPlan` | Named physical strength plans saved by account, including training goals, training priority, final bottom line and resource preferences; task plans are selected through nullable references |

The attributes of the holy relics piece by piece, equipment optimization, etc. can be subsequently expanded to the snapshot content without putting this part of the complexity into the execution engine.

The execution segment, allocation and pre-calculation results of the physical planning belong to the current running content of the corresponding original node. `PuloniaTask.Children` is not written, and the progress of character brushing across times is not persisted. The running record saves this version and evidence, and the next training gap will still be recalculated from the actual status. The ER diagram below retains the overall task system relationship, and the detailed relationship between the physical strength plan and the operation results is subject to the physical strength topic.

### ER Diagram

This is the main object relationship diagram; using file storage, no database tables. The type description comes from the registration dictionary and is omitted from the figure.

```mermaid
erDiagram
    PuloniaTaskPlan ||--|{ PuloniaTask : contains
    PuloniaTask o|--o{ PuloniaTask : parents
    PuloniaTaskPreset o|--o{ PuloniaTask : selected_by
    PuloniaTaskPlan o|--o{ PuloniaTask : referenced_by
    PuloniaTaskPlan ||--o{ PuloniaTaskTrigger : triggered_by
    PuloniaTaskPlan ||--o{ PuloniaTaskAccountBinding : binds
    PuloniaAccountProfile ||--o{ PuloniaTaskAccountBinding : uses
    PuloniaTaskState ||--o{ PuloniaTaskRequest : queues
    PuloniaTaskState ||--o{ PuloniaTaskPlanRun : active_or_pending_archive
    PuloniaTaskState ||--o{ PuloniaTaskLedgerEntry : retains
    PuloniaAccountProfile o|--o{ PuloniaTaskRequest : targets
    PuloniaTaskRequest ||--o| PuloniaTaskPlanRun : starts
    PuloniaTaskPlanRun ||--o{ PuloniaTaskRun : records
    PuloniaTaskRun o|--o{ PuloniaTaskLedgerEntry : supplies_evidence
    PuloniaAccountProfile ||--o{ PuloniaPlayerSnapshot : observed_as
    PuloniaAccountProfile ||--o{ PuloniaDevelopmentGoal : pursues
```

Constraints added:

- Each plan has exactly one root node; non-root nodes have exactly one parent node. A specific task has no subtasks; grouping and reference constrain the source of subtasks by type.
- The root node is fixed at `group`. References can form plan dependencies, but self-references and indirect loops are prohibited, and the maximum nesting depth is verified.
- The account bindings for each plan are not repeated. A request generates only one actual run, relies on a single writer to check status, and does not rely on database unique constraints.
- Each request generates at most one run; continued runs create new requests and new runs, and associate the original run with `ResumedFromPlanRunId`.
- The node attempt is associated with the node address in the running snapshot and does not depend on the current editable tree. Therefore, deleting nodes, moving sequences, and modifying plans will not rewrite history.
- `TaskAddress` Use stable node IDs, reference call paths, repeating turn combinations, and no display names or list subscripts.
- The ledger can be generated by manual correction or status verification, so `TaskRunId` can be empty; the account/world scope is expressed by `ScopeKey` and cannot be bound to only a certain plan.

## Minimal semantics of task tree

Preserve the "plan → root task → children" format of d-v3. `TaskType` distinguishes structural nodes and specific capabilities, `Source` only supplements the external sub-item sources of nodes:

| Type | Behavior |
| --- | --- |
| `group` | Execute in `Children` array order; assumes grouping, common configuration inheritance, and an optional fixed number of executions; when setting a plan or directory `Source`, subkeys are provided from this source instead |
| `javascript` / `pathing` / `keymouse` / `shell` / `csharp` / `builtin.*` | Find specific executors by type, and the parameters are saved directly in the node |

Format indication:

```json
{
  "id": "plan-daily",
  "schema_version": 1,
  "revision": 1,
  "name": "每日计划",
  "root_task": {
    "id": "task-root",
    "name": "每日计划",
    "task_type": "group",
    "is_enabled": true,
    "parameters": {},
    "children": [
      {
        "id": "task-collect",
        "name": "采集材料 A",
        "task_type": "pathing",
        "path": "{pathingRepoFolder}/材料A/路线1.json",
        "is_enabled": true,
        "parameters": { "party_name": "采集队" },
        "children": []
      }
    ]
  },
  "triggers": [],
  "accounts": []
}
```

The sample ID describes the relationship as a human-readable string and generates a stable ID when actually created. Compared with d-v3, the only necessary adjustments are:

- `parameters` Save JSON objects, which are verified and converted by type at runtime; escaped JSON strings are no longer saved, and Shell commands also put clear parameter objects.
- `is_directory` no longer determines behavior at the same time as `task_type` and is converted to `group` when imported; empty groups are still groups. `is_expanded` can be left displayed and ignored by the executor.
- Added node ID, the array position only indicates the order. Node `priority` does not participate in rescheduling, and the scheduling priority belongs only to requests.
- `Source` is an optional external source value object grouped by: directory save location and version, plan reference save target PlanId. Catalog references and plan references are still displayed in groups, without adding additional task types that users must learn. The reference group saves the source and the expanded group saves Children. Two editable subtasks cannot be maintained at the same time.
- Each `pathing` node points directly to the route, and each JS node points directly to the script resource. It is not mandatory to create a "capability definition entity" first and then create the node.

Nodes can come with enabled status, structured conditions, failure policies, and timeouts. The enable status shares a `IsEnabled`: The effective enable is the logical AND of the switches of the ancestor and this node. The parent is closed and does not cover the local switch of the child node. The original selection is retained after re-enabling. The one-stop interface also uses this semantics and does not introduce special switches or execution mechanisms. Snapshots fixed before running are not affected by editing changes. Calendar window, CD, low resin, etc. return explainable reasons for skipping or waiting, and cannot all be recorded as failures.

The built-in conditions only cover common situations such as day of the week, item gap, resin threshold, and remaining time. Complex logic is left to JS/C# capabilities; the first version does not design a graphical programming language. When the condition reads into an unknown state, it can be refreshed first. If it is still unknown, it will be skipped or pending. It cannot be regarded as 0.

```text
每日计划
├─ 日常
│  ├─ 领取邮件
│  ├─ 派遣
│  └─ 每日奖励
├─ 培养素材
│  ├─ 刷秘境 [预设：角色 A 天赋]
│  └─ 采集材料 A
│     ├─ 路线 1
│     └─ 路线 2
├─ 引用：每周事项
├─ 剩余时间采集 [有总时长上限]
└─ Shell：生成本次报告
```

Manual task trees are executed strictly in user order. Automatic hosting is sorted by target priority when building the tree; the queue priority only determines the next request and does not interrupt actions that are consuming resources.

Grouping multiple rounds of execution is not retrying: each round will generate a new business attempt and recheck the quota; retrying must first determine whether the last side effect has occurred. The first version of the failure strategy only requires stopping the plan, skipping subsequent groups, continuing to subsequent nodes, and limited retries. The post-completion operation uses the normal end node; exception cleanup belongs to executor `finally`, and "shutdown" and "release input" are not mixed together.

## Configuration hierarchy and reuse

Separate by meaning first to avoid putting everything into one `AllConfig`:

| Configuration Category | Attribution |
| --- | --- |
| Screenshot backend, window binding, log and other device configurations | Program/running environment; business nodes cannot be overwritten arbitrarily |
| UID, server, login information, account training goals | Account information; belongs to the context and does not participate in any JSON merging |
| Secret realm, team, route strategy, JS parameters, Shell parameters | Type default values, ability presets, tree overlays |
| Timeout, limited retry, failure strategy | Inheritable execution strategy; parsed by fields |
| Timing, hotkeys, trigger expiration time and busy strategy | Triggers |
| Resource refresh rules, reward upper limit, completion evidence requirements | Capability metadata and ledger; not an ordinary parameter coverage item |

Business parameters and execution strategies use unified parsing rules, with priorities from high to low:

```text
本次调用覆盖 > 本节点覆盖 > 最近祖先覆盖 > 选用预设 > 类型默认值
```

The root node is the plan-level configuration and top-level task container; the editing tree does not display the root node repeatedly, but directly displays its `Children`, and the structure commands in the blank area of ​​the tree act on the internal root node. Ancestor coverage is searched from nearest to far. General execution strategies can be organized according to `TaskType`; script-specific parameters also need to be bound to specific resources and parameter versions. Configurations cannot be merged just because they all belong to JS, nor can the team field of the route be poured into the Shell. The default interface only displays "Current Task Settings" and "Inherited Public Settings"; shared presets, nested overrides, and this temporary override are expanded as needed.

Account binding can select another preset for a specified node, for example, the large and small accounts use different combat teams; it replaces "which preset to use" and does not add a layer of implicit merging.

Each field displays the final valid value and source, such as "Combat Team: Collection Team, from Material Collection Group". Supports "restoration inheritance"; default, explicit null values, 0, and false are saved separately, and the collection is replaced as a whole by default. Configuration is resolved into a strongly typed, immutable snapshot at the start of a run.

Independent tasks, one-stop selected task configuration and tree node details are different display UIs, sharing the same set of valid parameters for parsing and submitting contracts. Edit actions clearly differentiate between "modify shared preset" and "only overwrite this node". Plan references inherit the internal configuration of the referenced plan by default; reference nodes are only allowed to override declared public parameters and execution strategies to prevent external ancestors from secretly rewriting the entire reference tree.

The UI can provide a dedicated parameter editor for built-in capabilities; JS generates forms based on Schema. The editor provider is placed at the WPF layer, and `PuloniaTaskDefinition` does not reference `UserControl`.

When switching plans, nodes, accounts or presets, the editor and valid value preview are bound to the same current selection; asynchronous loading only submits results that still belong to the current selection. The same parameter conversion and verification rules are used for copying, importing, and normal file reading, and array, Boolean, and numerical types are retained; there cannot be a second parameter representation that requires a restart after copying for normal operation.

## The trade-off between persistent tree and executable tree

The persistence model remains `PuloniaTaskPlan → RootTask → Children`. Before execution, it is necessary to expand the directory/plan reference, parse valid parameters, verify capabilities and fix the resource version, so it is allowed to generate a read-only execution tree in this step. It is an internal representation of this run and does not add another user profile.

It is recommended to evaluate both implementations in step 1 with a real-life example: directly executing the resolved snapshot, or generating a read-only node carrying strongly typed parameters and executor bindings. After both meet the same contract, it is determined by user acceptance; "forbidden executable trees" is no longer an architectural constraint.

- The construction logic is concentrated in one entrance. When an independent class is needed, it can be named `PuloniaTaskBuilder`; Converter, Factory and multi-layer Runner that only do forwarding are no longer connected in series.
- The execution node retains the source node ID and reference path, which are used for interface positioning, results and continuation; the correspondence cannot be based on array subscripts alone.
- Serializable running snapshot records expansion content, valid parameters and resource versions; executor instances, service references and delegates are not saved directly to JSON and are re-bound according to the snapshot when restored.
- The running status will continue to be classified as `PuloniaTaskRun` and other records. You cannot stuff execution behavior, variable status and WPF commands into one class just because the node has `RunAsync`.
- If parameter verification fails, an error will be reported to the original node before execution; it cannot be quietly replaced with a disabled placeholder node.

See [Execution mechanism](../execution.md) for specific calls and life cycle, and see [Result and storage](../results-and-storage.md) for snapshot placement.

## Step 1 Accepted specific format

The following representation has been fixed as a subsequent running contract with step 1 user acceptance; new capabilities must still adhere to the same identity, replication and snapshot semantics. Subsequent acceptance will be verified by the user using the real configuration, and the development self-examination data will not be used as user acceptance material.

- The new plan/default `revision` is 0; successful saving returns an independent copy with incremented revisions, and clear conflict reporting when saving old revisions. ID generated as `前缀_16 位小写 Crockford Base32` (Plan `pln_`, Node `tsk_`, Preset `pre_`, Trigger `trg_`, Account `acc_`), run ID as `run_<本地时间>-<4 位>`; verification allows lowercase readable IDs, up to 32 in length, rejects path characters and Windows reserved names (2026-10-24 Press [Identity and Disk Path Regulation](../identifiers-and-paths.md) to adjust).
- `group.parameters` remains an empty object; `parameters` of leaf tasks is covered by this node. Grouped `parameter_overrides` save `{task_type, resource_id?, schema_version, values}` list, clear public parameter scope. JS must bind `resource_id` and parameter versions; other capabilities allow for universal presets or resource-specific presets. Common overrides are applied to the same layer first, then resource-specific overrides; nearest ancestors always take precedence.
- `Source` is only configured in `group`: the directory format is `{kind: "directory", path, task_type, recursive, version?}` and the plan format is `{kind: "plan", plan_id}`. Reference groups are not saved and can be edited `children`. `plan` Not a legal task type. The directory prototype only expands the pathing/keymouse JSON file; ultra-deep, excessive, and access failures clearly report errors and skip the re-parsing point.
- Non-root `group.repeat_count` Optional, the value is 1-10000; the default or 1 means to execute once in sequence. If it is greater than 1, all sub-items of the group will be repeated completely. Fixed expanded addresses use node ID, `@planId` reference path, and `#轮次`. `repeat` Not a legal task type. The directory expansion node ID is `res_` plus a 16-digit short ID derived from the lowercase relative path. If it is repeated in the same directory, an error will be clearly reported. `source_task_id` locates the original reference group. Conditional loops are not configured with a fixed number of times. If necessary in the future, independent execution semantics with clear termination conditions should be established.
- `Policy` By `timeout_seconds`, `failure_behavior`, `max_retries`, `retry_delay_seconds` field inheritance. The internal tree referenced by the plan only receives policies and public parameters explicitly configured by the reference node, and ordinary external ancestor configurations are not implicitly poured in.
- `Triggers` Temporarily used `JArray` Keep JSON; account binding only defines identity reference and node default selection. Scheduling, account verification, running status and history are implemented in corresponding steps.
- The prototype uses two read-only running representations: `PuloniaTaskPreparedTask` and `PuloniaTaskSnapshot`. Parameters and policies are read through defensive replicas; snapshots save original plan/preset JSON, valid parameters, sources, and resource fingerprints, excluding executor instances. This read-only run indicates that it was fixed with user acceptance from step 1.
