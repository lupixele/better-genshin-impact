#Pulonia: Multiple Accounts

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

Multiple accounts determine "for whom to execute", corresponding to US-11. 2026-10-24 Removed from the original `scheduling-and-managed.md`, the original text can be found in [Archive](archive/scheduling-and-managed.md); 2026-10-31 Rewritten according to Section 4 of the overall design. Automatic switching only supports the local PC official server window (main instance and desktop clone), and the number cutter follows the implementation of step 10.1 of the roadmap. See [Overall Design Section 13](../instance-account-model.md#13-实施顺序) for the implementation sequence.

Implementation status: Rewritten according to [Instance, Account and Route CD Overall Design](../instance-account-model.md), the code has been implemented on 2026-11-01 and is pending user acceptance. See [Overall Design Section 15](../instance-account-model.md#15-实施记录) for implementation location, differences from design, and remaining issues.

## Model

A run is determined by three things: the plan determines what to do, the account determines who to do it for, and the instance determines where to do it. The account belongs to Pulonia: the account directory, completion records, and number of times the leader has received rewards all exist under `User/Pulonia` and are read and written by Pulonia’s storage layer.

| Concept | Meaning |
| --- | --- |
| Account | A Genshin Impact game account, distinguished by account ID, displayed as the name given to the user, with UID and server. It is also an account without login information |
| My Account | The account that comes with the account directory initially; there is at most one account in the directory that does not need to fill in the UID, and that is it |
| The current account of the instance | The value set by the user for the instance: which account the game of this instance is currently logged into |
| Run Account Settings | Scheduled `account_id`: Follow current account (default, don't switch), or specify account (switch if necessary) |
| Running account | The account for which a run is actually executed. Determine when the run starts and write the run record |
| UID verification | The operation of the specified account reads the UID in the game before and after switching, and it must be consistent with the target account, otherwise the business node will not be executed |
| UID comparison | Read the UID at the beginning of a run following the current account and compare it with the current account. Inconsistency only prompts and runs as usual |
| Account occupation | The same account can only be occupied by one run at the same time, no matter which instance |
| Account Progress | Execution facts that only belong to a certain account: completion records and number of times the leader has received rewards. Not entering plans and snapshots |

See [Overall Design Section 2](../instance-account-model.md#2-术语) for full terminology and deactivation.

- Progress follows the account. The same account is used to run on the main instance today and on Yunyuanshen tomorrow, using the same completion record.
- Configuration is not split by account. When settings need to be differentiated by account, use different plans or settings to express them.
- Multiple instances can be run simultaneously for different accounts. The same account cannot be used in parallel and is guaranteed by [Account occupied](#账户占用).

## Account information

Account directory `User/Pulonia/accounts.json` Save `PuloniaGenshinAccountSettings`: `revision` (check for conflicts when saving) and account list. The directory has at least one account, and "My Account" is automatically created when you use it for the first time. Default accounts `default` and `multi_account_enabled` (original "Show account switching steps" interface preference) have been deleted.

Per account `PuloniaGenshinAccountProfile`:

| Field | Description |
| --- | --- |
| `id` | `acc_` plus 16 digits |
| `name` | Required, no duplicates in the directory |
| `uid` | Complete 9 to 10 digits, no duplicates in the directory. New account must be filled in; only "My Account" can be left blank |
| `server_time_zone` | Server time zone, the value is the same as the trigger: `UtcPlus8` (Chinese server, Asian server, Hong Kong, Macao and Taiwan), `Europe` (European server), `America` (US server). When adding an account, the server time zone in the general configuration is taken by default |
| `login_mode` | `Automatic`, `Image`, `ListText`, `Password`; `Automatic` Try pictures, list text, and password as backup (delete `LoginMode` pending D6) |
| `image_path` | The account identification picture relative to `User/Pulonia` is only allowed to be located at `account-images/` |
| `list_text` | Account list OCR matching text |
| `credential_reference` | Windows credential target name; only `Automatic` and `Password` are reserved |

`login_mode`, `image_path`, `list_text`, and `credential_reference` are collectively called login information and are all optional. Only fill this out if you want BetterGI to automatically switch to this account.

- How to fill in the UID: Manual input, or click "Read from current game" on the account page (requires this example game to stop on the main interface).
- List order can be adjusted.
- When the UID is modified, the data directory of the account in Kogaya will be renamed accordingly; modification will be refused if the new UID already contains Kogaya data.
- When deleting an account, its account progress, credentials, account pictures that are no longer referenced, and Koga House records will also be deleted. List these data and confirm before deletion. Deletion is refused under the following circumstances:
  - There are still plans to designate the account. Even if there are plan files that cannot be read, they will be rejected because it cannot be confirmed whether they are referenced.
  - It is the current account of an instance. These instances need to be changed to other accounts first.
  - The account is currently occupied.

### My account

- Automatically created when used for the first time and placed first in the list. Users with only one account can always use it without any settings.
- You can leave UID blank for at most one account in the directory. The initial "My Account" is this account. Without a UID, it cannot be assigned to a plan, does not perform a UID comparison, and does not appear in Komaharaya. After filling in these functions are automatically available. A filled UID can only be cleared if there are no other accounts that are missing the UID and there are no plans to assign it.
- Name changes, order adjustments or deletions are handled as ordinary accounts, with no other special identities.
- It's a regular account, not an alias for "any account currently logged in" like the old "default account". Progress is only recorded in its own name.

### Credentials

- The password only exists in Windows Credential Manager, and the target name is fixed by account: `BetterGenshinImpact.Pulonia.Account.<账户ID>`; the same entry will be overwritten when changing the password.
- Managed by storage layer `PuloniaTaskStore.SaveAccountSettingsAsync`: first save `accounts.json` permanently, then write the credentials filled in this time after success, and then delete the old credentials that are no longer referenced by the directory. If directory saving fails, no credentials will be touched and no orphan entries will be left; if writing of credentials fails, you will be prompted to refill them.
- When the account is deleted, or the login method is changed to pictures or list text, delete the old credentials after saving.
- Running a snapshot only logs the credential target name. Queued or continued runs read the **current** credentials when logging in: after changing the password, the old run uses the new password; after the credentials are deleted, the old run can no longer log in with the password.

### Account picture

- Create a new `account-images/<账户ID>-<yyyyMMdd-HHmmss>.png` every time you import or collect, append `-2`, `-3` with the same name in the same second, create it exclusively and never overwrite it.
- Because the file will not be overwritten, running the snapshot only records `image_path` to fix the image content, without freezing the image version or checking fingerprints before running. The user's manual modification of the pictures on the disk is a scenario that is not processed.
- When deleting the account, pictures that are no longer referenced will also be deleted; old pictures that were replaced while the account is still there will not be cleared yet.
- Imported images are processed as 1080p account logo cropped images. For other resolutions, priority is given to "Collect current account images".

## Current account of the instance

- Each instance saves one setting: which account the game of this instance is currently logged into. Among the `current_account_id` that exists in `User/Pulonia/instances/<目录名>/settings.json`, the value `null` means "undetermined". The instance directory name is shown in [Overall Design Section 6.1](../instance-account-model.md#61-实例键).
- This is the only Pulonia setting saved on a per-instance basis. It describes "who is logged into this game environment" and does not enter plans and snapshots.
- Initial value:
  - When the instance is used for the first time, the first account in the account list is taken. Users with only one account are called "My Account" and never need to be modified.
  - When creating a new Yuanyuanshin instance, if there are multiple accounts in the directory, select the first one in the new window by default.
- Modify entry:
  - The account logo in the title bar of this instance, and at the top of the account page.
  - In the prompt of inconsistent UID comparison, you can change it to the account corresponding to the read UID (if there is one in the directory) with one click.
  - The main instance can also modify the current account of the sub-instance in the title bar instance list and "Run on". The settings are shared files and do not go through IPC.
- Modifications are saved immediately, replaced atomically, and overwritten by later writers. Running tasks are not affected and will take effect when the next run starts.
- BetterGI overrides this setting itself only in two cases:
  - After the specified account is switched and verified successfully, it is changed to the target account.
  - When the switch fails midway (for example, logged out, stuck at the login interface), it will be changed to "Undetermined". Subsequent operations following the current account will enter pending processing until the user selects again.

## Run account settings

Both ordinary plans and one-stop plans use the same plan field `account_id`:

| `account_id` | Interface display | Meaning |
| --- | --- | --- |
| Empty (default) | Follow the current account | Do not switch, execute for the current account of the instance |
| `acc_…` | Specified account: B | Executed for B. When the person logged in in the game is not B, it will automatically switch to B first |

- Replaced `accounts` with single value, supported by both plans. See [Model and Configuration](model.md#计划-puloniataskplan) for fields.
- Only accounts with UID filled in can be specified, because switching and verification must find the target by UID.
- Scheduled, hotkey, manual running and master instance delivery all use planned settings. The trigger no longer has `account_id` and cannot override the scheduled settings.
- Plans without game nodes (Shell, C# only) are not sure about the running account.

## Determine the running account when running starts

When running game nodes, determine the running account before executing the first node. The current account of the instance reads the latest settings at this time, rather than at submission: the previous run in the queue switches accounts, and subsequent runs with the current account are executed for the switched account.

### Follow the current account and UID comparison

1. The running account is the current account of the instance. When the current account is "Undetermined", the operation enters pending processing, prompting you to set the current account of this instance first.
2. Get [Account Occupied](#账户占用).
3. UID comparison: The current account has filled in the UID, and when the game stops on the main interface, read the UID. Just take a screenshot, no keystrokes, about 3 seconds at most.

| Comparison results | Processing | `uid_check` |
| --- | --- | --- |
| Consistent | Recorded as "UID consistent" | `matched` |
| Inconsistent | Continue running after the prompt, and the progress will still be recorded under the current account name of the instance | `mismatched`, and the read UID will be recorded |
| Unable to read (not in the main interface or recognition failed) | Recorded as "unmatched", no prompt | `skipped` |
| The current account has no UID | Not read, recorded as "unmatched" | `skipped` |

Tips for inconsistencies:

- Mask log output warning, this instance pops up a notification: "The current account of this instance is A (UID tail number 1111), and the tail number is 2222 in the game. This time, the progress is still recorded according to A."
- When there is an account with UID 2222 in the directory, the notification will have a "Change current account to B" button, and the modification will take effect from the next run.
- The warning and read UID are written in the running record, and the execution record list is marked with a prompt color for this run.
- The account logo in the title bar displays a prompt color until the current account is modified or the next comparison is consistent.

Running following the current account is only compared once at the beginning, and the UID is no longer read during node execution. The comparison only prompts and does not block, so:

- Users with only one account will never be blocked even if they never fill in the UID.
- Missions started from special interfaces such as Seven Saints Summoning Game cannot read the UID at the beginning and will run as usual.
- When the user manually changes the account in the game but does not modify the current account of the instance, the running progress will still be recorded according to the set account. When the UID is filled in for the account and the startup is on the main interface, the user will receive a prompt; otherwise BetterGI will not be able to discover it. Mistaken completion records can be cleared on the account page.

### Specify account

First obtain the occupation of the target account, then press [Account preparation and UID verification](#账户准备与-uid-核验) to switch and verify. After successful verification, change the current account of the instance to the target account, and then execute the business node.

### Accounts in running records

| Field | Content |
| --- | --- |
| `account_id` | Running Account |
| `account_source` | `instance_current` (instance current account) or `specified` (plan specified) |
| `verified_uid` | When specifying an account, it is the verified UID; when following the current account, it is empty |
| `uid_check` | `matched`, `mismatched` or `skipped` when following the current account; empty when specifying an account |

The server offset is also written into the running record according to the server of the running account at this time, see [Account and Route CD](#账户与路线-cd).

### Continue running

The continued running uses the original running account:

- The original operation is for a designated account, and the original `verified_uid` is verified according to the rules of the designated account.
- The original running account follows the current account. It is required that the current account of this instance is the same as the original running account. If they are different, you will be prompted to modify them first; if they are the same, do the UID comparison as usual.

### Who is responsible for the correctness of the account?

The boundary that must be dealt with in [Pulonia demand](requirements.md#边界分级) "may be executed on the wrong account" is divided into two types:

- Designated account: BetterGI is responsible for strictly verifying the UID after switching, and will not execute it if it fails.
- Follow the current account: The user is responsible for ensuring that the current account of the instance is consistent with the game. BetterGI compares the UID and prompts, but there is no guarantee.

| Scenario | Read UID | When inconsistent |
| --- | --- | --- |
| Specify account: before switching | Read after returning to the main interface | Switch; enter pending processing if switching is not possible |
| Specify account: after switching, when the node starts | Read | Enter to be processed, do not execute the business node |
| Follow the current account: start running | Only read in the main interface, no keys | Prompt, continue running |
| Follow the current account: Node is executing | Not reading | — |
| Account page "Read from current game" | Only read in the main interface | — |

## Account preparation and UID verification

It is only used for the operation of designated accounts, and is applicable to both ordinary plans and one-stop plans. Account preparation is a service-level pre-phase (`PuloniaTaskService.PrepareGenshinAccountAsync`), not a task tree node; it is executed when the plan contains enabled game nodes.

1. Obtain the [Account Occupancy](#账户占用) of the target account; if the acquisition fails, it will directly enter the pending process without switching, so as to avoid discovering that the target account is running elsewhere after switching. Then obtain the game task lease; failure to obtain the lease will be treated as account preparation failure.
2. Return to the main interface to read the current UID. If it is equal to the UID of the target account, do not switch and skip to step 6.
3. Determine whether this instance can be switched if it is not equal to:
   - The instance is the local PC official server window (main instance or desktop clone), and the target account has login information: do [Check before switching](#切换前检查) first, and then switch.
   - The instance is Yun Yuanshen, or the target account does not have login information: it does not run, and enters the pending process: "The person logged in in the game is not B, and this instance cannot be switched to B." The interface will prompt you in advance according to the current account of the instance before submission.
4. Switch: Enter the account selection → Log in using the picture template, account list OCR or password according to the login method → ​​Return to the main interface → Verify. Up to two rounds, total budget 180 seconds, response waiting and polling interval 500 ms.
5. Verify UID: OCR two consecutive new screenshots of the main interface to obtain the same complete 9 to 10-digit UID, and it is equal to the target UID, without using similarity. Read in step 2 in the same way.
6. After successful verification, change the current account of the instance to the target account. Only after the verification UID and the "Switch Account" node result are written into `state.json` of this instance will the business node be executed.

After that, each node that needs the game tries to verify the UID again after obtaining the input (D7 is to be determined whether it is only verified after preparation and recovery). When the verification fails, the operation enters the pending process. Verification codes, two-step verification, clear password errors, invalid login status, inconsistent UIDs, or non-unique candidates all enter pending processing, and no business is executed, and the results are not recorded in the target account. When the switch fails midway, the game is logged out, or it stops at the login interface, the current account of the instance is changed to "Undetermined".

The number cutter (`PuloniaGenshinAccountSwitcher`, interface `IPuloniaGenshinAccountSwitcher`) is transplanted from the button template of `AccountSwitchStateMachine` and the list OCR, password and verification code recognition of `SwitchAccountMultipleMode`, and shares the input ownership and cancellation token with the business. Only the local window of PC official server is supported; server B does not perform special detection and will fail in the template matching stage without misoperation. Yunshen instances cannot switch accounts. The operation of the sub-instance is performed by the sub-instance's own coordinator, and switching and verification are completed in the game of the sub-instance.

Interface adjustment: Delete the `PrepareAsync` branch that "returns after reading any UID" for the default account; add a read-only, non-keypress `TryReadUidAsync` branch for UID comparison and "read from the current game" on the account page. It is only read in the main interface, and requires two consecutive new screenshots to get the same complete UID just like verification.

## Account occupation and check before switching

### Account occupation

- The same account can only be occupied by one run at the same time, no matter which instance it is on. The game also does not allow one account to be logged in to two places at the same time.
- The operation is occupied after the running account is determined and before the first business node is executed, and is released when the operation is completed. Runs in the queue are not occupied.
- Implementation: Open `User/Pulonia/accounts/<账户 ID>/run.lock` in the mode of "allow others to read, not allow others to write" during running, and write the instance key, running ID and start time. The handle is released by the system when the process exits, and a crash will not leave any occupation.
- When acquisition fails, the run goes to pending and is not queued, as this is almost always a setup error (General Design A7, decided). Prompt content: "The account "My Account" is running on Yuanyuanshin A. When multiple instances are running at the same time, please set a different current account for each instance."
- Interface advance check: When running manually, or selecting multiple instances in "Run on" or trigger execution instance, if the current account of the target instance is the same as the running account, or the current account of several selected instances is the same, a prompt will be displayed before submitting or saving, and the current account of each instance will be modified directly in the prompt. Actual approach: When running manually, a description pops up. The user selects "No" and then expands "Run on", where the current account of each instance is modified. There is no separate account editing dialog box; when saving the timed trigger, it only explains the problem, and the user can insist on saving.

This rule is the entry point for "account differentiation required when multiple instances are running at the same time". Users with only one instance will never encounter it.

### Check before switching

- Before switching to B, if the current account of another online instance is B, this switch will push that side offline:
  - Manually run on this instance interface: a prompt will pop up and the user will confirm to continue.
  - Trigger submission and main instance delivery: no switching, the operation enters pending processing.
- Online judgment: Each instance opens `User/Pulonia/instances/<目录名>/online.lock` in the same way during operation. If other instances fail to open, they are considered online. Not going through IPC.

### When do I need to set up an account?

| Situation | What the user needs to do |
| --- | --- |
| There is only one account, which can be used alternately between the main instance, desktop clone, and Yuanyuanshen | No need to do anything |
| If you have multiple accounts, run it after manually changing the number in the same instance | After changing the number, change the current account in the title bar to the corresponding account. If you forget to change it, if the account fills in the UID, an inconsistency prompt will appear at the beginning of the operation. You can modify it with one click in the prompt |
| Multiple instances running simultaneously | Set a different current account for each instance. If it is not set, you will be prompted before submitting. After selecting "No", you can set it in the expanded "Run on" |
| Let BetterGI automatically switch accounts | Fill in the UID and login information for the target account, and set the plan to "Designated Account" |

## Accounts and Routes CD

- The route CD is not stored separately and is calculated from two parts: the refresh rules belong to the plan settings, and the snapshot (`refresh_rule`) is fixed during runtime; the completion record belongs to the progress of the running account.
- The completion record (original "ledger") is stored in `User/Pulonia/accounts/<账户 ID>/route-completions.json` by account. Only the latest one for each route of each account is retained, and there is no scope key anymore.
- Only the completion record of the running account is read when judging. The map tracking node requires the game, so the operation of the map tracking node must have a running account.
- The Riqie time zone takes `server_time_zone` of the running account, writes the running record when the running account is determined at the beginning of the run, and continues to run; it is no longer filled in according to the general configuration when joining the team. The server time zone of the general configuration is only used as the default value for new accounts, as well as the time zone of old functions and JS `ServerTime`.
- The number of times the leader has received rewards has been moved to `User/Pulonia/accounts/<账户 ID>/boss-rewards.json`, press Run Account Record, and no longer use empty strings or `default` as keys.
- Task tree CD mark, run preview and route CD form: the plan of the specified account is displayed according to the account, the plan following the current account is displayed according to the current account of this instance, and the time zone of the day is taken from the server of the account. When there are multiple accounts in the directory, "CD by Account: B ▾" at the top of the page can temporarily view other accounts, which only affects the display of this page.
- Wrong completion records can be cleared in the "Route CD" on the account page. Any instance can be cleared, read and modified within `.writer.lock`, cannot be undone, and will not affect the running history.

See [RESULTS, CD AND STORAGE](results-and-storage.md#文件级路线-cd) for the format, writing order, and cross-instance reading of completion records.

## interface

Only the summary is listed here, see [Interface·Account Page](user-interface.md#账户页) for the detailed interface.

- Added "Account" page to Pulonia navigation, displayed in all instances. It replaces `PuloniaGenshinAccountsWindow`: The management buttons in the original "New One-stop → More → Account Management" and "Switch Account" panels are changed to jump to the account page.
- The top of the account page is the current account of this instance; the left side is the account list and "New Account"; the right side details are divided into five pages: overview, login information (including "test switching"), route CD, leader award, and Komanari House. When there is only one account, the list is collapsed and the details of "My Account" are directly displayed.
- Title bar account logo: "Account: B ▾" is displayed when the directory has multiple accounts; a prompt color is displayed when the current account is "Undetermined" or the latest UID comparison is inconsistent.
- There is "Running Account" next to the plan title on the task planning page and the new one-stop page. The one-stop service for a designated account displays the "Switch Account" preparation item at the top of the list. Delete "Show account switching steps".
- The "Run on" of the main instance is changed to multiple selections, each item displays the instance and the current account; only one instance can be selected for the plan of the specified account.
- The "Account Parameter Information" drop-down box and "Run Account" description are deleted in the trigger settings, and the "Execution Instance" multi-selection is added to the scheduled trigger; the hotkey trigger does not have this option.
- The execution record adds two columns, "Instance" and "Account"; the running information displays the execution instance and running account, such as "B · Current account of this instance · UID consistent" "C · Plan specified · Verified UID".

## Relationship with Komaharaya

Kogaya no longer maintains its own UID list:

- The UID drop-down box lists the accounts with UIDs filled in in the account directory, displayed as "Name (UID)", and the order is consistent with the account list. When the page is opened, the current account of this instance is selected by default.
- Delete the "Add UID" pop-up window of Koga House, change it to "Manage Account", and jump to the account page.
- Account menu only retains "Clear Inventory Records". Deleting an account can only be done on the account page, and the records of Komaharaya will also be deleted.
- When importing the exchange file, if the UID in the file is not in the account directory, it will prompt "Create an account with "account tail number 5678" and import it?". After confirmation, create an account first and then import it.
- The data still exists according to UID `User/AccountRecords/<uid>/`, and the format remains unchanged; `InventoryStore` no longer enumerates the UID from the directory name, but instead passes the UID in the account directory from the page.
- Komaheya uses `IPuloniaAccountService` to read the account list and subscribe to account changes. The direction of dependence is that Kogaya relies on the Pulonia account service, and vice versa.
- When the UID is modified or the account is deleted, `PuloniaAccountService` allows Komahaya to rename or delete the data directory through the extension point `IPuloniaAccountDataHandler`. The interface is defined in Pulonia, and the implementation of Komakariya is `AccountRecordsAccountDataHandler`, and the dependency direction remains unchanged.
- There is data under `User/AccountRecords/`, but the directory without corresponding UID in the account directory will not be displayed, and the account will not be automatically created. To continue viewing, create a new account with the UID on the account page.

`IPuloniaAccountService` is implemented by `PuloniaAccountService` of the application service layer and is responsible for the account directory, instance current account, account occupancy, pre-switch check, UID comparison and account progress reading and writing; storage is still responsible for `PuloniaTaskStore`, see [Overall Design Section 5.7](../instance-account-model.md#57-命名与代码对照).

## TBD

- D6: Delete `LoginMode` and try instead according to the configured data. The login information is only used to switch the specified account, and the current account will not be affected.
- D7: Specify whether the account's run verifies UID per node, or only after preparation and recovery (current practice puts the entire run into pending when a node is stuck in the settlement popup). Running following the current account does not read the UID in the node execution and does not involve D7.
- The overall design of the A series has been decided, see [Overall Design Section 14](../instance-account-model.md#14-已决定). Relevant to this article are: A6 Miyoushe Cookie is not currently used as an account attribute; A7 does not wait when there is an account occupation conflict and goes directly to pending processing; A8 after the automatic switching fails, the current account of the instance is changed to "Undetermined".
- To run batches continuously (step 10.2) see [Triggers and Hotkeys](scheduling.md#连续运行批次步骤-102已确认范围未实现).

It has been decided:

- D5: The plan is changed to a single value `account_id`, empty means following the current account; both ordinary plans and one-stop plans are supported; delete the `account_id` (account parameter information) of the trigger. Differentiating settings by account is represented by different plans or settings.
- D15: The sub-instance will write `User/Pulonia`. `.writer.lock` and `revision` of the account directory are reserved.
- A4: Account increased by `server_time_zone`, route CD calculated per server running the account.
- A5: The UID list of Kogaya is changed to read the account directory.
