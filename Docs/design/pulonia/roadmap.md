#Pulonia: Roadmap

[Return to Overview](README.md) · [User Stories](requirements.md)

The step status and acceptance conclusion are only maintained in this article. 2026-10-24 Simplified from the original `development-plan.md`; the original text of step-by-step delivery instructions, acceptance operations and compilation records can be found in [Archive](archive/development-plan.md).

## Acceptance rules

1. **Gradual acceptance. ** The process of each step (including sub-steps) is fixed as: Determine the scope → Implement and self-examination → Submit acceptance materials → Wait until the user clearly accepts the acceptance → Start the next step. When modifications are needed, stay in the current step and do not advance step by step; when adjusting the order or expanding the scope, update this article first and obtain confirmation from the user.
2. **User acceptance with real data. ** It is up to the user to choose the real configuration, real resources and actual usage scenarios, and the conclusions are clearly given. No `examples` JSON, canned plans, or specially crafted success data for acceptance is provided or maintained.
3. **Self-examination does not equal acceptance. ** The passing of compilation, unit testing, static checking and agent construction data are only development self-checks and do not prove that the real data is compatible, the interface is available or the business is correct. "To be accepted" cannot be changed to "passed". The agent does not start the program or game; compilation is performed according to the command of AGENTS.md, and the unverified reason is recorded when the program is occupied.
4. **Submit four items of materials. ** What is completed in this step, how to accept, compile and check the results, and known limitations.
5. **Not compatible with old formats during the development period. ** Pulonia is still under development, and format changes (deleting fields, adjusting structures) do not include read upgrade or elimination code, unless otherwise stated; when old files fail to be read, they must be deleted or manually corrected by the user.
6. **You cannot use "subsequent optimization" to cover up deficiencies. ** Unfinished items are marked as undelivered; remote HTTP, multi-machine online orchestration, and arbitrary parallel workflows are not included in this roadmap.

## Step status

