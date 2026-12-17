#BetterGI Domain Terminology

This glossary records the domain concepts that have been defined in BetterGI, and only defines the definitions; see the corresponding design documents for the details of the rules. The Pulonia part is based on [Pulonia Architecture Overview](Docs/design/pulonia/README.md). The original text before simplification on 2026-10-24 can be found in [Archive](Docs/design/pulonia/archive/CONTEXT-2026-10-24.md).

The terms related to account, instance and route CD were rewritten according to [Instance, account and route CD overall design](Docs/design/instance-account-model.md), and the code was implemented on 2026-11-01.

## Language

### Pulonia Mission Plan

**Task Schedule**: A task tree organized by the user, along with its triggers and run account settings (`PuloniaTaskPlan`). A one-stop configuration is a task plan edited on the "New one-stop" page and shares the model and execution meaning with a normal task plan.
_Avoid_: Call the script warehouse a task plan, or treat a dragon as another task system.

**Node**: An item (`PuloniaTask`) in the task tree, which is a group or a specific task (route, JS, keyboard and mouse recording, independent task, Shell, C#).
_Avoid_: Refer to the node by its display name or list position.

**Group**: Nodes that execute child nodes in order, the number of executions can be set, and public parameters are provided for child nodes.
_Avoid_: Understand the number of executions as a separate task type.

**Quote**: Content comes from an external group. A plan reference executes another task plan; a directory reference executes a route or recorded file in a certain directory.
_Avoid_: Treat the reference as a copy; changes in the referenced content will be reflected in the reference.

**Default**: A set of parameters that can be reused by multiple nodes. It only takes effect on nodes of the same type, the same resource, and the same parameter version.
_Avoid_: Treat the preset as a task template, it contains no structure or order.

**Effective parameters**: The parameters actually used by a node this time are derived layer by layer according to unique parsing rules from capability default values, presets, grouped public parameters, node parameters, etc. Each field can explain the source.
_Avoid_: Equality the explicit parameters saved on the node with the effective parameters.

**Task trigger**: The launch rule of the task plan, expressing the running schedule or shortcut keys. The scheduled trigger is checked by the execution instance it selects, and is submitted in this instance when the point is reached; the scheduled hotkey is only registered in the main instance, and is executed in the main instance after being pressed.
_Avoid_: Confusing when a task is initiated with when game resources are refreshed.

**Run Snapshot**: Expand the task tree, valid parameters and resource versions when submitting; run and continue the read-only snapshot, and subsequent edits will not affect it.
_Avoid_: Consider modifying the plan to change queued or running tasks.

**Running record**: The status of a run, execution instance, running account, results of each node, and the completed route; it becomes an immutable execution history after the end.
_Avoid_: Use execution history as the basis for judging CD.

**Account**: A Genshin Impact game account in Pulonia, distinguished by account ID, showing the name given to the user, with UID and server; login information is optional. All accounts form the account directory `User/Pulonia/accounts.json`.
_Avoid_: The account is equated with login information. No login information is still an account; in Pulonia, it is uniformly called "account" and no longer called "account number".

**My Account**: The account that comes with the account directory initially. Users who only have one game account always use it and do not need any settings; it is the only account that allows no UID to be filled in.
_Avoid_: Think of it as "any account currently logged in", that's what the deactivated "default account" (`default`) means.

**Run Account Settings**: `account_id` on plan. Empty means following the current account (default, no switching), `acc_…` means specifying the account (automatically switching when necessary). Both normal plans and one-stop plans are supported, but triggers cannot override it.
_Avoid_: Treat "Follow current account" as an account.

**Running Account**: The account for which a run is actually executed. The operation of a game node is determined before executing the first node: when following the current account, the current account of the instance is taken, and when an account is specified, the account specified by the plan is taken; the result is written to the running record.
_Avoid_: The running account is considered determined at the time of submission.

**UID Verification**: The operation of the specified account reads the UID in the game before and after switching, and it must be consistent with the UID of the target account. Otherwise, the business node will not be executed and the operation will enter pending processing.
_Avoid_: Use this to follow the run of the current account.

**UID comparison**: When running with the current account starts, if the current account fills in the UID and the game stops on the main interface, read the UID in the game and compare it with it. If there is any inconsistency, it will only prompt and the operation will continue as usual.
_Avoid_: Treat the UID read from the comparison as the running account; the running account is still the current account of the instance.

**Account occupied**: An account is being used by a certain operation. The same account can only be occupied by one run at the same time, no matter which instance it is in; when the acquisition fails, the run enters pending processing.
_Avoid_: Treats as a record of where the account is logged in; it only exists during runtime.

**Account Progress**: Execution facts that only belong to a certain account, including completion records and number of times the leader has received rewards, exist `User/Pulonia/accounts/<账户 ID>/`.
_Avoid_: Treat as configuration; it does not go into plans and snapshots.

### Pulonia Resources and CDs

**Route CD**: The "temporarily unexecutable" period calculated based on the refresh rules and the completion record of the running account. If a map tracking route is successfully executed, it is estimated that the collection of the route has been completed; if it fails, partial collection will not be recorded, and different routes of the same material will be timed separately. Route CDs are not stored and each decision is recalculated based on the current refresh rules and the server time zone of the running account. It's called route cooldown in the code.
_Avoid_: Treat all routes of the same material as the same cooling object, regard the completion of route execution as point-by-point picking verification, or consider that there is an independent "CD data"; no longer use the terms "acquisition CD" and "file-level route CD".

**Refresh rules**: How long after the route is completed can it be executed again: automatic identification, no check or custom cycle. Shared settings belonging to the plan are fixed into the snapshot when running.
_Avoid_: Save the refresh rules to the account progress.

**Completion record**: The last time an account successfully executed a certain route, there are `User/Pulonia/accounts/<账户 ID>/route-completions.json`. Only one route per account is retained, regardless of whether the route checks CD; "Clear History" deletes it.
_Avoid_: regarded as historical details, the details of each success are in the running record; it is no longer called "ledger".

**Script Repository**: A set of script resources with clear origin and management boundaries. The remote warehouse (official or third-party) is synchronized to the local copy by the program, and the local warehouse is maintained by the user; only the successfully added warehouse can be used.
_Avoid_: Use "subscription" to represent Pulonia's warehouse operation; warehouse subscription is the installation mechanism of the old configuration group.

**Task used version**: The task has been confirmed and the source version actually read by the operation (`approved_revision`). The synchronization warehouse only updates the local copy, and only "update task resources" changes the version used by the task.
_Avoid_: Think that synchronizing the warehouse will automatically change the task.

**Resource Fingerprint**: A content summary to determine whether the task resource has been updated. It is only used to prompt for updates and check before continuing. Route comparison JSON text; JS only compares `main.js` and `manifest.json`.
_Avoid_: Treat the resource fingerprint as the task usage version or the complete project version.

**Declaration version number**: The version text written in the text of the script or route is for display only; it may be missing or not updated with the content.
_Avoid_: Use the statement version number to determine whether there is an update.

Managed terms such as physical strength plans are still proposals, see [physical strength plan proposals](Docs/design/pulonia/proposals/resin-plan.md)Section 1.

### Multi-instance collaboration

**Master instance**: The only instance management entrance under the same Windows user. It is responsible for starting and shutting down sub-instances, and forwarding manual operations to sub-instances; it also performs tasks in the local game environment and checks the timing triggers it is responsible for. It is the only instance that registers scheduled hotkeys, which are only executed on the master instance.
_Avoid_: Understand the main instance as a control panel that can only manage but cannot execute, or think that the running and timing of sub-instances depend on the orchestration of the main instance; "root instance" is the existing name for the same role.

**Sub-instance**: Desktop clone or Yuanshin web version instance. It has a complete interface and its own Pulonia scheduling: you can initiate tasks in your own interface, check that the execution instance contains its own timing triggers, queue, orchestrate, execute and record by yourself, and also accept operations issued by the main instance in one step, and do not rely on the main instance in the future. Child instances do not register scheduled hotkeys and do not support hotkey triggering.
_Avoid_: Point the sub-instance only to the desktop clone; consider that the sub-instance does not have its own Pulonia scheduling rights and can only execute nodes dispatched by the main instance; consider that the timing of the sub-instance is managed by the main instance.

**Desktop clone**: A child instance running in another Windows session, providing game operations and local interface within that desktop.
_Avoid_: Treat the desktop clone as another master instance that is responsible for all instances.

**Yun Yuanshen web version instance**: A sub-instance with a named Yunyuan Shen web environment as the execution object, providing the game screen and automated execution of the environment.
_Avoid_: Treat it as a window that can only display web pages and cannot perform tasks.

**Instance key**: Stable identification of the instance, unchanged after restart: main instance `primary`, desktop clone `child_session`, Yuanyuanshen web version instance `webview:<小写实例名>`.
_Avoid_: Identifies the instance with its process number or Windows session number.

**Execution instance**: The instance in which a run is executed determines which game environment is actually operated. The run is orchestrated by the execution instance itself: preparing the snapshot, queuing, determining the run account, executing and logging.
_Avoid_: It is considered that after selecting a sub-instance, the execution is still orchestrated by the main instance; the name "execution target" is no longer used.

**One-step delivery**: The main instance requests the sub-instance "Run Plan P" (`pulonia.run.submit`), which is only used for manual "Run on" on the main instance interface. After accepting it, the sub-instance prepares snapshots, queues, executes and records on its own, and then no longer relies on the main instance; disconnecting the main instance does not cancel this run. Neither timing nor hotkeys are issued in one step.
_Avoid_: It is understood that the main instance controls the sub-instances node by node.

**Instance current account**: A value set by the user for each instance, indicating which account the game of this instance is currently logged into, exists `User/Pulonia/instances/<目录名>/settings.json`. BetterGI only rewrites it when it switches accounts: if the verification is successful, it will be changed to the target account, if the switch fails midway, it will be changed to "Undetermined".
_Avoid_: Think BetterGI will automatically detect and override this setting.

**Shared configuration**: Persistence settings used by the same BetterGI instance, including general configuration `User/config.json` and Pulonia configuration (plan, setting scheme, account directory); each instance can temporarily use the content read at different times, and there is no promise that it will be consistent everywhere immediately after modification. Instance running status (each instance's own queue and activity runs) and account progress are not part of the shared configuration.
_Avoid_: Understand shared configuration as shared running status, or understand shared files as real-time synchronization across instances.

### Interface language

**Interface language**: The language displayed on the BetterGI software interface, saved in `OtherConfig.UiCultureInfoName`; the original Simplified Chinese text is also the translation Key. Selectable languages ​​​​are provided by built-in languages ​​​​(Simplified Chinese, Traditional Chinese, English, Japanese, Русский) and enabled language plugins. See [Interface language plug-in](Docs/design/ui-language-plugin.md) for details.
_Avoid_: Confused with "game language" (`GameCultureInfoName`, the language of the Genshin Impact client, affecting identification).

**Language plug-in**: Use the assembly feature `[assembly: UiLanguage]` to declare the interface language, `[assembly: GameLanguage]` to declare the game language (recognize text, Key is `GameTextKeys`), and the plug-in that comes with JSON is identified as `lang_<语言代码>`, such as `lang_it`. The two languages ​​are independent of each other, and a plugin can provide only one of them. You can add new languages ​​or overwrite some entries of built-in languages. When the plug-in for the selected language is not enabled, it will fall back to Simplified Chinese and the saved selection will remain unchanged. The built-in game languages ​​are Simplified Chinese, Traditional Chinese, English, Français, and Italian provided by `lang_it`.
_Avoid_: Treat the language plug-in as an implementation of pluggable capabilities; it does not go through the "feature selection" of the plug-in page.

### External access

**External access capability**: BetterGI is a stable function explicitly provided to the caller, independent of HTTP, MCP and other transmission methods.
_Avoid_: Treat the entrances of the same function in different protocols as independent capabilities.

**External Access Service**: BetterGI provides external access capabilities and application boundaries for real-time information to native callers.
_Avoid_: Think of it as a remote management service for LAN or public network.

**External caller**: A native program, page, or tool that uses BetterGI capabilities through an external access service.
_Avoid_: By default, the caller is considered to be an internal component of the BetterGI main process.
