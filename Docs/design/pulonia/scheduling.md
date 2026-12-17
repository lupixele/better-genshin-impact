# Pulonia: Triggers and Hotkeys

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

Scheduling determines when to initiate a request, corresponding to US-02 (in-program timing) and US-08 (quick trigger). 2026-10-24 Removed from the original `scheduling-and-managed.md` and rewritten according to the current code. See [ARCHIVE](archive/scheduling-and-managed.md) for the original text. See [Multiple Accounts](accounts.md) for accounts and [Proposal](proposals/managed-hosting.md) for target hosting. Implementation status: Rewritten according to [Instance, Account and Route CD Overall Design](../instance-account-model.md), the code has been implemented on 2026-11-01 and is pending user acceptance, see [Overall Design Section 15](../instance-account-model.md#15-实施记录).

## Running boundaries

- Each instance (main instance, desktop clone, Yuanshen instance) runs `PuloniaTaskTriggerHost`, and only checks the scheduled triggers responsible for this instance: the execution instance contains the triggers of this instance; `instances` is empty and is only processed by the main instance. Timing only takes effect while the execution instance is running. The program is not executed when it is closed, nor is it started by the operating system; after the instance is restarted, the omissions are handled according to its own cursor and compensation triggering rules.
- The scheduled hotkey is only registered in the main instance, and will only be executed in the main instance when pressed. Sub-instances do not register scheduled hotkeys and do not support hotkey triggering, see [hotkey](#热键) and [next section](#多个实例同时存在时不会重复触发).
- Both timing and hotkeys only generate requests. In this instance, they are submitted via `IPuloniaTaskService` and enter the queue of this instance. They do not go through IPC, nor directly call the screenshot maker or page command. One-step delivery (`pulonia.run.submit`) is only used for manual "Run on" on the main instance interface, see [execution·cross-instance execution](execution.md#跨实例执行一步下发).
- Does not detect user activity and does not distinguish between user input and simulated input.
- Manual command line `--pulonia-run <planId>` is an explicit submission by the user. It is submitted locally to the instance where the startup parameters are located, enters the queue of the instance, and does not go to other instances for execution. When the master instance is started, parameters are passed to the running master instance via single-instance IPC. Do not go through the old task page and do not start the screenshot maker in advance. It is not an automatic schedule activation mechanism.

## Will not be triggered repeatedly when multiple instances exist at the same time

Triggers are embedded in a shared plan file that can be read by all instances, but each timed trigger is only checked by its execution instance ([Design 6.4.1](../instance-account-model.md#641-多个实例同时存在时会不会重复触发)):

- Each instance's `PuloniaTaskTriggerHost` checks the timing once every second, and only processes the triggers whose execution instance contains this instance; `instances` empty triggers are only processed by the main instance.
- A (trigger, execution instance) combination has only one checker, which is the execution instance itself. Under the same Windows user, an instance key will not have two processes at the same time: there is only one main instance and only one desktop clone at the same time. The Yuanshen instance with the same name is guaranteed to run only one by the instance name mutex.
- The triggered cursor is stored in the execution instance's own state.json, and enqueuing and cursor advancement are submitted in the same replacement. After the instance is restarted, pressing the cursor to continue will not replay the processed moment.
- The plan hotkey is only registered and executed on the main instance ([Overall Design 6.4.3](../instance-account-model.md#643-计划热键)), and will not respond on multiple instances.

When multiple timed triggers expire at the same time:

| Situation | Result |
| --- | --- |
| Different execution instances | Each instance is submitted separately and runs in parallel |
| The execution instance is the same | Enter the queue of the instance in turn and run serially. When busy, it will be processed according to the busy policy of each trigger |
| A trigger selects multiple execution instances | Each execution instance is checked and submitted once, and runs in parallel |

When an execution instance is not running, no process checks its timing. The master instance does not check for it, nor does it start offline instances (overarching design A10; original TBD A3 is no longer needed). After the instance is started, omissions are handled according to its own cursor and compensation triggering rules, see [timing check](#定时检查).

## Trigger model

Trigger `PuloniaTaskTrigger` embedded in schedule `triggers`:

| Field | Description | Default Value |
| --- | --- | --- |
| `id` | `trg_` plus 16 bits | New generation |
| `kind` | `Schedule` (timed) or `Hotkey` (hotkey) | `Schedule` |
| `enabled` | Whether to enable; the newly created trigger will be saved in disabled state first | `false` |
| `activated_at_utc` | Configuration effective time, refreshed when enabled or modified; it is both the configuration version and the lower limit of compensation triggering | Saving time |
| `cron` | Five-segment number Cron | `0 4 * * *` |
| `server_time_zone` | Explanation of Cron’s fixed offset: `UtcPlus8` (+8), `Europe` (+1), `America` (-5); only used to explain Cron | When new, the plan specifies the account to take the server time zone of the account, otherwise `UtcPlus8` |
| `window_minutes` | The number of minutes allowed to delay startup, 1-10080; also used as the request deadline | 360 |
| `catch_up` | Whether to update the latest one when offline or sleeping | `true` |
| `busy_policy` | `Skip`、`QueueOnce`、`StopCurrent` | `Skip` |
| `hotkey`, `hotkey_type` | Hot key position and mode (`GlobalRegister` or `KeyboardMonitor`) | Model default `Ctrl + Alt + F8` Global registration; interface "New shortcut key trigger" default keyboard and mouse monitoring `F8` |
| `target_task_id` | Only run a certain subtree in the plan; the default is to run the entire plan | Empty |
| `instances` | List of execution instance keys: `primary`, `child_session`, `webview:<小写实例名>`; empty means execution only on the main instance. Only valid for timed triggers, hotkey triggers must be empty | empty |

Delete the original `account_id` (account parameter information of the normal plan). Triggers cannot override the plan's running account settings, which are determined by the plan settings and the current account of the executing instance when the run starts, see [Execution · Queue and Execution Order](execution.md#队列与执行顺序).

Execute the rule for instance `instances` ([Overall Design 6.4.2](../instance-account-model.md#642-定时触发)):

- Only valid for timed triggers. The hotkey trigger has no execution instance option and requires `instances` to be empty ([Design 6.4.3](../instance-account-model.md#643-计划热键)) when saving.
- Optional master instance, desktop clone, and existing Yunshindmi instances. The interface lists all instances and is not required to be online.
- Only one execution instance can be selected when the plan specifies an account, because the same account cannot run at the same time.
- When multiple execution instances are selected, press [Account Occupancy](../instance-account-model.md#45-账户占用) before saving to check whether the current accounts of these instances are duplicated.
- When the plan specifies an account, the execution instance is Yuanyuanshen, and the current account of the instance is not this account, it will prompt before saving: "The Yuanyuanshen instance cannot switch accounts, and the instance needs to be logged in to B at the end."
- Old format triggers with `account_id` are not converted: reading is refused when the plan format version is not 4. The old plan needs to be deleted and rebuilt, see [Overall Design Section 11](../instance-account-model.md#11-迁移).

Time zones only have the three fixed offsets mentioned above, do not use `TimeZoneInfo`, and have no daylight saving time rules. The trigger's `server_time_zone` is only used to explain Cron and is independent of the account's server time zone; the route CD's day cut is calculated based on the running account's `server_time_zone`, see [RESULTS, CD AND STORAGE](results-and-storage.md). `catch_up` and `window_minutes` are merged, the interface is mainly based on time forms and Cron is included in advanced, to be determined D9.

## Cron

- Five segments: minute, hour, day, month, week; supports numbers, `*`, list `,`, range `-` and step size `/`; day of the week 0 and 7 are both Sundays.
- When the day and week are restricted at the same time, the intersection is obtained. `? L W #` for Seconds, Name, and Quartz are not supported; months without the date are skipped.
- When saving, it must be valid for at least one time within 8 years from the effective date.
- The editor provides "quick settings": presets (every 5 minutes, every 15 minutes, every hour, every day at 04:00, weekdays at 09:00, every Monday at 04:00, every month at 04:00 on the 1st) can be written with a click; combine "Periodic Execution" and "Fixed Time Execution" and click "Apply to Expression".
- When d-v3's Quartz expressions are imported, those that can be expressed equivalently are converted into five-segment Cron. Those that cannot be expressed are retained in the original text and marked for adjustment, and the time semantics are not changed silently.

## Regular check

Each instance's `PuloniaTaskTriggerHost` calls this instance's `IPuloniaTaskService.CheckTriggersAsync` once per second. There is only one check or hotkey being processed at the same time in the same instance (trigger gate), which is also the only write path for this instance to trigger the cursor.

This instance only processes the execution instance including the enabled timing trigger of this instance; if `instances` is empty, it will only be processed by the main instance. Each such trigger:

1. Get `last_occurrence_utc` of the trigger cursor in this instance; if the cursor does not exist or `trigger_activated_at_utc` is different from the current configuration, restart from the effective time.
2. Find the latest arrival time after the later of the "last processing time" and "now minus the allowed delay time".
3. There is no startable moment but it has been missed: the cursor is advanced to the present and is recorded as "missed" (exceeding the allowable delayed start time).
4. When `catch_up = false` and the current arrival point is counted as missing: when the cursor advances to this moment, it will be recorded as "missing". Judgment rules:
   - If the inspection time is no more than 5 seconds later than the arrival time, it will be treated as on time (only this tolerance is used for the first round of inspection);
   - The interval between two rounds of checking does not exceed 30 seconds and is regarded as continuous polling. The time of arrival after the previous round will be treated as online arrival, even if the current round is late due to busyness;
   - When the interval exceeds 30 seconds (system sleep or scheduling pause), the time at the end of the period will be treated as offline omission.
5. In other cases, the request is submitted locally to this instance according to the busy policy and enters the queue of this instance without going through IPC.

A restore only merges the latest one that can still be started with delay, and does not make up for the entire offline history. The deadline for the request is the arrival time plus `window_minutes`.

When an execution instance is not running, no process checks its timing. After the instance is started, omissions are handled according to its own cursor and compensation triggering rules (`catch_up`, `window_minutes`): the latest compensation run within the allowed delay time is still within the allowed delay time, and the excess is recorded as an omission. It does not change to other instances for execution, and the main instance does not start instances for it. When the execution instance has been deleted (for example, the Yuanshen instance is deleted), there is no instance to check this combination, and the settings page is triggered to prompt "The execution instance does not exist."

### Cursor

The cursor is stored in the execution instance's own state.json (`User/Pulonia/instances/<目录名>/state.json`) and is recorded by (plan, trigger). `trigger_states` Only the fields required to prevent duplication are saved: `plan_id`, `trigger_id`, `trigger_activated_at_utc`, `last_occurrence_utc`. When a trigger selects A, B, and C, each of the three instances has a cursor and moves forward independently without affecting each other.

The enqueue request and the cursor advance are submitted in the same state.json replacement for this instance. `Latest` Only returns times that are strictly later than the cursor, so restarts and clock rollbacks will not replay the same time.

- Eliminate orphan cursors in each round and only write to the disk when there are indeed orphans. Orphans include: the plan or trigger has been deleted (including the hotkey cursor written in the old version), and the execution instance of the trigger no longer contains this instance. When the execution instance is changed back to include this instance, the cursor restarts from the effective time.
- Deactivated timed triggers retain cursors, preventing replay when undoing edits and restoring old configuration versions.
- A plan that failed to read has its cursor and run feedback left intact, and the processed moment will not be replayed after the fix.
- The cursor in the old root directory `User/Pulonia/state.json` will not be converted, and the old files need to be deleted, see [Overall Design Section 11](../instance-account-model.md#11-迁移). For triggers without cursors after deletion, follow Step 1 of [Timing Check](#定时检查) to restart from the effective time.

最近一次处理结果 `PuloniaTaskTriggerStatus`（`Outcome` 为 Waiting、Submitted、Missed、Merged、PrepareFailed，以及消息、关联运行和下次时间）只在执行实例的内存中维护，由本实例的 `GetTriggerStatuses` 提供给界面，不写入 state.json。触发设置页实时显示本实例负责的部分；其他实例负责的部分，每 10 秒读取一次它们 state.json 中的游标和 `online.lock`，只显示游标记录的上次处理时刻和是否在线，例如“云原神 · 小号A：在线，已处理到 04:30；云原神 · 小号B：未运行”。游标在提交、合并和遗漏时都会前移，所以从其他实例看不出那一次是否真的提交了运行，要看执行记录。

### Schedule reload

- After this process saves or deletes the plan, the next round of checking (about 1 second later) will re-read all plans.
- In addition, the plan file modification mark (`PuloniaTaskStore.GetPlanFilesStamp`) is compared every 30 seconds, and the changes are re-read; the last time the planned read failed, the system will also retry according to this cycle. Modifying the trigger in another instance takes up to 30 seconds to take effect.
- Read usage `ListPlansWithFailuresAsync`: A bad plan only skips itself, other plans are scheduled as usual, and the status bar prompts the skipped files.

## Busy Policy and Access

"Busy" means that in this example there are unfinished requests for the same plan. The busy policy is judged on the queue of this instance: the timing is judged on the execution instance, and the hot key is judged on the main instance.

| Strategy | On the Busy |
| --- | --- |
| `Skip` | Not submitted, the cursor moves forward, recorded as "merged" |
| `QueueOnce` | If there is already a queued request, the same as `Skip`; if there is only a running request, queue another one |
| `StopCurrent` | Same as `Skip` when there is already a queued request; otherwise, join the queue, and call `TaskStopService.StopAll` of this instance after the disk writing is successful, and let the request take priority in the queue of this instance |

When different plans on the same execution instance expire at the same time, they are queued in sequence; different execution instances submit their plans at the same time and run in parallel. There is no secondary busy review when submitting. There is a narrow race condition between manual or continued requests and triggered submissions. At worst, one more request will be queued. `StopCurrent` will stop executing all registered runs in the instance, not just the same plan, and other instances will not be affected; this is not completely consistent with the interface copy "When the same plan/account is busy", limiting the scope or deleting this policy is pending D8. Enabling triggers for `StopCurrent` requires a second confirmation.

The trigger request is reviewed when the execution instance is dequeued: the trigger still exists, is enabled, the configuration version has not changed, and the planned running account settings have not changed, otherwise it will be recorded as "cancelled"; if the deadline is exceeded, it will be recorded as "expired"; no task will be executed.

## Hotkey

Hotkey reuse `HotKeySettingModel`, two modes:

- **Global Registration** (`GlobalRegister`): key combination or function key; mouse keys and F12 are not accepted, and only F1-F24 are allowed without modifier keys.
- **Keyboard and mouse monitoring** (`KeyboardMonitor`): Unmodified single button or mouse side button (XButton1/XButton2), which takes effect with the existing start and stop of keyboard and mouse monitoring, game front desk and chat blocking rules, without installing additional hooks.

The key position rules in `PuloniaTaskHotkeyValidator` are only checked before saving the trigger and before registering the hotkey; the key position is not checked when loading the plan. The saved illegal key position will only cause an error when registering and does not affect the plan reading.

- **Conflict**: The software already has shortcut keys that take priority. Use reflection to read `HotKeyConfig` before registration. Preflight conflict (when starting from command line `--pulonia-run`, scheduled hotkeys may be registered before application hotkeys. Pressing first come, first served will cause application hotkeys to fail, so preflight is retained). Keyboard and mouse monitoring does not distinguish between modifier keys. Monitoring `F8` and global `Ctrl+F8` are considered to conflict. If the registration fails, the reason will be displayed, and the plan will be checked and retried every 30 seconds without logging out of the original function.
- **Debounce**: Repeated pressing of the same hotkey within 1 second only counts once, and is judged by monotonic timing (`Environment.TickCount64`) in the memory. If state.json is not written, the clock callback will not swallow the hotkey.
- **Submit**: The plan hotkey is only registered in the main instance. After pressing, it is submitted locally on the main instance and enters the queue of the main instance. The hotkey trigger has no execution instance option and requires `instances` to be empty when saving. Use the same busy policy and access as scheduled, and do not write cursors.
- **Sub-instance**: Does not register scheduled hotkeys and does not support hotkey triggering. The Yuanyuanshen instance and the main instance are in the same Windows session. The same key combination can only be registered globally by one process, and the keyboard and mouse monitoring will respond repeatedly in each process; the desktop clone only receives keyboard input when the focus is on the clone window of the main instance. When you need to run the plan on the sub-instance, you need to use the sub-instance's own interface, scheduled trigger, or the "Run on" of the main instance.
- **Release**: When the main instance is closed, the registrations of the two modes are released uniformly in `ShutdownStarted` of the UI thread to which it belongs.

## Run batches continuously (step 10.2, scope confirmed, not implemented)

"More → Continuous Run" checks the existing one-stop plan and sorts it, supporting multiple configurations for the same account and separate configurations for multiple accounts; it can be run immediately, or named batches can be saved and configured with timing or hot keys. Members retain independent snapshots, running accounts and histories, associated with the same `BatchId`, and run continuously in series; members who fail to switch accounts enter pending processing, and continue to the next item after releasing the input. When the entire batch is stopped, unstarted members are cancelled. When submitting, all member snapshots are uniformly verified and no part is added to the queue; interrupted batches are not automatically continued.

When any saved batch has a timing trigger enabled, all independent timings of its members will not be submitted for running: the original switches and schedules will be retained, and the interface will display "Taken over by the batch timing". Multiple batches are merged and taken over as a set; all batch timings are disabled or deleted, batches are deleted, or members are removed, and no other takeovers will be restored until there are no other takeovers, and the time during the takeover period will not be replenished. Only hotkeys or disabled timings are not taken over; manual, hotkey and resume runs are not affected. Each round of scheduling first uses consistent configuration to calculate the takeover relationship, and then calculates the expiration; queued independent timings are reviewed during admission, and running requests are not forcibly stopped.
