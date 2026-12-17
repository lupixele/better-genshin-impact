#Pulonia: results, route CD & storage

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

Know when you are done, when you can redo it, and how to use JSON files to save consistent running status and account progress. Incorporated into the original `collection-cooldown.md` on 2026-10-24 (see [ARCHIVE](archive/collection-cooldown.md) for the original text and the impact assessment of the route return value transformation), and checked according to the current code; the file-level route CD section was rewritten according to the modified code on 2026-10-28. No Quartz, SQLite or ORM introduced.

Implementation status: Rewritten according to [Instance, Account and Route CD Overall Design](../instance-account-model.md), the code has been implemented on 2026-11-01, pending user acceptance, see [Overall Design Section 15](../instance-account-model.md#15-实施记录). The types and fields in the code have been changed to new names. For a comparison of the old and new names, see [Overall Design 5.7](../instance-account-model.md#57-命名与代码对照).

## Answer three questions separately

| Question | Who handles it | Example |
| --- | --- | --- |
| When will it be launched? | Trigger `PuloniaTaskTrigger` | Every day 04:00 |
| Can we start now? | Requesting admission and node switching | Trigger still enabled, deadline not exceeded, node enabled |
| Can this resource be used again now? | Route CD and completion record | This route file has not yet been refreshed since the last completion of the running account |

"Run once a week" is an execution preference, and "a certain reward can only be received once a week" is a game fact, and the two are handled separately.

## Complete the contract

The executor returns `PuloniaTaskOutcome` with a completion level `Kind` of Succeeded, ExecutedUnverified, PartiallySucceeded, Failed, Cancelled, Skipped, NeedsAttention, with a message, structured data, evidence, and a machine-readable reason code `ReasonCode` (e.g., "Insufficient resin, challenge not executed"). Both Succeeded and ExecutedUnverified allow nodes to be recorded as successful, but only Succeeded can write completion records and generate route CDs, and only Succeeded nodes are considered completed when running continues.

| Scenario | What can be confirmed | Processing |
| --- | --- | --- |
| Shell exit code is 0 | The process is successful as agreed | The node is successful and is completed without launching any game resources |
| The map traces the entire file and is executed successfully | The route is executed | The estimated collection according to the file is completed and written to the completion record of the running account |
| Map tracking is abandoned midway, retries are exhausted, canceled, and timed out | The file is not fully executed | No completion record is written, and the entire copy can be rerun next time |
| Old JS, keyboard and mouse recording returns normally | Script execution ends | Default is "executed, not verified", no completion record is written |
| Independent tasks return structured results | Result contracts based on tasks | The cumulative number of rewards received from the leader crusade is recorded separately by the orchestration layer by running account, see [Configuration Class Data](#配置类数据) |

Generic completion event reporting, credit rules, pre-execution action intent, and pending actions were removed on 2026-10-24: the only declaring party was the example task, and the production capacity was never used. When other abilities require frequency or period restrictions, they will be implemented individually based on their respective completion evidence, and no unified framework will be preset. When designing such rules, it is still necessary to distinguish between rolling CD, period quota and open days according to the server calendar; the time is stored in UTC, and the period boundary is calculated according to the server time zone.

### Prevent repeated execution and misjudgment after crash

1. The route CD is determined before execution and is not pre-written and occupied. After the entire file is successfully written in a fixed order, continue after both steps are completed:
   1. Write the completion record first: read and rewrite the running account’s `route-completions.json` within `.writer.lock`, and replace it permanently.
   2. Write the node results and the route completed this time: write `state.json` in this instance.
2. When the same run, the same node, and the same attempt are repeated to write the completion record, it is idempotent and judged according to `run_id`, `task_address`, and `attempt`.
3. The crash occurs before the completion of record writing. If it is not processed successfully, the entire file can be rerun. When a crash occurs after the completion record is written but before the node results are written, the completion record already exists, and the run becomes "interrupted" after restarting; when continuing or running the next time, this route will be skipped according to CD and will not be executed repeatedly.
4. After the program crashes, the remaining activity runs will be changed to "interrupted" at startup and will not be regarded as never executed; when the critical status disk writing fails (including the failure to complete the record writing), the circuit breaker will stop the automatic running of this instance and let the operation enter pending processing. Successful collection will not be treated as an ordinary failure and automatically retried.

The completion record is in the account directory, and the node results are in the instance running state. The two cannot be submitted in one file replacement, so the order is fixed to complete the record first, then the node results. Game operations and local files cannot be submitted at the same time, so we do not promise to execute any task strictly once. We only reduce the repetition window through "immediately after success" and interrupt state. When CD is encountered, the current node will be skipped by default and continue with subsequent tasks without waiting in place.

## File level route CD

Currently the only pre-execution resource limit (US-03), the interface is called "route CD" (formerly "acquisition CD" on 2026-10-28), and the code is called route cooldown. The route CD is not stored separately and is calculated from two parts: the refresh rules belong to the plan settings and are fixed into the snapshot during runtime; the completion record belongs to the progress of the running account. Applicable to Pulonia map tracking nodes, including directory expansion, plan reference, scheduled, manual and continuation entries; old configuration groups and route calls within JS are not connected. 2026-10-28 Modified according to [Route CD proposal](proposals/cooldown-visibility.md), and the rule table, mode, status and reason code are checked according to the modified code.

### Definition of success

Taking a map tracking JSON as the minimum unit: only when all path segments are successfully executed can the "collection of this file has been completed" be estimated based on the file end time. Does not verify actual pickup, nor save partial success within the file.

`Pathing()` returns an immutable object `PathingResult` that is independent for each call:

| Field | Content |
| --- | --- |
| `IsSuccess` | True if the entire file is successfully executed; false if any path segment exits early or exhausts retries |
| `SuccessFightCount` | The number of confirmed successful battles in this execution, not the number of kills; re-counted each time |
| `ErrorMessage` | Known reasons such as empty route, preparation failure, early end, or exhausted retries; empty on success |
| `ReviveCount` | Reserved, currently null; 0 only if counted and without resurrection |
| `CollectedItems` | Reserved picking details, currently null; it is an empty set when statistics have been collected but no pickings have been made |

Uncounted fields are displayed as "Uncounted" and do not pretend to be 0. The result object is serialized into the run record along with the node results; the host only writes the completion record based on an explicit successful completion status. `success_end` and `fully_executed` in the old history are only kept for display and do not participate in the judgment.

### Identity and Rules

- **Route Identity**: Warehouse route is `repository:<仓库 ID>/<小写相对路径>`; local route is `local:<小写规范化绝对路径>`. Identities do not contain plans, nodes, versions, or content hashes.
- The same route of the same account shares the CD across plans and instances, and the CD is retained after the content is updated; moving, renaming or copying to a new location is considered a new route. Overlapping points on different routes will not be duplicated.
- **Material Rules**: From the directory where the file is located upwards, accurately match the latest material name, alias or category directory name, and stop when the latest level hit is hit. Rule table centered at `PuloniaRouteRefreshRuleCatalog` (source is [Collection Refresh Document](../../technical/genshin-collectable-respawn.md), Markdown is not parsed at runtime):

| Category | Rules |
| --- | --- |
| Specialty products (including stone amber, night stone, clear water jade) and specific plants, ingredients, and organisms | Rolling 12, 24 or 46 hours, divided by document |
| Fishing (including official warehouse directory `提瓦特钓鱼指南`) | Rolling 72 hours |
| Crystal core, crystal butterfly (refer to the rules); monsters, monsters, ordinary monsters, ordinary monsters, elite monsters, elite monsters, local legends, ground vein flowers, treasure stealing groups | Next server 04:00 |
| Category catalog `敌人与魔物`, `锄地专区` | Next server 04:00; above material catalog, material rules take precedence |
| Ore (including official warehouse directory `魔晶矿`) | The server date on the successful day plus 00:00 of 1, 2 or 3 days, showing "Midnight Conservative Estimate" |
| Treasure chest and rock seal investigation | One-time, no longer automatically executed after success |
| Mixed categories such as holy relics, wood (including `木材伐木点`), Mora boxes, etc. | Recognized as "mixed categories", CDs are not checked |
| No directory is matched | "Not recognized", the CD is not checked, and the interface prompts alone |

不确定的数据在规则说明中标为参考规则。不实现木材循环刷新，也不实现调查、击杀（每日 400 只）、领奖的全局额度。按官方脚本仓库提交 `d775a4b` 的 5315 个路线文件统计，自动识别覆盖 3875 个（73%）；未识别的 1440 个中 1386 个在 `食材与炼金`，需先补刷新数据。统计方法见[提案 1.1 节](proposals/cooldown-visibility.md#11-魔物路线几乎没有-cd)，单元测试用一组真实目录样本防止规则表回退。

### set up

The refresh rule is the shared setting of the plan: `pathing` Parameter `route_cd` is an object, and [valid parameter parsing rule](model.md#有效参数解析规则) participates in the overall coverage of each layer without deep merging. The default is `{ "mode": "auto" }`.

| `mode` | Field | Meaning |
| --- | --- | --- |
| `auto` | — | Matches table above by directory; ignores `reset_hour`, `reset_weekday`, daily boundary is `PuloniaServerTime.DayResetHour` (4 points) |
| `disabled` | — | Do not check CD |
| `rolling` | `hours` | Success time plus fixed number of hours |
| `daily` | `reset_hour` (0-23, default 4) | When the next server game day starts |
| `calendar_days` | `days` | Server time zone today’s date plus a number of days 00:00 |
| `weekly` | `reset_hour`, `reset_weekday` (1 is Monday, 7 is Sunday, default is Monday at 4 o'clock) | The next game day will be postponed to the specified week |
| `once` | — | No longer executed after successful record |

The mode in the code is enumeration `PuloniaRouteRefreshMode`, and the parameters and snapshots are still written as strings in the table above. The source of the rule object `PuloniaRouteRefreshRule` is the enumeration `PuloniaRouteRefreshRuleSource` (Directory, Mixed, Unmatched, Manual), and the snapshot field `refresh_rule` has a Chinese value ("Directory Automatic Recognition", "Mixed Category", "Unmatched Rule", "Manual Override"). Rule description text is only generated by `PuloniaRouteRefreshRule.Description`. There is only one copy of Schema `PuloniaRouteCooldown.CreateSchema`, which is referenced by both the executor and the settings directory.

The form only gives three options: automatic identification by material (recommended), no CD check, and custom cycle; after selecting custom, select "Every N hours", "Daily", "Weekly", "Date interval" and "Execute only once", and the storage format remains unchanged. The shared settings row shows a summary of the rules ("Automatically identify", "Daily at 04:00", "Don't check", etc.).

Use `PuloniaServerTime.GetGameDate` for day and week (take the date by the server boundaries minus the day-cut hour). The server offset takes `server_time_zone` (`UtcPlus8`, `Europe`, `America`) of the running account, and writes `ServerUtcOffsetMinutes` in the running record when the running account is determined at the beginning of the run. The offset of the original run is used for continued runs; it is no longer filled in according to the general configuration when joining the team. The judgment on the interface is based on the server time zone of the account selected in [Complete Record](#完成记录).

Prepare a snapshot to fix the refresh rules of this node. Modifying the settings during queuing will not affect this run. After modifying the rules or turning off restrictions, the next judgment will be recalculated from the original completion time according to the new rules, and the completion record will not be rewritten; when it is not checked or recognized, complete success will still be written into the completion record.

### Status and Judgment

The only decision function is `PuloniaRouteCooldown.GetStatus(rule, latestCompletion, now, serverOffset)`, which is called by run decisions, run previews, task tree markers, route CD overviews, and CD forms. At runtime, only the completion record of the running account is read; the map tracking node requires the game, so the operation of the map tracking node must have a running account.

| Status `PuloniaRouteCooldownState` | Conditions | This run |
| --- | --- | --- |
| Ready (executable) | No completion record, or the next execution time has arrived | Execute |
| CoolingDown (in CD) | There is a record, but the next execution time recalculated according to the current rules has not yet arrived | Skip, reason code `pathing.cooldown_active` |
| Completed | One-time rule and documented | Skip, reason code `pathing.cooldown_completed` |
| Unmatched (unrecognized) | Automatic recognition did not hit | Execute |
| NotChecked | User closed or mixed categories | Execute |

The result of the skipped node is Skipped, with the above reason code and `route_*` data, and the message is in the form of "Skipped: Still on CD, executable after 10-30 04:00 (Luoluoberry · 46 hours after success)"; at the same time, the current node running and the message are updated (only in memory). The run summary separates "Route CD Skip N" from other skips by reason code. The interface time is always displayed according to the local time; the time in the result data still contains UTC ISO string. The next executable time after success is only calculated once and the node result is written; the completion record is not saved and is recalculated according to the current rules when judging.

### Deposit by account

The completed record is stored directly in `accounts/<账户 ID>/route-completions.json` according to the account. There is no scope key, nor resource key, event key and cycle key.

- Both writing and running decisions use the running account: running following the current account is the current account of the instance, and running under the specified account is the account specified by the plan. The running account is determined at the beginning of the run. See [Multiple Accounts](accounts.md) for the rules.
- The completion record of the same account is shared by all plans and all instances: the same account is used to run on the main instance today and Yunyuanshen tomorrow, and the same record is used. The records of different accounts do not affect each other.
- Use [route identity](#身份与规则) to distinguish routes in the record, and the identity rules remain unchanged.

### Complete record

The completion record indicates the last time an account successfully executed a certain route. It exists in `User/Pulonia/accounts/<账户 ID>/route-completions.json`: The file contains `schema_version`(1) and `completions` lists. Each field is as follows.

| Field | Content |
| --- | --- |
| `route` | Route Identity |
| `completed_at` | Completion time, UTC |
| `run_id` | Run ID |
| `task_address` | Node address |
| `attempt` | Number of attempts |
| `instance` | Execution instance keys, such as `primary`, `webview:小号a` |
| `rule` | The refresh rules (such as mode, hours, materials, sources) during recording are only used to display the "recording rules" in the overview; the current rules are used when making judgments |

- Only the **latest one** is retained for each route of each account: when successful, the old entry is replaced, and only the latest one is judged.
- The details of each success are saved in the "This Completed Route" `route_completions` corresponding to the running history, which is the same structure as the completion record. Completion of records does not assume historical responsibility.
- Unchecked and unrecognized routes are also written after success. Completed records are cleared without expiration, with a maximum of 100,000 records per account.
- Compared to the ledger entries, `scope_key`, `effect_key`, `event_key`, `window_key`, `units`, `next_eligible_at` are removed (D19 is completed accordingly).
- **Read**: `IPuloniaAccountService.ListRouteCompletionsAsync(accountId)`. Each instance caches the account progress according to the file modification time. The modification time is compared at the beginning of the run, before the map tracking node determines CD, and when the page is refreshed every minute, and is read again only if there are changes. Reading and writing do not go through IPC.
- **Clear Record**: `IPuloniaAccountService.ClearRouteCompletionsAsync(accountId, routes)` Read and modify within `.writer.lock`, delete the completion record of the specified route, and will not overwrite the records just written by other instances. The interface of any instance can be cleared; the route completed this time in the running history remains unchanged; it cannot be undone. "Mark as captured" is not available (D18).
- **Account progress change notification**: After the newly completed record is placed or the record is cleared, this process will trigger `AccountProgressChanged` immediately, and the interface will be re-read accordingly and will not be rebuilt every time `RunChanged`. The writing of other instances is found by comparing the modification time, and the page is displayed with a delay of up to 1 minute.
- **Run Preview**: `IPuloniaTaskService.PreviewAsync` Shared with commit `PrepareRunAsync` Prepare snapshot (read-only open reserved archive), do not write `state.json`, do not enqueue; call `GetStatus` for each leaf in execution order, and predict "same route as before, skip after previous item succeeds".

Run the preview, task tree CD mark and route CD form to select the account according to the following table, and the time zone is the server time zone of the account:

| Scheduled running account settings | Displayed accounts |
| --- | --- |
| Designated account | This account |
| Follow the current account | The current account of this instance |

When there are multiple accounts in the account directory, "CD by account: B ▾" is displayed at the top of the page, and you can temporarily switch to view other accounts. This selection only affects the display of this page and does not modify the plan and instance settings. The actual operation is subject to the running account determined at the beginning of the operation.

See [Interface · Route CD](user-interface.md#路线-cd) for interface presentation.

## Storage

### File organization

```text
User/Pulonia/
├─ plans/<planId>.json              计划；保存时留 .bak
├─ profiles/<profileId>.json        设置方案（共享设置）
├─ plan-order.json                  计划列表顺序（编辑器元数据）
├─ plan-view-state.json             节点折叠状态（编辑器元数据）
├─ accounts.json                    账户目录
├─ account-images/<账户 ID>-<yyyyMMdd-HHmmss>.png   账户标识图片，每次新建
├─ accounts/<账户 ID>/
│  ├─ route-completions.json        完成记录
│  ├─ boss-rewards.json             首领讨伐累计领奖次数
│  └─ run.lock                      账户占用（运行期间打开）
├─ instances/<实例目录名>/
│  ├─ settings.json                 实例当前账户
│  ├─ state.json / state.json.bak   实例运行状态（见下文）
│  └─ online.lock                   在线标记（实例运行期间打开）
├─ history/<planId>/<runId>.json    已结束运行的不可变记录，所有实例共用
├─ imports/<yyyyMMdd-HHmmss>.txt    旧配置导入报告
├─ .writer.lock                     跨进程写锁
└─ ScriptResources/                 仓库注册、保留归档、预览与 JS 工作目录
```

Instance directory name: main instance is `primary`, desktop clone is `child_session`, Yuanyuanshen instance is `webview-<小写实例名>`, see [统筹设计 6.1](../instance-account-model.md#61-实例键). See [标识与磁盘路径](identifiers-and-paths.md) for ID and file naming rules; see [脚本仓库与任务资源](repository-resources.md) for `ScriptResources`.

The root directory no longer has `state.json`, `state.json.bak` and `boss-rewards/`, and the old files are not converted, see [Overall Design Section 11](../instance-account-model.md#11-迁移).

All writes first write to the temporary file `~<8 位>.tmp` in the same directory and flush it to the underlying storage. When the target already exists, replace it with `File.Replace` (while retaining `.bak`), and move it when it is first created; when reading, open it with `FileShare.Read | FileShare.Delete`, and the handle that has been opened during replacement continues to read the old version. The write of `PuloniaTaskStore` also holds `.writer.lock`, preventing multiple processes from interleaving writes. The child instance will write `User/Pulonia`, so `.writer.lock` and the revision number of the account directory are retained (D15).

`run.lock` and `online.lock` are mutually exclusive lock files, which are opened in the mode of "allowing others to read and not allowing others to write" during the running of the occupied account and the running of the instance; `run.lock` writes the instance key, running ID and start time. The handle is released by the system when the process exits, and a crash will not leave any occupation. See [Multiple Accounts](accounts.md) for rules.

### Configuration class data

Planning, setting plans, account directories, planning sequences, folding states and warehouse registrations only require "atomic replacement + the last writer wins". The plan and account directories have separate revision numbers. When saving old revisions, conflicts occur. The two pages share the same editing session. This check is very cheap. The configuration is fixed into the snapshot before running, and different configuration files do not require synchronous submission.

Corrupted plan files do not block other plans: `ListPlansWithFailuresAsync` Skip bad files and return to failure list, files remain on disk. A prompt pops up when the editing session is loaded; the schedule retains the trigger cursor of the plan that fails to be read; and the account is refused to be deleted when the plan cannot be read. If the default list encounters a damaged file, an error will still be reported directly.

The following two types of data are not configurations, nor do they enter plans and snapshots, and are written in different ways:

- **Instance Settings** `instances/<实例目录名>/settings.json` Only save the current account of the instance `current_account_id`. Written by this instance, the main instance can also modify the settings of the sub-instance without going through IPC; atomic replacement, overwritten by the later writer. Modifications are saved immediately, running tasks are not affected, and will take effect when the next run starts.
- **Account Progress** Under `accounts/<账户 ID>/`: Completion record `route-completions.json`, and the number of times the leader has received rewards `boss-rewards.json` (keys are plan ID, node ID, reset batch, values ​​​​are times, recorded by running account). Any instance can be written, read, modified and replaced permanently within `.writer.lock` without losing the updates of other instances. When you delete an account, its account progress is also deleted.

### Instance running status

The running status of each instance exists `User/Pulonia/instances/<实例目录名>/state.json`, which is the only current basis for the queue and activity running of this instance. Format version 7:

| Field | Content |
| --- | --- |
| `schema_version`, `sequence` | Format version; incremental sequence saved each time |
| `pending_requests` | This instance has fixed snapshots and running records that have not yet started |
| `active_run` | The only active run of this instance |
| `pending_archives` | A run that has ended but has not been confirmed to write history |
| `trigger_states` | Each instance has a cursor containing only the scheduled triggers that this instance is responsible for, recorded by (plan, trigger), see [Triggers and Hotkeys](scheduling.md#游标) |

The instance running status does not include completion records, and the account progress is shown as [store by account](#按账户存放).

**The only write entry** is `PuloniaTaskRunStateStore.MutateAsync` of this instance: copy the current state in the state gate (only copy the collection, copy on write) → apply modifications → serialize once and self-check according to the read rules → durable replacement → submit to the new current state. When the save fails, the memory retains the previous version and is blown. After that, the instance rejects new submissions and stops automatic operation. Read-only queries read the committed state directly without locking or cloning the entire state for scheduled checks per second. Other instances only read this file (the execution record page shows queued and running runs), but do not write.

The following changes are completed in one replacement: requesting to join the queue and triggering the cursor to move forward; running start; verification UID of the specified account and "switch account" node result; node result (when the map tracking is successful, together with the route completed this time, the completion record has been written to the account directory by pressing [write order](#防止重复执行与崩溃后的误判) first). The address of the current execution node is only updated in the memory and is not written to the disk separately.

**Read**: Only format version 7 is accepted. Other versions will report an error and prompt to delete `state.json` and `state.json.bak` in this instance; old files will not be converted, see [General Design Section 11](../instance-account-model.md#11-迁移). Disabled fields will not be eliminated during the development period, and unknown fields will be read strictly and errors will be reported. Historical files are also read strictly according to the current format, and files that cannot be read are skipped and prompted.

**Backup rollback**: When the official file is damaged, restore from `.bak`. The startup prompt is "Reverted from backup". The next time you save, the official file will be directly replaced and this valid backup will be retained (determined by the flag recorded during loading, and the old file will no longer be read back); when both copies cannot be read, the automatic operation of this instance will be stopped and the file will be retained. Backup rollback cannot prove that there was no game operation during the lost period. Collection limit is 10,000 items.

The instance running state is the replacement of one file, not a multi-file transaction. The completion records and node results are divided into two files, and only the fixed writing order ensures that they are not executed repeatedly after a crash.

### history

The history directory `history/<planId>/<runId>.json` is shared by all instances. Each instance only writes its own runs, and the run IDs are not repeated. At the end of the run, first put `pending_archives` of this instance and save it, and then write the history file idempotently according to the run ID (the same run already exists and the content is different and overwriting is refused), and it will be removed from the state after success. Retry archiving with the same run ID after starting when it crashes midway. History reading does not participate in CD determination, and failure to save history will not cause the task to be re-executed.

- The running record is increased by `instance` (execution instance key), `account_id` (running account), `account_source` (`instance_current` or `specified`) and `uid_check` (when following the current account, it is `matched`, `mismatched` or `skipped`, if inconsistent, the read UID is recorded; when specifying the account, it is empty). `verified_uid` Only valid when specifying an account. The route completed this time is written in `route_completions`.
- The execution record page of any instance displays the runs of all instances: completed runs are read from the history directory, queued and running runs are read only `state.json` of each instance.
- Read all history at startup; history files that cannot be read are skipped, files are not deleted or rewritten, and are prompted with `RecoveryNotice` (up to 3 copies are listed).
- The memory-resident history only retains the summary (removing the snapshot body), and the snapshot is read on demand from the history file when viewing details for the first time or resuming the run.
-Historical files are not automatically cleaned, and the retention quantity policy is yet to be determined.

The final save uses independent and time-capped cancellation control (15 seconds) and does not reuse canceled task tokens. UI progress can be merged and refreshed, and the start and end of the run, completion records, and node results must wait for the save to be completed.

### Depend on selection

| Choice | Conclusion |
| --- | --- |
| SQLite / ORM | Not introduced, use the above JSON storage |
| Quartz / Hangfire / Elsa / Cronos | Not introduced; self-written five-segment Cron subset and .NET timed loop |
| `PeriodicTimer`, cancellation token, `SemaphoreSlim`, `File.Replace` | Used for scheduling, single writer and atomic replacement |
| Newtonsoft.Json | Reuse the existing dependencies of the project |
| WPF-UI, MVVM Toolkit, Behaviors, gong-wpf-dragdrop | Inherit existing UI technology |

[File.Replace Document](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace?view=netframework-4.8), [.NET File I/O Description](https://devblogs.microsoft.com/dotnet/file-io-improvements-in-dotnet-6/)
