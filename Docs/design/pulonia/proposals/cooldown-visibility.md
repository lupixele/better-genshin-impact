#Pulonia Route CD: Identification, Visibility & Simplification

Status: Implemented, pending user acceptance (2026-10-28); D16-D19 are decided according to suggestions. The difference with this article is [Section 9](#9-实施记录). Current rules have been written into [Results, CD and Storage](../results-and-storage.md#文件级路线-cd) and [Interface](../user-interface.md#路线-cd). Demand sources US-03 (display completion basis, remaining CD, and next runtime), US-09 (valid values ​​and sources are visible), US-11 (no CDs between accounts). See [RESULTS, CDS AND STORAGE](../results-and-storage.md#文件级路线-cd) for the current rules. This article only describes the changes.
Naming and storage have been updated from [Instance, Account and Route CD Coordination Design](../../instance-account-model.md): the ledger is renamed and the records are stored according to accounts, and the scope key is deleted. Please refer to 5.7 of the design for code and parameter renaming, for example, `collection_cd` is changed to `route_cd`.
[Back to Overview](../README.md) · [Results, CDs & Storage](../results-and-storage.md) · [Interface](../user-interface.md) · [Roadmap](../roadmap.md)

## 1. Current situation problem

Check against 2026-10-28 workspace code.

### 1.1 There are almost no CDs in the monster route

The rule table matches materials exactly by directory name (`PuloniaCollectionCooldown.CreateRules`), and routes without matching are not restricted. All 5315 route files using the official script repository [bettergi-scripts-list](https://github.com/babalae/bettergi-scripts-list/tree/d775a4b8b7911ef0dd6d41e1350ca2ae41f59b62/repo/pathing) (`main`, submitted `d775a4b`), statistics according to the current rule table:

| Top-level directory | Files | Recognition | Unrecognized | Main reasons for unrecognized |
| --- | --- | --- | --- | --- |
| Local specialties | 743 | 743 | 0 | — |
| Ingredients and Alchemy | 2373 | 987 | 1386 | Matsutake, bird eggs, eel meat, snapdragons, violets, etc. are not in the rule table, and [Refresh document](../../../technical/genshin-collectable-respawn.md) has no data; `提瓦特食材一条龙` is a mixed collection |
| Minerals | 671 | 501 | 170 | The warehouse directory is called `魔晶矿` (146 items), and the rule table only has `魔晶块`; `莉奈娅一条龙` is a collection |
| Enemies and monsters | 1018 | 13 | 1005 | The directory is `敌人与魔物/<怪物名>/<作者>`, the "monsters, monsters, elite monsters" in the rule table do not appear in the path, only `盗宝团` happens to have the same name |
| Hoe area | 417 | 0 | 417 | The directory is the author's route group, such as `精英400@汐/1-精英` |
| Other | 93 | 0 | 93 | `提瓦特钓鱼指南` does not match "fishing", `木材伐木点` does not match "wood", `成就` has no rule |
| Total | 5315 | 2244 (42%) | 3071 (58%) | |

Only 13 (0.9%) of the 1435 monster and hoe routes were identified. The user thinks that the monster route has a CD, but in fact it will be repeated on the same day. Chapter 10 of the refresh document states that ordinary monsters, elite monsters, and treasure stealing groups are reset at 04:00 every day, so repeating these routes on the same day is just a waste of time.

### 1.2 Users cannot see the circulation of CDs

| Moment | What the user can see now |
| --- | --- |
| Add a task | Do not display the recognition results, add a pop-up window and do not fill in the CD |
| Edit | The task tree and one-stop list do not display CDs; the shared settings row always displays "Customized" (`PuloniaSharedSettingText`) for CDs; the CD form only displays materials and rules, without the last success time and remaining time |
| Before starting | There is no prediction; the determination method `Evaluate` is `internal` and is only called when executing the node |
| Running | CD skips and only appends a Skipped result and does not update the "current node" message |
| After running | CD skipping and disabling, continued running completed, and the executor skipping by itself are all recorded as Skipped, without reason codes; the one-stop status point displays "Skip or Stopped"; the running summary only has "Skip N" |
| "Current CD" tab | Displays the original keys (`pathing.file:repository:…`, `cn/world/default`); contains expired entries; `next_eligible_at` saved when displaying records, which is different from the actual judgment after changing the rules; does not filter according to the plan; cannot be cleared or corrected; the list is not virtualized |

The time display is also inconsistent: the skip message uses the local time, the result field is a UTC ISO string and marked "(UTC)", and the rule description is based on the server time.

### 1.3 Code structure

- `PuloniaCollectionCooldown` A static class is responsible for the rule table, Schema, verification, analysis, time calculation, judgment, ledger modification and display text. `mode` is 7 string constants, scattered in Schema, rule object, form VM, time calculation and judgment; the source of the rule `Source` is stored in Chinese, and `Description` is branched by string comparison.
- Matching the "unrestricted" files (holy relics, wood) in auto mode is also recorded as "unmatched rules", so the form displays "Collected objects: holy relics / Rules: CD is not automatically set", which is inconsistent. `reset_hour` in auto mode is fixed to literal 4, but `reset_weekday` reads the user value.
- Schema has two copies (`PuloniaPathingTaskExecutor` and `PuloniaSettingCatalog.CreateHostSchema`). After success, `GetNextEligibleAt` and `Describe` are counted once in the main service process and `CommitCollectionSuccessAsync`.
- The deleted quota framework remains: `window_key`, `units`, and the "Cycle·Used" branch of `PuloniaTaskLedgerItemViewModel` of the ledger entries, the page text "CD and quota ledger", and the comments of `PuloniaTaskLedgerEntry`.
- Dead code: `PuloniaTaskPlanDocumentViewModel.ApplyCollectionCooldown` is only called by tests; `PuloniaTaskCreationDialogViewModel.CollectionCooldown` has no bindings.

## 2. Goals and Don’ts

Target:

1. The monster and hoe routes in the official warehouse are recorded at 04:00 every day by default; routes that are still unrecognized can be seen when adding and editing.
2. Users can answer three questions when editing, before starting, during operation, and after operation: whether this route will be run this time, why, and when it can be run again.
3. Run judgment, run preview, node mark and CD overview call the same status function, and there are no two sets of calibers.
4. A certain success record can be cleared so that the route can be executed as usual next time.

Don’t do:

- Cross-file quotas are not implemented: 400 kills per day, 100 holy relic investigation points per day, and wood per day. `SuccessFightCount` is the number of successful battles, not the number of kills, and cannot be deducted accordingly; wait until there are reliable kills or pickup events in step 12 before discussing.
- The judgment of success is not based on the actual pickup, but still "the entire file is executed successfully and the collection is estimated to be completed".
- Do not access route calls and old configuration groups within JS; JS scripts such as one-stop hoeing will continue to manage themselves.
- No waiting for CD to finish while running, no confirmation box popping up before starting. Neither routine nor scheduled runs should be interrupted by additional confirmations.
- Do not change the scope key, file identity and the ledger rule of "only the latest one of the same (scope, file)".
- No new global material rules file will be added. See [4.3](#43-规则覆盖放在哪里) for the reason.

## 3. CD status and circulation

### 3.1 Unified status

Each map tracking file can only be in one of the following states under a certain account, and all interfaces use the same set of names:

| Status | Conditions | This Run | Tags |
| --- | --- | --- | --- |
| Executable | No success record, or the next executable time has passed | Execute | Not displayed |
| In CD | There is a successful record, but the next execution time has not yet arrived | Skip | `CD 中 · 剩 5 小时`; Display across days `CD 中 · 明天 04:00` |
| Completed | One-time rule with success record | Skip | `已完成` |
| Unrecognized | Automatic recognition has no match, so there is no limit | Execute | `未识别 CD` (prompt color, not error color) |
| Do not check | User turns off restrictions, or recognized as mixed category | Execute | Do not display, visible on hover |

"Unrecognized" is treated as a separate status so that problems such as 1.1 can be seen on the interface. "Don't check" is an explicit choice by the user or a known mixed category that does not require reminders.

```mermaid
stateDiagram-v2
    state "可执行" as Ready
    state "CD 中" as Cooling
    state "已完成（一次性）" as Done
    [*] --> Ready
    Ready --> Ready: 失败、取消、超时，不记录
    Ready --> Cooling: 整份文件执行成功
    Ready --> Done: 一次性规则下执行成功
    Cooling --> Ready: 到达下次可执行时间
    Cooling --> Ready: 清除记录
    Done --> Ready: 清除记录
```

After modifying the rules, the next determination will be recalculated from the original success time according to the new rules, and the file may be directly switched between "on CD" and "executable" (current rules remain unchanged).

**Time display. ** The interface always uses local time. Shows relative times within 24 hours ("5 hours 12 minutes left"), and further back shows "tomorrow 04:00" or "10-30 04:00"; hover shows absolute times, rules and the last successful run. The time fields in the result data still contain UTC ISO strings and are only converted during presentation.

### 3.2 What users see at each moment

| time | location | content |
| --- | --- | --- |
| Add task | Map tracking adding pop-up window details area | File: "Refresh rule: Fallen Berry · 46 hours after success" or "Unrecognized refresh rule, will not skip after success"; Directory: "Recognized 120 · Unrecognized 8" |
| Edit | Task tree leaf line end, one-stop list line | 3.1 mark |
| Edit | Grouping, plan reference | Summarize "5/20 CD in", hover to list the earliest executable time and unrecognized number |
| Edit | Table of Contents Reference | "N items on CD". Only count the records in the directory in the ledger without expanding the directory, so there is no total number |
| Edit | Sharing settings line, CD card | Effective rule summary ("Automatic recognition", "Daily 04:00", "No check"), replacing the constant "Customized"; the top of the leaf card displays the account status, last successful time and operation, and "Clear record" button |
| Before starting | Below the one-stop start button and at the top of the "Task" tab on the task planning page | One-line summary "8 items in CD · 3 items not recognized · Preview this execution ›", click to open the run preview (3.4); directory references are only counted in the number in the CD |
| Running | The current message and count of the running entry | "Skip "Luoluoberry-01": CD, can be executed after 04:00 tomorrow"; Count "CD Skip 8" |
| After running | One-stop status points, running summary, node results | The status point adds "CD in progress" (3.3); the summary separates CD skips from other skips; the node results display reason codes, rules and next execution time |
| Any time | CD overview (3.5) | View and clear by account, plan, material |

**The mark is calculated according to which account. ** The default account of the ordinary plan and One-stop is `default` (current login account); when one-stop has bound an account, the UID in the account information is used. The verified UID will still prevail during runtime. When the two are inconsistent, the operation will fail during the account verification phase and the wrong CD will not be executed.

### 3.3 One-stop status point

`PuloniaTaskSubtreeStatus` Added `CoolingDown`, text “CD in”, color `TextFillColorSecondaryBrush`:

- All results in the subtree are CD skip: `CoolingDown`, and the earliest executable time is displayed when hovering.
- Successfully mixed with CD skip: `Completed` ("Completed"), CD skip is considered completed for this cycle.
- Other classification rules remain unchanged. CD skips identification by reason code and does not parse the message text.

### 3.4 Run Preview

"Preview this execution" forecasts item by item the current configuration of the plan:

- List each leaf and its predicted outcome in order of execution: Execution, CD (time remaining), Completed, Disabled, "Same file as the Nth item, skip if previous item succeeds". Catalog references are expanded by fixed version, grouped rounds and plan references are expanded.
- Top summary "Expected to execute N · CD skipped M · Unrecognized K", the list can be collapsed by material grouping.
- You can select the entry "Clear Records" in the list and then "Start Execution" directly.
- Fixed description at the bottom: "Predict based on the current time; it will be re-judged when running to each node, and CD will not be recorded on failure and cancellation."
- Preparation errors such as resources that need to be confirmed and updated are displayed directly in the preview, which is the same as the error when submitting the runtime.

The preview is read-only: do not write state.json, do not join the queue, and do not retain new warehouse archives.

### 3.5 CD Overview

Replace the "Current CD" tab in the execution record page and one-stop execution record window:

- **Filter**: Account (`default` is displayed as "current login account", UID displays the account information name); plan (only view the files used in the plan); status (by default, only CD and completed, can be switched to display executable records at the same time); search route name or material.
- **Column**: route (file name and directory, original key is not displayed), material, rule, last success, next executable (relative and absolute time), source run (you can jump to this run).
- **Group**: Fold by material, the group header displays "Luoluo Berry 12 items · 8 items in CD · The earliest tomorrow is 04:00".
- **Operation**: Clear records, supports single record, multiple selection, entire group or entire account. Confirmation box description: "These routes will be executed on the next run after clearing; success records in the run history will not be affected; this operation cannot be undone."
- **Caliber**: The overview has no planning context, and the remaining time is calculated according to the rules of the last success, that is, `next_eligible_at` stored in the ledger. The column header states "The nodes in the plan are determined according to the current rules, and the node label shall prevail." Only files that have changed the rules will be different.
- List virtualization; refresh only when the ledger changes (see 5.3).

### 3.6 CD setup form

- Mode changed from 1 out of 7 to 1 out of 3: **Automatic identification by material (recommended)**, **Do not check CD**, **Custom cycle**. After selecting Custom, select "Every N hours", "Daily at HH:00", "Every week at X HH:00", "Every N days at 00:00" and "Execute only once". The storage format remains unchanged, it is still `mode` plus fields.
- Display the recognition process during automatic recognition, such as "Directory `敌人与魔物` → Monster · Reset at 04:00 every day". If it is not recognized, it will be explained that "there are no known materials or category names in the path, and it will not be skipped after success" and the custom entry will be given directly.
- Grouped nodes show the recognition distribution of subordinate routes, such as "Luoluoberry 12 · Unrecognized 8"; directory reference description "File-by-file recognition after expansion".
- The top of the leaf node displays the status of this account and "clear record" (see 3.2); the same file prompts when other plans use different rules (calculated only when the card is opened).

## 4. Rules and Identification

### 4.1 Identify coverage

The rule of matching from the directory where the file is located upwards and stopping when the latest level is hit remains unchanged. **Category-level rules** have been added to the rules table and are written in the same table as the materials. The category catalog sits above the material catalog, so material-level rules still take precedence:

| New | Rule | Basis (refresh document chapter) |
| --- | --- | --- |
| `敌人与魔物`, `锄地专区` | 04:00 every day | Chapter 10: Ordinary monsters, elite monsters, and treasure stealing groups are reset at 04:00 every day |
| `魔晶矿` | As an alias for `魔晶块`, the date plus 3 days | Chapter 4 |
| `提瓦特钓鱼指南` | As an alias for `钓鱼`, rolling 72 hours | Chapter 6 |
| `木材伐木点` | As an alias for `木材`, mixed category, not checked | Chapter 7 |

Recounting the same submission after adding the above table: 3875 (73%) were identified, 1440 were not identified, of which 1386 were in `食材与炼金`. This part needs to be refreshed first, do not fill in the data based on guesswork.

The rule table is split from `PuloniaCollectionCooldown` to a separate `PuloniaCollectionCooldownRules` (pure data) to facilitate the maintenance of the warehouse directory. Use a fixed real directory sample for unit testing (without accessing the network) to prevent the rule table from rolling back.

### 4.2 Rule sources and modes

`Source` Change to enumeration, distinguish four sources, and interface text is only generated in one place:

| Value | Meaning | Display |
| --- | --- | --- |
| `Directory` | Automatically identify materials or categories that hit CD | "Automatically identify: Fallen Berry" |
| `Mixed` | Automatic identification hits mixed categories (Holy Relic, Wood, Mora Box) | "Auto-recognition: Holy Relic (Mixed categories, no check)" |
| `Unmatched` | Automatic recognition did not hit | “Not recognized” |
| `Manual` | The user has chosen not to check or customize the cycle | "Manual settings" |

`mode` is changed to enumeration `PuloniaCollectionCooldownMode`, JSON still writes the original string (`auto`, `disabled`, etc.), and the storage format remains unchanged. auto mode ignores `reset_hour` and `reset_weekday`; daily boundary reference `PuloniaServerTime.DayResetHour`, no longer writes the literal 4.

### 4.3 Where to place rule overrides

The refresh cycle is a fact of the game and belongs to the material in theory; but the override is currently written in the shared settings of the node, and the same file can use different rules in two plans. Comparison of three approaches:

| Solution | Practice | Advantages | Cost |
| --- | --- | --- | --- |
| A Current Situation | Node sharing settings, downward inheritance | No storage; setting once on the directory reference group will cover the entire directory | The same file may have different rules across plans and cannot be seen by users |
| B Global Material Rules | Added `cooldown-rules.json` (Material → Rule), the node only retains "check/uncheck" | The concept is clearest, there is only one rule for the same file | New storage, editor and import; existing node coverage needs to be migrated |
| C Status quo plus interface convergence | Keep A; form changed to 3-choose-1; CD card prompts "This file uses different rules in other plans" | Small changes, covering common requirements | Inconsistencies across plans may still occur, but they can be seen |

Adopt C. It is rare to set different rules for the same file across plans; overwriting of unrecognized directories is inherently written in groups by directory. If user feedback is inconsistent across plans and causing trouble, then consider B.

## 5. Architecture adjustment

### 5.1 A state function

```csharp
// 纯函数：不读时钟、不读文件、不生成界面文字
PuloniaCollectionCooldownStatus GetStatus(PuloniaCollectionCooldownPolicy policy, string scopeKey,
    PuloniaCollectionCooldownIndex ledger, DateTimeOffset now, int serverUtcOffsetMinutes);
```

- Returns the status in 3.1, the last successful time, the next execution time and the corresponding ledger entries.
- `Evaluate` and `PuloniaCollectionCooldownDecision` replace `internal`. Run decisions, run previews, node markers, CD overviews, and CD cards all call it.
- `PuloniaCollectionCooldownIndex` is a read-only dictionary built by (scope, file) in the ledger. It is built once from a submitted state and can be queried multiple times. Directory references are counted by file identity prefix; non-recursive directories exclude deeper files.
- Node result messages and interface text are generated by the same formatting method; `Describe` is retained as machine-readable data.

### 5.2 Service interface

`IPuloniaTaskService` New:

| Members | Description |
| --- | --- |
| `long LedgerRevision` | Incremented every time the ledger changes, only in memory. The editing session determines whether to rebuild the index based on this, without having to rebuild the dictionary with up to 100,000 entries every time `RunChanged` |
| `Task<PuloniaTaskRunPreview> PreviewAsync(PuloniaTaskRequest request, CancellationToken ct)` | Use the same `PuloniaTaskBuilder` as `EnqueueAsync` to prepare a snapshot, but do not write state.json and do not join the queue; call `GetStatus` for each leaf in the order of execution, and simulate "the same file will be skipped after this previous success" |
| `Task ClearCollectionCooldownAsync(IReadOnlyCollection<PuloniaCollectionCooldownKey> keys, CancellationToken ct)` | Delete the ledger entry of the specified (scope, file) by `PuloniaTaskRunStateStore.MutateAsync`; only execute on the main instance; the confirmation event in the running history remains unchanged; record the log |

`ListLedgerAsync` Reserved. If there are write side effects (such as retaining warehouse archives) when the Builder prepares a snapshot, the preview must go to the read-only branch, and check each item during implementation.

### 5.3 Edit session

- `PuloniaPlanEditingSession` holds a ledger index, which is rebuilt when `LedgerRevision` changes.
- The calculation of node markers is divided into two levels: when the document changes (structure, sharing settings, attached solutions), the rules for tracking leaves of each map are re-analysed. The method is the same as the resource check, and batch calculation is done after anti-shaking; only the status is recalculated when time passes, once every minute while the page is visible, and stops when leaving the page.
- Node VM only exposes markup text, semantic classification and hover instructions, and the color is determined by the view by topic resource, consistent with the resource update label.

### 5.4 Runtime

- Reason codes for writing node results skipped by CD: `pathing.cooldown_active` (in CD), `pathing.cooldown_completed` (completed once); the data fields remain unchanged.
- The current node and message are also updated when skipping (only in memory, not disk).
- The next executable time and description after success are only counted once, `CommitCollectionSuccessAsync` reuse the results of the main process.

### 5.5 Cleanup

- Schema only keeps a copy of `PuloniaCollectionCooldown.CreateSchema` and caches it, and both the executor and settings directories reference it.
- Delete the quota branches of `ApplyCollectionCooldown`, `CollectionCooldown` and `PuloniaTaskLedgerItemViewModel` of creating pop-up VMs and "CD and quota ledger"; correct the comment of `PuloniaTaskLedgerEntry`.
- Explicit write `Mode=OneWay` for read-only bindings in CD form and ledger related XAML.

### 5.6 Storage

This proposal does not change the state.json format, which is still version 4. `next_eligible_at` of the ledger entry is used by the CD overview (according to the rules when recording); `window_key` and `units` no longer participate in any logic and are no longer read by the interface. Whether to delete these two fields will be processed together when the next state.json format changes (D19): According to the development period rules, format changes require users to delete state.json, which will lose existing CD records and queued requests. It is not worth doing it separately for the two fields.

## 6. Naming

| Concept | Interface | Code and Storage (unchanged) |
| --- | --- | --- |
| Refresh limits by route file | Route CD | `collection_cd`, `collection.cooldown`, `PuloniaCollectionCooldown*` |
| Ledger | CD record | `ledger`, `PuloniaTaskLedgerEntry` |
| Rule mode | Automatic recognition / No check / Custom cycle | `auto` / `disabled` / The remaining five |
| File Status | Executable / On CD / Completed / Not Recognized / Not Checked | `PuloniaCollectionCooldownState` |

The name "Collection CD" will make hoeing users think that it has nothing to do with monsters, so the interface is renamed "Route CD", and the setting instructions state that "it is suitable for tracking routes on maps such as collecting, monsters, treasure chests, etc." (D16). Codes and storage keys are not renamed to avoid a single format change.

## 7. Implementation steps

Each step is individually inspected and accepted before starting the next step.

| Steps | Content | User-acceptable results |
| --- | --- | --- |
| 1 Identification and Cleaning | Categories and aliases of 4.1; Source and mode enumeration of 4.2; 5.5 Cleaning; Shared settings row display rule summary | The monster route in the official warehouse displays "Daily 04:00" in the CD form, and is skipped when running the second time on the same day |
| 2 Status function and running feedback | 5.1, 5.4; one-stop "CD in progress" status point; running summary is counted separately; time is uniformly displayed according to the local time | The reason for skipping can be seen during running; the status point and summary after running can distinguish CD skipping |
| 3 Visible during editing | `LedgerRevision` of 5.2, 5.3; node marking and summary; CD card status area; choose 1 from 3 forms; add pop-up rule prompts | You can see which routes are in the CD and which are not recognized in the task tree and one-stop list without running |
| 4 CD Overview and Clearance | 3.5;`ClearCollectionCooldownAsync` | Ability to view and clear records by account, plan, and material |
| 5 Run Preview | 3.4;`PreviewAsync`;Summary next to the start button | Before starting, you can see whether each item will be executed or skipped this time |

Step 1 is the lowest cost and directly fixes the problem of no CD in the monster route, so it should be done first.

## 8. To be decided

User 2026-10-28 decided to "follow the suggestions":

| ID | Question | Decision |
| --- | --- | --- |
| D16 | Change the interface name to "Route CD" or keep "Acquisition CD" | Change to "Route CD"; the code and storage keys will not be renamed |
| D17 | Whether to accept category-level daily rules for `敌人与魔物` and `锄地专区`. After accepting, the monster route that was previously executed every time will be executed only once a day | Accept |
| D18 | In addition to "clear record", whether to provide "mark as collected" (already run outside the game) | Only clear record |
| D19 | When the next state.json format changes, whether to delete `window_key` and `units` of the ledger entries | Delete; do not change the format this time |

## 9. Implementation records

2026-10-28 Implement all 5 steps in Section 7 at one time (the user requires direct transformation), the difference from the above:

- **The one-stop list will not be changed. ** Users believe that route CD mainly affects the presentation of mission plans. The "CD in progress" status point of 3.3, the mark of the one-stop list line, and the summary next to the start button are not done; one-stop only replaces the "Current CD" tab with the route CD overview in the execution record window, and the status point still shows "Skip or Stopped".
- **Replace `LedgerRevision` with events. ** The `LedgerRevision` in 5.2 is changed to `IPuloniaTaskService.LedgerChanged` event: triggered after a new successful record is placed or the record is cleared. The editing session switches to the UI thread to re-read the ledger and rebuild the index.
- **Summary of plan references** follows the rules of the referenced plan itself and does not superimpose the shared settings of the outer layer of the reference node; the item-by-item results are subject to the run preview.
- **The "Route CD" tab of the task planning page** only looks at the route used in the current plan (including directory reference and plan reference) by default, and will follow when switching plans; the global execution record page defaults to looking at all plans.
- The "Start Execution" of **Run Preview** follows the same submission process as the Run button of the plan card; complete the automatic saving of unsaved modifications before previewing.
- **Rule source** continues to write Chinese values ​​​​in the snapshot, and adds "mixed category"; the rules that match the mixed category in the old snapshot are still "unmatched rules", and the reading is not affected.
- **Deleted code**: `PuloniaCollectionCooldown.Evaluate` and `PuloniaCollectionCooldownDecision` (replaced by `GetStatus`), `PuloniaTaskLedgerItemViewModel`, `ApplyCollectionCooldown` of document VM, `CollectionCooldown` of creating pop-up VM, and the "Current CD" tab and credit residual text in the execution record view.

Development self-examination: The full solution Debug compilation passed (the running program locks the default output directory and uses an independent output directory to compile); all 390 Pulonia unit tests passed, including new use cases for official warehouse directory sample identification, status determination, run preview and clearing records. Also use a temporary STA smoke test (load the WPF-UI theme, open the task schedule page, execution record page, route CD form, one-stop execution record view and run preview content off-screen) to confirm that these views can be instantiated, laid out and bound. There are no path errors in the new binding. The test has been deleted after verification. No programs or games have been launched, and the interface and actual operating effects are subject to user acceptance.
