# Pulonia shared settings and settings plan

Status: The one-stop entrance for steps 1-3 and 4 has been implemented (2026-10-27), independent task binding has not been done; the difference with this article is shown in [Section 14](#14-实施记录). Replaced shared parameter presets (`PuloniaTaskPreset`) and grouped common parameters (`parameter_overrides`). Demand sources US-04, US-09, US-12, communities [#3168](https://github.com/babalae/better-genshin-impact/issues/3168), [#3235](https://github.com/babalae/better-genshin-impact/issues/3235), [#3323](https://github.com/babalae/better-genshin-impact/issues/3323).
Naming and storage have been updated from [Instance, Account and Route CD Coordination Design](../../instance-account-model.md): the ledger is renamed and the records are stored according to accounts, and the scope key is deleted. Relevant to this article are: the parameter `collection_cd` is renamed to `route_cd`, and the interface is called "Route CD"; the "Account Parameter Data" of the ordinary plan trigger is deleted (S6, D5).
[Return to Overview](../README.md) · [Model and Configuration](../model.md) · [Interface](../user-interface.md) · [User Story](../requirements.md)

## 1. Background

### 1.1 Configuration group settings of the old scheduler

The old configuration group settings (`ScriptGroupConfig` → `PathingPartyConfig` + `ShellConfig`) cover map tracking and JS for party, walking, combat, pickup, food and shell. User feedback is difficult to use for the following reasons:

- **Choose one of the two items. **
  - When the main walking switch `Enabled` is turned off, the global map tracking condition configuration will be used instead, and the values ​​filled in the group will become invalid silently.
  - When the combat switch `AutoFightEnabled` is turned off, the global `AutoFightConfig` is used instead; turning it on will force the main walking switch to turn on.
  - No item-by-item inheritance, and items within a group can no longer override group settings.
- **Default value trap. ** By default, both switches are turned on for a new group, and the combat configuration is the factory value, so modifying the global automatic combat page will not take effect on the scheduler. This is most likely the source of #3168 (inference).
- **Can't see clearly and can't find it. ** There are about 60 items on a single page, with a maximum of three levels of nesting; many text boxes have no validation; you cannot see where the current value comes from (#3323).

### 1.2 Pulonia Current Situation

- **Group public parameters by task type. ** Map tracking and JS under the same group must set up the same team and battle. Independent task coverage and resource coverage can only be written in JSON.
- **Entire replacement of top-level fields. ** `auto_fight_config` is a field:
  - If you change one of the items, the entire value will be written to the explicit value of this layer;
  - Changing one item on a child node will cover the entire configuration of the ancestor.
- **原样沿用旧界面。** 公共设置窗口复用 `ScriptGroupConfigView`，旧总开关（`pathing_enabled`、`auto_fight_enabled`、`shell_config_enabled`）保留。无人读取的 `js_script_use_enabled`、`solo_task_use_fight_enabled` 仍是参数。
- **Restore and source. ** Restoring inheritance can only clear the entire form or entire node. The source only appears as text in the ToolTip in the advanced area.
- **Default and public parameters are two concepts. ** By default these restrictions apply:
  - It can only be reused according to a single task type and can only be hung on leaves;
  - There is no new interface, the only source is the old one-stop import;
  - Account replacement `preset_selections` has no interface.

## 2. Goal

1. Any node (plan root, group, reference node, leaf) can override the settings, and the coverage is propagated downward one by one, with the closer the priority.
2. The coverage granularity is a single setting item, including sub-items of combat configuration.
3. Settings shared by map tracking and JS can only be set once.
4. Each item can see the valid value and source, and the inheritance can be restored individually.
5. The naming scheme can be reused across plans. If you change one place, it will take effect everywhere it is used.
6. The shape of the parameters read by the executor remains unchanged, and the snapshot immutability principle remains unchanged.

| | Old Scheduler | This Proposal |
| --- | --- | --- |
| Override location | Configuration group | Any node |
| Granularity | Whole portion, switch by main switch | Single item |
| When not set | When the main switch is turned off, it will fall back to the global value, and when it is turned on, the factory value will be used | Inherited layer by layer, and the outermost layer will be the directory default value |
| Source | Invisible | Each item is visible and the entire chain can be viewed |
| Reuse | Copy configuration group | Setup scheme |
| Restore | None | Restore inheritance individually or in full, revocable |

**DO NOT DO:**

- Don't treat global `AllConfig` as an implicit default. The only exception is conditional team selection, see [Section 8](#8-执行器适配).
- The replacement plan is not based on the account, it is decided by D5.
- Schemes cannot reference schemes; conditional expressions and override by week are not supported.
- Independent tasks are not allowed to participate in the first batch, see [Section 11](#11-实施步骤)Step 4.
- The parameters of the task itself are not propagated downward, such as secret realm name, JS script `settings`, and Shell command.

## 3. Concept and naming

| Name | Code | Meaning |
| --- | --- | --- |
| Shared settings | `PuloniaTask.Settings` | Sparse coverage on nodes (setting item ID → value), can be written on any node, propagated downwards |
| Setting items | `PuloniaSettingDefinition` | A setting for code registration: ID, category, name, value type, default value, editing prompt |
| Settings directory | `PuloniaSettingCatalog` | All settings, not persistent |
| Binding | `PuloniaTaskDefinition.SettingBindings` | The ability declares which setting items it uses and which path to write parameters |
| Setting scheme | `PuloniaSettingsProfile` (`prf_`, `profiles/<id>.json`) | Named shared setting collection, which can be hung on any node and reused across plans |
| Task parameters | `PuloniaTask.Parameters` | Parameters that only belong to this task and are not propagated |

There is only one instruction for users: **The shared settings will be passed to all the following tasks, and the task parameters only belong to this task. **

| Existing | This proposal |
| --- | --- |
| Shared parameter presets `PuloniaTaskPreset`, `preset_id`, `presets/` | Setting plans `PuloniaSettingsProfile`, `profile_id`, `profiles/` |
| Group public parameters `parameter_overrides` (by type, resource) | Shared settings `settings` (by setting item) |
| Plans reference public parameters (layer 5), `PublicParameters` | Reference shared settings on nodes, see [6.2](#62-计划引用) |
| Account replacement default `preset_selections` | Delete |
| Form responsibilities and reuse of `PuloniaTaskCommonSettings` `ScriptGroupConfigView` | Add a new editor to the setting directory; `PuloniaTaskCommonSettings` Only retain the mutual conversion between parameters and old configuration objects |

## 4. Set directory

### 4.1 Setting items

| Field | Description |
| --- | --- |
| `key` | Stable ID, format `<类别>.<名称>`, for example `fight.strategy_name`; the ID will not change when the parameter is renamed |
| `category`, `order` | Editor classification and sorting |
| `display_name`, `description` | Chinese name and description; these fields are no longer registered to `PuloniaTaskFieldNames` |
| `value_schema` | Value type, inherit existing Schema subset |
| `default_value` | The value used when the entire chain is not set |
| `is_advanced` | Whether to hide by default |
| `editor` | Editing tips, such as switches, numbers (units, ranges), options, combat strategies, team names, character slots, collection CDs. The service layer only gives the prompt name, and the control is determined by the view layer |
| `visible_when` | Optional; it will only be displayed when another setting item takes a specified value, such as Mavica related items |

The value of the setting item is in atomic units. Object values ​​(such as acquisition CDs) are replaced in their entirety.

### 4.2 Binding

`SettingBindings` is the mapping of “setting item ID → parameter path”. The path is separated by dots, and each segment is consistent with the attribute name of the parameter JSON, such as `auto_fight_config.FinishDetectConfig.FastCheckEnabled`. Binding only does path mapping, not value conversion.

The following rules are guaranteed by unit tests:

- The path exists in the capability schema, and the type is consistent with the setting item.
- The value of the capability default value on this path is equal to the default value of the setting item. If they are inconsistent, they will not be bound.
- Top-level parameters (such as `auto_fight_config`) that are overridden by binding no longer accept direct writing by nodes, nor do they accept call overrides.

Setting items that are not bound to a capability will not take effect and no error will be reported. This is the meaning of downward propagation. For example, the Shell timeout set on the group will not affect the map tracking within the group.

### 4.3 First batch of catalogs

The first batch covers map tracking, JS and Shell, with fields from `PathingPartyConfig`, `AutoFightConfig`, `AutoEatConfig` and `ShellConfig`.

| Category | Setting items (parameter names in brackets) |
| --- | --- |
| Teams and Characters `party` | New `source` (see Section 8); `party_name`, `skip_party_switch`, `visit_statue_before_switch` (`is_visit_statue_before_switch_party`), `main_avatar_index`, `guardian_avatar_index`, `guardian_skill_interval` (`guardian_elemental_skill_second_interval`), `guardian_skill_long_press` |
| Combat `fight` | Commonly used: `strategy_name`, `timeout`, `action_scheduler_by_cd`, `swimming_enabled`<br> Advanced: `team_names`; shield milk position is released first `guardian_avatar`, `guardian_combat_skip`, `guardian_avatar_hold`, `burst_enabled` |
| End of battle detection `fight_end` | 13 items for `enabled` (`FightFinishDetectEnabled`) and `FinishDetectConfig`. Except for the main switch, quick detection, and rotation to find enemies, all are advanced |
| Combat recognition `fight_vision` (all advanced) | Continuous detection of enemies, waiting for release, recognition interval, damage number recognition method, drawing recognition results |
| Pickup `pickup` | Automatic pickup (`auto_pick_enabled`), post-battle light beam scan and seconds, Wanye pickup, Wanye team, secondary pickup, pickup based on experience, combat number of people threshold, only pick up elite drops |
| Walking `travel` | `auto_run_enabled`, `auto_skip_enabled`, `use_gadget_interval_ms`, `recover_timing` |
| On the road `hurry` | `hurry_on_avatar`, `travel_mode`, `distance`, `approach_stop_distance`, `switch_to_walk_enabled`, `hurry_on_frame_interval` (advanced); Mavica’s five related items are displayed according to the role of the road |
| Food `eat` | `auto_eat_enabled`, and three default dishes (`auto_eat_config.Default*DishName`) |
| Shell `shell` | `disabled`、`timeout_seconds`、`no_window`、`output` |
| Capture CD `collection` | `cooldown` (`collection_cd`), one value as a whole, use the existing capture CD editor |

**Binding range of each ability:**

- `pathing`: All categories from teams to food, plus gathering CDs.
- `javascript`: All categories from teams to food.
- `shell`: Shell only.
- `with_delay` of `keymouse` are still task parameters.

**Fields that do not enter the directory:**

- **Old Main Switch** `pathing_enabled`, `auto_fight_enabled`, `shell_config_enabled`. In the new model, "inherited if not set", the master switch has no meaning; it is fixed to true during execution, and the conditional team selection is changed to `party.source`.
- **Without reader** `js_script_use_enabled`, `solo_task_use_fight_enabled`, delete them directly.
- Fields not exposed in the old interface in **`auto_eat_config`** (detection interval, etc.), keep the default value of the capability.

**Shell default value** is based on the current actual behavior at `shell_config_enabled=false`: no additional time limit, hidden window, no skip, ensuring that the behavior of unset Shell nodes remains unchanged. When implementing, check item by item `PuloniaShellTaskExecutor`.

**Cross-item constraints** are prompted inline by the editor, and `PathingPartyConfig` existing fixes are inherited at runtime:

- Approach stop distance ≤ rush activation distance;
- Jump distance > Rush activation distance;
- "Rotate to seek enemies" and "Skip check when enemies are visible" are mutually exclusive.

## 5. Data model

Plan `schema_version` from 2 to 3.

| `PuloniaTask` Field | Change |
| --- | --- |
| `settings` | New. JSON object, setting item ID → value; any node can be written; an empty object means all inheritance |
| `profile_id` | New, can be empty; any node can be written |
| `parameters` | Only put task parameters; the group is still an empty object; it must not contain bound top-level parameters |
| `preset_id`, `parameter_overrides` | Delete |

`PuloniaTaskAccountBinding.preset_selections` is also deleted.

```json
{
  "id": "tsk_…",
  "name": "蒙德采集",
  "task_type": "group",
  "profile_id": "prf_…",
  "settings": {
    "fight.strategy_name": "那维莱特",
    "fight_end.fast_check_enabled": true,
    "pickup.kazuha_pickup_enabled": false
  },
  "parameters": {},
  "children": []
}
```

There are no `task_type`, `resource_id` and `schema_version` in the setting scheme because the setting item ID is globally unique and has a fixed meaning:

```json
{
  "id": "prf_…",
  "name": "深渊队",
  "description": "",
  "revision": 4,
  "settings": { "party.party_name": "深渊队", "fight.strategy_name": "那维莱特" }
}
```

**check:**

- Keys in nodes and schemes must exist in the directory, and values ​​are verified by `value_schema`. Unknown keys are treated as "undeclared parameters not allowed".
- The leaf's `settings` can only contain setting items bound to its capabilities; there is no limit to group, root and reference nodes.
- When the scheme pointed to by `profile_id` is missing, saving is still allowed, the preview prompts, and an error is reported when running.

**Snapshot:**

- Added `profile_json_by_id` to fix the plan used this time.
- `preset_json_by_id` Reserved as read-only to ensure that the old history is readable; it is empty in the new snapshot.
- `PuloniaTaskPreparedTask` Added `setting_sources`.

## 6. Parsing rules

Still implemented by `PuloniaParameterResolver.Resolve`. Level from low to high:

1. **Default value of ability. **
2. **Sharing settings. **Start from the directory default value, stack it from outside to inside along the setting chain, and then press Bind to write parameters.
3. **Task parameters. **Leaf `parameters`, top-level field replacement.
4. **Covered by this call. ** Only change the task parameters.

Finally, check based on capability Schema. The original preset, grouped and referenced common parameter layers are merged into layer 2.

### 6.1 Set up chain

A setup chain is a sequence of nodes from the plan root to the leaves. Each node contributes two layers: first the attached solution, and then its own `settings`. For the same item, the one written later will take effect.

| Node | Solution | `settings` |
| --- | --- | --- |
| plan root | — | `fight.strategy_name = A` |
| Group "Mondstadt" | "Team Abyss": `fight.strategy_name = B`, `party.party_name = 深渊队` | — |
| Subgroup "Windwheel Chrysanthemum" | — | `party.party_name = 采集队` |
| Leaves "Windwheel Chrysanthemum-01" | — | — |

Results obtained for leaves:

- Combat Strategy B, source "Plan "Abyss Team" (Group "Mondstadt")";
- Team "Collection Team", source "Group "Windwheel Chrysanthemum"";
- The remaining items are default values.

### 6.2 Plan Reference

When the reference node R points to plan P, the set chain is: external ancestor → root of P → R → P internal node → leaf. The meaning is as follows:

- Plan-level settings for **P take precedence over external ancestors. ** External items can only be filled in if P is not set.
- **Settings on R (including plans) override plan-level settings on P. ** That is, replace its plan-level settings in this reference.
- **P Internal grouping and task settings are always retained. **

| Layer | `fight.strategy_name` |
| --- | --- |
| external root | A |
| root of P | B |
| Reference node R | C |
| Grouping within P | Not set → leaves get C; if set to D → leaves get D |

The current approach is to "clear the boundaries and only release parameters declared as public". The new rule is more consistent with the intuition of downward propagation and no longer requires `PublicParameters`. Task parameters belong to leaves and do not cross references. Directory references are ordinary groupings.

### 6.3 Writing capability parameters

1. First figure out the effective settings of the leaf: the value and source of each item in the directory.
2. Press the binding of the ability again and write each item to the end of the parameter path. Unbound items are ignored.

Because only the ends of the path are written, different children of `auto_fight_config` can come from different layers. Task parameters are still top-level global replacements. The shape of the parameters obtained by the executor is the same as now, and there is no need to know the setting chain.

### 6.4 Source

- **`setting_sources`**: Setting item ID → `default`, `node/<地址>` or `profile/<方案 ID>@<地址>`.
- **`parameter_sources`**: Task parameters are still recorded as usual; top-level parameters covered by binding are recorded as `settings`.
- **Interface text**: Default, plan "Daily", group "Mondstadt", plan "Team Abyss" (group "Mondstadt"), this mission.

### 6.5 Preview and run

| Situation | Operation preparation | Interface preview |
| --- | --- | --- |
| The plan is missing | Error reported, the request is not queued | Skip the plan, prompt in the tree and settings page |
| Referencing Node | Press 6.2 | The Settings page of the referencing node displays the incoming value as per 6.2; only see itself when editing the referenced plan |
| Call Override | Apply | Do Not Apply |

The original text of the plan is fixed in the snapshot. Modifying the plan will not affect queued and running requests, and the original snapshot will be used for continued operations.

## 7. Interface and interaction

Design principles:

- **Default path is short. ** Frequently used items are directly visible, advanced items are hidden, and search can directly lead to any item.
- **Changing one item means overwriting one item. ** There is no main switch, modified items are clearly marked, and inheritance can be restored individually for each item.
- **You can see the origin. ** The source is displayed next to each item. Click to see the value of the entire chain.
- **Effective immediately. ** Modifications are written immediately and automatically saved, and can be undone, consistent with the setting area on the right side of the one-stop process.

### 7.1 Entrance

| Location | Entrance | Edit Object |
| --- | --- | --- |
| Task planning page · Right-click on the plan card | Plan sharing settings... | Plan root node |
| Right-click on a blank space in the task tree | Plan sharing settings... | Plan root node |
| Right click on the node | Sharing settings... | This node |
| Node settings pop-up window | "Sharing settings" page | This node |
| Task planning page header menu | Set plan... | Plan management window |
| New one-stop service · "More" menu | Configure sharing settings... | The root node of the current configuration |
| New one-stop service · Settings area on the right | "Shared Settings" card | Selected node |

The node setting pop-up window has been changed to the left navigation: basic, task parameters, sharing settings, execution strategy, and advanced.

- Delete the three buttons and parameter preset drop-down box of "Walk, Fight and Execute".
- Capture CD cards are merged into the "Capture CD" category of shared settings.
- Advanced page retains original JSON (parameters, sharing settings, policies, sources) and "finalized parameters".
- The "Sharing Settings" page does not appear for leaves whose abilities do not have any bindings (recording playback, independent tasks in the first batch).

### 7.2 Sharing settings editor

The same control is used for node pop-up windows, plan sharing settings windows, one-stop cards (compact mode) and solution editing (scheme mode).

```
┌ 共享设置 · 分组「蒙德采集」 ───────────────────────────────────────────┐
│ 设置方案 [ 深渊队 ▾ ]  编辑方案  另存为方案…                            │
│ [🔍 搜索设置              ]   ☐ 只看本节点修改   ☐ 显示高级设置         │
├────────────────┬───────────────────────────────────────────────────────┤
│ 队伍与角色   ● │ 战斗                              影响本组 12 个任务   │
│ 战斗         ● │ ▌战斗策略        [ 那维莱特        ▾ ]   本节点      ↺ │
│ 战斗结束检测   │  战斗超时        [ 120 ] 秒             方案「深渊队」 │
│ 拾取           │  游泳检测        [ 开 ]                 计划「每日」   │
│ 行走           │  按 CD 跳过出招  [            ]          默认          │
│ 赶路           │                                                        │
│ 食物           │                                                        │
│ 采集 CD        │                                                        │
│ Shell（无任务）│                                                        │
├────────────────┴───────────────────────────────────────────────────────┤
│ 本节点覆盖 3 项              清除与继承值相同的覆盖    全部恢复继承     │
└────────────────────────────────────────────────────────────────────────┘
```

**OK:**

- **Structure. ** Each line is the name and description, editing control, source, and restore inheritance button.
- **Override markers. ** An accent color vertical bar is displayed on the left side of the item covered by this node, the source is "this node", and ↺ appears.
- The origin of the ** value. ** The source text can be clicked, and the "Origin of Value" pops up: the values ​​of each layer are listed layer by layer from the default value to this node, and the effective layer is highlighted.
- **Modification is overwritten. **
  - Modify the inherited value and create an override on this node.
  - When changing back to the same as the inherited value, the override will not be automatically deleted to avoid jumping back and forth during the input process; the in-line prompt "Same as the inherited value", and the button at the bottom can be used to clean up in batches.
- **Enter and undo. ** Invalid content in verbatim input will only be skipped and prompted. The rules are in the setting area on the right side of the same dragon; consecutive inputs of the same item are combined into one undo.

**category:**

- The dot on the navigation indicates that the category is covered by this node.
- The category header of the grouped page shows the number of affected tasks, split by type; catalog references and schedule references count as one each.
- Categories that will be used by no tasks in the group are grayed out, with a note saying "There are no tasks in this group that use these settings." It can still be set, and tasks added in the future will take effect.
-Leaves only show the categories to which their abilities are bound.

**Linkage:**

- Press `visible_when` to show or hide, for example, when the character on the road is not Mavica or "automatic", Mavica related items are hidden.
- When `party.source` is "configured according to map tracking conditions", the team name and character position are grayed out, and it is stated that they are determined by conditional configuration.
- Inline warnings when cross-constraints are violated and instructions on how to correct them at runtime.

**filter:**

- Search for matches by name, description, and ID, and the navigation shows the number of hits for each category.
- "See only the modifications of this node" is used to quickly review what has been changed on this node.

**Scheme Mode:**

- Inheritance is not shown, rows just show "set" or "unset".
- ↺ Change to "Remove".
- "See only settings" is turned on by default.

### 7.3 Setting scheme

**Choose and use:**

- The drop-down box at the top includes: unused plans, each plan (with citation count), new plan..., management plan... The replacement plan takes effect immediately and can be revoked.
- Modifications on a node will always only modify this node. To change the plan itself, click "Edit Plan." For items from a project, the source is shown as "Project "name"".

**Save as scenario:**

- Save this node's own coverage (excluding inherited ones) as a new solution.
- "This node will use this solution after saving and remove these overrides" is checked by default.

**Project management window:**

- On the left is the scheme list (name, number of citations), and on the right is the editor of scheme mode.
- Supports new creation, copy, rename, and delete.
- "Create from global configuration" will explicitly read the items in the current global automatic battle configuration and map tracking condition configuration that can correspond to the directory, and only write the items that are different from the default values ​​into new plans. Old users can use this to bring over their original global settings at once.

**Save and delete:**

- Scheme edits are drafts and saved explicitly. Show impact scope before saving, for example "Will affect 7 nodes in 3 plans; queued and running tasks are not affected".
  - Reason: The plan affects multiple plans and is not in the cancellation history of a single plan.
- Save and check revisions, report conflicts and keep drafts.
- When deleting a solution that is still referenced, the reference location is listed and the reference is required to be changed first; cascading deletion is not performed.

### 7.4 Task tree prompts

- A small marker is displayed at the end of the node line:
  - When there is coverage, the gear and coverage quantity are displayed;
  - When the plan is suspended, the plan name label is displayed;
  - Lists the setting names and values ​​covered by this node on hover.
- When a solution is missing, the marker uses a warning color.

### 7.5 Move, Paste and Undo

- **Undo. ** Changing settings and changing plans is an undoable edit in the plan document; modifications to the plan file do not enter the undo history.
- **copy. ** Preserve `settings` and `profile_id` of each node when copying subtree.
- **Paste. ** Existing "Show valid value differences before pasting" continues, expanded to include shared settings. When "Keep current effective settings" is selected, inconsistent items are written to the root node of the pasted subtree, rather than written leaf by leaf.
- **Drag. **
  - If the effective settings of any leaves change after moving, a non-modal prompt "M settings of N tasks have changed after moving" is displayed, and "View" and "Keep original values" are provided.
  - "Keep original value" is also written on the root of the moved subtree.
  - Ignore the prompt to accept inheritance of the new location.

### 7.6 New one-stop page

- The root node of the one-stop configuration is "Configuration-level Sharing Settings", which can be entered from "More → Configuration Sharing Settings...".
- When map tracking, JS, Shell or reference lines are selected, a "Sharing Settings" card is added to the settings area on the right. Compact mode of the card inline editor: no category navigation, cards arranged in category groups.
- Standalone tasks do not have shared settings before step 4.
- The left inventory row shows the same coverage and scenario markers as the task tree.

## 8. Actuator adaptation

**Map Tracking with JS:**

- The parameter shape remains unchanged, continue to use `PuloniaTaskCommonSettings.FromParameters`.
- After constructing `PathingPartyConfig`, fix `Enabled = true` and `AutoFightEnabled = true`. Combat configurations will always come from parameters and will no longer fall back to the global `AutoFightConfig`.

**Conditions for team selection:**

- `party.source` takes `fixed` (default) or `condition` and is bound to the new parameter `party_source`.
- When taking `condition`, the executor sets the new runtime properties on `PathingPartyConfig` (`JsonIgnore`, similar to `SkipPartySwitch`). `PathExecutor` Process accordingly:
  - The team name is configured and selected according to the map tracking conditions;
  - The walking bit, survival bit and its E settings are overwritten with the result of `BuildPartyConfigByCondition`;
  - The remaining fields retain parameter values, including combat, travel, pickup, food and recovery timing.
- The behavior of the old scheduler at `Enabled=false` is unchanged (full rollback). When calling map tracking from within JS, the same property is passed along with the configuration object.
- This is the only place where the global configuration is still read, as the conditional rules themselves exist in the global map tracking conditional configuration, listed as Pending S2.

**Shell:** `EnableShellConfig` is fixed to true, and each item takes the parameter value; see 4.3 for the default value.

**Ability description:**

- `PuloniaTaskDefinition` added `SettingBindings`, deleted `PublicParameters`.
- The parameter schema for `PuloniaTaskCommonSettings` no longer contains the old master switch and dead fields.

## 9. Import and old data

Pulonia has not been released yet. According to the development period agreement of [model and configuration](../model.md), schema 3 does not read schema 2:

- Old schedule files are skipped and prompted by existing "bad files" rules, and the files remain on disk.
- Data of the old scheduler, d-v3 and old one-stop are re-imported through the importer.
- Files under `presets/` will no longer be read or deleted.

The importer changes are as follows:

| Source | Convert |
| --- | --- |
| Old configuration group `ScriptGroupConfig`, `Enabled=true` | Only items that are different from the directory default value are written to `settings` of this group; to avoid the problem of writing in full and covering the upper settings now |
| Same as above, `AutoFightEnabled=false` | Combat items changed to freeze global `AutoFightConfig` on import (equivalent to the old behavior) |
| Same as above, `Enabled=false` | Write `party.source=condition`; Freeze global `AutoFightConfig`; Freeze `BuildDefault` Borrowed reply timing, prop interval, automatic medicine taking; do not write group walking and rushing items (they were ignored in the old behavior) |
| Same as above, `EnableShellConfig=false` | Do not write Shell item |
| `pathing_party_config` of d-v3 | Write node `settings` according to the same rules; directory references are written on the reference group |
| Global configuration borrowed from the old one-stop service | Directly write the task parameters of each independent task node and no longer generate presets |

The location of the frozen global configuration will be written in the difference report: "Fixed according to the global configuration at the time of import."

## 10. Layering and code placement

| Layer | Add or modify |
| --- | --- |
| Model `Pulonia/Models` | `PuloniaTask.Settings`, `ProfileId`; `PuloniaSettingsProfile`; `PuloniaTaskDefinition.SettingBindings`; snapshot fields |
| Service `Pulonia/Services` | `PuloniaSettingCatalog` (Pure data, no reference to WPF) <br>`PuloniaParameterResolver` Change to setting chain plus binding writing (still the only implementation) <br>`PuloniaTaskBuilder` Assemble setting chain, fixed solution <br>`PuloniaTaskStore` Added program addition, deletion, modification and citation statistics <br>`PuloniaTaskValidator`, `PuloniaTaskLegacyImporter` |
| Execution | Map tracking, JS, Shell executor; conditional team selection runtime properties of `PathExecutor` |
| ViewModel | `PuloniaSharedSettingsEditorViewModel` (node ​​mode, plan mode) and row VM<br> document VM’s `SetSetting`, `ResetSetting`, `ResetAllSettings`, `RemoveRedundantSettings`, `SelectProfile`<br> plan management VM<br> options inherit `PuloniaOneDragonSettingChoices` and `CombatStrategyPicker` |
| View | Shared settings editor control (including compact mode), solution management window; the window is created by `IPuloniaTaskSettingsDialogs`, the VM does not create the window directly |
| Delete | Default models, storage and drop-down boxes; `parameter_overrides` and its interface; public settings windows (`EditCommonSettings`, `PuloniaOneDragonCommonSettingsDialog`); Pulonia’s reuse of `ScriptGroupConfigView`; `PublicParameters` |

After deleting `PuloniaOneDragonCommonSettingsDialog`, the first item in [known deviation](../README.md#已知偏差) disappears. New XAML adheres to project conventions: read-only bindings explicit `Mode=OneWay`, partial styles `BasedOn` WPF-UI default styles, and class templates to verify actual instantiation and layout.

## 11. Implementation steps

1. **Directory and analysis. **
   - Content: Setting directory, binding, model fields, parser and builder, sources and snapshots, validation, importer, executor adaptation.
   - Unit testing: binding consistency (path, type, default value), chain order, deep write, reference order, import equivalence.
2. **Editor. **
   - Content: Sharing settings editor, "Sharing Settings" page of node pop-up window, planned sharing setting entrance, tree markup, and difference prompts between pasting and dragging.
   - Delete the public settings window and the interface of `parameter_overrides` at the same time.
3. **Set the plan. ** Model, save, select, save as, manage window, create from global configuration; delete preset.
4. **One-stop and independent tasks. **
   - One-stop entry and compact editor.
   - Independent tasks evaluate whether to bind one by one according to "the semantics and default values ​​are completely consistent". It is recommended to only bind the tuning categories (combat end detection, battle identification, pickup) and not the selection categories (team, battle strategy) to avoid the collection team set up in the collection group being transferred to the secret realm.

During implementation, the parsing rules of [model.md](../model.md), the node configuration of [user-interface.md](../user-interface.md), and the "Complex Rules → User Stories" table of [requirements.md](../requirements.md) are updated simultaneously.

## 12. Acceptance scenario

1. The plan is based on combat strategy A, and group G is set on B. Map tracking and JS leaves under G both show B with source "Group "G"". G resumes inheritance and shows A with source "Plan".
2. Let the group be `fight_end.fast_check_enabled` and the leaves be `fight_end.rotary_factor`. Both items in `auto_fight_config.FinishDetectConfig` of the leaf snapshot are effective, and the remaining sub-items are default values.
3. Setting the Shell timeout in a group will not affect the map tracking within the group; setting a combat strategy in a group will not affect the Shell in the group.
4. The two planned groups are linked to the same plan. After modifying the plan, both previews are updated immediately; runs queued before the modification still use the old values.
5. Reference order: external root A, referenced plan root B, reference node C, the leaves get C; the grouping within the referenced plan is set to D, and the leaves get D.
6. When the scheme file is missing, the tree and settings page will give a prompt; if the submission is rejected, it will explain which scheme is missing.
7. When a subtree is dragged to another group and the effective settings change, a prompt appears. After selecting "Keep original value", the effective value of the leaf will be the same as before the move; undo one step to return to before the move.
8. Import the old configuration group of `Enabled=false`: `party.source=condition`, and the combat settings are equal to the global automatic combat configuration at the time of import. The same route is valid `PathingPartyConfig` identically in the old scheduler and the new schedule, except for the removed master switch and dead fields.
9. At `party.source=condition`, the rush and pickup settings still take effect according to the shared settings (the old scheduler will fall back to the default values).
10. Search for "Wanye" to find Wanye pickup and Wanye team; "See only modifications of this node" only lists covered items.

## 13. TBD

| ID | Question | Suggestion |
| --- | --- | --- |
| S1 | Do you need a cross-plan "global default plan": automatically hang it on the root when creating a new plan, or serve as the outermost layer of the entire chain | Not included in the first version, use the plan root plan |
| S2 | Conditional team selection still reads the global map tracking condition configuration | Reserved; whether conditional rules will be moved to the directory is discussed separately |
| S3 | Does the plan for schema 2 require one-time conversion | Not released, no conversion. If necessary: ​​perform structural conversion first, and then use the old parsing results to compare leaf by leaf. If there is any inconsistency, write explicit values ​​on the leaves |
| S4 | The rest of the node pop-up window (basic, task parameters) has also been changed to take effect immediately, and save and cancel are removed | It is recommended to do it, consistent with the one-stop process, and be scheduled separately |
| S5 | Binding scope of independent tasks | See Section 11 Step 4 |
| S6 | After deleting `preset_selections`, the "account parameter data" of the ordinary plan trigger loses its use | Merged into D5 |
| S7 | Can C# or external request call override change shared settings | The first version does not allow it, call override only changes task parameters |

## 14. Implementation records

2026-10-27 Implementation, differences from the above:

- **One-stop does not have a built-in compact editor. ** The "Sharing Settings" card in the settings area on the right displays a summary. Click to open the same sharing settings window as the task schedule page (`PuloniaSharedSettingsWindow`, effective immediately, revocable). The editor control therefore only has node mode and scheme mode.
- **New `keymouse` category added. ** Only "Press Recording Delay Playback" (`with_delay`) is included, so that the recording playback referenced by the directory can also be controlled by the sharing settings; the recording playback leaf therefore displays "Sharing Settings".
- **The new task pop-up window only retains five common items. ** The parameters bound to the shared settings are hidden in the new pop-up window, leaving only `party_name`, `skip_party_switch`, `auto_pick_enabled`, `auto_skip_enabled`, `with_delay`; create a service and write them into the leaf's `settings`, and the remaining fields into `parameters`. If there are still task parameters left in the directory reference, an error will be reported during creation.
- **The "View" of the drag prompt is to expand the details. ** The prompt bar lists "Task: Setting item Old value → New value" (up to 30 lines) without opening the setting window. "Keep original value" and move are combined into one-step undo; if there are other edits or undos after the move, they will not be written again.
- **Estimates quoted by plan. ** The editor cannot see the inside of the referenced plan. The settings page counts all settings as references, and the drag comparison also counts all settings. When the referenced plan root itself has an item set, the prompt may be overreported; at this time, "Keep original value" is written on the reference node, which will overwrite the value of the referenced plan root (not processed yet).
- **Independent tasks are not bound. **The independent task assessment for Section 11 Step 4 has not yet begun. Overrides for independent task groups and JS group-by-resource settings from the old data are no longer imported as shared settings.
- **Snapshot compatible. ** `preset_json_by_id` is still written out (the new snapshot is an empty object); `profile_json_by_id` and `setting_sources` are not written when they are empty, and the old snapshot round trip remains unchanged.
