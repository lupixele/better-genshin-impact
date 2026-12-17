#Pulonia Physical Plan Design

Status: Proposal, not implemented ([Roadmap](../roadmap.md)Steps 11.1-11.3). Demand sources [#3396](https://github.com/babalae/better-genshin-impact/issues/3396), [#3716](https://github.com/babalae/better-genshin-impact/issues/3716).
Naming and storage have been updated from [Instance, Account and Route CD Coordination Design](../../instance-account-model.md): the ledger is renamed and the records are stored according to accounts, and the scope key is deleted.
[Return to Overview](../README.md) · [Model and Configuration](../model.md) · [Multiple Accounts](../accounts.md) · [Target Hosting Proposal](managed-hosting.md)

## 1. Positioning

The physical plan is an independent task `resin_plan` (task plan type `solo.resin_plan`), which is run in a train. It schedules five existing independent tasks in one run: synthesizing concentrated resin, automatic secret realm, automatic boss expedition, automatic secret realm danger battle, and automatic leyline flower. What to brush, how many times to brush, and what kind of resin to use for each subtask are all determined by the physical plan based on the budget. The task returns all the rewards obtained by consuming resin this time.

- **Account**: A one-stop service is responsible for account switching and UID verification (see [Multiple Accounts](../accounts.md)). The physical plan is only executed on the currently logged in account and does not save any account data.
- **Cultivation Goals**: Based on the in-game development plan, there is no separate character selection for the physical strength plan. Secret realm requirements are read through the promotion guide.
- **STATELESS**: Resin, activity and boost guides are re-read for each run, culture progress across runs is not saved. Parameters are only saved on the node.
- **Subtask is an internal step**: Do not write `PuloniaTask.Children`, and do not add a new task plan node.

| Terminology | Meaning |
| --- | --- |
| Budget | The number of resin points allowed to be consumed this time. The original essence is calculated according to the actual points, and each condensed one is calculated as 60 |
| Phase | The steps executed in a fixed order within the physical strength plan, each phase calls a subtask |
| Migration activities | Migration of earth veins, Migration of materials, and Migration of consecration. There are double rewards 3 times a day during the event |
| Double times | The "number of multiple outputs remaining today" in the details of the migration activity is recorded as r. The original 20 levels can be collected once and used once, and the 40 levels can be used 2 times |
| Transfer to receive | Use the original content to receive a few times in the event applicable content, and use the double number of times on the day, see [7.3](#73-各活动的执行方式) |
| Disorder outbreak period | The reward phase of the Netherworld battle. Only in this phase can resin be consumed in the battle |
| Improvement Guide | "Secret Realm → Improvement Guide" in the Adventure Certificate lists the secret realms that can be farmed according to the in-game development plan |
| Remaining undertaking | The remaining budget after the cultivation is completed will be used up by the first opened and available subtask |

## 2. Scope

Include:

- Settings: upper limit of stamina usage, priority for synthesis and concentration, participation in task switch, activity priority, strict activity usage;
- Scheduling of five subtasks;
- Secret realm cultivation follows the improvement guide plan;
- Identify and prioritize migration activities and disorder outbreaks;
- Summarize all rewards.

Does not include:

- Temporary resin, fragile resin and rough stone;
- Zhou Ben;
- Select a secret realm or boss according to your role;
- Automatic upgrades, breakthroughs and material synthesis;
- Relic rating;
- Share budgets across runs or accounts;
- Automatically generate task plans;
- Identification of the progress of the Dangerous War Honors: Only the execution category is reserved in this issue, see [7.9](#79-危战勋望进度识别预留).

## 3. Parameters

| Parameters | Fields | Default | Description |
| --- | --- | --- | --- |
| Stamina consumption | `max_resin` | `0` (all) | `0`: Use up all the current essence and concentrate; greater than 0: consume up to this many points this time |
| Prioritize synthesis of concentrated resin | `craft_condensed_first` | No | Yes: Synthesize and concentrate the available raw materials before brushing, see [5.3](#53-合成浓缩) |
| Participate in missions | `domain.enabled`, `boss.enabled`, `stygian.enabled`, `ley_line.enabled` | Secret realm is opened, boss level is opened, dangerous battle is opened, ley line flower blooms | The boss battle is unstable and is not enabled by default |
| Prioritize satisfaction activities | `event_priority` | Yes | Prioritize the use of resin during migration activities and disorder outbreaks, see [Section 7](#7-活动优先) (added in 11.2). When the existing node parameters are empty, they are opened by default values ​​​​|
| Strictly use 60 resin | `event_strict_resin` | No | Only effective during transfer. When r=3, close: get 2 times at level 40, consuming 80 essences; open: get 3 times at level 20, exactly 60 essences. For other r see [7.4](#74-移涌领取的用量) (added in 11.2) |

The settings of each subtask inherit its existing parameter class, nested in the node parameters (`ResinPlanSubTask<TParam>`: `enabled` and `param`). The fields in the table below are overwritten by the physical plan at runtime and are therefore hidden in the subtask settings. The remaining fields are valid as usual, such as team, battle strategy, country, promotion guide options, alternative crypts, and timeout.

| Subtask | Fields determined by physical plan |
| --- | --- |
| `domain`（`AutoDomainParam`） | `resin_usage`、`domain_name`、`sunday_selected_value`、`training_guide_calculate_runs_enabled`、`reward_recognition_enabled`、`target_items`、`training_targets_json` |
| `boss`（`AutoBossParam`） | `reward_recognition_enabled`, `target_items`; `combat_strategy_path` hidden, written at the same time as `strategy_name` when modifying the combat strategy. `resin_usage` Reserved, only take the number of times (see below) |
| `stygian` (`AutoStygianOnslaughtParam`) | `resin_usage`, and [7.9](#79-危战勋望进度识别预留) Newly added `dire_prestige_target`; `combat_script_bag_path` Hidden, cleared when modifying combat strategies |
| `ley_line`（`AutoLeyLineOutcropParam`） | `resin_usage`、`target_items` |
| `craft` (`CraftCondensedResinParam`) | `min_resin_to_keep`, and the new `craft_count` (the settings page for synthetic concentrated resin also does not display it) |

The linkage method of the combat strategy is consistent with the mission-specific settings page to avoid the hidden fields that the mission reads first and the modification will not take effect.

There are three secret realms selected by the user in the secret realm settings and read by the physical plan (the settings pop-up window contains secret realm selection boxes grouped by country):

| Field | Name | Purpose | Optional secret realm | Meaning of null value |
| --- | --- | --- | --- | --- |
| `training_guide_fallback_domain_name` | Alternative secret realm | Remaining inheritance of stage 5 | All materials and holy relic secret realm | Do not accept, keep the remaining resin |
| `material_overflow_domain_name` | 盛材移涌秘境 | 阶段 2 的盛材移涌领取 | 精通秘境、炼武秘境 | 跟随培养计划：按提升指南选择秘境 |
| `blessing_overflow_domain_name` | Consecrated Migration Secret Realm | Receiving Consecrated Migration in Phase 2 | Consecrated Migration Realm | Follow the training plan: The secret realm where the recommended holy relics are located in the character development guide |

- Two Migration Activity Secret Realm fields are added in `AutoDomainParam` (only added, not changed), and only take effect in the physical plan. In the settings, first select the source of the secret realm (follow the training plan/specify the secret realm), and save the following training plan as an empty string; the selection box will be displayed after selecting "Specify the secret realm". If no secret realm is selected, a confirmation prompt will appear.
- Ordinary automatic secret nodes do not read or display these two fields (listed as `AutoDomainSettingsViewModel.EditedParameterNames`, which is the same as the synthesized and concentrated `craft_count`).
- There is no secret realm in Leyline Shift, and the country and type set by the automatic Leyline Hanako will be used.
- The alternative secret realm has nothing to do with the migration activity, see [7.3](#73-各活动的执行方式).

Parameter description (subtask field omitted):

```json
{
  "max_resin": 0,
  "craft_condensed_first": false,
  "event_priority": true,
  "event_strict_resin": false,
  "domain": { "enabled": true, "param": { "party_name": "养成队", "training_guide_fallback_domain_name": "",
              "material_overflow_domain_name": "", "blessing_overflow_domain_name": "" } },
  "boss": { "enabled": false, "param": { "boss_name": "", "resin_usage": { "mode": "RunCount", "run_count": 1 } } },
  "stygian": { "enabled": true, "param": { "boss_num": 1 } },
  "ley_line": { "enabled": true, "param": { "country": "蒙德", "ley_line_outcrop_type": "启示之花" } },
  "craft": { "country": "枫丹" }
}
```

The leader's number of defeats follows the leader's own resin usage settings, and no additional parameters are set:

- Specified times: The maximum number of expeditions per run;
- Brushing until exhausted: There is no upper limit for the number of times, only limited by the amount of stamina and essence;
- The stamina plan only uses the original essence, and the momentary and fragile supplements in the boss settings do not take effect. The resin editor in the boss settings popup does not offer these two items (ability `ResinPlanBudget.BossCapability`);
- The bosses in the stamina plan default to "1 designated number of times" to avoid running out of resin before growing up after being turned on.

The physical plan does not use the node orchestration parameter `total_run_count_limit`.

## 4. Execution process

```mermaid
flowchart TD
    P[0 准备：读树脂，识别活动] --> C{优先合成?}
    C -- 是 --> C1[1 合成浓缩]
    C -- 否 --> E
    C1 --> E{优先满足活动且有活动?}
    E -- 是 --> E1[2 活动：地脉移涌 → 盛材移涌 → 祝圣移涌 → 紊乱爆发期]
    E -- 否 --> B
    E1 --> X{爆发期危战要求暂停养成?}
    X -- 是 --> R
    X -- 否 --> B
    B[3 首领：固定次数] --> D[4 秘境养成：提升指南]
    D --> R[5 剩余承接：危战 → 地脉花 → 备选秘境 → 保留]
    R --> S[6 汇总奖励与消耗]
```

| Stage | Execution Conditions | Content |
| --- | --- | --- |
| 0 Preparation | Always | 1. Return to the main interface, read the current value of the original, the upper limit and the amount of enrichment (`ResinRecognition.RecognizeInBigMapTopBar`) in the top bar of the big map, and calculate the budget. When the original content cannot be read, the mission fails (`resin_unknown`) and no resin is consumed. <br>2. When the "Priority Satisfaction Activity" is turned on or a dangerous battle is started, open the activity page to identify the activity, see [7.2](#72-识别方式) |
| 1 Synthetic Condensation | Turn on priority synthesis and read the concentration quantity | Press [5.3](#53-合成浓缩) to calculate the number of copies and synthesize, and re-read the top bar after completion |
| 2 Activities | Turn on the "Priority Satisfaction Activities", and recognize that migration activities or disorder outbreaks are in progress | Press [7.3](#73-各活动的执行方式) to receive migrations in sequence, and then press [7.5](#75-紊乱爆发期) to execute the crisis battle. Dangerous War pauses stages 3 and 4 after using up the resin during the outbreak period |
| 3 bosses | The boss is activated and has not been suspended during the chaos outbreak period | Set up crusade according to the leader's own resin usage (specified times or brush until exhausted), only use the original essence |
| 4 Secret Realm Cultivation | The Secret Realm is opened and has not been suspended during the disorder outbreak period | Press [Section 6](#6-秘境养成沿用提升指南) to execute. The promotion guide ends when all candidate requirements are met or the budget is exhausted |
| 5 Remaining Undertake | There is still budget remaining | Check the Dangerous Battle, Leyline Flower, and Alternative Secret Realm in order, and use the entire remaining budget from the first opened and available task; keep the remaining resin when none is available. Dangerous battle: Skip when the activity page shows that the outbreak period has ended (`event_ended`); Phase 2 will not be executed if the Dangerous Battle has already been executed; in other cases, try as usual, and it is up to the Dangerous Battle mission to judge whether it has ended |
| 6 Summary | Always | Combine the rewards and consumption of each step, see [Section 8](#8-返回结果) |

- After the subtask is executed, the holding amount is marked as changed; the top bar resin is re-read before the next stage that requires resin starts. Phases that do not execute subtasks do not read repeatedly.
- The remaining budget is deducted by points converted from `ResinUsageReport.Consumed` in the sub-task report (original points, enrichment and pre-war replenishment are 60 points each).
- When the budget is insufficient to collect once, the subsequent stages will be skipped, the reason is `budget_reached`; when the budget is sufficient but the holding amount is insufficient, the reason is `resin_exhausted`; when the resin cannot be read, only the current stage will be skipped, the reason is `resin_unknown`.
- The subtask is created directly within the physical plan and called through `ExecuteAsync` (the same way as the "Receive Daily Reward" combines subtasks), sharing the `GameRuntime` and cancellation token of the physical plan. Press `SoloTaskJson` to copy the parameters first and then rewrite them. The node parameters will not be affected.

## 5. Budget and Resin

### 5.1 point caliber

- Only use pure and concentrated products. The types of resin allowed in the sub-quest will be rewritten to these two, and the boss's pre-battle supplement (Temporary, Fragile) will be forcibly closed.
- Originality is calculated based on the actual points spent (20, 40). Each concentrated piece is worth 60 points, and you can get 3 rewards at one time.
- All modes: There is no upper limit on points, and each stage is only limited by the holding amount read at that time; the originality recovered naturally during operation will be used incidentally in the subsequent "brush to exhaustion" stage.
- Limited mode: Budget B = `max_resin`, each stage is limited by the remaining budget and the current holdings. Only the points spent to claim the prize will be counted; synthetic concentrates are conversions and will not be counted.
- When the enrichment icon is displayed but the quantity recognition fails, it is regarded as "at least 1": all modes will be refreshed until exhausted as usual, and the limited mode will not arrange the number of enrichments and will not be synthesized.

### 5.2 Resin settings at each stage

R is the remaining budget at the beginning of this stage, O and C are the current estimated pure and concentrated quantities.

| Situation | `resin_usage` of subtask |
| --- | --- |
| Transfer to receive | `PerType`: Only use the original essence (the number of times of concentration is 0), the times and levels are calculated as [7.4](#74-移涌领取的用量). When r=3, the strict closing is 40 gears 2 times (80 originals), and the strict opening is 20 gears 3 times (60 originals) |
| Leader | `RunCount = min(首领设置的次数, ⌊min(R, O)/40⌋)`; The leader will take `⌊min(R, O)/40⌋` when it is exhausted. Only originals allowed |
| Other stages in limited mode | `PerType`: Concentrated `c = min(C, ⌊R/60⌋)`, Original `min(⌊O/20⌋, ⌊(R − 60c)/20⌋)`, Gear `Only20` |
| Secret realm cultivation, disorder outbreak period, and remaining inheritance in all modes | `Exhaust`, original and condensed are allowed, and the gear is defaulted according to the mission |

When the number of times is calculated to be 0, this stage is skipped because the reason is `budget_reached`.

### 5.3 Synthetic Condensation

When "Prioritize synthesis of concentrated resin" is turned on, synthesize before brushing:

```text
可合成原粹 X = 全部模式：O；限定模式：min(O, B − 60 × C)
X = X − 活动预留 − 首领预留
份数 k = min(5 − C, ⌊X / 60⌋)
```

- In limited mode, existing concentrates will occupy the budget first to avoid synthesizing concentrates that are not used this time.
- Event reservation: Press [7.4](#74-移涌领取的用量) to reserve the original essence for each transfer that will be executed this time: strictly closed is 40 × ⌈r/2⌉, strictly opened is 20 × r (80 and 60 respectively when r=3). "Will execute" means that the prerequisite is satisfied and r > 0 (see [7.3](#73-各活动的执行方式)). Doubling only takes effect on the original, so set it aside first (added in 11.2).
- Leader reservation: When the leader is activated and has not been suspended during the chaos outbreak period, 40 × the number of times the leader is set are reserved; when the leader is exhausted, all the originals will be retained and will not be synthesized. When the priority satisfaction activity is enabled and the outbreak period is in progress, the leader will be suspended and will not be reserved.
- The two reservations are added together according to saturated addition. When the boss is exhausted (`int.MaxValue`), the result is still "all reserved" and will not overflow.
- It will not be synthesized if the concentration quantity is not recognized.
- When k is greater than 0, call the synthesis task and pass in the new `craft_count = k`. After specifying the number of copies, the synthesis task will be synthesized according to the number of copies, ignoring `min_resin_to_keep`.
- When "Priority Synthesis" is turned off, it will not be synthesized, and existing concentrates will be used as usual.

## 6. Secret Realm Development: Follow the Improvement Guide

The secret realm scheduling directly uses the existing "select a secret realm according to the promotion guide" solution (#3729) of the automatic secret realm, and there are no restrictions on the behavior:

- The demand comes from the in-game development plan. The improvement guide lists the secret realms of materials that can be farmed that day, and the floating window at the entrance shows "Cultivation Requirements X/Y".
- After the requirements for a secret realm are met, continue to the next candidate secret realm in the improvement guide until all are met or the budget is exhausted.
- Times calculation, synthetic revenue reservation, inventory update according to recognized rewards, continuation according to fixed budget when recognition fails, low risk level adaptation, diagnostic recording, these settings are all left in the `domain` sub-settings.
- Only plan talent books and weapon breakthrough materials. The secret realm of holy relics is not within the scope of cultivation.

When running this phase of the physical program, overwrite the following fields:

- `domain_name` Set as upgrade guide option, `training_guide_calculate_runs_enabled = true`, `reward_recognition_enabled = true`;
- In this call, `training_guide_fallback_domain_name` is cleared, and the alternative secret realm is changed to stage 5 for execution to ensure that the order of the remaining undertakings is fixed. The value saved by the user is unchanged.

The double number of Shengcai Shifts can be obtained separately in Phase 2 (see [7.3](#73-各活动的执行方式)). This phase will run as usual and no new parameters will be added. The original plan added `TrainingGuideEventClaims` and `TrainingGuideEventOriginalTier` at this stage, restricting the first N times to only use the original essence to receive prizes. It has been canceled. The reason is shown in [7.10](#710-设计取舍与待确认).

## 7. Activities take priority

### 7.1 Activities and Rules

| Events | Applicable content | Double rewards |
| --- | --- | --- |
| Earthline Shifting | Earthline Flower | Mora, Character Experience Book |
| Shengcai Yiyong (formerly known as Mastery Yiyong) | Mastery Secret Realm, Martial Arts Secret Realm | Talent cultivation materials, weapon breakthrough materials. Talents and weapons merged in the same event |
| Consecrated Movement | Consecrated Secret Realm | Holy Relic. There is a high probability that it will no longer be open after Rift Crisis, but support will still be retained |
| Battle in the Netherworld·Disorder Outbreak Period | Battle in the Netherworld | Not a fixed double. After meeting the conditions during the outbreak period, you can consume resin to receive holy relics, and accumulate "Dangerous War Honors" to obtain additional holy relic rewards |

General rules for migration activities:

- Each migration event is doubled 3 times per day, reset by server game day (4am).
- The doubling is automatically effective by the game: when you use the original essence to receive it in the applicable content, the game will double the number of remaining times on the day, and the physical plan does not require additional operations.
- Only the original enjoyment is doubled. Condensation neither enjoys double nor consumes double times.
- If you collect 20 levels, you can use it twice once, and if you collect 40 levels, you can use it twice. When there is only 1 time left, use 40 levels. Only half will enjoy double rewards, and the other half will be settled as normal rewards.
- The remaining double times of the day cannot be read, and all three times will be arranged. If it has been used on the same day, the excess received will be settled as a normal reward, and the resin will not be wasted.
- See [7.4](#74-移涌领取的用量) for usage of physical plan (strict switch).

### 7.2 Identification method

The identification is carried out after reading the resin in stage 0, and is executed when any condition is met: the "priority satisfaction activity" is turned on; the crisis battle is started (it is necessary to know whether the disorder outbreak period has ended). When both are closed, the active page is not opened.

Recognition steps (`ResinPlanEventDetector.DetectAsync`, implemented):

1. Return to the main interface, press F5 (`GIActions.OpenTheEventsMenu`) to open the activity page, and confirm that “Activity List” appears in the upper left corner. Press again when it is not open.
2. Press and hold W for about 4 seconds to return to the top of the list and read the screen visible at the top. New activities are ranked at the top, so only this screen can be read; activities that are not on this screen are treated as "none".
3. Click on the migration activities with keywords in the list one by one, and read the "remaining multiple output times today" in the details (such as `3/3`, `已用完`).
4. Click on Ripendanger in the list (press S to move down item by item when you can’t see it, up to 15 times), and read the chaos outbreak period prompt in the middle of the page.
5. Return to the main interface.

| Judgment results | Keywords |
| --- | --- |
| Earth Veins Shifting | "Earth Veins Shifting" |
| Shengcai Yiyong | "Shengcai Yiyong" or the old name "Mastery Yiyong" |
| Consecrated Yiyong | "Consecrated Yiyong" |
| Chaos Outbreak Period | "Disorder Outbreak Period" appears on the Netherworld War page; "Ended" appears at the same time to indicate that it has ended; otherwise, it is in progress |

Recognition result (`ResinPlanEventReport`):

| Field | Content |
| --- | --- |
| `recognized` | Whether the activity page is opened and the list is read; when false, the remaining fields do not represent the game status |
| `overflows` | One item for each migration activity: type, remaining times r ("used up" is 0, if not read, it is empty, press 3 when scheduling), daily upper limit |
| `stygian_burst` | In progress, ended, not recognized (entered the dangerous battle page but did not read the prompt), not found the dangerous battle |

- Keywords are defined in `ResinPlanEventDetector`. Only the Simplified Chinese interface is supported, which is consistent with the improvement guide; activities cannot be recognized in other languages ​​and will be processed as "no activity".
- When recognition fails, it will be treated as "no activity" and development will not be suspended.
- The existing "Disorder Outbreak Period Ended" recognition for critical battle missions will continue to take effect. When the event page misjudges, the critical battle will return to `Skipped(event_ended)`, and the physical plan will then resume stages 3 and 4.

### 7.3 How each activity is performed

The transfer collection is a sub-task performed separately in Phase 2: first use the original content to receive a few times in the applicable content of the event, and use up the double number of times that day. After the collection is completed, stages 3-5 will be carried out as usual.

| Activities | Prerequisites | Subtasks performed in Phase 2 | When the prerequisites are not met |
| --- | --- | --- | --- |
| Leyline Shifting | Leyline Flower Opens | Automatic Leyline Flower. The country, type, team, etc. follow the settings of Leymai Hanako. The resin is marked as skipped by [7.4](#74-移涌领取的用量)|, and `event_task_disabled`|
| Materials move | Secret realm opens | Automatic secret realm. When following the training plan, select the secret realm according to the improvement guide. The parameter rewriting is the same as in stage 4 (see [第 6 节](#6-秘境养成沿用提升指南)); when specifying the secret realm, refresh the secret realm. The Sunday entrance is determined by the game. Resin Press [7.4](#74-移涌领取的用量) | Secret Realm Closed: `event_task_disabled`. The designated secret realm is not a mastery or martial arts secret realm: `event_domain_missing` |
| Consecrated Shift | Secret Realm Opened | Automatic Secret Realm. When following the training plan for the Consecrated Shifting Secret Realm, first read the improvement guide and brush the first Consecrated Secret Realm in the list; when specifying a secret realm, brush that secret realm. Resin press [7.4](#74-移涌领取的用量) | Secret realm closed: `event_task_disabled`. The designated Rift is not a Consecrated Rift, or there is no Consecrated Rift in the Ascension Guide when following the training plan: `event_domain_missing` |
| Chaos outbreak period (in progress) | Crisis battle starts | Automatic secluded crisis battle, use up all remaining budget, see [7.5](#75-紊乱爆发期) | Marked as skipped, `event_task_disabled` |

- The order of execution is fixed: Earth Vein Shifting → Materials Shifting → Consecration Shifting → Chaos Outbreak Period. When the budget is not enough in limited mode, the one in front will be used first.
- When the remaining times r is 0, it is recorded as skipped, and the reason is `event_claims_used_up`.
- Judgment of secret realm type: The type of secret realm in `MapLazyAssets.Get().DomainPositionMap`. There are 22 consecrated secret realms in `BlessDomain` and `tp.json`, such as the End of Sin and the Pure Land of Rainbow Spirit; the mastery secret realm is `MasteryDomain`, and the martial arts secret realm is `ForgeryDomain`. Huangluo's holy relic is a mastery secret realm (drops a talent book), not a consecrated secret realm.
- Ordination Yiyong's "Follow the Training Plan" approach:
  1. Press [7.4](#74-移涌领取的用量) first to calculate the number of redemptions. If there is not enough resin to collect it, skip it directly and do not open the improvement guide.
  2. Call the new read-only method `ScanTrainingGuideArtifactDomainsAsync` of the automatic secret realm: Open the Adventure Certificate → Secret Realm → Improvement Guide, read the list from top to bottom, collect the consecrated secret realms in order, and return to the main interface after finishing. It reuses the scan of the material secret realm (`ScanGuideDomains`). The consecrated secret realm names that were originally only used to prove successful page recognition and then discarded are collected instead and do not enter the material planning.
  3. Take the first consecrated secret realm and use it as the object of this step. When there is no consecrated secret realm, the upgrade guide prompts that there are no training materials, or the recognition fails, it is recorded as skipped (`event_domain_missing`), indicating that the user is required to add the character to the development plan or specify the consecrated moving secret realm.
- Activity reservations before synthesis and concentration: Both Shengcai Yiyong and Consecrated Yiyong will receive reservations when following the training plan (Consecrated Yiyong will not be known until you collect it to know whether there is a consecrated secret realm in the improvement guide). When not collected, the reserved essence will be used as usual in subsequent stages, but it will be less synthesized and concentrated.
- When entering the same type of content in stages 4 and 5, if there are still double times left, the game will still automatically give double times, and the physical plan will no longer intervene.
- When there are no requirements to be refreshed on the day of the upgrade guide, no rewards will be claimed in the step of moving the materials, and the double times will not be transferred to other secret realms (not processed in the first edition).

When "Priority Satisfaction Activities" is turned off:

- Phase 2 will not be executed, and no activities will be reserved during synthesis;
- The recognition results are only used in stage 5: the activity page shows that the critical battle is skipped when the outbreak period has ended, and the critical battle is the first remaining item to be taken up when it is in progress;
- When the Yiyong activity is recognized, the log prompts once "The priority satisfaction activity is not enabled, and the Yiyong activity will not be received separately."

### 7.4 Amount of transfer received

```text
r = 今日剩余双倍次数（读不到按 3）
P = 本次可用于领取的原粹：全部模式为 O，限定模式为 min(R, O)

严格关闭：n = ⌈r / 2⌉
    P ≥ 40 × n：原粹领取 n 次，档位 Prefer40
    P < 40 × n：改按严格开启计算
严格开启：n = min(r, ⌊P / 20⌋)，原粹领取 n 次，档位 Only20
n = 0：跳过；预算不足记 budget_reached，原粹不足记 resin_exhausted
```

The `resin_usage` of the subtask is `PerType`: `counts.original = n`, `counts.condensed = 0`, `original_tier` as per the above result. The number of PerType is the number of times to claim the prize. Each time you claim 40 levels, it counts as one time and consumes 40 points. Concentrates do not enjoy double, so they are not allowed.

| Remaining times r | Strictly off (default) | Strictly on |
| --- | --- | --- |
| 3 | 40 levels × 2, 80 essence, hit 2 times | 20 levels × 3, 60 essence, hit 3 times |
| 2 | 40 levels × 1, 40 originals, hit 1 time | 20 levels × 2, 40 originals, hit 2 times |
| 1 | 40 levels × 1, 40 originals, half enjoy double | 20 levels × 1, 20 originals |
| 0 | Skip | Skip |

- Strictly close to playing less times first, allowing only half the last time to enjoy double. Strictly turning it on ensures that you can enjoy double every point of essence, but you have to play it once more.
- When the original or the budget is not enough for 40 × n, switch to 20 levels and use double as much as possible. For example r=3 but only 60 primitives remain: 20 steps × 3.
- When the subtask cannot be switched to gear 40, it will automatically switch to gear 20 (existing behavior). The actual consumption will be less and the budget will not be exceeded.
- Activity reservations before synthetic enrichment are of the same caliber: 40 × ⌈r/2⌉ for strictly closed and 20 × r for strictly open (see [5.3](#53-合成浓缩)).

Pure computation is placed at `ResinPlanBudget`:

| Method | Function |
| --- | --- |
| `BuildOverflowUsage(int? remaining, ResinPlanStock stock, int doubles, bool strict)` | Generate the resin settings received by the migration according to the above rules; when n is 0, return null |
| `OverflowReserve(int doubles, bool strict)` | The number of primordial points reserved for a transfer before synthesis |

### 7.5 Disorder outbreak period

Conditions: The "Priority Satisfaction Activity" is turned on, the dangerous battle is started, and the activity page shows that the disorder outbreak period is in progress.

1. After all the migration collection in Phase 2 is completed, the critical battle will be carried out. `resin_usage` is the same as remaining undertaking: all modes are brushed until exhausted, and limited mode generates `PerType` according to the remaining budget.
2. After the critical battle is over, decide whether to continue stages 3 and 4 based on the result:

| Crisis Battle Result | Stage 3 Boss, Stage 4 Secret Realm Development |
| --- | --- |
| `Skipped(event_ended)`: The event page misjudged, and the critical battle mission discovered that the outbreak period was over | Perform as usual |
| `Failed`, or the subtask throws a business exception | Execute as usual |
| The end reason is `TargetReached`: Xunwang reaches the goal (it will appear after [7.9](#79-危战勋望进度识别预留) is achieved) | Execute as usual |
| Other results | Marked as skipped, reason `stygian_burst` |

3. Phase 5 is no longer a dangerous battle. Leyline flowers and alternative secrets will be taken over as usual when there is still money left in the budget, such as the originality that will be naturally restored during operation.
4. No essence is reserved for the leader when synthesizing the concentrate (the leader will be suspended). Condensation can be used in dangerous battles.

### 7.6 Running sequence

`ResinPlanTask.RunAsync` Changed order:

```text
0  读取树脂；开启优先满足活动或危战开启时识别活动（7.2）
1  开启优先合成：合成浓缩，预留 = 活动预留 + 首领预留（爆发期优先时首领预留为 0）
2  开启优先满足活动：
     2.1 地脉移涌 → 盛材移涌 → 祝圣移涌：识别到才处理；前提满足且 r > 0 时按 7.4 领取，否则记为跳过
     2.2 爆发期进行中：危战用掉剩余预算，按 7.5 决定是否暂停阶段 3、4
3  首领（未暂停时）
4  秘境养成（未暂停时）
5  剩余承接：危战（已结束跳过；阶段 2 已执行则不再执行）→ 地脉花 → 备选秘境
6  汇总
```

- Use the existing `PlanUsageAsync` at the beginning of each stage: re-read the top column resin after the previous subtask has been executed, and then generate the resin settings according to the remaining budget.
- The subtask parameters in Phase 2 reuse the rewriting methods of Phases 4 and 5, only replacing `resin_usage`. The secret realm parameters were rewritten and extracted into two private methods: `BuildTrainingDomainParam` Generate promotion guide parameters (shared by Phase 2 Shengcai Yiyong follow-up training plan and Phase 4); `BuildManualDomainParam` Generate specified secret realm parameters (shared by the designated Migrations activity secret realm in Phase 2 and the Consecrated Migrants and Phase 5 alternative secret realms).
- The automatic secret realm reward collection process and the automatic Leyline Flower will not be modified. `AutoDomainParam` Only two new migration activity secret realm fields are added (see Section 3), the automatic secret realm only adds a read-only method `ScanTrainingGuideArtifactDomainsAsync`, and the JS host contract is only added but not changed.

### 7.7 Execution records and reason codes

Each item in stage 2 is recorded as a step, and the stage is the newly added `ResinPlanStage.Event` (appended at the end of the enumeration; `SoloTaskJson` is saved according to the enumeration name, without affecting the old record). If the prerequisite is not met, it will be recorded as skipping the step, and you can see "Why the event was not received" in the execution record.

| step name | object |
| --- | --- |
| Earth Vein Shift·Ley Vein Flower | Country·Type |
| Migration of Shengcai·Secret Realm Cultivation | Select the secret realm according to the improvement guide (follow the training plan) |
| Shengcai Migration·Designated Secret Land | Designated Shengcai Migration Secret Land |
| Consecrated Yiyong · Consecrated Secret Realm | The designated Consecrated Yiyong secret realm; the secret realm selected for the improvement guide when following the training plan, or "following the training plan" if not selected |
| Chaos outbreak period·Dangerous battle in the underworld | Leader N |

Added reason code (`ResinPlanReasons`):

| Reason code | Meaning | Example of description in execution record |
| --- | --- | --- |
| `event_claims_used_up` | Today’s double times have been used up | Today’s double times of Consecrated Yiyong have been used up, no longer available separately |
| `event_task_disabled` | The sub-task corresponding to the activity has not been enabled | Leyline Shifting requires the automatic Leyline Flower to be turned on |
| `event_domain_missing` | There is no secret realm available for the Shifting event: the specified secret type does not match, or there is no consecrated secret realm in the upgrade guide when consecrating the migration to follow the training plan | Consecrating the secret realm to follow the cultivation plan, but there is no holy relic secret realm in the upgrade guide: please first add the character who wants to cultivate the holy relic to the development plan in the game, or specify the consecrated shifting secret realm in the automatic secret realm setting |
| `stygian_burst` | Priority is given to the use of resin during the outbreak of disorder, and will not be performed at this stage | Priority is given to the period of outbreak of disorder, and cultivation in the secret realm is skipped |

- These reasons do not count as "resin out". `ResinPlanResults.IsExhausted` only recognizes `resin_exhausted` and `budget_reached`, and the judgment of the entire result remains unchanged.
- The `events` field only saves the recognition results, and the processing results depend on the activity steps. The "Activity Identification" line in the execution record (implemented) remains unchanged.

### 7.8 Example

Take a real run on 2026-10-29 as an example: all modes, strictly closed, original 182, condensed 0; the activity page shows "Consecrated Shift 3/3", the chaos outbreak period has ended; the upgrade guide has only one candidate secret realm "Desolate Falling Sacred Relic".

| Consecrated Yiyong Secret Realm | Execution Record |
| --- | --- |
| Follow the training plan (default), there is a consecrated secret realm in the improvement guide | 1. Consecrated Shift·Consecrated Secret Realm: Read the improvement guide, and brush the first consecrated secret realm in the list, 40 files × 2, 80 essence, 3 double copies. <br>2. Cultivation in the Secret Realm: Use the remaining 102 essences of the Holy Relic in the Desolate Land as needed. <br>3. Battle in Netherland: Skip (`event_ended`). <br>4. Remaining acceptance: If the original value is less than 20, it will no longer be accepted. |
| Following the training plan, there is no Consecrated Secret Realm in the upgrade guide | 1. Consecrated Shifting and Consecrated Secret Realm: Skip (`event_domain_missing`), please add the character to the development plan or specify the Consecrated Shifting Secret Realm. <br>2. Secret Realm Cultivation: Desolate Holy Relic, use 182 Essence as needed. <br>3. Netherland Danger Battle: Skip (`event_ended`). |
| Specify the end of sin | 1. Consecrated Shift·Consecrated Secret Realm: The end of sin, 40 files × 2, 80 essences, 3 double copies; do not read the improvement guide. <br>2. Same as the first line after that. |

Under the same conditions, if the activity is "Shengcai Migong 3/3":

1. Migration of materials·Secret Realm Cultivation: Open the promotion guide, and use the original essence level 40 to receive 2 times in the first candidate secret realm (Desolate Holy Relic), 80 original essences.
2. Secret Realm Development: Reopen the improvement guide and continue to grind according to the remaining needs. Condensation and original essence are used according to the original selection method of automatic secret realm.

### 7.9 Identification of progress in dangerous wars (reserved)

Final plan: During the disorder outbreak period, when the number of critical battle credits reaches 1,200, it will be deemed that the activity needs have been met, and the remaining budget will return to stages 3-5 for continued allocation.

In this issue, only the execution class and call point are reserved, and the identification is left blank. It will be implemented separately after the user provides a screenshot:

- Added `GameTask/AutoStygianOnslaught/StygianDirePrestigeReader.cs`:
  - Method `Task<StygianDirePrestigeProgress?> ReadAsync(GameRuntime runtime, CancellationToken ct)`, fixedly returns `null` in this period;
  - `StygianDirePrestigeProgress` contains `Current` and `Target`;
  - The class annotation states: The recognition position is the progress of the reward in the dangerous battle interface. It is expected to be called before receiving the prize. Returning `null` means it is not recognized. The caller must treat it as "unknown" instead of 0. The required screenshots are provided by the user.
- `AutoStygianOnslaughtParam` Added `DirePrestigeTarget` (`dire_prestige_target`, 0 means no limit). When the disorder outbreak period takes priority, the physical strength plan is passed in 1200 (constant `StygianDirePrestigeReader.CommendationPrestige`).
- Call `ReadAsync` before each reward in the dangerous battle mission:
  - Stop when reading `Current ≥ DirePrestigeTarget`, the end reason is `TargetReached`;
  - Continue when returning `null`, consistent with the behavior of "using the entire budget" for this period.
- After the recognition implementation is completed, only the internal logic of `ReadAsync` will be replaced. The parameters, call points and physical plan do not need to be changed.

### 7.10 Design trade-offs and pending confirmation

The following trade-offs have been confirmed by the user (2026-10-29), and 11.2 is implemented as follows:

| Number | Trade-off | Reason | Price |
| --- | --- | --- | --- |
| E1 | Shengcai Yiyong runs the promotion guide secret realm alone in Phase 2, and does not limit "only use the original essence for the first N times" in Phase 4 | The three methods of receiving the transfer are consistent; the two resin selection paths of the automatic secret realm are not changed, and the parameter of "only the original essence for the first N times" is not added to the reward process | Phase 4 will open the promotion guide again and transfer it again, which is about 1 minute longer |
| E2 | When the Consecrated Migration Secret Realm and the alternative secret realm in Phase 5 are the same secret realm, they will be entered in two times and will not be merged | Phase 2 and Phase 5 are independent, and Phase 5 may not be able to turn at all | Teleport one more time |
| E3 | Strictly closed, use 40 levels when there is 1 remaining shot | Consistent with the rule of r=3: Strictly closed, with fewer hits first | The extra 20 originals will be settled as ordinary rewards |
| E4 | When there is no demand for the upgrade guide on the day, the double times of Shengcai Shiguang will not be transferred to the alternative secret realm | The first version focuses on the main process | In this case, the double times are invalid |
| E5 | Read-only top screen of activity list | New activities are listed at the top; implemented recognition is like this | Migration activities listed below are not recognized |
| E6 | Activities are only identified when priority satisfaction activities are enabled or critical battles are enabled | The identification results are useless when both are turned off | None |

The following choices are added according to the user's requirements on 2026-10-30 (select the active secret realm in the automatic secret realm settings, and follow the training plan by default), pending acceptance:

| Number | Trade-off | Reason | Price |
| --- | --- | --- | --- |
| E7 | The migration secret realm and the alternative secret realm are set up separately, and the alternative secret realm is no longer used to consecrate the migration | The remaining resin to be brushed and the migration activity have no influence on each other; the description of the alternative secret realm is no longer dual-use | Two more setting items; for users who previously set the alternative secret realm to the consecration secret realm, the consecration migration will be changed to follow the training plan |
| E8 | When the Consecrated Migrations follow the training plan, the first Consecrated Secret Realm in the list of the Upgrade Guide shall prevail | The Upgrade Guide lists the secret realms according to the in-game development plan, and there is no data of "Character → Recommended Holy Relics" in the warehouse | Read the Upgrade Guide one more time, about 1 minute longer; the rules and ordering of the Consecrated Secret Realms listed in the Upgrade Guide need to be verified in the game |
| E9 | No additional Sunday reward serial number will be set when the Shengcai moves into the designated secret realm | The first edition focuses on the main process | Use the game's default entrance on Sundays or when it is fully open for a limited time |

## 8. Return results

The task returns `SoloTaskResult<ResinPlanData>`. In Pulonia, it is saved with the run history as `Data` of the node result.

| Field | Content |
| --- | --- |
| `rewards` | The rewards recognized in all steps are combined into one by name `RewardSummary` |
| `resin` | The total of `ResinUsageReport` in each stage (number of awards received, times of receiving various awards and consumption), the execution record is displayed as "resin usage" like a single subtask |
| `budget` | Stamina usage, starting essence and concentrate, total points consumed to receive the prize, number of synthesized concentrates |
| `events` | Activity recognition result (`ResinPlanEventReport`, see [7.2](#72-识别方式)). The processing results (execution, skipping and reasons) are recorded in the activity steps of `steps`, see [7.7](#77-执行记录与原因码) (added in 11.2) |
| `steps` | One item for each stage: stage, name, subtask ID, object (secret realm, boss, ley line type), whether to execute, result type, reason code, message, `ResinUsageReport`, reward for this step, whether the reward has been identified, number of synthesis copies |

In the execution record, `budget` is displayed as a line of "physical budget", and `steps` is displayed as a line of "Step N·Name: Result (Object): Description; Reward:..." for each stage, and the original JSON is not displayed.

Reward identification for each sub-task:

| Subtasks | Reward identification |
| --- | --- |
| Automatic secret realm, automatic boss | Already available, physical strength plan is forcibly enabled |
| Automatic Underworld Danger, Automatic Leyline Flower | Newly added: Call `RewardResultRecognizer.RecognizeMultiPage` on the prize results page and write `ResinClaimData.Rewards` |
| Synthetic Condensation | No rewards are generated, only the number of synthesized copies is recorded |

Recognition of reward results pages currently only supports 1920×1080. In other resolutions, these steps are marked as "Reward Unrecognized", and the number of reward claims and resin consumption are returned as usual.

Determination of result type:

| Result | Condition |
| --- | --- |
| `Failed` | Preparation failed; or some steps failed, and no prizes were received this time |
| `Partial` | Some steps failed, but the prize has been claimed |
| `Skipped(resin_exhausted)` | Did not claim the prize, and some stages were skipped due to insufficient budget or resin |
| `Skipped(nothing_claimed)` | No reward has been received, but there is still resin left, for example, there is no demand for the development plan and other tasks have not been started |
| `Unverified` | There is no failed step, but there is `Unverified` step |
| `Success` | Rest of cases |

## 9. One-stop access

-The mission statement is `[SoloTaskInfo("resin_plan", "体力计划", Group = "树脂与战斗", Order = 200, Scopes = SoloTaskScopes.Plan, OneDragonOrder = 2)]`.
  - Only appears in Mission Plan and a Dragon. The parameters of the independent task page come from the global configuration. The physical plan has no corresponding configuration, so it is not provided on the independent task page.
- When creating a new dragon, the default list is changed to: Receive mail → Physical plan → Receive daily rewards → Dust Song Pot.
  - The `OneDragonOrder` of the five subtasks has been changed to 0, and they can still be added individually.
  - Existing one-stop configuration will not be automatically modified.
- When the physical plan and any subtask are enabled in the same plan, the configuration summary of the one-stop list prompts the sharing of resin (the physical plan line displays "⚠ There are other resin-consuming tasks in the plan, which will share resin with the physical plan", and the subtask line displays "⚠ shares the resin with the physical plan"), which does not prevent the operation.
- The configuration summary of the stamina plan in the one-stop list shows the stamina usage, whether to prioritize synthesis and the tasks involved.

## 10. Failure, cancellation and continuation

- When the subtask returns `Failed` or throws a business exception (such as promotion guide identification failure), the step is recorded as a failure. The physical plan is to return to the main interface, re-read the resin, and then continue with the subsequent stages.
- Canceling and running context stops being thrown directly out, consistent with other independent tasks. At this time, the results will not be returned, and the rewards received will only be recorded in the log.
- Continuation of the run will re-implement the entire physical strength plan. Because it is stateless, it will be recalculated according to the current resin, activity and promotion guidelines, and the needs that have been met will not be repeated.
- Preventing repeated awarding is the responsibility of each sub-task's own awarding process, and the physical plan does not increase the ledger.

## 11. Class diagram

`existing` is an existing type, `existing_extension` is an existing type that needs to be extended, `planned` is a new type, and `reserved` is a type that is only reserved and left blank for implementation in this period.

```mermaid
classDiagram
    direction LR
    class ResinPlanTask {
        <<planned>>
        +RunAsync(ResinPlanParam, ct) SoloTaskResult~ResinPlanData~
    }
    class ResinPlanParam {
        <<planned>>
        +int MaxResin
        +bool CraftCondensedFirst
        +bool EventPriority
        +bool EventStrictResin
        +Domain Boss Stygian LeyLine 子任务开关与参数
        +CraftCondensedResinParam Craft
    }
    class ResinPlanBudget {
        <<planned>>
        纯计算：各阶段树脂设置、移涌领取用量、合成份数与预留、点数折算
    }
    class ResinPlanResults {
        <<planned>>
        纯计算：合并奖励、合计树脂、整次结果
    }
    class ResinPlanData {
        <<planned>>
        +RewardSummary Rewards
        +ResinUsageReport Resin
        +Budget 预算
        +Events 活动
        +Steps 阶段结果
    }
    class ResinPlanEventDetector {
        <<existing>>
        +ResinPlanEventDetector(GameRuntime)
        +DetectAsync(ct) ResinPlanEventReport
        活动名称关键词
    }
    class StygianDirePrestigeReader {
        <<reserved>>
        +int CommendationPrestige = 1200
        +ReadAsync(runtime, ct) 本期返回 null
    }
    class SoloTaskRegistry {
        <<existing>>
        +Get(taskId) SoloTaskDescriptor
    }
    class ResinRecognition {
        <<existing>>
        +RecognizeInBigMapTopBar(capture)
    }
    class AutoDomainTask {
        <<existing>>
    }
    class AutoStygianOnslaughtTask {
        <<existing_extension>>
        奖励识别
        领奖前读取勋望进度
    }
    class AutoLeyLineOutcropTask {
        <<existing_extension>>
        奖励识别
    }
    class AutoBossTask {
        <<existing>>
    }
    class GoToCraftingBenchTask {
        <<existing_extension>>
        指定合成份数
    }
    ResinPlanTask ..> ResinPlanParam
    ResinPlanTask ..> ResinPlanData
    ResinPlanTask ..> ResinRecognition : 读树脂
    ResinPlanTask ..> ResinPlanEventDetector : 识别活动
    ResinPlanTask ..> ResinPlanBudget : 生成树脂设置
    ResinPlanTask ..> ResinPlanResults : 汇总
    ResinPlanTask ..> AutoDomainTask : ExecuteAsync
    ResinPlanTask ..> AutoBossTask : ExecuteAsync
    ResinPlanTask ..> AutoStygianOnslaughtTask : ExecuteAsync
    ResinPlanTask ..> AutoLeyLineOutcropTask : ExecuteAsync
    ResinPlanTask ..> GoToCraftingBenchTask : ExecuteAsync
    AutoStygianOnslaughtTask ..> StygianDirePrestigeReader : 达到目标即停
```

Physical planning has no persistent entities and does not require an ER diagram: parameters are saved on the nodes and results are saved in the run history.

## 12. Interface

Settings view of physical strength plan (View and ViewModel under `SoloTaskSettings`):

```text
限定体力用量      [关]      展开：最多消耗 [ 180 ] 点
优先合成浓缩      [关]      展开：合成台所在地区 枫丹 ▼
参与的任务
  自动首领讨伐    摘要（含讨伐次数）  [设置] [ ]
  自动秘境        摘要  [设置] [✔]
  自动幽境危战    摘要  [设置] [✔]
  自动地脉花      摘要  [设置] [✔]
优先满足活动      [开]      （11.2）
  严格使用 60 树脂 [关]    关闭时，移涌活动用 40 档刷两次，共消耗 80 树脂
  说明：盛材移涌与祝圣移涌的秘境在自动秘境的“设置”中选择，默认跟随培养计划；地脉移涌使用自动地脉花的国家与类型
执行顺序          读取树脂 → 识别活动 → 合成 → 活动（移涌领取 → 紊乱爆发期）→ 首领 → 秘境养成 → 剩余：危战 → 地脉花 → 备选秘境
```

- The "Priority Satisfaction Activity" card is placed after "Quests Involved" and before "Execution Order", with the same style as "Priority Synthesis Enrichment": the head switch is bound to `event_priority`, the "Use Strictly 60 Resin" in expanded content is bound to `event_strict_resin`, and is disabled when `event_priority` is closed.

- The requirements for secret realms come from the in-game development plan. The interface prompts the user to first add the characters to be cultivated into the development plan in the game; for the remaining roles, the alternative secret realms in the secret realm settings will be used, and for the migration activities, the Shengcai Migration Secret Realm and the Consecrated Migration Secret Realm in the secret realm settings will be used (see Section 3).
- The summary of the sub-task card lists the key settings that have been filled in (team, alternative secrets, manually designated migration activity secrets, bosses, countries, etc.); it will not be displayed when following the training plan. The boss card also shows resin usage, such as "Received 1 prize · Original".
- In the setting card of the Secret Realm of the Migration Event, first select the secret realm source (two single options: "Follow the training plan" and "Specify the secret realm"). After selecting the designated secret realm, the selection box will be displayed. The selection box is the same as the alternative secrets (grouped by country). Only the corresponding types of secrets are listed, excluding "Follow the Training Plan". Options are provided by the field view model by Schema tag `x-domain-picker` (`fallback`, `material_overflow`, `blessing_overflow`).
- The "Settings" of the subtask opens the subtask settings window of the physical plan: press the task parameter Schema to generate the same setting items as the one-stop general card. The fields determined by the physical plan in the section 3 table are not displayed. The top of the window states that these fields are determined by the physical plan. When confirmed, press Schema to verify and cancel discarding the draft.
  - Do not reuse the exclusive settings page for each mission, because the exclusive page will edit resin usage and secret realm selection, which are not effective or supported in the physical plan.
  - Relevant fields in the improvement guide (brushing preferences, synthetic income reservation, reward identification, low adventure level adaptation, alternative secret realms, etc.) have been supplemented with Chinese names, descriptions and options, and general cards for ordinary automatic secret realm nodes will also benefit.
- Execution records are displayed by stage: objects, number of times to receive rewards, resin usage, rewards, and reasons for skipping.
- Changing settings will not operate the game. The new page follows the project’s MVVM, Behaviors, and `ThemedMessageBox` specifications.

## 13. Basis

Game rules are subject to in-game announcements:

- Event name, applicable content, and reward mechanism during the disorder outbreak period: compiled and confirmed by the user (2026-10-25).
- Level 40 consumes 2 doubles: Confirmed by user (2026-10-25).
- The migration activity is available 3 times a day, only effective for the original essence, and the concentration does not enjoy double: [Game8 成 Material Migration](https://game8.jp/genshin/661211), [Game8 Consecrated Migration](https://game8.jp/genshin/676971), [Fandom Earthline Migration](https://genshin.fandom.com/wiki/Ley_Line_Overflow). User confirmed.
- Each condense is synthesized from 60 essences, and you can get 3 rewards at one time: [GameWith](https://gamewith.jp/genshin/article/show/236811).
- The reward for accumulating 1200 honors during the disorder outbreak period: [Game8](https://game8.co/games/Genshin-Impact/archives/532636). The user has confirmed that it can be read.

The content of external materials has been rewritten and organized.

## 14. Step-by-step delivery and acceptance

Each sub-step is submitted separately and waits for user acceptance. The progress recognition of "Dangerous Battle" is not within 11.1-11.3, and the user will provide a screenshot and schedule it separately.

| Sub-steps | Delivery | Key points for acceptance |
| --- | --- | --- |
| 11.1 Skeleton | Parameters and setting view, reading resin, budget, synthesis concentration (including `craft_count`), boss, secret realm cultivation (enhancement guide), remaining inheritance, result summary, one-stop default list | The budget limit is in effect; the leader is not executed by default; the improvement guide can be used to brush multiple secret realms; the remaining resin is taken over in order; the result includes the rewards and consumption of all steps |
| 11.2 Activity Priority | `ResinPlanEventDetector` (identification completed), Earth Line Shifting, Sheng Material Shifting and Consecrated Shifting Collection ([7.3](#73-各活动的执行方式), [7.4](#74-移涌领取的用量)), Strict 60 Options, Disorder Outbreak Period ([7.5](#75-紊乱爆发期)), Activity Steps and Reason Codes ([7.7](#77-执行记录与原因码)), and `StygianDirePrestigeReader` Reserved Classes and Call Points | r=3 When turned off, strictly use level 40 to brush twice for a total of 80 essences, and when turned on, use level 20 to brush three times for a total of 60 essences; no need to concentrate to get double; essences are reserved for activities before synthesis; cultivation is suspended during the outbreak period; cultivation is normal when the activity cannot be recognized; when the prerequisites are not met, the execution record states the reasons |
| 11.3 Completion of reward identification | Reward identification of Dangerous Battle and Leyline Flower | The rewards of the four sub-tasks all appear in the results; there is a clear mark when the resolution is not supported |

Acceptance scenario (user uses real data and selects according to the current sub-step):

1. The resin is used up in all modes; when the limit is 120 points, the actual consumption does not exceed 120 points.
2. When priority synthesis is turned on, the number of synthesized copies leaves the original essence for subsequent boss and migration activities; when it is turned off, it will not be synthesized.
3. After the first secret realm in the upgrade guide is satisfied, continue to the next candidate secret realm; after all are satisfied, the remaining budget can be used to enter the Leyline Flower or alternative secret realm.
4. The leader is not executed by default; after turning it on, the leader will be defeated according to his own resin usage settings (specified times or brushed until exhausted), without using Moment or Fragility.
5. During the Earth Vein Shift, you can receive 40 gears twice when it is strictly closed, and you can receive 20 gears 3 times when it is on; it will not be affected when there is no activity.
6. During the transfer of materials, in Phase 2, you can only use the original essence to receive it in the secret realm of the upgrade guide according to the rules in Article 5. After that, the secret realm cultivation will return to the normal selection.
7. During the Consecrated Shifting Period, when the Consecrated Shifting Secret Realm follows the training plan, read the upgrade guide and refresh the first Consecrated Secret Realm in it; when there is no Consecrated Secret Realm in the upgrade guide, the execution record will display `event_domain_missing` and an explanation. When specifying a consecrated secret realm, brush the secret realm directly. In both cases collection is subject to the rules of Article 5.
7a. When the Shengcaiyong secret realm is designated as a mastery or martial arts secret realm, the secret realm will be refreshed in stage 2; when following the training plan, it is the same as Article 6. The two Migration Activity Secret Realm fields do not appear in the settings of ordinary automatic secret realm nodes.
8. When the activity page shows that the disorder outbreak period is in progress, the dangerous battle uses resin first, and the cultivation of leaders and secret realms is suspended; the cultivation will be automatically resumed after the outbreak period is over.
9. After a subtask fails, subsequent stages continue to execute, and the result is `Partial`, along with the reason for the failure.
10. After switching accounts in one-stop service, the physical strength plan will be recalculated according to the improvement guide of the new account.
11. When the physical plan and a separate automatic secret realm are enabled in the same plan, there will be a prompt for sharing resin.

The implementation complies with the project MVVM, Chinese annotations and UTF-8 BOM-free specifications, and the compilation verification is performed according to AGENTS.md. New parameter class attributes are only added but not modified to maintain JS host contract compatibility.

## 15. Document maintenance

This article is a proposal, and the terminology is only maintained in Section 1; the stable terminology will be synchronized to [CONTEXT.md](../../../../CONTEXT.md) after the function is implemented. The implementation status and acceptance conclusion are only maintained at [roadmap](../roadmap.md).