| Steps | Delivery Scope | Status | Story |
| --- | --- | --- | --- |
| 0 Design baseline | Overview, topic design, this roadmap | 2026-10-24 Reorganize by code (see summary below); 2026-10-31 Rewrite account, instance and route CD related documents according to [Instance, account and route CD overall design](../instance-account-model.md); 2026-11-01 Step 14 Synchronize the implementation status of each document after implementation | All |
| 1 model and minimum storage | Plan/node/default/policy/account binding model, stable ID, JSON reading, writing and verification, reference and group execution times, read-only execution tree | **Passed** (2026-10-02) | 04, 05, 09, 11 |
| 2 Tree editing and configuration | "Task Plan" page: plan list, tree editing, drag and drop, activation, cross-plan copy, undo, parameter editing and source preview, automatic saving | **Partial acceptance passed** (2026-10-03), the remaining functions of the interface will be improved in subsequent steps | 04, 09, 12 |
| 3 Minimum runnable link | Serial execution, request and status, running snapshot, timeout and cancellation, Shell and in-process C# | Implemented and pending acceptance | 04, 05, 06 |
| 4 Game capability adaptation | Game lease and input ownership; routes, JS, keyboard and mouse macros, built-in tasks (4.1-4.4) | **Partial acceptance passed** (2026-10-04) | 03, 04, 05, 07 |
| 5 New tasks and batch addition | Type-specific new pop-up window, on-demand indexing, README preview, directory reference and expansion, resource version | **Partial acceptance passed** (2026-10-04) | 10 |
| 6 CD, history and node continuation | state.json Durable status, history, ledger, node continuation | Implemented and pending acceptance; the general quota framework has been deleted on 2026-10-24 and is now undertaken by the file-level collection CD; the ledger has been changed from step 14.2 to a completion record stored by account | 03, 06, 11 |
| 7 In-program timing and hotkeys | Cron, hotkeys, supplementary triggering, busy strategy, command line entry | Implemented and pending acceptance | 02, 08 |
| 8 Bounded recovery | Known interrupt processing, total time limit, unknown interface pending | **Suspended** (user decided on 2026-10-04) | 07 |
| 9 One-stop view and old data import | New one-stop page (old `OneDragonFlowPage` left and right layout), purpose isolation, old configuration group/one-stop/d-v3 import | Pending acceptance after redo (2026-10-04) | 04, 09, 10, 12 |
| 10.1 Account and single configuration trigger | Default account, each configured account, PC official server account switching, UID verification, single configuration timing | Implemented and pending acceptance (2026-10-10); the default account has been changed from step 14.1 to "Follow the current account" | 11 |
| 10.2 Continuously running batches | Ordered batches, batch timing and member timing takeover, see [Trigger and hotkey](scheduling.md#连续运行批次步骤-102已确认范围未实现) | Not started, waiting for 10.1 Acceptance | 11 |
| 11 Basic goal hosting | [physical plan](proposals/resin-plan.md)Independent tasks (put into one train): 11.1 skeleton, 11.2 activity priority, 11.3 reward identification and completion, and each sub-step is accepted separately; only the execution category is reserved for the progress identification of dangerous battles, and will be scheduled separately after the user provides screenshots (see [Proposal Section 14](proposals/resin-plan.md#14-分步交付与验收)); "N added in this cycle" and other calibers can be found in [Target Escrow Proposal](proposals/managed-hosting.md) | 11.1 Realized and pending acceptance (2026-10-26); 11.2 Realized and pending acceptance (2026-10-29); 11.3 Not started | 01 |
| 12 Expand automatic identification coverage | boxes, items, holy relics, reliable collection events, each ability is accepted separately | Not started | 01, 03, 06, 07 |
| 13 Complete replacement and closure | Capability comparison, import differences, user confirms the list and switches to the old menu | Not started | All |
| 14.1 Account Basics | New rules for the account directory (non-duplicate names, required UID for new accounts, `server_time_zone`) and current account settings of the instance; determine the running account, UID comparison and prompts at the start of the run, and write the running record `account_id`, `account_source`, `uid_check`; account page home page (list, details, new addition, name change, login information, test switching, read UID from the current game) and title bar account logo | Completed (2026-11-01, pending acceptance) | 11 |
| 14.2 Account Progress | The completion record and number of leader prizes have been moved to `accounts/<账户 ID>/`, read and write according to the running account, change the name according to the overall design 5.7, change the time zone to the server of the running account; the interface CD mark is according to the overall design 5.6 and select the account. After completion `state.json` no longer includes progress and is the prerequisite for 14.4 | Completed (2026-11-01, pending acceptance) | 03, 11 |
| 14.3 Koga House access account directory | Koga House's UID list is changed to read the account directory, see overall design 4.9 | Completed (2026-11-01, pending acceptance) | 11 |
| 14.4 Instance running status split | The running status is changed to `instances/<目录名>/state.json` (format version 7), the sub-instance becomes the coordinator, and local submissions are accepted | Completed (2026-11-01, pending acceptance) | 13 |
| 14.5 One-step delivery | `pulonia.run.*` replaces `pulonia.node.*`; "Run on" is changed to multiple selections; the execution record page displays the running of all instances | Completed (2026-11-01, pending acceptance) | 13 |
| 14.6 Account occupation and pre-switching check | `run.lock`, `online.lock`, and account duplication prompt before submission; 14.4, 14.5 must be present after opening parallelism | Completed (2026-11-01, pending acceptance); Unit testing to be completed | 11, 13 |
| 14.7 Execution instances of triggers | Multi-select execution instances of timed triggers. The `PuloniaTaskTriggerHost` of each instance checks the timing responsible for this instance. The cursor exists in `state.json` of this instance; the planned hotkey is only registered and executed in the main instance, and the `instances` of the hotkey trigger must be empty | Completed (2026-11-01, to be accepted); Unit testing to be completed | 02, 13 |

Step 14 is split according to [实例、账户与路线 CD 统筹设计第 13 节](../instance-account-model.md#13-实施顺序). For scenarios, see Section 10 of this article. For implementation key points and remaining issues, see [第 15 节](../instance-account-model.md#15-实施记录) of this article. 14.1-14.3 only involves the main instance and can be accepted separately first; 14.4-14.7 accepts sub-instances and parallelism together. Step 14 has been completed on 2026-11-01. In the 2026-10-24 transformation summary below, the practices of "all execution instances share a serial queue", only the main instance writes `state.json`, and the ledger is stored by scope, have been replaced by each instance's own coordination, instance running status is stored by instance, and completion records are stored by account. Old data will not be migrated, see [统筹设计第 11 节](../instance-account-model.md#11-迁移).

The conclusions of steps 4 and 5 are based on the user's original words on 2026-10-04, "Partial acceptance of steps 4 and 5 has been passed, please continue to implement step 6"; in the old records, 4.1-4.4 and step 5 were marked as "passed" respectively. The two places are inconsistent. This table records according to the original words. Steps 3, 6, and 7 are implemented continuously according to the explicit authorization of the user, and do not mean that the previous step has been fully accepted.

Deliveries that are not numbered steps and are completed at the explicit request of the user:

| Delivery | Status |
| --- | --- |
| Map tracking file-level collection CD (2026-10-10) | Implemented, pending user actual acceptance |
| Route execution result object `PathingResult` (2026-10-12) | Development check completed, pending user acceptance |
| Logo and disk path remediation (2026-10-24), see [Logo and disk path](identifiers-and-paths.md) | Implemented, pending user acceptance |
| Convergence transformation after architecture review (2026-10-24), see below | Development inspection completed, interface and real operation effects await user acceptance |
| Delete independent task weekly schedule `weekday_overrides` (2026-10-26), see [Model and Configuration](model.md#合并语义) | Development check completed, pending user acceptance; old fields will not be deleted according to rule 5 |
| Identification, visibility and simplification of route CD (2026-10-28), 5 steps at once, one-stop list implemented unchanged, see [Proposal Section 9](proposals/cooldown-visibility.md#9-实施记录) | Development check completed (compilation, 390 Pulonia tests, XAML smoke), pending user acceptance |

## 2026-10-24 Renovation Summary

Implemented based on `Docs/tmp/pulonia-architecture-review.md` and the user’s decisions on D1 (choose B: only distribution without parallelization), R1 (delete the general quota framework), D4 (one-stop setting takes effect immediately), etc. Each status quo has been written into the corresponding baseline document, and only the key points are listed here. D1's choice B has been overturned by [Overall Design](../instance-account-model.md), and has been changed to each instance's own coordination and parallelism between instances, which has been implemented in step 14.

**Execution and status** ([Execution](execution.md), [Storage](results-and-storage.md))

- All execution instances share a serial queue and a unique `active_run`, which is only distributed across instances; the state.json format version is changed to 4. Old version files will not be upgraded and need to be deleted and rebuilt. `pulonia.node.report` Delete, the sub-instance report will not be retried after completion, `CancelledByTarget` Stop the entire operation. (Replaced by steps 14.4, 14.5: Each instance has its own queue and `instances/<目录名>/state.json`, format version 7; `pulonia.run.*` One-step delivery replaces `pulonia.node.*`.)
- `PuloniaTaskRunStateStore` becomes the only write entry to state.json (each instance only writes the running status of this instance from step 14.4); the final status is concentrated in `ResolveFinalStatus`; the running lock is merged into `_runsGate`, `QueueReady` is deleted, and the queue wake-up is changed to a semaphore; the current node address is no longer placed on the disk.
- Bad history files and planned files are skipped and prompted, and the files are not deleted; the resident history only retains summaries, and snapshots are read on demand.
- Verify the UID (`PuloniaLocalNodeRunner`) after each node attempts to re-acquire the game lease; `AcquireAsync` detects nested acquisition, and waits for the subscription script to automatically update after acquisition (up to 10 minutes).
- When `CheckTriggersAsync`, `FireHotkeyAsync`, `GetTriggerStatuses` enter `IPuloniaTaskService`, DI only registers one copy of the interface.

**CD and time** ([Storage](results-and-storage.md), [Multiple Accounts](accounts.md))

- Removed common credit framework (Availability Rules, Action Intents, Completion Event Reports, Pending Actions) and the file-level capture CD is the only CD. Only the latest entry for each ledger (scope, file) is retained.
- Scope key `cn/world/{身份}`: The unswitched account is `default`, and switching to the specified account is the verification UID; as a result, some old ledger keys become invalid, and related files may be run one more time.
- The server time zone is uniformly filled in with `PuloniaServerTime` when joining the team (it is UTC+8 when not initialized), and the collection CD day/week boundary shares `GetGameDate` with the independent task weekly schedule. Request fields `Server`, `WorldOwnerAccountId` to be deleted.
- The above three items have been replaced by step 14.2: the ledger is changed to the completion record stored by the account, and there is no scope key; the daily time zone of the route CD is changed to be filled in according to the server of the running account when the run starts.

**Parameters and Model** ([Model and Configuration](model.md))

- `PuloniaParameterResolver` Becomes the only effective parameter parsing implementation, shared by Builder and interface preview; `PuloniaTaskPreparedTask` Saves a frozen copy, and the snapshot JSON shape remains unchanged.
- Schema subset added `minimum`; capability description legality changed to `ValidateDefinitions` and unit test guarantee, Builder no longer retests every time (previously AutoBoss's `minimum` caused all plan preparations to fail). The validator removes object ring detection and several duplicate null checks, retaining Windows reserved name checks.
- `IsExpanded` is removed from the plan, and the folded status is stored in `plan-view-state.json`.
- According to acceptance rule 5, all old format compatible codes written in this round have been deleted (state.json version 2 and 3 upgrade, deactivated field elimination, ledger compression, expanded state migration, old route result display); old state.json, history, plan and account files need to be deleted or manually corrected by the user.

**Scheduling** ([Triggers and Hotkeys](scheduling.md))

- Trigger cursors only persist four fields, and running feedback is maintained in memory; hotkey debounce is changed to memory monotonic timing; orphan cursors are eliminated in each round, and deactivated timed triggers retain cursors.
- Lateness determination when supplementary triggering is not enabled: 5-second tolerance in the first round, and arrivals during continuous polling (the interval between two rounds shall not exceed 30 seconds) are not missed. Time zone changed to three fixed offsets, daylight saving time rules, secondary busy review, "submitted" review and `TriggerBusyException` removed.
- Hotkey mapping rules moved to `PuloniaTaskHotkeyValidator`; reflection preflight for hotkey conflicts applied remains. The planned reload is changed to the next round of rereading after the process is saved, and the file modification mark is compared every 30 seconds.

**Warehouse and Resources** ([Script Warehouse and Task Resources](repository-resources.md))

- There is only one implementation of resource fingerprint `PuloniaTaskResourceFingerprint`, and the output is consistent with the old value byte by byte; the JS fingerprint range has not been expanded (D11 to be determined).
- The source lock is based on the directory, the registry lock is only used for writing, and the selection lock is deleted; the configuration write is changed to `File.Replace`; the JS working directory lock has a 10-second timeout. The generation of file-based sources is deleted and replaced with `repo_updated.json`. The writing time is included in the revision (`file-v3`).
- Resource checks are performed in batches by warehouse, and the declared version is checked in the cache first. Corrupted manifests or route JSONs no longer interrupt the entire round of checks; when the update fails to save, the draft and `LastSaveError` are retained, can be undone, and are no longer automatically rolled back.

**Account** ([Multiple Accounts](accounts.md))

- Credentials are managed by the storage layer: save the account directory first and then submit the credentials; the credential name is fixed according to the account; old credentials are deleted when the account is removed or the passwordless method is used; current credentials are used for continued runs. Every time the account picture is created, delete the picture version freeze and SHA review; delete the B server `config.ini` detection.

**Interface** ([Interface](user-interface.md))

- `PuloniaPlanEditingSession` The single editing session is responsible for the document sharing, loading, automatic saving, addition and deletion import, resource checking and run submission of the two pages; the page VM only retains selection, menu and pop-up window input.
- The settings on the right side of the one-stop process take effect immediately, removing "Application Settings" and "Reset Draft"; the two pages share `PuloniaTaskTriggerView` and `PuloniaPlanTriggersViewModel`; "Run Account" is permanently displayed (step 14 has been changed to "Run Account", which is not displayed when there is only one account and is following the current account, see Overall Design 9.4).
- Advanced settings are calculated on demand by `PuloniaTaskNodeAdvancedSettingsViewModel`, and windows such as public settings are created by the view layer `PuloniaTaskSettingsDialogs`; the one-stop execution record window uses an independent historical VM instance. There is only one copy of the parameter Chinese name, result explanation, and status classification (`PuloniaTaskFieldNames`, `PuloniaTaskResultInterpreter`, `PuloniaTaskRunClassifier`); new tasks are constructed by `PuloniaTaskCreationService`; only "Warehouse Management" is used to add and remove warehouses.

Development self-examination: After all changes were merged, the debug compilation of the entire solution passed (the running program locks the default output directory and uses an independent output directory for compilation); all 382 Pulonia unit tests passed, and the results were consistent after running twice. 12 previous existing failures related to warehouse resources have been identified and fixed in this round (4 out of date tests, 4 defects that corrupted manifest/route JSON interrupting the entire round of resource checking, 3 assertions were reversed, and 1 was deleted and rewritten with the file source generation). There were another 74 failures in the full test, which were concentrated in recognition tests that relied on test image resources and had nothing to do with Pulonia. The program or game has not been started, and the interface and actual operation effects are subject to user acceptance.

## To be decided by the user

| ID | Question |
| --- | --- |
| D6 | Delete `LoginMode` and try instead according to the configured data |
| D7 | Is the UID verified on every node, or only after account preparation and recovery? Only applicable to the specified account; following the current account, the UID will only be compared once at the beginning of the run, and will not be read during node execution (Overall Design 4.4) |
| D8 | Reserve `StopCurrent` busy policy, or limit the stop range and provide "blocked" feedback |
| D9 | The trigger interface is mainly based on time forms, and Cron is included in advanced; `catch_up` and `window_minutes` are merged |
| D10 | Original JSON (parameters, strategies, sources) is only displayed in developer mode |
| D11 | JS resource fingerprint changes to use project subtree identity; long-term removal of `resource_version`, only retains `approved_revision` |
| D12 | Remove the "flat expansion" method when adding directories |
| D13 | Three top buttons for resource versions merged into one |
| D14 | Shell and in-process C# only appear in the Add menu in development mode |
| R2 | `csharp` types and `sample.sum` samples |
| — | Merge `PuloniaTaskNodeStatus` with `PuloniaTaskOutcomeKind` |
| — | Nested JSON strings in snapshots are migrated to embedded objects |
| — | `PuloniaGameTaskCoordinator` and `TaskRunner` are merged into `GameTaskLease` ([task-contract.md](../task-contract.md) Step D) |
| — | Retention quantity policy for running history |

D16-D18 has been decided on 2026-10-28: The interface will be renamed "Route CD"; `敌人与魔物` and `锄地专区` will record CD at 04:00 every day; only clearing records will be provided, and "mark as collected" will not be provided. See [Route CD proposal](proposals/cooldown-visibility.md#8-待决定).

D5, D15, and D19 were decided with [Instance, Account and Route CD Overall Design](../instance-account-model.md#14-已决定) on 2026-10-31 and implemented by step 14 on 2026-11-01:

- **D5**: `Plan.Accounts` is changed to a single value `account_id`, empty means following the current account (default, no switching), `acc_…` is a designated account; both normal plans and one-stop plans are supported. The account parameter data (`account_id`) of the ordinary plan trigger is deleted, and the trigger cannot override the plan settings.
- **D15**: The sub-instance will write `User/Pulonia`, such as account progress, running status and history of this instance. Store cross-process write lock `.writer.lock` and account directory `revision` are reserved.
- **D19**: The transformation is completed with the completion record. Complete the record to remove `window_key`, `units`, and also remove `scope_key`, `effect_key`, `event_key`, and `next_eligible_at`.

A1-A10 of the overall design have all been decided on 2026-10-31 (A1, A2, A6-A9 are implemented as recommended, A3 is no longer needed), and the conclusion is only maintained at [Overall Design Section 14](../instance-account-model.md#14-已决定).

## Acceptance scenario index

The following are scenarios that users can refer to when selecting real data for acceptance according to the current steps. It is not required to repeat all verifications every time; some scenarios rely on capabilities that have not yet been implemented (steps 8 and 12) and will be accepted again at that time.

1. **V01** The same route appears in two plans. After the first one is successful, the second one shows the remaining CD; after changing the account, the records will not be linked. The "Route CD" tab of the task tree mark, run preview, and execution record (moved to the account page starting from step 14) is consistent with the actual skip; the monster route in the official warehouse is skipped when running for the second time that day; it is executed as usual after clearing the record.
2. **V02** Submit at 20:00; if queued to 20:10 according to the policy, review the deadline before starting, and it will expire if it times out.
3. **V03** Manually cancel when running, wait for the executor to exit and release the input and then complete the stop; prepare the environment again before continuing.
4. **V04** crashes when the reward has been claimed and the record has not been submitted. After restarting, it will enter verification instead of directly re-claiming (relying on the evidence of award receipt in step 12).
5. **V05** It started before the daily cut, completed after the daily cut, and some materials were collected before the failure, and the ledger ownership is correct.
6. **V06** Modifying the plan or setting scheme will not change the snapshot being executed; resource version changes will not silently affect the continuation.
7. **V07** Any entry that calls the same action will display the same valid parameters and sources.
8. **V08** Large resource directories are loaded and saved in batches on demand, and the actual directory is used to record the time taken for opening, searching and adding the entire directory for the first time.
9. **V09** When the old task does not respond to cancellation, the next account or node contention input must not be started.
10. **V10** Unknown interfaces, blocked accounts, verification codes, and UID errors can all be terminated in a limited manner and leave clear reasons for processing.
11. **V11** When crashing before and after state replacement, crashing before and after archiving, disk writing failure, and backup rollback, the progress and CD will not have conflicting records.
12. **V12** Directory reference updates only affect new snapshots; closing and opening groups does not lose sub-items; dragging and renaming does not destroy historical correspondence.
13. **V13** Sleep recovery, clock rollback, and repeated hotkeys will not fill in unbounded tasks or occupy input repeatedly.
14. **V14** JS configurations with arrays and Boolean values ​​can be edited and executed without restarting after being copied across plans; accidental deletions and accidental drags can be undone, and there are prompts for pasting inheritance differences.
15. **V15** The same route is started by task tree and JS sub-call, and the result and cause are the same; the CD will not be updated if it is not fully executed.
16. **V16** "Inventory replenished to N", "N added today" and "Character training to target" are calculated separately (step 11).
17. **V17** There are clear final states when the backpack is full, the total planned time limit is reached, the public monthly card is interrupted, and the number switching fails; when the old task is not stopped, the request for the next day cannot preempt the input.
18. **V18** For the instance and account scenarios of step 14 (a single account uses three instances in turn, multiple instances in parallel, account occupation conflicts, triggers to multiple-select execution instances, sub-instances to run directly, etc.) see [Overall Design Section 10](../instance-account-model.md#10-场景) Case 1-13.
