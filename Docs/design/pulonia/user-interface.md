#Pulonia: Interface

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

"Task Plan" follows the tree table interaction of d-v3, and "New One-stop" follows the left and right layout of the old `OneDragonFlowPage`. The two have different interfaces and share `PuloniaPlanEditingSession`, planning model, [valid parameter parsing rules](model.md#有效参数解析规则) and execution services. 2026-10-24 Check according to the current code; see [archive](archive/user-interface-step-notes.md) for the original implementation record of steps 2 and 5.

Implementation status: Rewritten according to [Instance, account and route CD overall design](../instance-account-model.md), the code has been implemented on 2026-11-01, the interface has only been compiled and verified, and is pending user acceptance, see [Overall design section 15](../instance-account-model.md#15-实施记录). Covers the account page, title bar account logo, running account, execution instance to run on, trigger settings, execution record, and location of the route CD (Design Section 9).

## Pages and division of labor

Pulonia navigation is grouped into task plans, new trains, execution records, and accounts. All instances (including desktop clones and Yuanshen instances) display these four pages.

| Page | Content |
| --- | --- |
| Task plan (`PuloniaTaskPlanPage`) | The plan list on the left (only `purpose` is listed as the General plan); the three tabs of "Task, Execution Record, and Trigger Method" on the right, and the task tree is the main work area. The original "Route CD" tab is changed to the "View Route CD" entry, jump to the account page |
| New one-stop service (`PuloniaOneDragonPage`) | Flat task list on the left, configuration selection and settings of selected tasks on the right; execution records, timing and hot keys, and import as secondary windows; account management jumps to the account page |
| Execution record (`PuloniaTaskHistoryPage`) | The running summary of all plans and all instances, sharing the same instance `PuloniaTaskHistoryViewModel` with the "Execution Record" tab of the plan page. The original "Route CD" tab has been deleted, and the route CD can be viewed on the account page |
| Account (new) | In this instance, the current account, account list and account details (overview, login information, route CD, leader receiving prizes, Komaga House), replace `PuloniaGenshinAccountsWindow`, see [Account Page](#账户页) |
| Hosting | Not implemented, see [Target Hosting Proposal](proposals/managed-hosting.md) |

**Edit session. ** `PuloniaPlanEditingSession` is a DI single instance, shared by two pages: it holds all plan documents (normal plans and one-stop configuration are divided into two sets), and is responsible for first loading (two entries reuse the same disk read), automatic saving, plan addition, deletion, copy and import, resource version checking and run submission. The page VM only retains selection, menu, and popup input. `PuloniaTaskPlanDocumentViewModel` represents a plan: node tree, 30-step snapshot undo (the caller can pass the merge key, and the one-stop setting area merges the continuous input of the same field into one step), valid parameter preview and save status.

**Auto-save. ** Anti-shake takes about 350 ms to write to disk after a structure or configuration operation; each document has a dedicated save gate, and the same plan is written serially. New edits during writing will continue to be retained. Successful saving will not rebuild the tree or clear the undo history. Normal saves remain silent; only errors are displayed on failure and the draft (`LastSaveError`) is retained and will be tried again after the next edit. There is no manual save button on the interface.

**Bad files. ** Unreadable plan files are skipped, and a prompt pops up when entering the page. The file remains on the disk, and it can be loaded after repairing and re-entering.

**Window and layering. ** The status of the node advanced settings window is calculated on demand by `PuloniaTaskNodeAdvancedSettingsViewModel` (original JSON of task parameters, shared settings, policies, sources and shared settings summary); windows such as shared settings, setting scheme management, route CD, run preview and JS script settings are created by the view layer `PuloniaTaskSettingsDialogs` (interface `IPuloniaTaskSettingsDialogs`). The document VM does not create windows and does not read the global configuration (the "Create from global configuration" scheme is only read in the view layer `AllConfig`). There is only one Chinese name of the parameter in `PuloniaTaskFieldNames`; the explanation of the node result is in `PuloniaTaskResultInterpreter`, and the running and subtree status is classified in `PuloniaTaskRunClassifier`. The transgression that still exists [known deviation of the overview](README.md#已知偏差).

## Task planning page

### Plan list

Right-click to create, rename, copy, delete, reload, double-click or `F2` rename. When creating a new plan, a pop-up window will pop up to fill in the name and select the setting plan (the plan is not used by default). The selected plan is hung on the plan root node. If canceled, the plan will not be created. The result of drag-and-drop sorting is written as `plan-order.json` without changing the plan content and revision number. The plan card displays the setting plan of the plan root node under the name (unused, plan name, or plan missing warning), and does not display the revision number. Each plan card has a "newly execute this plan" button (default is not time-limited and does not continue running history). When resources are to be updated, "Update this planned task resource" is displayed. All commands explicitly carry the plan of this card.

### Running account and running on

- There is "Running Account" next to the plan title on the right, the rules are the same as the new one-stop, see [Running Account](#运行账户).
- When the main instance has sub-instances online, "Running on" is displayed. See [Running on](#运行于) for the rules.

### Task tree

- The tree displays `RootTask.Children` directly without repeating the root node. Add, paste and reference by right-clicking in the blank space are fixed to the root level of the current plan; when right-clicking on a node, the group is added to the group and the leaves are inserted after it.
- Node right-click menu: Edit configuration (`F2`, double-click), share settings..., add group, add independent task, add map tracking / JS script / recording playback / Shell / in-process C# Task, reference existing task plan..., copy subtree (`Ctrl+C`), paste (`Ctrl+V`), delete (`Delete`), undo last edit (`Ctrl+Z`), enable all subtasks, update this task resource.... Shell and in-process C# resident menu, whether it will only be displayed in development mode is to be determined D14.
- Right-click to select the node where the mouse is located; `ContextMenu` Access page commands through binding agents. All new, paste and reference commands explicitly carry the target node and modify the data through the document to which the node belongs.
- Right-click on the blank space of the tree and there are "Plan Sharing Settings..." (edit the plan root and pass it to all tasks) and "Set Plan..."; the right-click menu of the plan card provides the same two items.
- Shared settings mark at the end of the node line: the program name is displayed when the program is suspended (a warning color is used when the program is missing and "scheme is missing" is displayed). When the node is covered, the setting icon and the number of coverage items are displayed; hovering lists the setting items and values ​​of the program and coverage.
- Drag to insert lines or group highlighted feedback locations to prevent loops.
- Fixed repetition is not a task type: fill in the "number of executions" from 1 to 10000 in the group configuration without changing the tree structure.
- When the group is closed, the entire subtree will not be executed, but the subnode's own switch will not be rewritten; "Enable all subtasks" is an independent command.

### Node configuration

Double-click, `F2` or "Edit Configuration..." to open the unified node settings pop-up window, where you can edit the name, activation, execution times, resource version, task parameters, strategy and reference sources. The task parameters are generated according to the capability schema, and the parameters bound to the shared settings do not appear in the form; JS `settings` opens an independent window (`PuloniaJsScriptSettingsDialog`) through the button of the "Script Custom Settings" card, and the form is generated according to the script's own `settings_ui`, which takes effect immediately after confirmation and can be revoked. The leaves of the group, plan root, reference and use shared settings display the "Shared Settings" card: the summary is the number of items modified by the attached plan and this node, and the button opens the Shared Settings window. The advanced area directly exposes four JSON sections of task parameters, sharing settings, policies, and sources (the source JSON can change the node type). Whether it will only be displayed in developer mode is pending D10.

### Shared settings and settings plan

See [Effective Parameter Parsing Rules](model.md#有效参数解析规则) for rules and [Shared Settings and Setting Plans](proposals/shared-settings.md) for design.

- **Shared settings window** (`PuloniaSharedSettingsWindow`, modal): Category navigation on the left, settings card on the right, each item displays the current valid value, source (default, plan, group "...", plan "..." (group "..."), this node) and the origin of the value (hover). Modifications are written to the node immediately and saved automatically. Continuous inputs of the same item on the same node are merged into one undo.
- Select the plan at the top of the window, "Save as plan" (bring the original plan content, the effective value will not change after switching to the new plan) and "Manage plan"; support search, see only modifications of this node, display advanced items, restore inheritance of a single item, restore inheritance of all, and remove overrides with the same inherited value. Items whose dependency conditions are not met are disabled and the reasons are explained.
- The number of affected tasks is displayed under the grouped category heading; leaves only list the setting items used by their capabilities, and leaves with unbound capabilities do not provide access to shared settings.
- **Set Plan Management Window** (`PuloniaSettingsProfileManagerWindow`): New, copy, rename, delete, create from global configuration (select teams according to conditions, and take the items in the current global automatic battle and map tracking condition configuration that are different from the default values, that is, the behavior when the old scheduler does not enable configuration group settings; subsequent modifications to the global configuration will not affect the plan). The solution content is edited on the draft, explicitly saved or discarded; affected nodes are listed and confirmed before saving the used solution. Schemes that are still used by saved plans cannot be deleted and are listed where they are used.

### Copy, paste and quote (US-12)

- Copying subtrees across plans preserves task parameters (arrays, booleans, null and numeric types unchanged), shared settings and hooked scenarios for each node, and generates new IDs for each node; does not copy triggers or historical progress.
- The outer shared settings at the pasting location may be different. Valid value differences are displayed before pasting, and "Keep current effective settings" is provided: Setting items that are different from those in the outer layer from which the copy is made are written to the root of the pasted subtree (items already set by the root node itself or its scheme are not written).
- If the effective shared settings of a task are changed after dragging across groups, a non-modal prompt "M settings of N tasks have been changed after the move" is displayed at the bottom of the page: "View" to expand item-by-item details, "Keep original value" to write the value before the move to the root of the moved subtree and undo it in one step with the move, and "Ignore" to accept the inheritance of the new location. If there are other edits or undoes after the move, "Keep original value" will no longer be written; when switching plans, the prompt will be closed.
- Deleting, dragging, and batch adding are each one-time undoable edits; undo only affects configuration and does not undo game operations that have occurred.
- Reference candidates are other normal plans in the session, not filtered by whether they are saved or not. When the target plan is still being automatically saved and stabilized, the save must be completed before the reference is created. If the save fails, the reference will not be created. Check direct and indirect dependencies before adding and reject loops.

### Resource update

- An update label is displayed after the resource name: `1.1 → 1.2` is displayed when the statement version number is different; "Update" is displayed when the version number is the same, missing or unreadable but the resource fingerprint changes; "Resource Unavailable" is displayed when reading fails, hover to see the reason. JS, routes, recording playback, directory references and plan references are all involved in the check, and repeated references are only counted once.
- Check once before entering the page, manually refreshing and submitting the run; review every 10 seconds while the page is visible, and the warehouse synchronization event only checks the nodes that reference the warehouse; stop when leaving the page. Checks are read in batches by warehouse without adding plan revisions.
- There are three icon buttons at the head of the plan list: "One-click synchronization and update" (synchronize all warehouses actually referenced by the plan and then update all available resources, and do not synchronize warehouses that are not referenced), "Update all task plans", "Check task resource updates". Merged into one entrance pending D13.
- Recheck the candidate set before confirming the update; merge it into one reversible modification as planned and save it. Failure of a single item does not prevent other items. When saving fails, the new version remains in the draft and displays `LastSaveError`. It can be undone or retried later without automatic rollback.
- Parameters, switches and existing execution records remain unchanged; disabled tasks can still be viewed and updated.
- When submitting a run, if there are unconfirmed updates to the enabled local path resources, the submission will be rejected.

The resource fingerprint of JS only reads `manifest.json` and `main.js` in the project root directory. Changes in other files (modules, `packages`, `settings_ui`, README, assets, and running data) will not prompt for updates (the project subtree identity is to be determined D11 instead). Resource Unavailable is displayed when two required files are missing or unreadable, and partial or empty versions cannot be confirmed.

## New one-stop page

### Layout

- **Left Column**: Start, Stop and More buttons above, flat task list below. Each row has a drag icon, status point, task name and switch; the list only supports root-level sorting, groups and references each occupy one line, and cannot be dragged into a group.
- **Right column**: "Configuration" title, "Run Account" button, configuration drop-down box (only column `purpose` is OneDragon's plan) and adding, renaming, and deleting; below only the settings of the selected task on the left are displayed, presented with `ui:CardControl` / `ui:CardExpander`, the combat object is a nested card, and the resin priority is an ordered drop-down box. There is no provision for overriding parameters by week or skipping weekly schedules.
- When the main instance has sub-instances online, "Running on" is displayed. Multiple execution instances can be selected, see [Running on](#运行于).
- The main page does not include tabs, plan sidebars, tree/card switching, or large toolbars divided by type.

"More" menu: Reference existing task schedules..., add tasks, execution records, manage accounts (jump to the account page), timing and hotkeys, undo recent edits, configure shared settings... (configure the root node and pass it to all tasks in the list), set plans..., import old configurations, view import reports. Delete "Show account switching steps". Right-click on the task card: reference existing task plan..., add task, delete task.

The list row displays the same shared settings mark as the task tree in front of the switch (setting icon and number of overlay items, hover to see details). When a task that is grouped, referenced or uses shared settings is selected, the "Shared Settings" card is displayed in the settings area on the right. The summary is the plan and the number of items modified by this task. Click to open the shared settings window; there is no inline editor.

The default configuration of a new dragon contains 8 items in the old order: receiving mail, synthetic resin, automatic secret realm, automatic boss crusade, automatic underworld battle, automatic leyline flower, receiving daily rewards, and receiving Dust Song Pot rewards (generated by `OneDragonOrder` in the ability description). All registered task types and existing common plans can be added to the list, and can be added, deleted, and sorted repeatedly.

### Status Point

The status is classified by `PuloniaTaskRunClassifier` according to the node result of the latest run of the row subtree, and the color uses the theme semantic resource:

| Status | Text | Theme Resources |
| --- | --- | --- |
| NotRun | Not executed yet | `TextFillColorTertiaryBrush` |
| SkippedOrStopped | Skipped or stopped | `TextFillColorTertiaryBrush` |
| Running | Executing | `AccentFillColorDefaultBrush` |
| Failed | Execution failed | `SystemFillColorCriticalBrush` |
| NeedsVerification | To be verified | `SystemFillColorCautionBrush` |
| Completed | Completed | `SystemFillColorSuccessBrush` |

### The settings on the right take effect immediately

- Each input of the exclusive view and general card is immediately converted to the explicit parameter of the node and automatically saved: the modified field is written with a new value, and the field changed back to the original value restores the explicit value or inherited state when the setting area is opened, and other explicit parameters remain unchanged. See [Valid parameter parsing rules](model.md#合并语义) for the write-back method of object fields.
- Verify according to capability Schema before writing. Input that cannot be parsed (such as incomplete content in verbatim input) only skips this field, and prompts "The following input is not valid, and the last value is still used" in the settings area; when the overall Schema verification fails, this modification will not take effect.
- Continuous inputs in the same group of fields are combined into one undo, and another step is started when changing fields. There is no "Apply Settings" and "Reset Draft", and you can use Undo to restore changes.
- The settings area is only rebuilt when the selected row is changed, undoed, or other entries rewrite the node parameters. It is not rebuilt when submitted by itself, and the input focus is not interrupted.
- Start running directly using the parameters that have taken effect; invalid input that has not taken effect does not prevent the operation. The name and execution count also take effect immediately.
- The advanced settings window only retains the source, inheritance, shared setting entries and original JSON, and no longer repeats a set of parameter forms.

### Running account

- There is a "Run Account" button next to the plan title on the task planning page and the new one-stop page. You can choose to follow the current account (default) or specify the account. The drop-down box for the specified account only lists accounts with UIDs filled in. It is not displayed when the account directory has only one account and is planned to follow the current account.
- When the specified account is not in the directory or does not have a UID, you will be prompted to reselect it.
- A one-stop service for specifying accounts, with the "Switch Account" preparation item that cannot be dragged or deleted displayed at the top of the list. Delete "Show account switching steps" and the plan for the specified account will always display this item.
- When the plan specifies an account, and the execution instance is Yuanyuanshen, and its current account is not that account, a prompt is displayed before submission, for example, "The current account of Yuanyuanshen A is B, and the Yuanyuanshen instance cannot be switched to C." When the user insists on submitting, the UID read during the deployment is not the target account, and cannot be switched, and it enters the pending process.
- See [Multiple Accounts · Run Account Settings](accounts.md#运行账户设置) for rules.

### Runs on

The main instance displays "Running on" when there are sub-instances online. Change it to multiple selection:

- Each item displays the instance name and current account, such as "Yun Yuanshen·Small A — B", and the account can be modified on the spot.
- Only one instance can be selected for the plan of a specified account. By default, the current account selected is the instance of this account.
- You can select multiple instances to follow the plan of the current account, and submit each instance to run once.
- Check account duplication before submission: When the current account of the target instance is the same as the running account, or the current accounts of several selected instances are the same, a prompt will pop up listing each instance and their account drop-down box, which can be modified directly or a new account can be added. See[多账户 · 账户占用](accounts.md#账户占用). Actual approach: The prompt only explains the problem, and the user can insist on submitting; select "No" and expand "Run on", and modify the current account of each instance in the account drop-down box of each item. There is no separate dialog box with account editing ([统筹设计第 15 节](../instance-account-model.md#15-实施记录)).
- When the sub-instance is selected, the main instance delivers the entire run (`pulonia.run.submit`) in one step, and the sub-instance prepares snapshots, queues, determines the running account and executes by itself, see [Cross-instance execution (one-step delivery)](execution.md#跨实例执行一步下发).

### Secondary window

- **Scheduling and Hotkeys**: Shared with the task schedule page `PuloniaTaskTriggerView` and `PuloniaPlanTriggersViewModel`, each time you open a new trigger setting VM to directly edit the shared document, it will be released when it is closed, and the page VM will not be cloned.
- **Execution Record**: Using an independent `PuloniaTaskHistoryViewModel` instance, only the current configuration is displayed and does not affect the filtering of the global execution record page.
- **Import old configuration**: see [Refactoring and Migration](migration.md#旧数据导入).

## Trigger settings

Two pages share `PuloniaTaskTriggerView`:

- The switch on the card can be directly enabled or disabled and saved without submitting unsaved drafts on the right; enabling the "Stop Current" policy requires a second confirmation.
- On the right is an independent draft, save or cancel explicitly. "Add scheduled trigger" and "Add shortcut key trigger" (default keyboard and mouse monitoring `F8`); the list supports right-click deletion.
- The "Complement Trigger" checkbox is only displayed for scheduled triggers; the original key value is cleared when the hotkey mode is switched, and is saved after recapture.
- Delete the "Account Parameter Information" drop-down box and the one-stop "Run Account" description of the ordinary plan. Triggers use the plan's running account settings and cannot be overridden.
- The scheduled trigger has "execution instance" multiple selection: main instance, desktop clone, and each created Yuanshin instance (all instance names are listed, and online is not required). When empty, it will only be executed on the main instance. Changes to single selection when the plan specifies an account. Description text: "When the point is reached, the execution instance will check and run it by itself. The instance needs to be open; if it is not open, it will be processed according to the supplementary triggering rules after startup."
- The hotkey trigger does not display "Execution instance", and the description text: "Scheduled hotkeys only take effect in the main instance."
- When multiple execution instances are selected, check whether the current accounts of these instances are duplicated before saving. The rules are the same as [Run on](#运行于). When there is a problem, only a description will pop up, and the user can insist on saving.
- When the plan specifies an account, the execution instance is Yuanyuanshen, and the current account of the Yuanyuanshen instance is not this account, it will prompt before saving: "The Yuanyuanshen instance cannot switch accounts, and the instance needs to be logged in to B at the end."
- When creating a new trigger, if the account is specified in the plan, the server time zone of the account will be taken by default, otherwise it will default to `UtcPlus8`.
- The trigger status is displayed separately by execution instance: the part responsible for this instance displays the real-time status; the part responsible for other instances is read every 10 seconds, and only the last trigger time and whether it is online are displayed, for example, "Yun Yuanshen · Trumpet A: online, processed until 04:30; Yunyuan Shen · Trumpet B: not running." The cursor will move forward during submission, merge and omission, so it cannot be seen from other instances whether the operation was actually submitted at that time. It depends on the execution record. "Execution instance does not exist" is displayed when the execution instance has been deleted.
- See [Triggering and Hotkeys](scheduling.md) for triggering rules.

## Execution record

Lists queued, running, and archived runs for all instances: ended runs are read from the shared history directory, queued and running runs read only `state.json` of each instance. Changes in other instances are compared with modification marks every 5 seconds, and are re-read only if there are any changes. The "Route CD" tab has been deleted from the global execution record page. This tab is no longer available in the one-stop execution record window. Route CD can be viewed in [Account page](#账户页).

- Added "Instance" and "Account" columns to the list. Hide the account column when there is only one account; hide the instance column when there are no running records of sub-instances. Runs with inconsistent UID comparisons are highlighted with a prompt color.
- The "Running Information" of the details displays the execution instance and running account, such as "B · The current account of this instance · The UID is consistent" "C · Plan specified · Verified UID" "A · The current account of this instance · The last number read in the game is 2222". It also displays the source, trigger and execution scope, node results, completed route (original "confirmed fact") and next execution time.
- Stop running: Each instance can only stop the running of its own instance; the master instance can also stop the running of its own.
- Resume running is only initiated from the execution record: "continue last time" or "start from the selected node"; confirmation is required when unverified results or explicit starting points are included, see [续跑](execution.md#续跑). The continuation is executed in the instance that initiated the continuation, and the running account is determined by [多账户 · 续跑](accounts.md#续跑).

## Account page

The Account page replaces `PuloniaGenshinAccountsWindow` and is displayed in all instances. See [Multiple Accounts](accounts.md) for rules.

- **Top: The current account of this instance**, with a drop-down box, which can be modified directly.
- **Left side: Account list. ** Each line displays:
  - Name and UID tail number.
  - As the current account of which instances, such as "main instance, Yunyuanshen·Small A".
  - Whether it is running, such as "Running·Yun Yuanshen·Small A".
  - Whether automatic switching is possible (whether there is login information).
- Above the list is "New Account": fill in the name, UID and server. The UID can be read from the current game (this example game is required to stop on the main interface).
- **Right side: Account details, divided into five pages. **
  - Overview: name, UID, server, current account for which instances, last run, and schedule that specified the account (click to jump).
  - Login information: All contents of the original account management window (collecting or importing pictures, list text, passwords), plus "test switching". Test the switch to obtain the game lease in this instance, switch to the account and verify the UID. After success, change the current account of this instance to this account. This button is unavailable in the Yuanyuanshen instance, and the message "The Yuanyuanshen instance cannot switch accounts."
  - Route CD: The original "Route CD" overview, fixed to the selected account, can be filtered by plan, status, keywords, and records can be cleared, see [Route CD](#路线-cd).
  - Leaders receive rewards: the number of times each plan node receives rewards during this reset cycle.
  - Komahaya: Jump to the Komagaya page and select the account. If there is no UID, you will be prompted to fill it in first.
- **Account operation menu**: Change name, adjust order, delete account. Before deleting, list and confirm the account progress, credentials, account pictures and Komaha House records that will be deleted together; see [Multiple Accounts·Account Information](accounts.md#账户资料) for refusal of deletion.
- **Save method**: The account details (name, UID, server, login information) are drafts. Click "Save" and save them once. The revision number check of the original account management window and the order of "save directory first, write credentials later" will be followed. Modifications to the current account in this instance are saved immediately.
- **When there is only one account**, the list is collapsed and the details of "My Account" are directly displayed, and the "Add Account" button is still at the top of the page. Top page description: "No settings are required when there is only one account. When there are multiple accounts, add the account here and select the account currently running for each instance in the title bar."
- The "Manage Account and Login Information" buttons in the original one-stop "More → Account Management" and "Switch Account" panels have been changed to jump to the account page. The "New UID" on the Komaga House page is changed to "Manage Account", and you also jump here, see [Multiple Accounts·Relationship with Komaga House](accounts.md#与狛荷屋的关系).

## Title bar and new instance

### Title bar account logo

- When there are multiple accounts in the account directory, the title bar of each instance displays "Account: B ▾". Click to change to another account or "Manage Account".
- Not displayed when there is only one account.
- When the current account is "Undetermined", or the latest UID comparison is inconsistent, the logo will be displayed in a prompt color, and the reason will be displayed on hover.
- In the instance list in the title bar of the main instance, in addition to the name of each online sub-instance, the current account and running plan name are displayed. The current account can be modified here.

### Create the current account of the Yuanyuanshen instance

When there are multiple accounts in the account directory, the "Current Account" drop-down box is added to the window for creating a new Yuanshen instance, and the first account in the account list is defaulted. It is not displayed when there is only one account. The current account of the new instance is it.

## Route CD

2026-10-28 Implemented by [Route CD Proposal](proposals/cooldown-visibility.md), mainly affecting the task planning page; the new one-stop task list and status points remain unchanged (user decision). See [Results, CD and Storage](results-and-storage.md#文件级路线-cd) for rules and judgments. According to the overall design, the CD mark is changed to be displayed by account, and the CD overview is moved to the account page.

**Show according to which account. **For task tree CD marking, run preview and route CD form, select the account according to the table below, and take the server time zone of the account as the daytime zone:

| Scheduled running account settings | Displayed accounts |
| --- | --- |
| Designated account | This account |
| Follow the current account | The current account of this instance |

When there are multiple accounts in the account directory, "CD Press Account: B ▾" is displayed at the top of the "Task" tab on the task schedule page and in the run preview window, and you can temporarily switch to view other accounts. This selection only affects the display of this page and does not modify the plan and instance settings; the task schedule page will restore the settings according to the plan after switching plans or leaving the page. The new one-stop page does not have CD mark and run preview. Without this selector, "More → View Route CD" will jump to the account page according to the account selected in the above table.

| Location | Content |
| --- | --- |
| Task tree leaf line end | "CD · 5 hours and 12 minutes left" "CD · tomorrow 04:00" "Completed"; "Unrecognized CD" (prompt color) is displayed when the refresh rule is not recognized; executable and unchecked are not displayed. Hover to list rules, last success and next execution time |
| Grouping, plan reference | Summarize "2/5 CDs in" or "3 unidentified CDs", hover to give the earliest execution time; only count enabled routes |
| Directory reference | "N items in CD": Do not expand the directory, only determine the records in the directory in the completion records of the selected account according to this set of rules |
| Top of the "Task" tab | Summary of the current plan "Route CD: This time 3 items will be skipped due to CD · 1 item does not recognize the refresh rule", "Preview this execution" button on the right; there is also "Preview this execution..." on the right click of the plan card |
| Run preview window (`PuloniaTaskRunPreviewWindow`) | List each leaf in order of execution: Executed, Closed, Skip · CD, Skip · Completed, Skip · Repeat this time; you can only view skipped items, multi-select to clear records and refresh, or directly "Start execution" |
| Account page "Route CD" (replacing the "Route CD" tab of the task plan page, global execution record page and one-stop execution record window) | `PuloniaRouteCooldownOverviewViewModel`: fixed to the selected account, filtered by plan (including directory and plan reference), status and keywords, grouped by material; display route name and directory, rules when recording, last successful, executable next time; selected records or all records in the current list can be cleared. The remaining time is based on the rules at the time of recording. The list description "The nodes in the plan are determined according to the current rules and are subject to the task tree mark" |
| "View Route CD" on the task planning page | Next to "Preview this execution" at the top of the "Task" tab, jump to "Route CD" on the account page, select the account displayed in "CD by Account", and bring the filter of the current plan |
| Shared settings row, route CD form | Display summary of rules in the row; choose one of three forms (automatic recognition / no check / custom cycle) and display recognition results; the top of the leaf displays the status of the selected account, the last successful and next executable time and "clear record"; grouping displays the recognition distribution of subordinate routes; prompts when the same file has different rules elsewhere |
| Add a pop-up window for map tracking | The recognition results are displayed above the resource details: the file is "Luoluo Berry · 46 hours after success" or "Unrecognized Refresh Rule", the directory is "120 route files, 112 recognized (...), 8 unrecognized" |
| During and after running | When skipping, the current message is "Skipped "...": still on CD, executable after..."; running summary single column "Route CD Skip N"; the time in the result field is displayed in local time |

Tags are calculated by the editing session (`PuloniaPlanEditingSession.Cooldowns`): subscribe to `AccountProgressChanged` when the task schedule page is visible, recalculate after 500 ms of anti-shake after editing, refresh the remaining time every minute, stop when leaving the page. Accounts are selected according to the rules above. The record of this process is refreshed immediately after writing; the writing of other instances is discovered by comparing the file modification time every minute, and is displayed with a delay of up to 1 minute. Clearing records only affects the completion records of the selected account, and any instance can be cleared; confirm with `ThemedMessageBox` before clearing, indicating that it will not affect the running history and cannot be undone.

## Add new tasks and entire directory

- Right-click to select the specific task type and open the corresponding pop-up window (`PuloniaTaskCreationDialog`; independent task is `PuloniaSoloTaskCreationDialog`). After confirmation, insert the task tree once, and cancel without leaving placeholder nodes. The pop-up window only collects input, and task construction, parameter verification, resource retention and directory expansion are completed by `PuloniaTaskCreationService`.
- The resource index is only established after selecting the corresponding type. It only reads the directory structure, file attributes and JS manifest location of the current type, up to 10,000 items, and skips the re-parsing point; the search only filters the cache and anti-shakes, and the details are read on demand. The text of routes and recordings is not parsed in the list stage.
- Use a collapsible directory tree for map tracking, and retain the ancestor chain when searching for hits; use native `MarkdownView` to render `README.md` for JS details; when the project declares `manifest.settings_ui`, the task plan will pop up a script setting window after clicking "Add Task" to fill in the node `settings`. If canceled, it will not be added (the form will still be embedded in the new one-stop adding pop-up window).
- The pop-up window for adding a task plan does not fill in the map tracking and JS running settings (team, pickup, battle, route CD, etc.). The new task will inherit the group or default value, and modify it in the node "Edit Configuration" after adding; only the directory addition method and "Press Recording Delay Playback" of recording playback will be retained. The map tracking resource only shows identification results for route CD.
- At the top of the resource area is the warehouse drop-down box and the "Manage Warehouse" button; adding, synchronizing, and removing warehouses are only performed in the warehouse management window, see [Script Warehouse and Task Resources](repository-resources.md). The added task only reads local content and does not access the remote end.

There are three ways to add directories (`PuloniaTaskDirectoryImportMode`), which are only available for route and keyboard and mouse recording directories:

| Method | Saving and Editing Method |
| --- | --- |
| Reference directory (default) | Grouped `source` saves the directory location and directory fingerprint; lists the JSON list on the fixed version before running, expands the node ID and stably generates it according to the relative path |
| Preserve structure expansion | Write in batches at one time ordinary task nodes that preserve the directory hierarchy |
| Flat expansion | Write ordinary task nodes of the same layer in batches at one time (remove this method to be determined D12) |

The reference directory is not "always run the latest content": the default is a fixed version, and an update prompt will be issued after the content changes, and the user will confirm. When expanding, a limited complete enumeration will be completed first. If the upper limit is exceeded, the entire enumeration will be rejected. Only some files will be added without silence. Batch addition is one model change and one save.

## Technical Agreement

- ViewModel inherits `ObservableObject` or project `ViewModel`, uses `[ObservableProperty]`, `[RelayCommand]`, Behaviors and gong-wpf-dragdrop; simple prompt uses `ThemedMessageBox`.
- Trees and lists enable virtualization and container recycling; no third-party tree components are added.
- The interface design of the physical strength plan is shown in [Proposal](proposals/resin-plan.md#4-ui--ux-设计), which has not been implemented.
