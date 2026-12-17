# Instance, account, configuration and route CD overall design

Status: Design baseline version 3, direction confirmed, implemented. 2026-10-31 Based on `refactor/20260930` branch code verification; the 7 steps in Section 13 have been implemented in this branch on 2026-11-01 (not yet submitted), pending user acceptance, see [Section 15](#15-实施记录) for remaining issues. Section 3 is pre-implementation coding issues. Incompatible changes are allowed during the development period, and no data migration is required. See Section 11.

Version changes:

- Version 2: Disable automatic UID recognition, which account each instance is currently running under is set by the user.
- Version 3:
  - When switching accounts, still find and verify the target account by UID, which must be consistent.
  - Following the running of the current account, only the UID is compared. If there is any inconsistency, it will prompt and the running will not be blocked.
  - Added a server field to the account to determine the day-to-day time zone of the route CD.
  - The UID list of Komakariya is changed to read the account directory.
  - You can select multiple trigger execution instances, and the trigger cursor is recorded by execution instance.
- Supplement to version 3 (2026-10-31): Timing triggers are changed to be checked by each execution instance itself, and the main instance no longer checks or delivers timings for sub-instances; plan hotkeys are only registered and executed in the main instance, and sub-instances do not support hotkey triggering.

Related documents: [Capability Boundaries of Three Instances](instance-capability-boundaries.md), [Multi-Instance Named Pipe Protocol](multi-instance-ipc.md), [Pulonia Overview](pulonia/README.md), [Pulonia Multi-Account](pulonia/accounts.md), [Results, CD and Storage](pulonia/results-and-storage.md), [Execution](pulonia/execution.md), [Triggers and Hotkeys](pulonia/scheduling.md).

This article answers five questions:

1. What are instances, accounts, configurations, and route CDs, and what are their relationships with each other.
2. For users who only have one game account, how can they avoid setting up an account at all?
3. When multiple instances are running at the same time, how to require users to distinguish accounts to avoid misremembering progress or squeezing accounts offline.
4. What functions are needed for account management and where should they be placed.
5. The trigger is saved in the shared plan and will not be triggered repeatedly when multiple instances exist at the same time.

This article uses the word "account" uniformly, and the "account" in the interface is changed to "account" simultaneously. In-game button template names (such as `SwitchAccount`) are not affected.

## 1. Model

A run is determined by three things:

| Question | Answered by | Description |
| --- | --- | --- |
| What to do | Planning | Task tree, setting scheme, triggers, running account settings |
| Who to do it for | Account | A Genshin Impact game account with its own progress |
| Where to do it | Example | A BetterGI process that can operate the game, with its own run queue and "current account" settings |

The route CD is not stored separately and is calculated in two parts:

- **Refresh Rules** are plan settings, indicating how long after a route is completed it can be run again.
- **Completion Record** belongs to the account progress, indicating the last time this account completed the route.

```mermaid
flowchart LR
    Plan["计划<br/>任务树 · 设置方案 · 刷新规则<br/>运行账户设置 · 触发器"]
    Account["账户<br/>名称 · UID · 服务器 · 登录资料"]
    Progress["账户进度<br/>完成记录 · 首领领奖次数"]
    Instance["实例<br/>游戏环境 · 运行队列 · 运行状态<br/>当前账户（用户设置）"]
    Run["运行<br/>快照 · 节点结果 · 历史"]
    Plan -->|提交| Run
    Instance -->|执行，提供当前账户| Run
    Run -->|开局确定运行账户| Account
    Account --- Progress
    Run -->|判定 CD · 写完成记录| Progress
```

Attribution rules:

- **Account belongs to Pulonia. ** The account directory, completion records, and number of times the leader has received rewards all exist under `User/Pulonia` and are read and written by Pulonia’s storage layer. The list of UIDs used by other modules such as Kogaya also comes from the account directory.
- **Instances have runtime stuff and an account setting**: game environment, task locks, queue and run status for this instance, and "current account". Instances do not own configuration, nor do they own progress.
- **Progress follows the account. ** If the same account is run on the main instance today and on Yunyuanshen tomorrow, the same completion record will be used.
- **The configuration does not follow the instance or the account. ** When settings need to be differentiated by account, express them with different plans or settings, see Section 7.
- **The running account is determined by the settings, and the UID is used for verification. ** The account under which the run is executed depends on the plan's running account settings and the current account of the instance. The operation of the specified account requires the UID in the game to be consistent with the target account; the operation following the current account only compares the UID, and prompts when it is inconsistent.

## 2. Terminology

| Terminology | Definition | Don’t take it this way |
| --- | --- | --- |
| Instance | A BetterGI process and its game environment: the main instance, a desktop clone, or a Yuanshin web version instance | Treat the instance as a configuration file or account |
| Master instance | The only instance management entrance under the same Windows user. Responsible for starting and shutting down sub-instances, and forwarding manual operations to sub-instances in one step; it also performs tasks on its own, checks its own timing triggers, and is the only instance that registers scheduled hot keys | It is believed that the operation or timing of sub-instances depends on the orchestration of the main instance |
| Sub-instance | Desktop clone or Yuanshen web version instance. It has a complete interface and its own run queue, and can initiate, schedule and execute tasks by itself: its own check execution instance contains its own timing trigger, and it also accepts runs issued by the main instance in one step. Not registering schedule hotkeys | It is believed that the sub-instance can only execute nodes dispatched by the main instance, or that the timing of the sub-instance is managed by the main instance |
| Instance key | Stable identification of the instance, unchanged after restart: `primary`, `child_session`, `webview:<小写实例名>` | Use process number or Windows session number to identify the instance |
| Execution instance | In which instance a run is executed, replacing the "execution target" | It is considered that after selecting a sub-instance, the run will still be orchestrated by the main instance |
| One-step delivery | The master instance requests the sub-instance "Run Plan P". After accepting it, the sub-instance prepares snapshots, queues, executes and records by itself, and then no longer relies on the main instance | The main instance remotely controls the sub-instances node by node |
| Account | A Genshin Impact game account in Pulonia, distinguished by account ID, showing the name given to the user, with UID and server. Even an account without login information | Equating an account with login information |
| My Account | The account that comes with the account directory initially. Users with only one account always only use it, without any settings; it is the only account allowed to leave the UID unfilled | Think of it as an alias for "any account currently logged in", that is the meaning of the old "default account" |
| Current account of the instance | A value set by the user for the instance: which account the game of this instance is currently logged into. BetterGI only overwrites it after switching accounts | Thinking BetterGI will automatically detect and overwrite this setting |
| Running account settings | Settings on the plan: follow the current account (default, do not switch), or specify the account (switch if necessary) | Treat "Follow the current account" as an account |
| Running account | The account for which a run is actually executed. Determine when the run starts and write the run record | The running account is considered to be determined when submitting |
| UID verification | The operation of the specified account reads the UID in the game before and after switching, which must be consistent with the UID of the target account, otherwise the business node will not be executed | Used to follow the operation of the current account |
| UID comparison | Read the UID in the game at the beginning of the run following the current account, and compare it with the UID of the current account. If there is an inconsistency, it will only prompt and the operation will proceed as usual | Treat the comparison result as the running account; the running account is still the current account of the instance |
| Account occupied | An account is being used by a certain operation. The same account can only be occupied by one run at the same time, no matter which instance | is used as a record of "where the account is logged in"; it only exists during the run |
| Account progress | Execution facts that only belong to a certain account: completion records and number of leader rewards | Treated as configuration; it does not enter plans and snapshots |
| Route | A map tracking JSON file, distinguished by route identity: warehouse route `repository:<仓库 ID>/<小写相对路径>`, local route `local:<小写绝对路径>` | Treat all routes of the same material as one route |
| Refresh rules | How long after the route is completed can it be executed again: automatic identification, no check or custom cycle. The shared settings belonging to the plan are fixed into the snapshot when running | Save the refresh rules into the account progress |
| Completion record | The last time an account successfully executed a certain route. Only one route is retained for each account, regardless of whether the route is checked for CD | as historical details; the details of each success are in the running record |
| Route CD | "Temporarily unexecutable" period calculated based on refresh rules and completion records. Not stored, each determination is recalculated based on the current rules and the server time zone of the running account. The statuses include executable, CD, completed, unrecognized, and not checked | It is considered that there is an independent "CD data"; "Clear Record" deletes the completion record |
| General configuration | `User/config.json`, settings independent of accounts and instances. Shared by all instances, weakly consistent | Write differences between accounts into common configuration |
| Pulonia Configuration | Planning, Settings, Account Catalog. Common to all instances, use revision number to prevent overwriting | |
| Instance running status | Queued requests, active runs, to-be-archived runs of an instance, and cursors of scheduled triggers that this instance is responsible for | Put account progress into instance running status |

### 2.1 Statement of deactivation

| Old saying | Question | Change to |
| --- | --- | --- |
| Default account (`default`) | The same ID means both "no switching" and "any account currently logged in". CDs from different accounts are mixed together when progress is credited to it | Run account settings "Follow current account". The progress is recorded under the current account name of the instance; when there is only one account, it is "My Account" |
| The "actual UID" read when the default account is running | Accept whatever UID is read and do not participate in the CD, just make a note | Follow the UID comparison of the current account and prompt if there is any inconsistency |
| Ledger, ledger entry (`PuloniaTaskLedgerEntry`) | “Ledger” implies accounting entries one by one, but only the latest entry is actually kept. Glossary definition as "Records that are still constrained to be executed", but are not checked and expired records are also retained | Completion Records |
| Collection CD, file-level route CD, collection cooldown | There are four names for the same concept | The interface is called "route CD" and the code is called route cooldown |
| Scope `cn/world/{身份}` | `cn` is hard-coded, `world` has no meaning, `default` is not an identity | Completed records are stored directly according to the account, there is no scope key anymore |
| Confirm facts and events (`confirmed_effects`) | The name left by the deleted quota framework | The route completed this time (`route_completions`) |
| Account parameter information (`account_id` for ordinary plan triggers) | Keys that do not switch accounts and only affect the number of times the leader can receive rewards | Delete. The running account is determined by the plan settings and the instance's current account |
| Show account switching steps (`multi_account_enabled`) | It’s just an interface preference, but it exists in the account directory | Delete. The plan for the specified account always displays the "Switch Account" preparation item |
| execution target | mixed with "execution instance" | execution instance |

## 3. Current situation problem

The following are pre-implementation code issues on 2026-10-31 that are retained as design basis and have been resolved by the 7 steps of Section 13.

Account:

- **There are three sets of account identities. ** The account data ID is used for plan binding and the number of leader rewards; the CD mark on the edit page and the run preview use the UID filled in the data; the runtime CD uses the verified UID, and is only used when the account is specified.
- **The progress of the default account is mixed together. ** The CD of the normal plan and the one-stop default account are recorded at `cn/world/default`. When several instances register one number each, the route run by one number will be skipped by other numbers.
- **The instance does not know which account it is running as. ** There is no concept of "instance current account"; the one-stop default account will read the UID once, and the ordinary plan does not distinguish it at all.
- **Account management is just a secondary window. ** The entrance is in the new one-stop "More" menu. You cannot test the switch, you cannot see the progress of an account, and you cannot see which plans are using it.
- **The server time zone has only one global setting** (`OtherConfig.ServerTimeZoneOffset`), and accounts on different servers share the same date time.
- **Komahaya has another set of UID lists** (subdirectories of `User/AccountRecords/<uid>`), which are added manually and are not related to the Pulonia account.

Route CD:

- **The progress is stored in the running status of the main instance. ** The ledger is stored in `state.json` of the main instance, mixed with the run queue. Sub-instances cannot record by themselves and can only be written by the main instance. This is one of the reasons why "all instances share a serial queue".
- **Ledger entries carry legacy fields. ** `event_key`, `window_key`, `units` are all from the deleted quota frame.
- **The number of times the leader has received rewards is stored in another place, and the keys are not unified. ** It exists under `boss-rewards/`, recorded by account data ID. The key may be an empty string, `default` or `acc_…`. The same current login account will correspond to two keys.

Example:

- **Only the master instance can coordinate Pulonia runs. ** The sub-instance only executes the nodes dispatched one by one by the main instance and cannot run the plan in its own interface.
- **All execution instances share a serial queue. ** Multiple Yuanshen cannot be run at the same time; when the main instance is disconnected, the node being executed on the sub-instance will be cancelled.
- **Timing and hotkeys can only be executed on the main instance, and the execution instance cannot be specified. **

## 4. Account

### 4.1 Account Directory

- Account directory `User/Pulonia/accounts.json` has at least one account. "My Account" is automatically created when you use it for the first time.
- Account fields:
  - `id`: `acc_` plus 16 digits.
  - `name`: Required, no duplicates in the directory.
  - `uid`: Complete 9 to 10 digits, no duplicates in the directory. UID can be left blank for at most one account in the directory. The initial "My Account" is this account; new accounts added later must be filled in. After "My Account" is renamed, it will still be an ordinary account with no other special identities; the filled-in UID can only be cleared when there are no other accounts missing the UID and there are no plans to specify it.
  - `server_time_zone`: Server time zone, the value is the same as the trigger: `UtcPlus8` (Chinese server, Asian server, Hong Kong, Macao and Taiwan), `Europe` (European server), `America` (US server). When adding an account, the server time zone in the general configuration is taken by default.
  - Login information: `login_mode`, `image_path`, `list_text`, `credential_reference`, optional, fill in only if you need BetterGI to automatically switch to this account. The meaning and credential rules remain unchanged, see [Multiple Accounts · Credentials](pulonia/accounts.md#凭据).
- How to fill in the UID: Manual input, or click "Read from current game" on the account page (requires this example game to stop on the main interface).
- When "My Account" does not have a UID: it cannot be designated by the plan, UID comparison will not be performed, and it will not appear in Kogaya. After filling in these functions are automatically available.
- List order can be adjusted.
- When the UID is modified, the data directory of the account in Kogaya will be renamed accordingly; modification will be rejected if the new UID already has Kogaya data, and clearing a UID that already has Kogaya data will also be rejected.
- When deleting an account, its account progress, credentials, account pictures that are no longer referenced, and Koga House records will also be deleted. List these data and confirm before deletion. Deletion is refused under the following circumstances:
  - There are still plans to designate the account.
  - It is the current account of an instance. These instances need to be changed to other accounts first.
  - The account is currently occupied.

### 4.2 Instance current account

- Each instance saves one setting: which account the game of this instance is currently logged into. Among `current_account_id` of `User/Pulonia/instances/<目录名>/settings.json`, a value of `null` means "undetermined".
- Initial value:
  - When the instance is used for the first time, the first account in the account list is taken. Users with only one account are called "My Account" and never need to be modified.
  - When creating a new Yuanyuanshin instance, if there are multiple accounts in the directory, select the first one in the new window by default.
- Modify entry:
  - The account logo in the title bar of this instance, and at the top of the account page.
  - In the prompt of inconsistent UID comparison, you can change it to the account corresponding to the read UID (if there is one in the directory) with one click.
  - The main instance can also modify the current account of the sub-instance in the title bar instance list and "Run on". The settings are shared files and do not go through IPC.
- Modifications are saved immediately. Running tasks are not affected and will take effect when the next run starts.
- BetterGI overrides this setting itself only in two cases:
  - After the specified account is switched and verified successfully, it is changed to the target account.
  - When the switch fails midway (for example, logged out, stuck at the login interface), it will be changed to "Undetermined". Subsequent operations following the current account will enter pending processing until the user selects again.

### 4.3 Run account settings

Both ordinary plans and one-stop plans use the same field `account_id`:

| `account_id` | Interface display | Meaning |
| --- | --- | --- |
| Empty (default) | Follow the current account | Do not switch, execute for the current account of the instance |
| `acc_…` | Specified account: B | Executed for B. When the person logged in in the game is not B, it will automatically switch to B first |

- Replaced `accounts: List<PuloniaTaskAccountBinding>` with single value, supported by both plans.
- Only accounts with UID filled in can be specified, because switching and verification must find the target by UID.
- Triggers no longer have `account_id` and cannot override scheduled settings.
- Plans without game nodes (Shell, C# only) are not sure about the running account.

### 4.4 Determine the running account when running starts

When running game nodes, determine the running account before executing the first node. The current account of the instance reads the latest settings at this time, rather than at submission: the previous run in the queue switches accounts, and subsequent runs with the current account are executed for the switched account.

**Follow current account:**

1. The running account is the current account of the instance. When the current account is "Undetermined", the operation enters pending processing, prompting you to set the current account of this instance first.
2. Obtain account occupancy (4.5).
3. UID comparison: The current account has filled in the UID, and when the game stops at the main interface, read the UID (only screenshots, no keys, about 3 seconds at most). The reading method is the same as the verification after switching: two consecutive new screenshots will be used only if they get the same complete UID.

| Comparison results | Processing |
| --- | --- |
| Consistent | Recorded as "UID consistent" |
| Inconsistency | Continue running after the prompt, and the progress will still be recorded under the current account name of the instance (see below) |
| Unable to read (not in the main interface or recognition failed) | Recorded as "Unmatched", no prompt |
| The current account does not have a UID | Not read, recorded as "unmatched" |

Tips for inconsistencies:

- Mask log output warning, this instance pops up a notification: "The current account of this instance is A (UID tail number 1111), and the tail number is 2222 in the game. This time, the progress is still recorded according to A."
- When there is an account with UID 2222 in the directory, the notification will have a "Change current account to B" button, and the modification will take effect from the next run.
- The warning and read UID are written in the running record, and the execution record list is marked with a prompt color for this run.
- The account logo in the title bar displays a prompt color until the current account is modified or the next comparison is consistent.

Running following the current account is only compared once at the beginning, and the UID is no longer read during node execution.

**Designated Account B:**

1. Obtain B’s account occupation (4.5). When the acquisition fails, it directly enters the pending process without switching, so as to avoid finding out that B is running elsewhere after switching.
2. Account preparation, use the existing number cutter ([Account preparation and UID verification](pulonia/accounts.md#账户准备与-uid-核验)): first return to the main interface to read the UID.
   - UID equal to B: no switching.
   - Not equal, and the instance is the local PC official server window (main instance or desktop clone), and B has login information: press 4.6 to check first, and then switch. After switching, read the UID, which must be equal to B's UID.
   - Not equal, and the instance is Yunyuanshen, or B has no login information: does not run, enters pending process: "The person logged in in the game is not B, this instance cannot be switched to B." The interface will prompt you in advance according to the current account of the instance before submission.
3. After the verification is successful, change the current account of the instance to B. The verification results will be placed together with the "Switch Account" node results, and then the business node will be executed.
4. Nodes that require games during operation will verify the UID again according to the existing rules (whether each node is verified, see Pulonia pending item D7). When the verification fails, the operation enters pending processing.

**Run record** writes:

- `account_id`: Running account.
- `account_source`: `instance_current` (instance current account) or `specified` (plan specified).
- `verified_uid`: When specifying an account, it is the UID that has passed the verification; when following the current account, it is empty.
- `uid_check`: `matched`, `mismatched` (remember the read UID) or `skipped` when following the current account; empty when specifying an account.

**Continue running** Use the original running account:

- The original operation is for a designated account, and the original `verified_uid` is verified according to the rules of the designated account.
- The original running account follows the current account. It is required that the current account of this instance is the same as the original running account. If they are different, you will be prompted to modify them first; if they are the same, do the UID comparison as usual.

### 4.5 Account occupation

- The same account can only be occupied by one run at the same time, no matter which instance it is on. The game also does not allow one account to be logged in to two places at the same time.
- The operation is occupied after the running account is determined and before the first business node is executed, and is released when the operation is completed. The operation of the specified account is obtained before switching. Runs in the queue are not occupied.
- Implementation: Open `User/Pulonia/accounts/<账户 ID>/run.lock` in the mode of "allow others to read, not allow others to write" during running, and write the instance key, running ID and start time. The handle is released by the system when the process exits, and a crash will not leave any occupation.
- When fetching fails, the run goes into pending and is not queued, as this will almost always set the error. Prompt content: "The account "My Account" is running on Yuanyuanshin A. When multiple instances are running at the same time, please set a different current account for each instance."
- Interface advance check: When running manually, or selecting multiple instances in "Run on" or trigger execution instance, if the current account of the target instance is the same as the running account, or the current account of several selected instances is the same, a description will pop up before submitting or saving, and the user can insist on submitting or saving. Selecting "No" when running manually will expand "Run in", where you can modify the current account of each instance in place; there will be no separate dialog box with account editing. The pre-submission check is completed by `PuloniaRunTargetCheck`. At the same time, it is checked that the current account is not determined, Yuanyuanshen cannot be switched and switching will cause offline (4.6).

This rule is the entry point for "account differentiation required when multiple instances are running at the same time". Users with only one instance will never encounter it.

### 4.6 Check before switching

- Before switching to B, if the current account of another online instance is B, this switch will push that side offline:
  - Manually run on this instance interface: a prompt will pop up and the user will confirm to continue.
  - Trigger submission and main instance delivery: no switching, the operation enters pending processing.
- Online judgment: Each instance opens `User/Pulonia/instances/<目录名>/online.lock` in the same way during operation. If other instances fail to open, they are considered online. Not going through IPC.

### 4.7 When do users need to set up an account?

| Situation | What the user needs to do |
| --- | --- |
| There is only one account, which can be used alternately between the main instance, desktop clone, and Yuanyuanshen | No need to do anything |
| If you have multiple accounts, run it after manually changing the number in the same instance | After changing the number, change the current account in the title bar to the corresponding account. If you forget to change it, if the account fills in the UID, an inconsistency prompt will appear at the beginning of the operation. You can modify it with one click in the prompt |
| Multiple instances running simultaneously | Set a different current account for each instance. If it is not set, a prompt will appear before submission, and you can set it directly in the prompt |
| Let BetterGI automatically switch accounts | Fill in the UID and login information for the target account, and set the plan to "Designated Account" |

### 4.8 UID usage and trade-offs

| Scenario | Read UID | When inconsistent |
| --- | --- | --- |
| Specify account: before switching | Read after returning to the main interface | Switch; enter pending processing if switching is not possible |
| Specify account: after switching, when the node starts | Read | Enter to be processed, do not execute the business node |
| Follow the current account: start running | Only read in the main interface, no keys | Prompt, continue running |
| Follow the current account: Node is executing | Not reading | — |
| Account page "Read from current game" | Only read in the main interface | — |

Following the current account only prompts but does not block, resulting in the following results:

- Users with only one account will never be blocked even if they never fill in the UID.
- Missions started from special interfaces such as Seven Saints Summoning Game cannot read the UID at the beginning and will run as usual.
- When the user manually changes the account in the game but does not modify the current account of the instance, the running progress will still be recorded according to the set account. When the UID is filled in for the account and the startup is on the main interface, the user will receive a prompt; otherwise BetterGI will not be able to discover it. Mistaken completion records can be cleared on the account page.

The boundary "may be executed on the wrong account" in [Pulonia Requirement](pulonia/requirements.md#边界分级) that must be dealt with is therefore divided into two types:

- Designated account: BetterGI is responsible for strictly verifying the UID after switching, and will not execute it if it fails.
- Follow the current account: The user is responsible for ensuring that the current account of the instance is consistent with the game. BetterGI compares the UID and prompts, but there is no guarantee.

### 4.9 UID list of Kogaya

Kogaya no longer maintains its own UID list:

- The UID drop-down box lists the accounts with UIDs filled in in the account directory, displayed as "Name (UID)", and the order is consistent with the account list. When the page is opened, the current account of this instance is selected by default.
- Delete the "Add UID" pop-up window of Koga House, change it to "Manage Account", and jump to the account page.
- Account menu only retains "Clear Inventory Records". Deleting an account can only be done on the account page, and the records of Komaharaya will also be deleted.
- When importing the exchange file, if the UID in the file is not in the account directory, it will prompt "Create an account with "account tail number 5678" and import it?". After confirmation, create an account first and then import it.
- The data still exists according to UID `User/AccountRecords/<uid>/`, and the format remains unchanged; `InventoryStore` no longer enumerates the UID from the directory name, but instead passes the UID in the account directory from the page.
- Komaheya uses `IPuloniaAccountService` to read the account list and subscribe to account changes. The direction of dependence is that Kogaya relies on the Pulonia account service, and vice versa.

## 5. Route CD and Account Progress

### 5.1 Determination chain

Route → Refresh Rules (Schedule Settings, Fixed in Snapshot) → Completion Record (Progress of Running Account) → Route CD Status.

- The only decision function remains unchanged: `GetStatus(刷新规则, 最近完成记录, 现在, 服务器偏移)`. Rule tables, modes, statuses, and reason codes all follow [file-level route CD](pulonia/results-and-storage.md#文件级路线-cd).
- Only the completion record of the running account is read when judging. The map tracking node requires the game, so the operation of the map tracking node must have a running account.
- The server offset is `server_time_zone` of the running account. When the running account is determined at the beginning of the run, it is written into the running record and will be used for continued runs. No longer fill in the general configuration when joining the team.
- After the refresh rules are changed, the original completion time will be recalculated according to the new rules, and the completion record will not be overwritten.

### 5.2 Complete the record

Stored at `User/Pulonia/accounts/<账户 ID>/route-completions.json`:

```json
{
  "schema_version": 1,
  "completions": [
    {
      "route": "repository:official/pathing/地方特产/蒙德/落落莓/落落莓-01.json",
      "completed_at": "2026-10-30T20:15:00Z",
      "run_id": "run_20261031-041500-ab12",
      "task_address": "<节点地址>",
      "attempt": 1,
      "instance": "webview:小号a",
      "rule": { "mode": "rolling", "hours": 46, "material": "落落莓", "source": "目录自动识别" }
    }
  ]
}
```

rule:

- A route file is written only after it has been successfully executed, and only the latest one is retained for each route. Routes with CDs and unrecognized rules are not checked and are written as well on success.
- `rule` is the refresh rule when recording, and is only used to display the "recording rules" in the overview. Use the current rules when determining CD.
- The same run, the same node, and the same attempt to write repeatedly are idempotent, judged by `run_id`, `task_address`, `attempt`.
- Each account has a maximum of 100,000 entries, and the original upper limit remains the same.
- Compared with ledger entries, `scope_key`, `effect_key`, `event_key`, `window_key`, `units`, `next_eligible_at` are removed. The original Pulonia pending item D19 was then completed.
- The "route completed this time" (original `confirmed_effects`) in the running record uses the same structure.
- **Clear Record**: The interface of any instance can be cleared, read and modified within `.writer.lock`. Clearing cannot be undone and does not affect run history. "Mark as collected" is not provided, and the decision of the original D18 is followed.

### 5.3 Number of times the leader collects prizes

- Moved to `User/Pulonia/accounts/<账户 ID>/boss-rewards.json`. The keys are (plan ID, node ID, reset batch) and the values ​​​​are times.
- Press run account record, no longer use empty string or `default` as key.

### 5.4 Writing order

The completion record is in the account directory, and the node results are in the instance running status. Both cannot be submitted in one file replacement. The writing order is fixed as:

1. Write the completion record first: read, modify, and permanently replace within `.writer.lock`.
2. Write the node results and the route completed this time: write `state.json` in this instance.

When crashing between steps, a completion record already exists and the run becomes "interrupted" after restart. When continuing or running next time, this route will be skipped by pressing CD and will not be repeated. When writing fails in step 1, the circuit breaker is broken according to the existing rules and the automatic operation of this instance is stopped.

### 5.5 Cross-instance reading

- Each instance caches account progress based on file modification time. At the start of the run, before the map tracking node determines CD, and when the page is refreshed every minute, the modification time is compared, and only re-read if there are changes.
- `LedgerChanged` changed to `AccountProgressChanged`. This process is triggered immediately after writing; the writing of other instances is found by comparing the modification time, and the page is displayed with a delay of up to 1 minute.
- Reading and writing of account progress does not go through IPC.

### 5.6 The interface displays CD according to which account

The task tree CD mark, run preview and route CD form select the account according to the following rules, and the daily time zone is the server time zone of the account:

| Scheduled running account settings | Displayed accounts |
| --- | --- |
| Designated account | This account |
| Follow the current account | The current account of this instance |

When there are multiple accounts in the account directory, "CD Press Account: B ▾" is displayed at the top of the "Task" tab on the task schedule page and in the run preview window, and you can temporarily switch to view other accounts. This selection only affects the display of this page and does not modify the plan and instance settings; the task schedule page will restore the settings according to the plan after switching plans or leaving the page. The "View Route CD" at the top of the "Task" tab is placed next to "Preview this execution". When jumping to the account page, select the account displayed here.

The new one-stop page does not have a task tree CD mark and a run preview, so "CD by account" is not placed; the "More" menu provides "View Route CD", jump to the account page, select this configuration and select the account selected in the above table, and filter by this configuration.

### 5.7 Naming and code comparison

| Current name | New name or processing |
| --- | --- |
| `PuloniaTaskLedgerEntry` | `PuloniaRouteCompletion` |
| `PuloniaCollectionCooldown` (static class) | `PuloniaRouteCooldown` |
| `PuloniaCollectionCooldownPolicy` | `PuloniaRouteRefreshRule` |
| `PuloniaCollectionCooldownState` | `PuloniaRouteCooldownState` |
| `PuloniaCollectionCooldownRules` (Directory Rule Table) | `PuloniaRouteRefreshRuleCatalog` |
| `PuloniaCollectionCooldownOverviewViewModel` | `PuloniaRouteCooldownOverviewViewModel` |
| `PuloniaCollectionCooldownMode`、`PuloniaCollectionCooldownRuleSource` | `PuloniaRouteRefreshMode`、`PuloniaRouteRefreshRuleSource` |
| Parameter `collection_cd`, setting item ID `collection.cooldown` | `route_cd`, `route.cooldown` |
| Snapshot field `collection_cooldown` | `refresh_rule` |
| Skip `collection_*` data key in results | `route_*` |
| `PuloniaTaskConfirmedEffect`、`confirmed_effects` | `PuloniaRouteCompletion`、`route_completions` |
| `IPuloniaTaskService.ListLedgerAsync`、`ClearCollectionCooldownAsync`、`LedgerChanged` | `IPuloniaAccountService.ListRouteCompletionsAsync(accountId)`、`ClearRouteCompletionsAsync(accountId, routes)`、`AccountProgressChanged` |
| Reason code `pathing.cooldown_active`, `pathing.cooldown_completed` | Unchanged |
| `PuloniaGenshinAccountProfile.DefaultId`, `PuloniaCollectionCooldown.DefaultScopeIdentity` | Delete |
| `PuloniaTaskRunRecord.VerifiedUid` | Reserved, only has value when specifying an account; add `account_id`, `account_source`, `uid_check` |
| Requested `ServerUtcOffsetMinutes` | Changed to fill in by running account when running starts |
| Requested `AccountId` | Delete. The running account is only determined by the plan settings and the current account of the instance. The continued running is determined by the original running |
| `PuloniaTaskService.Remote`, `PuloniaRemoteExecutionBroker`, `PuloniaRemoteNodeHost` | Delete. In one step, `PuloniaTaskService` of the main instance sends `pulonia.run.*`, and `PuloniaTaskService` of the sub-instance receives and joins the queue |
| `IPuloniaGenshinAccountSwitcher.PrepareAsync` For the default account "read any UID and return" branch | Delete; add read-only, non-keypress `TryReadUidAsync` for UID comparison and account page use |

Added `PuloniaAccountService` (implementation `IPuloniaAccountService`) to the layer, which belongs to the application service layer and is responsible for account directory, instance current account, account occupancy, pre-switch check, UID comparison and account progress reading and writing. Storage is still responsible for `PuloniaTaskStore`, and the account-related part is split into two partials: `PuloniaTaskStore.Accounts` and `PuloniaTaskStore.AccountProgress`. `PuloniaTaskService` Pass `PuloniaAccountService` to determine the operating account, judgment and writing completion record, and no longer directly hold the ledger.

`Bv.Uid` and JS’s `genshin.uid()` do not belong to the Pulonia account, and this design will not be changed.

## 6. Example and execution

### 6.1 Instance key

There are still three types of examples, see [Capability Boundaries of Three Examples](instance-capability-boundaries.md#1-三种实例) for definitions.

| instance | instance key | instance directory |
| --- | --- | --- |
| Master instance | `primary` | `instances/primary` |
| Desktop clone | `child_session` | `instances/child_session` |
| Yunyuanshen instance | `webview:<小写实例名>` | `instances/webview-<小写实例名>` |

Yuanyuanshen instance names follow the existing rules (1 to 32 characters, excluding illegal characters and reserved names), and the instance directory name can be up to 40 characters.

Currently, each Windows user only has one desktop clone at the same time (`WTSGetChildSessionId` only returns a session number), so the instance key of the desktop clone does not have a session number. The session number may change after the clone is rebuilt and is only used for runtime addressing. `PuloniaTaskExecutionTarget` originally distinguished by session number has been deleted along with node-by-node distribution.

### 6.2 Each instance coordinates its own operation

- Complete Pulonia coordinator for each instance: queues, snapshots, determining run account, execution, run status and history. Replaces the status quo of "only the master instance is the coordinator".
- Serial within the same instance, the task lock remains unchanged; parallel between different instances, the same account is occupied by the account to ensure no parallelism.
- The instance running status exists `User/Pulonia/instances/<目录名>/state.json` and is only written by this instance. The content is the cursor of queued requests, active runs, to-be-archived runs, and scheduled triggers that this instance is responsible for; completion records are no longer included.
- Runs submitted by the sub-instance from its own interface, its own timed trigger or command line `--pulonia-run` will be executed in this instance without going through IPC. Each instance runs `PuloniaTaskTriggerHost`: Check the scheduled triggers and processing `--pulonia-run` that this instance is responsible for; only the `PuloniaTaskTriggerHost` of the main instance registers the scheduled hotkey.

### 6.3 One step delivery

The master instance can only be delivered and run in its entirety:

| Operation | Direction | Content |
| --- | --- | --- |
| `pulonia.run.submit` | Main → Sub | Plan ID, plan revision number, execution scope (`target_task_id`) |
| `pulonia.run.cancel` | Main → Sub | Run ID |
| `pulonia.run.changed` | Child → Master | Run ID, status, current node message. Only the runs issued by the main instance are reported |

- The child instance reads the shared plan after receiving `pulonia.run.submit`:
  - If the revision number is inconsistent, it will be rejected and the prompt "The plan has changed, please run again."
  - When the revision numbers are consistent, a snapshot is generated, placed in the queue of this instance, and the running ID is immediately restored.
- The running account is determined by the sub-instance according to 4.4, and the current account of the sub-instance is used.
- "Run on" only lists online child instances.
- Accepted runs by child instances are not canceled when the master instance crashes or loses IPC. During the disconnection period, the main instance page displays these runs as "Connection disconnected, status unknown" and cannot be stopped remotely. It needs to be stopped on the sub-instance interface. After the sub-instance reconnects to the main instance, it will reissue the unfinished running status issued by the main instance. Normal exit of the master instance is still handled as A2.
- One-step delivery is only used for manual running on the main instance interface ("Run in" selects the sub-instance). Neither timing nor hotkeys go through IPC, see 6.4.
- Removed `pulonia.node.start`, `pulonia.node.cancel`, `pulonia.node.finished`, and `PuloniaRemoteExecutionBroker` and `PuloniaRemoteNodeHost`. The dispatch load cap of approximately 900 KB is also no longer required.
- The direction rules remain unchanged: sub-instances cannot deliver operations to the main instance or other sub-instances.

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
    C->>S: 写运行状态与历史（实例目录）
    C-->>P: pulonia.run.changed（只用于显示）
    Note over P,C: 主实例断开不影响 C 的运行
```

### 6.4 Trigger

#### 6.4.1 Will it be triggered repeatedly when multiple instances exist at the same time?

Won't. Triggers are embedded in a shared plan file that is read by all instances, but each timed trigger is only checked by its executing instance:

- Each instance's `PuloniaTaskTriggerHost` checks the timing once every second, and only processes the triggers whose execution instance contains this instance; `instances` empty triggers are only processed by the main instance.
- A (trigger, execution instance) combination has only one checker, which is the execution instance itself. The instance key will not have two processes under the same Windows user at the same time: there is only one main instance and only one desktop clone at the same time. The Yuanshen instance with the same name is guaranteed to run only one by the instance name mutex.
- The triggering cursor exists in `state.json` of the execution instance itself, and the enqueuing and cursor advancement are submitted in the same replacement. After the instance is restarted, pressing the cursor to continue will not replay the processed moment.
- Schedule hotkeys are only registered and executed on the main instance (6.4.3), and will not respond on multiple instances.

When multiple timed triggers expire at the same time:

| Situation | Result |
| --- | --- |
| Different execution instances | Each instance is submitted separately and runs in parallel |
| The execution instance is the same | Enter the queue of the instance in turn and run serially. When busy, it will be processed according to the busy policy of each trigger |
| A trigger selects multiple execution instances | Each execution instance is checked and submitted once, and runs in parallel |

#### 6.4.2 Timing trigger

- The `instances` field of the trigger is a list of execution instance keys. If it is empty, it means that it will only be executed on the main instance. This field is only valid for timed triggers.
- When the plan specifies an account, only one execution instance can be selected because the same account cannot run at the same time.
- When multiple execution instances are selected, press 4.5 before saving to check whether the current accounts of these instances are duplicated.
- When the point is reached, it is submitted locally by the execution instance and enters the queue of this instance without going through IPC. The master instance does not check the timing for the child instance, nor does it deliver it for it.
- The cursor is recorded in `state.json` of the execution instance by (plan, trigger). When a trigger selects A, B, and C, each of the three instances has a cursor and moves forward independently without affecting each other. After the execution instance of the trigger removes this instance, this instance removes its cursor as an orphan.
- Triggers are part of the plan and can be edited from the interface of any instance, including execution instances. Editing a shared plan does not count as cross-instance control: the point of execution is still checked and determined by the executing instance itself.
- When the execution instance is not running, no process checks its timing. After the instance is started, omissions are handled according to its own cursor and compensation triggering rules (`catch_up`, `window_minutes`): the latest compensation run within the allowed delay time is still within the allowed delay time, and the excess is recorded as an omission. It does not change to other instances for execution, and the main instance does not start instances for it.
- When the execution instance has been deleted (for example, the Yuanyuanshen instance is deleted), no instance will check this combination, and the settings page will be triggered to prompt "The execution instance does not exist."
- The busy policy is judged on the queue of this instance: "Busy" means that there are unfinished requests for the same plan in this instance.
- The trigger's `server_time_zone` is only used to interpret Cron and is independent of the account's server time zone. When creating a new trigger, if the account is specified in the plan, the server time zone of the account will be taken by default, otherwise it will default to `UtcPlus8`.
- The awareness of plan modifications follows the existing rules: in this instance, the plan is saved and reread in the next round. In other cases, the plan file modification mark is compared every 30 seconds. Modifying the trigger in another instance takes up to 30 seconds to take effect.
- Trigger states (waiting, committed, missing, etc.) are only in the memory of the executing instance. The trigger setting page displays in real time the parts that this instance is responsible for; for the parts that other instances are responsible for, read the cursors in `state.json` and `online.lock` to display the "last trigger time" and whether they are online.

#### 6.4.3 Scheduling Hotkeys

- The hotkey trigger is only registered in the main instance, and will only be executed in the main instance after being pressed. There is no execution instance option; `instances` is required to be empty when saving.
- Child instances do not register scheduled hotkeys and do not support hotkey triggering. Reason: The Yuanyuanshen instance and the main instance are in the same Windows session. The same key combination can only be registered globally by one process, and the keyboard and mouse monitoring will respond repeatedly in each process; the desktop clone only receives keyboard input when the focus is on the clone window of the main instance.
- When running the plan on the sub-instance, you need to use the sub-instance's own interface, scheduled trigger, or the "Run on" of the main instance.

### 6.5 Execution Record

- The history directory `User/Pulonia/history/<planId>/<runId>.json` is shared by all instances. Each instance only writes its own runs, and the run IDs are not repeated.
- The running records are increased by `instance`, `account_id`, `account_source`, and `uid_check`.
- The execution record page of any instance displays the runs of all instances: completed runs are read from the history directory, queued and running runs are read only `state.json` of each instance. When the page is visible, the modification time of other instances `state.json` and the historical directory are compared every 5 seconds, and only re-read if there are any changes.
- When the run ID is generated, in addition to the running of this instance, it also checks whether there is a file with the same name in the shared history directory. Historical writing follows the principle of "refuse to overwrite when the same run already exists and the content is different", and will not overwrite each other in the event of duplication.
- Stop running: Each instance can only stop the running of its own instance; the master instance can also stop the running of its own.
- The continuation is executed in the instance that initiated the continuation, and the running account is determined according to the continuation rules in 4.4.

## 7. Configuration

| Layers | Content | Location | Who wrote | Concurrent behavior |
| --- | --- | --- | --- | --- |
| General configuration | Screenshots, shortcuts, key positions, game paths, notifications, old function parameters, default server time zone | `User/config.json` | Any instance | Overwritten by late writers, weakly consistent (status quo) |
| Pulonia configuration | Plan, setting plan, plan sequence, account directory | `User/Pulonia/plans`, `profiles`, `accounts.json`, etc. | Any instance | Revision number check, conflict error (current situation) |
| Instance settings | Instance current account | `User/Pulonia/instances/<目录名>/settings.json` | This instance; the main instance can also modify the settings of sub-instances | Atomic replacement, overwritten by the last writer |
| Account progress | Completion records, number of leader rewards | `User/Pulonia/accounts/<ID>/` | Any instance | `.writer.lock` Internal read and rewrite, no update lost |
| Instance running status | Queue, active runs, pending archive runs, cursors of scheduled triggers that this instance is responsible for | `User/Pulonia/instances/<目录名>/state.json` | This instance | Single writer |
| Run history | Ended runs | `User/Pulonia/history/` | The instance that executed the run | Idempotent write by run ID |
| Komakariya records | Inventory, events, snapshots | `User/AccountRecords/<uid>/`, UID list from account directory | Any instance | Komakaraya's own cross-process mutual exclusion (current situation) |
| Instance differences | Yuanyuanshen is fixed to use WGC screenshots, and the desktop clone is fixed to start in 1920×1080 window | Code | — | — |

- **Multiple configurations expressed in plans and settings. ** You can configure one-stop configuration for each account, or you can share a plan and install different setting plans on the node.
- **There is only one copy of the common configuration. ** Do not make multiple configuration files, nor split `config.json` by instance or account. The old one-stop, scheduler and independent task pages read common configurations without distinguishing accounts; use Pulonia instead when you need to distinguish by account. The server time zone of the general configuration is only used as the default value for new accounts, as well as the time zone of old functions and JS `ServerTime`.
- **Do not do "account development configuration". ** It has been discussed before that the fields such as team name should be moved from `config.json` to the account, but this will not be done now: teams, battle strategies, etc. are already shared settings of Pulonia and can be distinguished by plans and settings.
- **The instance current account is the only Pulonia setting saved per instance. ** It describes "who is logged in to this game environment" and does not describe "how to run", so it does not violate the principle of "instance differences are written in the code".
- **Sub-instances will write `User/Pulonia`. ** Conclusion of original Pulonia pending item D15: `.writer.lock` and revision number of account catalog retained.

## 8. Storage layout

```text
User/Pulonia/
├─ plans/  profiles/  plan-order.json  plan-view-state.json   计划与设置方案（不变）
├─ accounts.json                       账户目录
├─ account-images/                     账户标识图片（不变）
├─ accounts/<账户 ID>/
│  ├─ route-completions.json           完成记录
│  ├─ boss-rewards.json                首领领奖次数
│  └─ run.lock                         账户占用（运行期间打开）
├─ instances/<实例目录名>/
│  ├─ settings.json                    实例当前账户
│  ├─ state.json                       实例运行状态（格式版本 7）
│  └─ online.lock                      在线标记（实例运行期间打开）
├─ history/<planId>/<runId>.json       运行历史（所有实例共用）
├─ imports/                            旧配置导入报告
├─ .writer.lock                        跨进程写锁
└─ ScriptResources/                    脚本仓库与任务资源（不变）

User/AccountRecords/<uid>/             狛荷屋记录（格式不变，UID 列表来自账户目录）
```

The root directory no longer has `state.json`, `state.json.bak` and `boss-rewards/`, and old files are not converted (section 11). The running status of the instance is still written to `.bak` according to the existing rules and backed up.

## 9. Interface

### 9.1 Navigation

Pulonia is grouped into: task plan, new one-stop, execution record, account (new). All instances display these four pages.

### 9.2 Title bar account logo

- When there are multiple accounts in the account directory, the title bar of each instance displays "Account: B ▾". Click to change to another account or "Manage Account".
- Not displayed when there is only one account.
- When the current account is "Undetermined", or the latest UID comparison is inconsistent, the logo will be displayed in a prompt color, and the reason will be displayed on hover.

### 9.3 Account page

- **Top: The current account of this instance**, with a drop-down box, which can be modified directly.
- **Left side: Account list. ** Each line displays:
  - Name and UID tail number.
  - As the current account of which instances, such as "main instance, Yunyuanshen·Small A".
  - Whether it is running, such as "Running·Yun Yuanshen·Small A".
  - Whether automatic switching is possible (whether there is login information).
  - Above the list is "New Account": fill in the name, UID and server, the UID can be read from the current game.
- **Right side: Account details, divided into five pages. **
  - Overview: name, UID, server, current account for which instances, last run, and schedule that specified the account (click to jump).
  - Login information: All contents of the existing account management window (collecting or importing pictures, list text, passwords), plus "test switching". Test the switch to obtain the game lease in this instance, switch to the account and verify the UID. After success, change the current account of this instance to this account. This button is unavailable in the Yuanyuanshen instance, and the message "The Yuanyuanshen instance cannot switch accounts."
  - Route CD: The original "Route CD" overview is fixed to the current account. It can be filtered by plan, status, and keywords, and records can be cleared.
  - Leaders receive rewards: the number of times each plan node receives rewards during this reset cycle.
  - Komahaya: Jump to the Komagaya page and select the account. If there is no UID, you will be prompted to fill it in first.
- **Account operation menu**: Change name, adjust order, delete account.
- **Save method**: The account details (name, UID, server, login information) are drafts. Click "Save" and save them once. The revision number check of the original account management window and the order of "save directory first, write credentials later" will be followed. Modifications to the current account in this instance are saved immediately.
- **When there is only one account**, the list is collapsed and the details of "My Account" are directly displayed, and the "Add Account" button is still at the top of the page. Top page description: "No settings are required when there is only one account. When there are multiple accounts, add the account here and select the account currently running for each instance in the title bar."
- The "Manage Account and Login Information" buttons in the original one-stop "More → Account Management" and "Switch Account" panels have been changed to jump to the account page. `PuloniaGenshinAccountsWindow` Delete.

### 9.4 Task planning page and new one-stop page

- Both pages have "Running Account" next to the plan title: follow the current account, or specify an account (only accounts with a UID are listed). It is not displayed when the directory has only one account and is scheduled to follow the current account.
- A one-stop service for specifying accounts, with the "Switch Account" preparation item displayed at the top of the list. Delete "Show account switching steps".
- The main instance displays "Running on" when there are sub-instances online. Change to multiple selection:
  - Each item displays the instance name and current account, such as "Yun Yuanshen·Small A — B", and the account can be modified on the spot.
  - Only one instance can be selected for the plan of a specified account. By default, the current account selected is the instance of this account.
  - You can select multiple instances to follow the plan of the current account, and submit each instance to run once.
  - Press 4.5 to check account duplication before submitting.
- Task Tree CD Marker Press 5.6 Select Account.
- Delete the "Route CD" tab on the mission plan page and change it to the "View Route CD" entry. Jump to the account page and bring the filters of the current plan. "Preview this execution" is retained.

### 9.5 Trigger settings

- Delete the "Account Parameter Information" drop-down box and the one-stop "Run Account" description of the ordinary plan.
- Timing trigger adds "Execution Instance", multiple selection: main instance, desktop clone, and each created Yuanshin instance (all instance names are listed, no online requirement is required). Changes to single selection when the plan specifies an account. Description text: "When the point is reached, the execution instance will check and run it by itself. The instance needs to be open; if it is not open, it will be processed according to the supplementary triggering rules after startup."
- The hotkey trigger does not display "Execution instance", and the description text: "Scheduled hotkeys only take effect in the main instance."
- When multiple execution instances are selected, press 4.5 before saving to check whether the current account is duplicated.
- When the plan specifies an account, the execution instance is Yuanyuanshen, and the current account of the Yuanyuanshen instance is not this account, it will prompt before saving: "The Yuanyuanshen instance cannot switch accounts, and the instance needs to be logged in to B at the end."
- The trigger status is displayed separately by execution instance: the part responsible for this instance displays the real-time status (submitted, merged, missing, etc.); other instances only display the last processing time of the cursor record and whether it is online, for example, "Yun Yuanshen · Trumpet A: online, processed until 04:30; Yunyuan Shen · Trumpet B: not running." The cursor will move forward during submission, merge and omission, so it cannot be seen from other instances whether the operation was actually submitted at that time. It depends on the execution record.

### 9.6 Execution record page

- Added "Instance" and "Account" columns to the list. Hide the account column when there is only one account; hide the instance column when there are no running records of sub-instances. Runs with inconsistent UID comparisons are highlighted with a prompt color.
- The "Route CD" tab has been deleted, and the route CD can be viewed on the account page.
- The "Running Information" of the details displays the execution instance and running account, such as "B · The current account of this instance · The UID is consistent" "C · Plan specified · Verified UID" "A · The current account of this instance · The last number read in the game is 2222".

### 9.7 Instance list of main instance title bar

In addition to the name of each online sub-instance, the current account and running plan name are displayed. The current account can be modified here.

### 9.8 Create a new Yunyuanshen instance

When there are multiple accounts in the account directory, a "Current Account" drop-down box is added to the new window, and the first account in the account list is defaulted.

### 9.9 Komaharaya page

Modified according to 4.9: The UID drop-down box is changed to the account list, "Add UID" is changed to "Manage Account", and the menu item for deleting UID is moved to the account page.

## 10. Scene

### Case 1: Only one account, used in three environments in turn

Prerequisite: The account directory only has "My Account" and no UID is filled in. It is the current account for all instances by default.

1. Manually run the scheduled "Daily Collection" on the master instance on Day 1 (following the current account). The running account is "My Account" and does not have a UID, so there is no comparison. A successful route writes its completion record.
2. Open the desktop clone that night, log in to the same account in the clone, and run "Daily Collection" on the clone's interface. The running account is still "My Account" and has been skipped directly on the CD route.
3. On the third day, create a new Yuanyuanshin instance "Small A", log in to the same account and run it. The process is the same as step 2.

Result: The user has not touched the account settings from beginning to end, and the account selection cannot be seen on the interface; the three instances share a completion record, and the execution record can see which instance is executed each time. The user later fills in the UID on the account page, and it will be compared when the operation starts.

### Case 2: There is only one account, but it is running on two instances at the same time.

The master instance is running using "My Account"; the user is running the plan on the Yuanshen instance.

- Yun Yuanshen's operation failed to obtain account occupation and entered pending processing: "The account "My Account" is running on the main instance. When multiple instances are running at the same time, please set a different current account for each instance."
- If it is delivered from the main instance to Yuanyuanshen, a prompt will be displayed before submission and no request will be issued.
- The same account cannot be logged in at two places at the same time, so it is refused to run here instead of waiting in line.

### Case 3: The master instance sends the same plan to three Yuanshen at the same time

premise:

- Yun Yuanshen A, B, and C have logged into three different game accounts respectively.
- The account directory only has "My Account", which is the current account of the three instances.
- Schedule "Daily Order" to follow the current account.

process:

1. The user selects a plan on the main instance, selects A, B, and C for "Run on" and clicks Run.
2. The pre-submit check found that the current accounts of the three instances are the same, and a prompt pops up: "When multiple instances are running at the same time, each instance requires a different current account." The prompt lists A, B, C and their respective account drop-down boxes, as well as the "Add Account" button.
3. The user adds two accounts "B" and "C" and fills in the UID. Set A, B, and C as my account, B, and C respectively, and submit after confirmation.
4. The master instance issues `pulonia.run.submit` three times. The three instances each generate snapshots, put them into their own queues, and execute them in parallel. The UIDs are compared at each start; the completion records of the three accounts are saved separately.
5. The main instance displays the status of the three runs; the main instance is disconnected at this time, and the three runs are completed as usual.

This is the first time the user needs to distinguish between accounts. After that, each instance remembers its current account and does not need to set it up again.

### Case 4: One-stop service for each account, executed in their respective instances

premise:

- Accounts A, B, and C have all filled in the UID, and the three one-stop services specify A, B, and C respectively.
- The current account of the main instance is A, the desktop clone is B, and Yuanyuanshen B is C.

process:

1. The user clicks "Run" three times in sequence on the main instance. "Run on" selects the instance that matches the current account by default.
2. "A's one-stop service" is executed locally; "B's one-stop service" is sent to the desktop clone in one step; "C's one-stop service" is sent to Yunyuan Shen B in one step.
3. Each instance reads the UID during deployment, which is consistent with the target and does not require switching. Three runs in parallel.

Misoperation: The user changed "C's one-stop service" to be sent to Yunyuan Shen A, and A's current account is B. Before submission, the interface prompts: "The current account of Yuanshen A is B, and the Yuanshen instance cannot be switched to C." When the user insists on submitting, the UID read by A at the start is not C, and cannot be switched, and the operation is pending.

### Case 5: Three accounts are played manually in three environments, and the main instance wants to run B’s one-stop service

Prerequisite: The main instance plays A locally, the desktop clone plays B, and Yunyuanshen plays C. The current accounts of the three instances are set to A, B, and C respectively.

Process: The user runs "B's one-stop service" locally on the main instance (specify B).

- The UID read by the main instance at the start is A and needs to be switched to B.
- Before switching, it was found that the desktop clone is online and the current account is B. The prompt: "B is the current account of the desktop clone. Switching will push it offline."
- Users can choose "Change to run on desktop clone" (one-step delivery), or they can choose "Switch anyway". After choosing to switch anyway and verifying successfully, the current account of the main instance is changed to B; the settings of the desktop clone remain unchanged, and it will prompt for inconsistency the next time it runs the deployment and compares the UID.

Other notes: Real-time triggers such as automatic pickup use common configurations, and the three settings are consistent. When the three numbers require different teams, they are expressed through their respective plans or settings.

### Case 6: Each of the three numbers runs a train at regular times every day.

Prerequisite: The three one-stop services all have a 04:30 timing. The execution instances are the main instance, desktop clone and Yuanyuan Shen B. The current accounts of the three instances are consistent with the plan.

1. After reaching the point, the three instances each check the triggers they are responsible for: the main instance submits A's plan, the desktop clone submits B's plan, and Yun Yuanshen B submits C's plan. Three runs in parallel, none going through IPC. Each instance can read three plans, but only the one containing its own execution instance will be processed and will not be triggered repeatedly.
2. When Yun Yuanshen B was not running at 04:30, no one checked C’s plan at this moment. After the user opens B at 06:00, B presses its own cursor and finds the omission at 04:30. If it is still within the allowed delay time (default 360 minutes), it will make up for it once; when it exceeds, it will be recorded as an omission. Do not change to other instances for execution.
3. The crash of the main instance does not affect the timing of Yunshen B. The desktop clone relies on the window of the main instance, and its timing stops when the clone session is logged out.

### Case 6b: Want to use hotkeys to run on Yuanyuanshen instance

The user wishes to press a hotkey to have Yun Yuanshen A run a "daily commission". Schedule hotkeys only take effect on the master instance, and hotkey triggers have no execution instance option. Possible methods: Click Run directly on the Yuanyuanshen A interface, add a scheduled trigger with execution instance A as the plan, or use "Run on" to select A on the main instance.

### Case 7: A trigger runs on multiple Yuanshen at the same time

Premise: The planned "daily commission" (following the current account) has a timing of 04:30. The execution instance has Yunyuanshen A, B, and C selected, and the current accounts of the three are A, B, and C respectively.

1. When saving the trigger, check that the current accounts of the three instances are not duplicated and pass.
2. 04:30 A, B, and C each check this trigger and submit it once each. The three runs are in parallel; each instance only moves forward its own cursor `state.json`.
3. When C is not running at the time, A and B are not affected; after C is started, it will be processed according to the cursor and supplementary triggering rules.
4. At the same time, there is also "A's one-stop" timing, and the execution instance is A: both it and the "daily commission" enter A's queue and run in sequence.
5. The main instance and other instances will not handle this trigger because they do not exist in the executing instance.

### Case 8: One instance switches multiple accounts in sequence

The main instance runs the one-stop process of A, B, and C in sequence, and all three accounts have designated accounts, and all three accounts have login information.

- This instance queue is serial. Read the UID for each running deployment: switch if it is not the target, verify the UID after switching, and overwrite the current account of the instance if successful.
- After the first run is switched to A, the subsequent runs following the current account will be executed for A.
- When the switch fails, the run enters pending processing, and the current account of the instance is changed to "Undetermined". Subsequent runs following the current account also enter pending processing until the user reselects it.

### Case 9: Account change environment

A usually runs locally on the main instance. During the business trip, let Yunyuanshen B log in to A to run.

- The user changes the current account of Yun Yuanshen B to A. After the plan running in B is completed, the progress of the local machine is recorded.
- When the user forgets to change it, B reads A's UID at the beginning, which is inconsistent with B's current account. The current account can be changed to A's with one click in the notification.
- Since Yunyuanshen cannot switch accounts, "A's Dragon" needs to select Yunyuanshen B in the "Run on" or trigger execution instance.

### Case 10: Run directly on the child instance

Users run plans in Yuanyuanshen A's own interface.

- It does not run through IPC and can run even when the main instance is not online.
- The running status is written in the instance directory of A, the history is written in the shared directory, and the execution record page of the main instance can also be seen.
- The master instance then delivers the run to A, and the delivered run is queued in A's queue. When A's own scheduled trigger expires, it will be processed according to the busy policy.

### Case 11: From one account to multiple

The user has registered a new account and manually logs in to the new account on this machine.

1. Add the account "small number" on the account page, click "Read from current game" and fill in the UID. After the addition, the title bar begins to display the account logo, and the current account of the main instance is changed to "small number".
2. The progress of subsequent runs will be recorded under the name of “Small Account” and separated from “My Account”.
3. If the user forgets to change the current account, an inconsistency will be prompted when running the deployment comparison UID (provided that the UID is also filled in "My Account"), which can be modified with one click. Completed records that have been recorded in error can be cleared on the account page.
4. If you want BetterGI to switch automatically, fill in the login information for the account, and then change the plan to the designated account.

### Case 12: Clear records while other instances are running

The desktop clone is running as B; the user clears the completion record of a certain route of B on the account page of the main instance. Clearing the read and write within `.writer.lock` will not overwrite other records just written by the desktop clone. The desktop clone finds that the file has changed before the next map tracking node determines the CD and re-reads it.

### Case 13: Check the inventory of small size at Kogaya

The account directory contains two accounts, A and B, both of which have UIDs filled in. The user opens Koga House, and the UID drop-down box lists "A (UID...)" and "B (UID...)". The current account of this instance is selected by default. When the user imports a swap file whose UID is not in the account directory, the account "account tail number 5678" will be automatically created after confirmation and then imported.

## 11. Migration

No data migration is performed. Pulonia has not yet been released. The old data during the development period will be directly deleted and rebuilt. The program can only read and write the new format of this article:

- `state.json`, `state.json.bak`, `boss-rewards/` and `history/` of the old format under `User/Pulonia` will not be converted. When reading an old format file, an error will be reported according to the existing rules (the format version is not supported), and the corresponding file will be deleted.
- Current format version: Plan 4, Account Directory 2, Instance Settings 1, Instance Running Status 7, Completion Record and Number of Leader Rewards 1 each.
- The data format of Komagaya `User/AccountRecords/<uid>/` remains unchanged, but the UID list only comes from the account directory: to continue viewing the records of a certain UID, create a new account with the UID on the account page, or follow the prompts to create an account when importing.

## 12. Documents that have been synchronized and modified

The following documents have been rewritten according to this design, and the implementation status has been updated simultaneously after the code is implemented:

| Documentation | Modify content |
| --- | --- |
| [CONTEXT.md](../../CONTEXT.md) | Account, instance, route CD related terms; sub-instances can schedule tasks by themselves |
| [pulonia/requirements.md](pulonia/requirements.md) | US-11, new US-13, boundary classification, complex rule table |
| [pulonia/README.md](pulonia/README.md) | Layering, core objects, main process, key constraints |
| [pulonia/accounts.md](pulonia/accounts.md) | Rewritten as per Section 4 |
| [pulonia/results-and-storage.md](pulonia/results-and-storage.md) | Route CD accounts and keys, completion records, instance running status, file organization |
| [pulonia/execution.md](pulonia/execution.md) | Queue, account preparation, one-step delivery, continuation, C# interface |
| [pulonia/scheduling.md](pulonia/scheduling.md) | The timing is checked by each execution instance itself, the cursor exists in the execution instance, the scheduled hotkey is only in the main instance, and the instructions for repeated triggering |
| [pulonia/model.md](pulonia/model.md) | Scheduled `account_id`, snapshot fields |
| [pulonia/user-interface.md](pulonia/user-interface.md) | Account page, Run account, Run on, Trigger settings, Route CD location |
| [pulonia/roadmap.md](pulonia/roadmap.md) | New steps and conclusions of D5, D15, D19 |
| [pulonia/identifiers-and-paths.md](pulonia/identifiers-and-paths.md) | New directories and files |
| [pulonia/migration.md](pulonia/migration.md) | Note that old data will not be migrated during this transformation |
| [pulonia/proposals/](pulonia/proposals/) | `cooldown-visibility.md`, `shared-settings.md`, `resin-plan.md` Add description of naming and storage changes at the top, the text remains unchanged |
| [instance-capability-boundaries.md](instance-capability-boundaries.md) | Principles, Capability Summary, Execution, Configuration, Interface, Timing, IPC Operations, To-Do |
| [multi-instance-ipc.md](multi-instance-ipc.md) | `pulonia.run.*`, disconnection semantics; trigger does not go through IPC |
| [account-records-memo.md](account-records-memo.md) | Added "UID List Source" section |
| [task-contract.md](task-contract.md), [game-runtime.md](game-runtime.md), [task-context-removal.md](task-context-removal.md) | Sentences that individually mention the ledger or split the configuration by instance |

## 13. Implementation sequence

1. **Account Basics**:
   - New rules for account directory (non-duplicate names, required UID for new accounts, server fields) and current account settings for instances.
   - Press 4.4 when running to confirm the running account, UID comparison and prompts; write `account_id`, `account_source`, `uid_check` in the running record.
   - Account page homepage (list, details, new addition, name change, login information, test switch, read UID from current game) and title bar account logo.
2. **Account Progress**:
   - The completion record and number of leader prizes are moved to the account directory, press the running account to read and write, press 5.7 to change the name, and change the time zone to get the server running the account.
   - Interface CD mark press 5.6 to select account.
   - After this step, `state.json` no longer contains progress and is a prerequisite for step 3.
3. **Komagaya Access Account Directory** (4.9).
4. **Instance running status split**: changed to `instances/<目录名>/state.json`, the child instance becomes the coordinator and accepts local submissions.
5. **One-step delivery**: `pulonia.run.*` replaces `pulonia.node.*`; "Run on" is changed to multiple selections; the execution record page displays the running of all instances.
6. **Account occupation and pre-switch check**: `run.lock`, `online.lock`, and account duplication prompt before submission. Steps 4 and 5 must be available at the same time after enabling parallelism.
7. **Trigger execution instance**: Timing trigger multi-select execution instance, each instance's `PuloniaTaskTriggerHost` checks the timing responsible for this instance, the cursor exists in this instance's `state.json`; the plan hotkey is only registered and executed in the main instance.

Steps 1 to 3 only involve the main instance and can be accepted first; steps 4 to 7 also accept sub-instances and parallelism.

Implementation status: All 7 steps have been implemented on 2026-11-01. Please see Section 15 for implementation key points and remaining issues.

## 14. Decided

2026-10-31 User confirmation: A1, A2, A6-A9 are all implemented as recommended. There are currently no pending items for this design.

| Number | Question | Conclusion |
| --- | --- | --- |
| A1 | Whether the instance key of the desktop clone does not contain a session number | No. Currently, each user only has one desktop clone at the same time; add names when multiple are supported in the future |
| A2 | Can only the main instance be shut down while the sub-instance is running? | Keep it prohibited. The desktop clone relies on the window of the main instance. Exiting the main instance will log out the clone session |
| A3 | When the timing expires, the Yuanshen instance goes offline. Should the main instance automatically start it? | No longer needed: The main instance does not check the timing for the sub-instance, nor does it start the offline instance; after the instance is started, it will handle it according to the supplementary triggering rules |
| A4 | Whether the account of multiple servers determines the time zone according to the account | The account increases by `server_time_zone`, and the route CD is calculated according to the server running the account |
| A5 | Is the UID list of Kogaya changed to read the account directory | Changed to read, Kogaya no longer maintains its own UID list |
| A6 | Whether Miyoushe cookies should be used as account attributes | Not yet |
| A7 | When there is an account occupation conflict, should the queued run wait for the other party to finish | No waiting, directly enter the pending process and prompt to set a different current account |
| A8 | After automatic switching fails, should the current account of the instance be changed to "Undetermined" or retain the original value | Change to "Undetermined" to avoid recording subsequent runs to the account before logging out |
| A9 | How to execute continuous running batches (Pulonia step 10.2) under multiple instances | Only one execution instance is selected for a batch, and members run in sequence within the instance, switching accounts as needed; create multiple batches when multiple instances are needed |
| A10 | Who checks the triggers of multiple instances | Scheduled triggers are checked by each execution instance itself without going through IPC; scheduled hotkeys are only registered and executed in the main instance, and sub-instances do not support hotkey triggering |
| A11 | Whether old data will be migrated | No migration. The function has not been released, and the old data will be deleted directly (Section 11) |

## 15. Implementation records

2026-10 will be implemented in the `refactor/20260930` branch. Steps 1-7 are submitted in `6f5d725b1`. After that, the omissions will be filled in according to this article one by one. Main code location (relative to `BetterGenshinImpact/`):

| Steps | Implementation points |
| --- | --- |
| 1 Account Basics | `Pulonia/Services/PuloniaAccountService.cs` (account directory, instance current account, UID comparison result); `PuloniaTaskService.Accounts.cs` (determine the running account when running starts); Account page `View/Pages/PuloniaAccountsPage.xaml`; Title bar logo `ViewModel/MainWindowViewModel.Accounts.cs` |
| 2 Account Progress | `PuloniaTaskStore.AccountProgress.cs` (`route-completions.json`, `boss-rewards.json`); `PuloniaTaskService.RouteCooldown.cs`; “CD by Account” on the mission planning page and run preview window; “Route CD” and “Leader Receives Prize” tab on the account page |
| 3 Komakariya | Extension point `Pulonia/Services/IPuloniaAccountDataHandler.cs`, Komakariya implements `Service/AccountRecords/AccountRecordsAccountDataHandler.cs`; the data directory is renamed when the UID is modified, rejected when the new UID already has data or the UID with data is cleared, and Komakariya records are deleted when the account is deleted |
| 4 Instance running status | `PuloniaTaskStore.Instances.cs` (`instances/<目录名>/state.json`, single writer, do not take `.writer.lock`); all instances are coordinators; `.writer.lock` will retry for a short time when occupied, and the total wait will not exceed 10 seconds; check the shared history directory when generating the running ID |
| 5 One-step delivery | `Pulonia/Remote/PuloniaRunDispatcher.cs` (main instance), `PuloniaRunDispatchHost.cs` (sub-instance), `Service/Instance/MessageHandlers/PuloniaRunMessageHandler.cs`; Cancel is issued only without waiting (`IPuloniaTaskService.RequestCancelAsync`); "Run on" component `ViewModel/Pages/Pulonia/PuloniaRunTargetsViewModel.cs`; Execution records are merged across instances `Pulonia/Services/PuloniaRunOverview.cs` |
| 6 Occupancy and checking | `PuloniaTaskStore.Locks.cs` (`run.lock`, `online.lock`), `PuloniaInstancePresence.cs`; check before switching and request field `allow_displace_online_instance` (valid only for source `ui`); check before submission `ViewModel/Pages/Pulonia/PuloniaRunTargetCheck.cs` |
| 7 Trigger execution instances | Trigger fields `instances` and `PuloniaTaskTrigger.IsScheduledOn`; `PuloniaTaskService.Scheduling.cs` only handles the timing that this instance is responsible for; `PuloniaTaskTriggerHost` Runs the scheduling loop on all instances, and only registers the plan hotkey in the main instance; triggers the execution instance option set by `PuloniaTriggerInstanceCatalog.cs` |

Contents to be completed after verification:

- 4.3 Yuanyuanshen instance runs the plan of the specified account: no button is pressed, only the UID is read; if it is consistent with the running account, it will run as usual, if it is inconsistent, it will enter pending processing (`PuloniaGenshinAccountSwitcher.PrepareAsync`).
- 4.4 UID inconsistent prompt: A prompt card is displayed at the top of the content area of ​​the main window and remains displayed until it is closed; when there is an account corresponding to the read UID in the directory, a "Change current account to B" button (`MainWindowViewModel.Accounts.cs`, `View/MainWindow.xaml`) is displayed.
- 9.3 Account page overview: Displays the last plan run and the account specified. Click the plan to jump to the task planning page or the new one-stop page (`PuloniaAccountsPageViewModel.Overview.cs`, `PuloniaPlanEditingSession.RequestOpenPlan`). Before deleting the account, list the completion records, leader reward records, credentials, account pictures, and Komagaya records that will actually be deleted (`IPuloniaAccountService.DescribeAccountRemovalAsync`).
- 9.6 Execution record: During the connection disconnection period, the execution record issued by the master instance displays "Connection disconnected, status unknown"; if the UID is inconsistent, only the last number of the UID read is displayed.

Differences from design:

- "Modify the current account of each instance directly in the prompt" of 4.5 and 9.4: When a problem is found in the pre-submit check, a pop-up description appears. The user selects "No" and then expands "Run on", where the current account of each instance is modified on the spot. There is no separate dialog box with account editing.
- 9.5 Status of other execution instances in trigger settings is read every 10 seconds (online markers with cursors in `state.json`), not real-time.

Unit tests are at `Test/BetterGenshinImpact.UnitTest/Pulonia/`. Tests in steps 6 and 7: `PuloniaAccountCoordinationTests` (account occupancy and online marking, occupancy prevention and deletion, the same account cannot run on two instances at the same time, offline confirmation, check rules before submission) and `PuloniaTriggerInstanceTests` (timed execution instances, hotkey restrictions, each instance cursor, instance directory name conversion).

Remaining issues:

- The interface is only compiled and verified without running the main program for inspection; there is no unit test for the interface class.
- The plan for the Yunshen instance to run the specified account relies on the real game window to read the UID, and there is no unit test.
- Pulonia pending items D6, D7 are still pending.
