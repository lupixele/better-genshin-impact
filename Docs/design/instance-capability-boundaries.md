# Capability boundaries and IPC planning of three instances

Status: Boundary confirmation, status verification and planning, 2026-10-26, based on `refactor/20260930` branch code. Updated according to [Instance, Account and Route CD Overall Design](instance-account-model.md) on 2026-10-31. The relevant code has been implemented on 2026-11-01 and is pending user acceptance. See [Instance, Account and Route CD Overall Design No. 15 section](instance-account-model.md#15-实施记录).

Related documents: See [CONTEXT.md](../../CONTEXT.md) "Multi-instance collaboration" for terminology; see [Instance, Account and Route CD Coordination Design](instance-account-model.md) for the ownership of instances, accounts, runs, and progress; see [Multi-instance Named Pipe Protocol](multi-instance-ipc.md) for protocol details; see [Configuration Persistence Link](config-persistence.md) for configuration placement; see [Triggers and Hotkeys](pulonia/scheduling.md) for Pulonia timing, and [Execution](pulonia/execution.md#跨实例执行一步下发) and [Design 6.3](instance-account-model.md#63-一步下发) for Pulonia timing; see [GameRuntime Design](game-runtime.md) for the operating environment.

This article answers two questions: what each instance can and cannot do; and what the IPC pipeline between instances is and is not responsible for. In each section, the rules are given first, and then the gaps in the status quo are listed. The rules related to Pulonia operation, accounts and triggers are written according to the overall design, and the code has been implemented on 2026-11-01. The current status gap in each section only retains items that are not related to the overall design; other items marked "planning" have not yet been implemented.

Confirmed total boundaries:

1. All instances start the complete BetterGI main interface, and tasks executed in this instance, including the Pulonia plan, can be directly initiated from this instance interface.
2. Only the master instance can enumerate, wake up, shut down, issue tasks or stop other instances through multi-instance IPC. Child instances cannot control or access other instances.

## 1. Three examples

| Examples | Types in Code | Positioning | How to Start | Quantity |
| --- | --- | --- | --- | --- |
| Master instance | `Primary` (root instance) | The local execution instance is also the only instance management entrance | Start without `--instance`, grab the root pipe and it will be the master instance | 1 for each Windows user |
| Desktop clone | `ChildSession` | Run the local Genshin Impact in another Windows session, and you can perform this instance task from the complete main interface | Create an RDP session on the main instance homepage "desktop clone", and use the temporary scheduled task to pull it up with `--instance childSession` after the login is complete | 1 per session; currently there is only 1 for each Windows user at the same time |
| Cloud Yuanshen web version instance | `WebView` | Taking a named Yunyuan Shen web environment as the execution object, this instance task can be executed from the complete main interface | The "Yun Yuanshen web version" card on the main instance homepage is pulled up with `--instance webview --instance-name <名> start` | 1 per instance name, multiple can be run at the same time |

In the following text, desktop clones and Yuanyuanshin web version instances are collectively referred to as sub-instances, and Yuanyuanshin web version instances are referred to as Yuanyuanshin instances.

```text
主实例 primary（完整主界面；自己的 Pulonia 队列；唯一的实例管理入口）
 ├─ 桌面分身              完整主界面；自己的 Pulonia 队列；执行实例 child_session
 ├─ 云原神 · 小号A        完整主界面；自己的 Pulonia 队列；执行实例 webview:小号a
 └─ 云原神 · 小号B        完整主界面；自己的 Pulonia 队列；执行实例 webview:小号b
```

All sub-instances are only connected to the main instance, and there is no communication between sub-instances. This connection only allows the master instance to initiate cross-instance control; sub-instances perform tasks locally without going through IPC.

The instance key is a stable identification of the execution instance, which remains unchanged after restarting: `primary`, `child_session`, `webview:<小写实例名>`. The corresponding instance directories are `primary`, `child_session`, and `webview-<小写实例名>` under `User/Pulonia/instances/`, see [统筹设计 6.1](instance-account-model.md#61-实例键). The instance key of the desktop clone does not have a session number, provided that each Windows user has only one desktop clone at the same time; the session number may change after the clone is rebuilt and is only used for runtime addressing (Overall Design A1, decided).

## 2. Basic principles

1. **Local execution of autonomy. ** Each instance has a complete main interface and a complete Pulonia coordinator, which can directly decide "what this instance does" and execute it in its own game environment. Local initiation, local stop, and local status presentation do not go through multi-instance IPC.
2. **Centralize control across instances. ** Only the master instance can manage the instance, or decide "what to let other instances do": enumeration, awakening, shutdown, issuing tasks, and remote stopping are all the responsibility of the master instance. The main instance only checks the timings it is responsible for and exclusively controls the scheduled hotkeys; the sub-instances check the timings they are responsible for. Sub-instances cannot assign tasks to the main instance or other sub-instances, nor can they query, evoke or control other instances. Editing the shared plan (including the execution instance of the trigger) in the interface of any instance does not count as cross-instance control: the execution point is still checked and determined by the execution instance itself.
3. **The main instance is also an execution instance. ** The master instance is not a pure control panel. When no execution instance is specified, the task will be executed on the main instance; tasks initiated by the sub-instance interface will be executed on this instance.
4. **One instance corresponds to one game environment. ** The same instance has only one automated task occupying the game at the same time (`TaskControl.TaskSemaphore` within the process), and different instances run in parallel. The same account can only be occupied by one run at the same time, no matter which instance it is on.
5. **Shared configuration, weak consistency. ** All instances share `User/` in the program directory. When each process starts, the configuration is read into the memory, and the entire copy is written back after modification, and the last writer will overwrite it. There is no real-time synchronization across instances, nor cross-instance locks.
6. **A run belongs to the instance that executes it, and the progress belongs to the account. ** Each instance has its own Pulonia queue and running status `User/Pulonia/instances/<目录名>/state.json`, which is only written by this instance. The one-step operation of the main instance is also coordinated, executed and recorded by the sub-instance that executes it; the main instance only displays the status reported by the sub-instance and does not save a separate copy. Account progress (completion records, number of times leader has received rewards) is stored in `User/Pulonia/accounts/<账户 ID>/` by account, and is written by the running instance. The running history is written to `User/Pulonia/history/` shared by all instances, and each instance only writes its own runs. See Section 5 for details.
7. **Instance differences are written in the code and not in the shared configuration. ** For example, Yuanshin instances are fixed to use WGC screenshots, and desktop avatars are fixed to start Genshin Impact in a 1920×1080 window. Both are determined in the code according to the instance type, and the shared configuration is not modified.
8. **IPC only transmits the one-step delivery and necessary status of the main instance. ** The main instance manages sub-instances through IPC, delivers independent tasks and manually "runs on" Pulonia; sub-instances only report the status of these tasks issued by the main instance. Configuration, logs, screenshots, Pulonia scheduled triggers and scheduled hotkeys do not go through IPC. The account directory, instance current account, account occupancy, online mark and account progress are read and written through the shared file under `User/Pulonia`, and do not go through IPC. Child instances' own tasks are not submitted via IPC.

## 3. Summary of abilities

"✓" means support, "—" means not provided, and "planning" means it has not been implemented yet. Pulonia The lines related to the account are filled in according to the overall design, and the code has been implemented on 2026-11-01.

| Aspects | Capabilities | Master instance | Desktop clone | Yunyuanshen instance |
| --- | --- | --- | --- | --- |
| Interface | Main window and all navigation pages | ✓ | ✓, title bar with "Desktop Clone" logo | ✓, title bar with "Yun Yuanshen·{实例名}" logo |
| | Tray | ✓ | ✓, no "desktop clone" menu | — |
| | Instance management entrance (two cards on the home page, sub-instance list in the title bar) | ✓ | — | — |
| | Desktop clone RDP window | ✓ | — | — |
| | Mask window | ✓ | ✓ | ✓ |
| Execution | Real-time triggers (automatic pickup, automatic plot, etc.) | ✓ | ✓ | ✓, automatically opened after startup |
| | Initiate an independent task from the interface of this instance | ✓, default to this instance | ✓, fix this instance | ✓, fix this instance |
| | Distribute independent tasks to other instances | ✓ | — | — |
| | Old one-stop, scheduler, command line task | ✓, this instance only | ✓, this instance only | ✓, this instance only |
| | Pulonia manual run | ✓, select this instance or online sub-instance in "Run in", multiple selections possible | ✓, fix this instance, coordinated by this instance | ✓, fix this instance, coordinated by this instance | ✓, fix this instance, coordinated by this instance |
| | Pulonia Coordinator (queue, snapshot, determine run account, execution, logging) | ✓ | ✓ | ✓ |
| | Accept the Pulonia operation delivered by the master instance in one step | — | ✓, put it into the queue of this instance | ✓, put it into the queue of this instance |
| Timing and shortcut keys | Pulonia timing check | ✓, only process triggers whose execution instance contains this instance, and triggers whose execution instance is empty | ✓, only process triggers whose execution instance contains this instance | ✓, only process triggers whose execution instance contains this instance |
| | Pulonia plan shortcut key | ✓, only executed on the main instance | —, do not register | —, do not register |
| | `--pulonia-run` Submit to this instance | ✓ | ✓ | ✓ |
| | Scheduled trigger specifies execution instance (multiple selections possible) | ✓, plan sharing, can be edited on the interface; reaching the point is checked by the execution instance itself | ✓, can be edited on the interface | ✓, can be edited on the interface |
| | Application shortcut keys (global registration, keyboard and mouse monitoring) | ✓, main session | ✓, only in clone session | — |
| Configuration | Read Share Configuration | ✓ | ✓ | ✓ |
| | Modify the shared configuration in the interface | ✓, recommended entry | ✓, allowed, but accepted to be overwritten | ✓, allowed, but accepted to be overwritten |
| | Edit Pulonia Plans and Accounts Catalog | ✓ | ✓ | ✓ |
| | Writing example Pulonia running status and history, as well as the account progress of the running account | ✓ | ✓ | ✓ |
| | Set the current account of this instance | ✓ | ✓ | ✓ |
| | Modify the current account of the sub-instance | ✓, modify it in the title bar instance list and "Run on", write shared files without going through IPC | — | — |
| Platform maintenance | Check for updates, script subscription updates, version migration, temporary directory cleanup, URL protocol registration, inference verification | ✓ | — (Manual pallet check for updates is an exception, see Section 10) | — |
| | External access service (HTTP, WebSocket, MCP) | ✓ | — | — |
| | WeChat notification long polling | ✓ | — | — |
| | Send notification | ✓ | ✓ | ✓ |
| Running environment | Screenshot | Screenshot method according to configuration | Screenshot method according to configuration | Fixed WGC |
| | Input | Win32 | Win32 | WebSdk injected into the page |
| | Start the game | Native Genshin Impact | Native Genshin Impact, forced windowing 1920×1080 | Do not start the local game |
| | Automatically switch game accounts | ✓ | ✓ | —, can only be run for logged-in accounts in the game |

## 4. Execution

### 4.1 Where does the task come from and where it runs?

| Task source | Initiator | Execution location | Whether to go through IPC |
| --- | --- | --- | --- |
| Real-time trigger | Each instance itself | This instance | No |
| Independent task | Any instance can be initiated from its own interface; only the master instance can select other online instances | This instance, or the instance selected by the master instance | Only the master instance can use `task.*` for remote delivery |
| Pulonia plan, manual operation | Any instance can be launched from its own interface; only the main instance can select other online instances in "Run on", multiple selections are possible | This instance is fixed when the sub-instance is launched; when the main instance is launched, it is the selected instances, and each instance runs once | Only the main instance uses `pulonia.run.*` when delivering to the sub-instances |
| Pulonia plan, timing | Each execution instance of the trigger checks itself; when the execution instance is empty, it is checked by the main instance | This instance; when a trigger selects multiple execution instances, each instance is executed once | No |
| Pulonia plan, plan shortcut keys | Master instance registration | Master instance | No |
| Pulonia plan, `--pulonia-run` | Instance where startup parameters are located | This instance | No |
| Old one-stop, scheduler script group | This example interface or command line | This example | No |

### 4.2 Rules

- When a sub-instance initiates a task from its own interface, the execution instance is always this instance. Online instances are not queried and IPC is not passed. The interface does not provide a "run on" selector or any remote stop entry.
- Cross-instance execution can only be initiated by the master instance and only takes two paths: independent task (single task) and Pulonia (plan). The old train and scheduler maintain local execution and do not extend cross-instance control. When you need to schedule batch execution of sub-instances from the main instance, use Pulonia and select the execution instance.
- Tasks delivered across instances use the parameters given by the main instance. The independent task parameters are constructed by the main instance and then issued by `task.start`. The sub-instance does not reassemble the parameters according to its own memory configuration. Pulonia runs only the plan ID, plan revision number and execution scope; the sub-instance reads the shared plan and generates a snapshot only if the revision numbers are consistent. If they are inconsistent, the snapshot is rejected and the prompt "The plan has changed, please run again" is displayed. The running account is determined by the child instance's current account when the run starts.
- Within the same instance, tasks from different sources compete for the same task lock. Independent tasks, old one-stop tasks, and schedulers are directly rejected when they cannot get the lock; Pulonia nodes that need the game will wait for the lock to be released.
- Each instance has its own Pulonia queue. Both local submissions and runs issued by the main instance enter the execution instance's own queue and no longer share the main instance queue. The same instance is serial and different instances are parallel. The same account cannot be run on two instances at the same time: the account occupancy (`User/Pulonia/accounts/<账户 ID>/run.lock`) is obtained at the beginning of the operation. When the acquisition fails, the operation enters the process pending and does not wait in line. 4.5](instance-account-model.md#45-账户占用).
- Stop running: Each instance can only stop the running of its own instance; the master instance can also use `pulonia.run.cancel` to stop the running of its own.
- Disconnection handling:
  - When the main instance crashes or the IPC is disconnected, the runs accepted by the sub-instance are not canceled and the sub-instance is executed and recorded as usual. During the disconnection period, the main instance page displays these runs as "Connection disconnected, status unknown" and cannot be stopped remotely. It needs to be stopped on the sub-instance interface. Normal exit of the master instance is still handled according to the exit protection in Section 6.1 (Overall Design A2).
  - After the sub-instance reconnects to the main instance, the unfinished running status issued by the main instance will be reissued.
  - "Run on" only lists online child instances.
  - The operation initiated by the sub-instance does not depend on IPC, and it will be executed as usual whether the main instance is online or not.
  - Scheduled triggering does not depend on the main instance being online. Each execution instance checks its own timing and commits it locally. The crash or disconnection of the main instance does not affect the timing of the child instances. See 7.2.

### 4.3 Current status gap

- The master instance cannot see the independent tasks, old trains or schedulers initiated locally by the sub-instance. The independent tasks issued at this time may be rejected by the sub-instance task lock. The overall design only allows the execution record page to display the Pulonia running of each instance, and other local tasks are still invisible, see 9.5.

## 5. Configuration

### 5.1 Data classification

| Data | Location | Who will write | Concurrent behavior |
| --- | --- | --- | --- |
| Application configuration (including `ChildSessionConfig`) | `User/config.json` | All instances | 500 ms full write-back after anti-shake, overwritten by the last writer; no hot reload |
| Script group, old one-stop configuration, route, script and other user data | `User/ScriptGroup`, `User/OneDragon`, `User/AutoPathing`, etc. | Any instance | Atomic replacement by file, overwritten by the last writer |
| Pulonia plan, setting plan, plan sequence, account directory | `User/Pulonia/plans`, `profiles`, `accounts.json`, etc. | All instances | Revision number check plus cross-process write lock `.writer.lock`, conflict error, no silent override |
| Instance settings (instance current account) | `User/Pulonia/instances/<目录名>/settings.json` | This instance; the main instance can also modify the settings of sub-instances | Atomic replacement, overwritten by the last writer |
| Account progress (completion record, number of times the leader has received awards) | `User/Pulonia/accounts/<账户 ID>/route-completions.json`, `boss-rewards.json` | Any instance, write according to the running account; the completion record can be cleared on the interface of any instance | `.writer.lock` Read and rewrite internally, without losing updates; other instances detect changes according to the file modification time |
| Account occupation, online mark | `User/Pulonia/accounts/<账户 ID>/run.lock`, `User/Pulonia/instances/<目录名>/online.lock` | Running operation, running instance | Open in the mode of "allow others to read, not allow others to write" during the running or instance existence, and the system will release the process when it exits |
| Instance running status (queued requests, active runs, to-be-archived runs, and cursors of scheduled triggers that this instance is responsible for) | `User/Pulonia/instances/<目录名>/state.json` | This instance | Single writer; does not include account progress |
| Pulonia run history | `User/Pulonia/history/<planId>/<runId>.json`, shared by all instances | The instance that executed the run | Idempotent writing by run ID, each instance only writes its own run |
| Komaharaya records | `User/AccountRecords/<uid>/`, UID list from account directory | Any instance | Komaharaya's own cross-process mutual exclusion |
| Web page data such as Yunyuanshen login status | `WebView2Data/CloudGame/<实例名>` | Corresponding Yuanyuanshen instance; the main instance is responsible for creating and deleting | Isolate by instance name |

Instance directory name: The main instance is `primary`, the desktop clone is `child_session`, and the Yuanshen instance is `webview-<小写实例名>`. See [Overall Design Section 8](instance-account-model.md#8-存储布局) for the complete layout.

`ChildSessionConfig` Although it is called desktop clone configuration, it is actually the settings of the RDP window on the main instance (window position, top, game mouse mode, mute, viewing mode, etc.), which are read and written by the main instance, not the configuration of the clone process itself.

### 5.2 The specific meaning of “not strictly consistent”

ensure:

- The configuration file will not be written bad: the temporary file is written first and then replaced atomically. The temporary file name contains the process number, and the same temporary file will not be used between instances.
- Independent tasks delivered across instances use the parameters of the initiator; Pulonia runs using the plan revision number to ensure that the sub-instance executes the plan submitted by the main instance (see 4.2).
- Before starting the sub-instance, the main instance first writes the unsaved configuration to disk (the launcher of the desktop clone and Yuanyuanshen instance will both be `Flush`). When the sub-instance is started, it reads the current configuration of the main instance.
- When an independent task is started, the configuration on the disk is re-read, and other configuration items used within the task take the latest disk values.

Not guaranteed:

- After one instance modifies the configuration, other running instances immediately see it. Resident functions such as real-time triggers use the configuration read when they are started.
- Both instances can be retained when modifying different fields. Write-back is a complete overwrite, and the later writer will overwrite the fields changed by the other party with the old values ​​in his own memory.

Usage convention:

- Use the master instance as the editing entry for configuration. After the modification is completed and the sub-instance needs to take effect, restart the sub-instance.
- The main interface of the sub-instance allows configuration modification, but do not modify the shared configuration in multiple instances at the same time.

### 5.3 Planning rules

- The sub-instance only writes the general configuration `config.json` when the user explicitly changes it on the interface of this instance, and does not actively write it during startup and running. Pulonia data is not subject to this restriction: when the sub-instance is running, the instance running status, running history and account progress will be written, so `.writer.lock` and revision number are retained (the conclusion of the original Pulonia pending item D15).
- The behavior differentiated by instance is determined by the instance type in the code, and there is no new shared configuration item of "fill in one copy for each instance". The only exception is the current account of the instance: it describes "who is logged in to this game environment", does not describe "how to run", and is saved in `instances/<目录名>/settings.json` by instance. Common configurations are not split by instance or account.
- Settings that need to be differentiated by account are expressed in different plans or settings. Account development configuration is not required. See [Overall Design Section 7](instance-account-model.md#7-配置).
- Does not introduce configuration hot reload, nor synchronize configuration via IPC. When a certain configuration really needs the sub-instance to be consistent with the main instance, priority will be given to it instead of being issued along with the task request.
- Pulonia plan and account directories are revision number protected, allowing editing in all instances.
- Pulonia's plan definitions and account directory continue to be shared. The running status is isolated by execution instance: whether it is submitted locally or issued by the main instance, the execution instance's own `state.json` is written for the operation; the history is written to the shared directory, and each instance only writes its own operation, and the main instance does not save separate records for the issued operations. See [Overall Design 5.4](instance-account-model.md#54-写入顺序).

### 5.4 Current status gap

- All instances will unconditionally save the configuration once when they are started (after the inference configuration in `App.xaml.cs` is standardized and the interface language is migrated). The sub-instance has just read the configuration, and the risk of overwriting is very small, but it does not comply with Article 1 of 5.3.
- The configuration automatically changed by the task during the running of the sub-instance (fields with running status mixed in the configuration, see Section 3 of [Configuration Persistence Link](config-persistence.md)) will also be written back in full.

## 6. Interface

### 6.1 Interface of each instance

Master instance:

- All pages and trays in the main window.
- Instance management: "Desktop Clone" and "Yun Yuanshen Web Version" cards on the homepage; online sub-instance list in the title bar, which can open or close the sub-instance. Each item also displays the current account and running plan name of the sub-instance. The current account can be modified here; desktop clone RDP window.
- Cross-instance operation entrance: When there are sub-instances online, the independent task button pops up a multi-instance window; the task schedule page and the new one-stop page display "Run on", multiple selections are available, each item displays the instance name and current account, such as "Yun Yuanshen·Small A - B", the account can be modified on the spot.
- Exit protection: When there is a Yuanshen instance online, or the desktop clone session still exists, closing the main window and exiting from the tray will be blocked, prompting you to close the child instance first.

Desktop clone:

- Run the complete main window in the clone desktop, and the user can view and operate through the desktop clone window of the main instance. The title bar displays the "Desktop Avatar" logo.
- This instance task can be initiated from the complete navigation page. The instance management and cross-instance control entrances are hidden; the execution instances of independent tasks, new one-stop services, etc. are fixed to this instance, and other instance selectors are not displayed.
- Only the theme is applied at startup, and maintenance steps such as checking for updates, version migration, inference verification, and OCR warm-up are not performed.

Example of Yun Yuanshen:

- Display the complete BetterGI main window, and the title bar displays the "Yun Yuanshen · {实例名}" logo; the home page enters the Yuanyuan Shen host window in the client area through preview, which is fixed at 1920×1080 physical pixels.
- This instance task can be initiated from the complete navigation page. Hide instance management and cross-instance control entrances; the execution instance is fixed to this instance, and other instance selectors are not displayed.
- There is currently no tray provided; closing the Yuanyuanshen host window will exit the instance, and the mask window will still be displayed as usual.

All instances: When there are multiple accounts in the account directory, the title bar displays the account logo "Account: B ▾". Click to change it to another account or "Manage Account"; it is not displayed when there is only one account. The Pulonia group displays four pages: task plan, new process, execution record and account, see [Overall Design Section 9](instance-account-model.md#9-界面).

### 6.2 Planning rules

- All instances retain complete pages for configuration, status viewing, and direct execution of tasks for this instance. Only the master instance displays instance management and cross-instance control; child instance pages must not query or operate other instances via IPC.
- Maintenance operations that affect the program directory or all instances are placed only on the master instance, such as checking for updates, script subscription updates, and version migrations. Shared configurations are allowed to be edited on sub-instances, subject to the weak consistency constraints of Section 5.
- The same sub-instance uses a consistent name and icon in the title bar, independent task window, and "Run in".
- Each instance can modify the current account of this instance (account logo in title bar, top of account page). The entry to modify the current account of the sub-instance is only in the main instance: title bar instance list and "Run on". Modify the instance settings file that is written directly to the share without going through IPC.
- In "Run in", only one instance can be selected for the plan of the specified account. The current account selected by default is the instance of this account; multiple instances can be selected following the plan of the current account. Before submitting, check whether the current account of the selected instance is duplicated or replicates the running account, and modify it directly in the prompt. Actual approach: The prompt only explains the problem. Section 15](instance-account-model.md#15-实施记录)) of each instance there.
- The Execution Log page shows all instances of Pulonia runs per instance: `state.json` of completed reads from the shared history directory, queued and running reads for each instance.

### 6.3 Current status gap

- The tray of the desktop clone still has "Check for Updates", and `UpdateService` does not determine the instance type and may update the same program directory while the main instance is running.
- Desktop clones do not have OCR warm-up (`MainWindowViewModel.OnLoaded` returns early to non-master instances), and the first recognition will be slower. The Yuanyuanshen instance was preheated in `ApplicationHostService`, and the two are inconsistent.
- The name and icon are inconsistent: the title bar uses the Globe icon and "Cloud Genshin Name/Desktop Clone (Session N)", and the independent task window uses the Cloud icon and "Cloud Genshin (Name)/Desktop Clone (Session N)".
- `ChildSessionService` will also be constructed in the sub-instance and start a 500 ms polling, which is not used by the sub-instance.
- There are still "please run in the main instance" or entries that only support command line triggering on the sub-instance page, which need to be changed item by item to be executed directly by this instance; only cross-instance selection and control continue to be limited to the main instance.

## 7. Pulonia timing trigger

### 7.1 Current situation

- All instances can edit and save plans. The planned change version number is only incremented within this process, so it will take up to 30 seconds for other instances to read it.

### 7.2 Planning

Press [Overall Design 6.4](instance-account-model.md#64-触发器), implemented on 2026-11-01:

1. **Each execution instance checks its own timing, and the shared plan will not be triggered repeatedly. ** The main instance, desktop clone and Yuanshen instance all run `PuloniaTaskTriggerHost`, check once every second, and only process scheduled triggers whose execution instance contains the instance key of this instance; triggers whose execution instance is empty are only processed by the main instance. There is only one checker for a (trigger, execution instance) combination: there is only one main instance, there is only one desktop clone at the same time, and the Yuanyuanshen instance with the same name is guaranteed to run only one by the instance name mutex. Planned shortcut keys do not belong to timing and are only registered and executed on the main instance. See 8.2.
2. **The scheduled trigger specifies the execution instance, multiple selections are available. ** The `instances` field of the trigger is a list of execution instance keys. If it is empty, it will only be executed on the main instance and is only valid for scheduled triggers. When the plan specifies an account, only one execution instance can be selected because the same account cannot run at the same time. When multiple execution instances are selected, check whether the current accounts of these instances are duplicated before saving. The trigger no longer has `account_id`.
3. **When the point is reached, it is submitted locally by the execution instance. **Run into the queue of this instance without going through IPC. The master instance does not check the timing for the child instance, nor does it deliver it for it. When a trigger selects multiple execution instances, each instance is checked and submitted once, and each instance runs in parallel.
4. **The cursor is recorded in the execution instance's own `state.json` by (plan, trigger)**, and the enqueue and cursor advance are submitted in the same replacement. When a trigger selects multiple execution instances, each instance has its own cursor and moves forward independently without affecting each other. After the instance is restarted, pressing the cursor to continue will not replay the processed moment.
   - The execution instance is not running: no process checks its timing. After the instance is started, omissions are handled according to its own cursor and compensation triggering rules (`catch_up`, `window_minutes`). The latest compensation run within the allowed delay time is still allowed. Anything exceeding it is recorded as an omission. It does not change to other instances for execution, and the main instance does not start instances for it.
   - The execution instance has been deleted (for example, the Yuanyuanshen instance was deleted): There is no instance to check this combination, and the settings page is triggered to prompt "The execution instance does not exist."
   - The trigger state is only in the memory of the executing instance. The trigger setting page of other instances reads its `state.json` cursor and `online.lock` every 10 seconds, showing the last trigger time and whether it is online, without going through IPC.
5. **The busy policy is judged on the queue of the execution instance. ** "Busy" means that there are unfinished requests for the same plan in this instance. When multiple triggers arrive at the same time, if the execution instances are different, they will be submitted and run in parallel; if the execution instances are the same, they will be entered into the queue of the instance in sequence. When busy, they will be processed according to the busy policy of each trigger.
6. **Sub-instance accepts local Pulonia submissions. ** When a sub-instance is submitted from the interface, its own timed trigger or `--pulonia-run`, the execution instance is fixed to this instance and is coordinated by the queue of this instance. It does not go through IPC and is not forwarded to the main instance. Any requests to other instances are rejected with the message that cross-instance runs can only be initiated from the primary instance.
7. **Perceived delay in planned changes to maintain status quo. ** In this instance, the plan will be reread in the next round after the plan is saved. In other cases, the plan file modification mark will be compared every 30 seconds. Modify the trigger in another instance and check it according to the new settings up to 30 seconds after executing the instance, which belongs to the weak consistency range. Shorten cycles or listen to scheduled directories without going through IPC when faster is needed.

The above is implemented in the order of [Overall Design Section 13](instance-account-model.md#13-实施顺序): first move out the account progress (step 2), then split the instance running status (step 4), followed by one-step release (step 5), account occupation (step 6) and trigger execution instance (step 7).

## 8. Shortcut keys

### 8.1 Current situation

| Shortcut keys | Master instance | Desktop clone | Yunyuanshen instance |
| --- | --- | --- | --- |
| Apply shortcut keys, register globally | Register in main session | Register in clone session | Do not register |
| Application shortcut keys, keyboard and mouse monitoring | Valid when the screenshot is running | Valid when the screenshot is running, and acts on the clone session | No registration |
| Pulonia plan shortcut key | Register | Do not register | Do not register |
| Cross-instance forwarding | None | None | None |

- The application shortcut keys are registered when creating the home page (`HomePage` injected into `HotKeyPageViewModel`), so both the master instance and the desktop clone will register a complete set of keys from the shared `HotKeyConfig`.
- The Yuanyuanshin instance is in the same session as the main instance. Global hotkeys can only be registered by one process, and keyboard and mouse monitoring will also respond repeatedly to the main instance, so Yuanyuanshen instances do not register any shortcut keys.
- Global hotkeys and keyboard and mouse hooks only apply to the current session. The desktop clone's shortcut keys are only triggered when the clone session receives keyboard input, that is, when the user operates in the desktop clone window of the main instance. (Inferred based on Win32 behavior, not tested)

### 8.2 Rules

- The shortcut key only controls the instance in the session and does not forward across instances.
- The Pulonia plan shortcut key is only registered in the main instance. When pressed, it is only executed in the main instance. It is not forwarded to child instances and has no execution instance option. The child instance does not register the scheduled shortcut keys. The reason is shown in 8.1: the Yuanyuanshen instance and the main instance are in the same session. Global hotkeys can only be registered by one process. window. When you need to run the plan on the sub-instance, use the sub-instance's own interface, timed trigger, or the "Run on" of the main instance, see [Overall Design 6.4.3](instance-account-model.md#643-计划热键).
- Users can initiate or stop local tasks on the sub-instance's own main interface. To remotely control a subinstance from another instance, you can only use the independent task multi-instance window or the Pulonia execution record page in the main instance interface; remote control is not provided by the subinstance interface.
- To be verified: When the desktop clone window gets focus and "Send system shortcut keys to remote" is turned on, which one responds first, the global hotkey of the main instance or the hotkey of the same name in the clone.
- Optional planning: When you need to "stop the tasks of all instances with one click", add a shortcut key to the main instance, and the main instance sends `task.stop` and `pulonia.run.cancel` one by one via IPC. `pulonia.run.cancel` You can only stop the running of the master instance. No general shortcut key forwarding is done.

## 9. IPC capability scope

### 9.1 Boundaries

All child instances only connect to the root pipe `BetterGI.v2.user-<用户SID>.root` of the main instance, and only native processes of the same Windows user can connect. Pipe topology does not equal control permissions: only the master instance can actively access and control other instances, and sub-instances connect to the pipeline only to register, accept commands and report necessary status.

IPC is responsible for:

- Instance registration and discovery: sub-instances are registered after being connected. The main instance obtains the real process number and session number from the pipe handle and does not trust the self-reported identity of the sub-instance.
- Life cycle: The main instance calls up the sub-instance window, requests the sub-instance to exit, and forwards parameters for repeated startups.
- Task control and status return: The main instance initiates the start and stop of independent tasks, and one-step delivery and cancellation of Pulonia running; the sub-instance reports the status of these tasks issued by the main instance, and reissues the unfinished Pulonia running status after reconnection.
- Input forwarding: The master instance forwards the user's real mouse displacement to the desktop clone (game mouse mode).
- Reserved: The master instance accesses the custom message channel of the Yuanshin instance.

IPC is not responsible for:

- Configuration synchronization or configuration change notification.
- Account directory, instance current account, account occupancy, online marking and account progress. These are read and written through shared files under `User/Pulonia`.
- Snapshots, node results and history of Pulonia runs. The execution instance is placed on disk by itself, and the main instance is not written by IPC.
- Pulonia scheduled trigger and schedule shortcut keys. The timing is checked by the execution instance itself and submitted locally, and the scheduled shortcut keys are only executed on the main instance.
- Log aggregation. Each instance only writes the shared log file (with instance ID), and externally accessed logs via WebSocket can only see the logs of the master instance.
- Transfer screenshots, files and other data.
- Shortcut key forwarding.
- Heartbeat.
-Remotely restart child instances. The child instance restarts itself, and the master instance presses `--restart-from-pid` to accept the new process replacing the old registration.
- Communication between sub-instances, sub-instances submit tasks to the main instance, and sub-instances access other sub-instances through the main instance.

### 9.2 Directional rules

- Business requests can only be sent from the main instance to the sub-instance. After receiving the request, the sub-instance must verify that the source is the main instance. Sub-instances cannot invoke other instance-oriented operations such as enumeration, query, evocation, shutdown, task start and stop, or message forwarding.
- The only things the child instance sends to the main instance are: connection registration, status reports of tasks issued by the main instance and Pulonia running, as well as messages necessary for establishing protocols such as relative mouse subscriptions. These messages do not grant control to the child instance.
- New operations must first fall into one of the two categories above. Requirements that do not belong to "the main instance controls the sub-instance" or "the sub-instance reports that the main instance has issued operations" will not be included in the IPC. The child instance's own local tasks are neither submitted nor reported back to the main instance.

### 9.3 Operation list

| Categories | Operations | Directions | Usage |
| --- | --- | --- | --- |
| Register | `connection.open` | Sub → Master | In use |
| Life cycle | `activation.dispatch` | Main → Child | In use: Title bar "Open instance", forward repeated startup parameters |
| | `application.shutdown` | Main → Sub | In use: Title bar "Close instance" |
| Independent tasks | `task.start`, `task.stop`, `task.status.get` | Main → Sub | In use |
| | `task.status.changed` | Child → Master | In use; after opening the local task of the child instance, only the operations issued by the master instance will be reported |
| Pulonia | `pulonia.run.submit`, `pulonia.run.cancel` | Main → Sub | In use, replaced `pulonia.node.start`, `pulonia.node.cancel`; Sent when "Run on" of task schedule page and new one-stop page selects sub instance |
| | `pulonia.run.changed` | Child → Master | In use, replaced `pulonia.node.finished`; only the runs issued by the master instance are reported, and the unfinished runs will be reissued after reconnection (`pulonia.node.report` has been deleted with the general quota framework) |
| Input | `input.relativeMouse.subscribe` | Desktop clone → Main | In use, automatically subscribe after connection |
| | Relative mouse binary batch and receipt | Batch master → desktop clone, receipt reverse | In use |
| | `input.relativeMouse.unsubscribe` | Desktop clone → Master | Only processor, no sender |
| | `input.relativeMouse.state` | — | Only name defined |
| Yuanyuanshen message | `webview.list`, `webview.send`, `webview.message` | Main → Yuanyuanshen instance; message return reverse direction | Infrastructure already exists, no business caller; Desktop clones are refused to be transferred through the main instance |
| Diagnosis | `ping` | Master → Child | Only handler, no sender; child instances do not actively detect other instances |

### 9.4 Development Constraints

- All request-response, no one-way notifications. Request a unified timeout of 5 seconds.
- Requests received on the same connection are processed one by one. Do not perform time-consuming operations in the processor, and do not send requests in reverse on the same connection and wait, otherwise it will be blocked until timeout. Long tasks are always "confirm immediately and report status later", which is consistent with `task.start` and `pulonia.run.submit`.
- The server of the root pipe must verify the operation direction according to the connection role. Business control requests from sub-instances must be rejected even if there is a processor with the same name in the protocol, and the main instance cannot be used as a proxy between sub-instances.
- No more than 1 MiB for a single frame. `pulonia.run.submit` Only fields such as plan ID and revision number are transmitted. The original distribution load limit of about 900 KB is no longer needed.
- The main instance and the sub-instance must be of the same version: the envelope version numbers are strictly equal, the enumeration is serialized as an integer, and there is no compatibility.
- No heartbeat. When the peer is stuck but the pipe is not broken, it can only be discovered by request timeout.

### 9.5 Planning

- Pulonia one-step release (implemented on 2026-11-01): Add `pulonia.run.submit`, `pulonia.run.cancel`, `pulonia.run.changed`, delete `pulonia.node.start`, `pulonia.node.cancel`, `pulonia.node.finished`, and `PuloniaRemoteExecutionBroker` and `PuloniaRemoteNodeHost`, see [Overall Design 6.3](instance-account-model.md#63-一步下发). `pulonia.run.submit` Only used for manual "Run on" of the main instance interface; the trigger does not go through IPC and does not add new operations to it. "Run on" multi-selection and cross-instance execution logging have also been implemented.
- Optional: The main instance queries the local occupancy summary of the sub-instance before delivering it to let the main instance know whether the target is occupied by local tasks. This query can only be initiated by the main instance, and the local tasks of the sub-instance are not registered with the main instance coordinator.
- Optional: Log aggregation. The sub-instance returns batches of logs to the main instance, and the externally accessed logs are uniformly output via WebSocket. Only do this if you really need to view the child instance logs remotely.
- Optional: Heartbeat. If the actual problem of "sub-instance is stuck but never goes offline" occurs and is added later, the existing `ping` can be directly sent regularly.
- Cleanup: `input.relativeMouse.state`, `input.relativeMouse.unsubscribe`, `ping` and `webview.*` currently have no business callers. When retained, it must be narrowed down to be initiated by the main instance; otherwise, it will be deleted during the next protocol upgrade.
- Explicitly do not do: configuration synchronization, shortcut key forwarding, direct connection between sub-instances or transfer through the main instance, sub-instance submission of tasks to the main instance, sub-instance query or control of other instances.

## 10. To-do summary

| Priority | Problem | Location | Suggestions |
| --- | --- | --- | --- |
| High | Desktop clone tray can manually check for updates, and may update the same directory while the main instance is running | `NotifyIconViewModel.CheckUpdateAsync` | Non-main instance hides the entrance, or prompts to the main instance for operation |
| Medium | Some pages of sub-instances still restrict local execution or only support command line startup | Independent tasks, old one-stop and scheduler-related ViewModels (task schedule and new one-stop have been run locally on all instances, see [Overall Design Section 6](instance-account-model.md#6-实例与执行)) | Keep the complete page and local execution entry, and only hide cross-instance selection and control |
| Medium | `webview.*` Allow desktop clones to access other sub-instances through the main instance transit | WebView operation processor of multi-instance IPC | Narrow to only main instance initiation, and reject sub-instance business requests according to the connection role |
| Low | Unconditionally save configuration when all instances start | `App.xaml.cs` | Sub-instances only save when content changes |
| Low | Desktop clone does not have OCR preheating | `MainWindowViewModel.OnLoaded` | Same as Yuanyuanshin instance |
| Low | Desktop clone polling is also started in child instances | `ChildSessionService` Constructor | Non-main instances do not start the timer |
| Low | The display name and icon of the child instance are inconsistent | `ConnectedInstanceItem`, `SoloTaskInstanceRowViewModel` | Unified |
| Low | Obsolete TODO | `HomePageViewModel.HandleActivation` | Removed, selection panel has been implemented by independent task multi-instance window |
| Low | The master instance does not see child instances occupied by local tasks | — | See 9.5 |
| To be verified | When the desktop clone window gains focus, the response sequence of hot keys with the same name between the main instance and the clone | — | Supplemented to Section 8 after actual testing |

The to-dos related to the overall design have been completed on 2026-11-01 and deleted from the above table: sub-instances accept local Pulonia submissions, instance running status splitting and account progress moved to the account directory, `pulonia.run.*` one-step delivery and "Run on" multi-selection, execution instances of timed triggers, sub-instance processing `--pulonia-run`. See [Overall Design No. 15 section](instance-account-model.md#15-实施记录).
