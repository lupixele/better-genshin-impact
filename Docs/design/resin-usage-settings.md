# Unified resin usage settings: pop-up interface, parameter contract and task adaptation

Status: Version 3 (2026-10-25), implemented according to Version 2, compiled and passed, pending interface and in-game acceptance; see [Section 12](#12-实施记录) for adjustments and verification during implementation.
Related documents: [Independent Mission Contract](task-contract.md) · [Unification of Automated Combat Strategies](auto-fight-strategy.md) · [Pulonia Physical Plan Proposal](pulonia/proposals/resin-plan.md)

Version record:

- Version 1: The resin is set as an expanded card in the exclusive settings page; it is forbidden to be momentary and fragile when the brush is exhausted; partial success is reported if the target is not reached; the independent task page is moved to the second phase.
- The second version is modified according to the review comments:
  - Resin settings are changed to **pop-up**, and each page uses the "Resin Usage" card button as the entrance (Section 7 rewritten).
  - Moment and Fragility are available in three modes and are turned off by default; confirmation is required to turn them on when they are exhausted (4.2, 7.4).
  - Because the resin is completed and returned as normal, the Message states the execution status (6.2).
  - The independent task page is accessed in this issue, the global configuration `AllConfig` is added `ResinUsage` and the old fields are migrated (5.6).
  - The game has been verified to be able to switch to 20/40, and the gear options for the three reward pop-up tasks are the same (4.4).
  - The reward collection process for boss crusade is explained and adapted separately (8.3).
  - During the development period of Pulonia, compatibility with old formats will not be considered and related migration content will be deleted; problems discovered during the investigation will be dealt with as recommended (8.4).
- Version 3 (this version): Synchronize actual implementation after implementation is complete. Section 9 is changed to the actual document list, and a new section 12 is added to record implementation details, verification situations, and remaining issues that are different from the main text.

## 1. Conclusion

- **One pop-up window, one entrance**. The resin settings of automatic secret realms, automatic secret realms, automatic boss expeditions, automatic leyline flowers, and synthetic concentrated resin can all be edited in the pop-up window. There is only a "Resin Usage" card button on the settings page, which displays a summary of the current settings. Click to open the pop-up window. The same set of cards and pop-up windows are used for mission plan node settings, new one-stop, independent mission pages, and secret realm entrances on the old one-stop page.
- **Three ways to use**: brush until the resin is exhausted, specify the number of times to receive rewards, and specify each resin. The four types of resin are fixed to be used in the order of "Condensed → Original → Momentary → Fragile"; the original 20 / 40 are individually selected by the "Original Resin Gear". Moment and Fragility are turned off by default. When the brush is exhausted, a confirmation pop-up will appear when turning it on.
- **One input parameter**. The resin parameters of the four prize quests are combined into one field `resin_usage` (type `ResinUsage`). The old property names and usage of JS remain unchanged; the old fields of global configuration are migrated once when reading.
- **One parameter**. The four award-receiving tasks will return `ResinClaimData`: reward summary plus resin usage report (number of awards received, amount of various resins used, and reasons for ending). Since the resin is completed and returned normally, the execution status is written in Message.
- **Differences are expressed by capability statements**. Each mission states the supported methods, resin types, original level, and whether Moment and Fragility will be used directly when receiving the award or replenished as original before the war. The pop-up window will be grayed out and the reason will be written accordingly, and the verification will reject the parameters accordingly.
- **Choose a centralized set of rules and implement individual game operations**. "Which resin to use next time and whether the goal is achieved" is determined by purely computational `ResinClaimSelector`; recognition and clicks are still implemented by each task. The reward collection process of the boss crusade is different from the other three tasks and is adapted separately (8.3).

## 2. Current situation and problems

### 2.1 Tasks involved

| Tasks | Existing resin parameters (JSON) | Exclusive settings interface | Behavior when not specified |
| --- | --- | --- | --- |
| Automatic Secret Realm `auto_domain` | `specify_resin_use`; `original/condensed/transient/fragile_resin_use_count`; `original_resin20/40_use_count`; `resin_priority_list`; `domain_round_num` | "Resin Settings" switch adds 4 times boxes; 20 / 40 times, priority, and number of rounds only appear in general cards | Concentrate first, then pure, brush until insufficient |
| Automatic Rift Battle `auto_stygian_onslaught` | Same as Rift, without 20 / 40 and number of rounds | Same as Rift verbatim | Same as above |
| Automatic boss subjugation `auto_boss` | `specify_run_count`, `run_count`, `use_transient_resin`, `use_fragile_resin`; there is also `total_run_count_limit` in the orchestration layer | "Specify the number of successful reward collections" switch to increase the number of times and two supplementary switches | Only use the original, brush until insufficient |
| Automatic Leyline Flower `auto_ley_line_outcrop` | `count`, `is_resin_exhaustion_mode`, `open_mode_count_min`, `use_transient_resin`, `use_fragile_resin`, `is_go_to_synthesizer` | "Leyline Flower brush count" card (exhausted, minimum value, manual times); Moment, fragile only appear in general cards | Fixed 6 times |
| Synthesize concentrated resin `craft_condensed_resin` | `min_resin_to_keep` | "Keep original resin after synthesis" number box, minimum value -1 | Synthesize by default quantity |

Other tasks: automatic combat, hoeing, and path tracking do not have resin parameters; the Chensong Pot only treats resin as a commodity; the one-stop summary notification only identifies resin and does not consume it.

In addition to the exclusive settings interface, there are two old interfaces directly bound to the configuration:

- Independent quest page `TaskSettingsPage`: Secret Realm (about 1424–1549 lines), Leader (about 1882–1946 lines), Netherland (about 2190–2320 lines), Leyline Flower (about 2963–3025 lines) each have one set, binding `AllConfig`’s `AutoDomainConfig`, etc.
- Old one-stop page `OneDragonFlowPage`: The "Reward Resin Settings" pop-up layer (about 952–1110 lines) of the secret realm is bound to `AllConfig.AutoDomainConfig`, which is the same configuration as the independent mission page; the leader, Leyline Flower, and synthetic resin areas are bound to their own fields `OneDragonFlowConfig`.

### 2.2 Question

| # | Question |
| --- | --- |
| P1 | There are four models for the same thing: Secret Realm and Netherland specify the number of times for each resin; the leader specifies the total number of times; Leyline Flower is "exhaustion switch + small value + manual number of times", and the switch polarity is opposite (on means automatic calculation). |
| P2 | Inconsistent copywriting: "Reward resin settings/Specify the number of successful rewards/Leyline Flower brushing times/Resin depletion mode"; "Number of times to take the smaller value/Number of times to take the smaller value/Number of brushing times to take the smaller value"; "Brushing/Challenge/Private times" are mixed. |
| P3 | Controls and ranges are inconsistent: Moment and Fragility are times boxes in the secret realm, switches in the boss, and Leyline Flowers are hidden in general cards; the minimum number of times is 0, 1, and -1. |
| P4 | Momentary, fragile rules are inconsistent: secret realms and secluded realms can only be used when specified separately; bosses can only be used when specified times, otherwise the parameters are invalid; Leyline Flowers are also counted in exhaustion mode. |
| P5 | Parameters are scattered across the top level and are different. Physical Planning Proposal Section 3.3 requires overwriting a different set of fields for each task. |
| P6 | Some fields do not take effect: `resin_priority_list` Neither task reads, `is_go_to_synthesizer` Dimaihua does not read; `AutoDomainParam.SetDefault` also directly shares the list reference of the global configuration. |
| P7 | Select logical duplication: Secret Realm `GettingTreasure` and Secret Realm `UseResinAndCheckLast` are almost the same line by line; the resin name is a scattered Chinese literal; the public operation of the prize pop-up window `PressUseResin` is placed in `AutoDomainTask` and is called across classes by other tasks. |
| P8 | Inconsistent parameters: secret realm, boss return `RewardSummary`, netherworld, leyline flower, synthesis return `NoData`; there is no mission report on how much resin was used. |

## 3. Goals and Scope

Target:

1. The resin settings of the five tasks have the same appearance and operation in all portals: the settings page has the same card button, and the pop-up window has the same structure and copywriting.
2. The four prize-receiving tasks use the same input parameter `resin_usage` and the same output parameter structure.
3. The differences between tasks are only expressed through the ability statement; the pop-up window, verification, and physical plan read the same statement.
4. Select the rule set as a purely computational component that can be unit tested.

Entrance range:

| Entry | Edited data |
| --- | --- |
| Task plan node settings, new one-stop service (Pulonia exclusive settings view) | Node parameters `resin_usage`; synthesized into `min_resin_to_keep` |
| Pulonia general fields (scenarios without dedicated interfaces, such as public parameters) | Same as above |
| Independent task page `TaskSettingsPage` | Four task configurations of `AllConfig` `ResinUsage` |
| The secret resin entrance of the old one-stop page | `AllConfig.AutoDomainConfig.ResinUsage` (same as the independent mission page) |

Compatibility requirements:

- **JS**: Old property names and semantics of parameter classes remain available (5.5).
- **Global configuration `AllConfig`**: Migrate old fields to `ResinUsage` when reading (5.6).
- **Pulonia**: The old format is not compatible during the development period. Press [Roadmap Rule 5](pulonia/roadmap.md). Plan nodes and presets saved with old fields need to be rebuilt.

Don’t do:

- In-game operations are not unified: the reward pop-up windows of Secret Realm and Netherland, the pre-battle supplement panel of the boss, and the pre-calculation of times before the start of Leyline Flower will continue to be implemented separately.
- Implementation of non-uniform resin identification. There are currently four sets of identification reservations.
- Custom usage order and retention amount are not provided. Retention and budget are the responsibility of the physical program.
- The leader, leyline flower, and synthetic resin areas of the old one-stop page are bound to independent fields of `OneDragonFlowConfig` and maintain the original interface. They will be offline after the old page is replaced by the new one-stop page; they are converted to `resin_usage` (5.5) through the JS compatibility attribute at runtime. Because the secret realm entrance shares the same configuration as the independent mission page, it must be replaced.

## 4. Unified model

### 4.1 Terminology

| Terminology | Meaning |
| --- | --- |
| Receive a reward | Consume resin on the reward interface to receive a reward. All times will only be counted if you successfully claim the prize. |
| Available resins | The types of resins allowed to be consumed this time. |
| Order of use | Condensed → Original → Momentary → Fragile, fixed. |
| Replenish resin | Momentary, fragile. Secret Realm, Netherland, and Leyline Flowers can be directly used to receive rewards in the reward pop-up window; the leader is added to the original essence before the battle. |
| Original resin gear | When the award interface can be switched between 20 and 40, which gear should be used for this task. |
| Capability Statement | Support scope of mission statement: method, resin type, gear, supplementary method, default value and description text. |

### 4.2 Three ways to use

| Usage | Enumeration | Valid fields | End conditions |
| --- | --- | --- | --- |
| Brushing until the resin is exhausted | `Exhaust` | `allowed`, `original_tier` | The allowed resin is less than once to claim the prize |
| Designated number of times to claim prizes | `RunCount` | `run_count`, `allowed`, `original_tier` | Successfully claim `run_count`; end early when the allowed resin is insufficient |
| Specify separately by resin | `PerType` | `counts`, `original_tier` | All types of times are completed; end early when the resin corresponding to the remaining times cannot be used |

rule:

- Moment and Fragility can be used in three modes, and are turned off by default. Opening them when they are exhausted will use up the entire inventory, so confirmation is required when opening them in the pop-up window (7.4); the parameters and configuration themselves are not limited.
- Fields that are not read in the current method retain their original values, do not participate in verification, and are not read by the task. When the user switches back to the original mode, the previously filled in values ​​are still there.

### 4.3 Order of use

Fixed as concentrated → pure → momentary → fragile:

- Condensed to the front, consistent with the existing default behavior of Secret Realm, Netherland, and Leyline Flower.
- Moment and Fragility come later, as a supplement when the concentration and essence are insufficient, consistent with the current order of the designated number of times in the Secret Realm and the supplement of the boss.
- Leyline Flower is now "Condensed → Moment → Pure → Fragile", and after unification, Moment will be moved to after the original.
- `resin_priority_list` has never taken effect and will be deleted directly. No custom order is provided.

"Specify separately by resin" also follows this order: when the number of times in the previous category is completed, or when there is no such resin available in the award-receiving interface, the next category will be used.

### 4.4 Capability Statement

Capability declarations are placed at the task layer as static attributes of the task class, such as `AutoDomainTask.ResinCapability`. Pop-up windows, parameter verification, and physical planning all read it.

```csharp
/// <summary>任务对树脂使用设置的支持范围；弹窗据此置灰选项，校验据此拒绝参数。</summary>
public sealed class ResinUsageCapability
{
    /// <summary>支持的使用方式。</summary>
    public required IReadOnlySet<ResinUsageMode> Modes { get; init; }

    /// <summary>每类树脂的支持方式：不支持、领奖时直接使用、战前补充为原粹。</summary>
    public required ResinKindValues<ResinKindSupport> Kinds { get; init; }

    /// <summary>可选的原粹档位；只有 Default 时弹窗中的档位置灰。</summary>
    public required IReadOnlyList<OriginalResinTier> Tiers { get; init; }

    /// <summary>默认设置，必须与参数类无参构造得到的 resin_usage 一致。</summary>
    public required ResinUsage Defaults { get; init; }

    /// <summary>任务专属说明：不支持某项的原因、“默认”档位的含义等；为空的项使用通用文案。</summary>
    public ResinCapabilityHints Hints { get; init; } = new();
}
```

Derivation rules: When only one kind of resin is "directly used", that type is locked and turned on (the boss's original essence).

Statement of each task:

| Ability | Secret Realm | Netherland | Leyline Flower | Leader |
| --- | --- | --- | --- | --- |
| How to use | Three | Three | Three | Brushing until exhausted, specified times |
| Concentrate | Use directly | Use directly | Use directly | Not supported (currently only click "Use Original Resin" during the award process) |
| Original | Direct use | Direct use | Direct use | Direct use, fixed at 40, locked on |
| Momentary, fragile | Use directly | Use directly | Use directly | Supplement before the war to the original |
| Original gear | Default, priority 40, only use 20 | Same as left | Same as left | Default (fixed 40) |
| "Default" gear meaning | Use the current gear of the prize-receiving interface | Same as left | Switch to 40 during double events, and use the current gear of the interface for the rest | Fixed 40 |
| Default settings | Brush until exhausted; concentrated, pure | Same as left | Specify 6 times; concentrated, pure | Brush until exhausted; pure |

- Newly added abilities: "Specify the number of times to receive rewards" for Secret Realm and Netherland; "Specify the number of times to receive rewards" for Leyline Flowers; "Specify the number of times to receive rewards" for Leyline Flowers; Selection of gears for Netherland and Leyline Flowers (20 / 40 can be switched on the verified reward interface of the Netherland).
- Leaders do not support "separate designation by resin": leaders only use the original essence to receive rewards, and Moment and Vulnerability are only sources that are converted into original essence before the battle.

## 5. Enter into the participation contract

### 5.1 JSON

`resin_usage` is the top-level field of the parameter class, serialized by `SoloTaskJson` (attribute snake_case, enumeration is stored as name string):

```json
"resin_usage": {
  "mode": "PerType",
  "run_count": 1,
  "allowed": { "condensed": true, "original": true, "transient": false, "fragile": false },
  "counts": { "condensed": 2, "original": 4, "transient": 0, "fragile": 0 },
  "original_tier": "Prefer40"
}
```

| field | type | default | scope | takes effect on | meaning |
| --- | --- | --- | --- | --- | --- |
| `mode` | `Exhaust` / `RunCount` / `PerType` | See Capability Statement | Capability Statement of `Modes` | All | Usage |
| `run_count` | int | 1 (Leyline Flower 6) | 1–999 | `RunCount` | Number of times successfully claimed |
| `allowed` | Four types of Boolean | Condensed, original open; momentary, fragile closed | Unsupported types must be false; locked types must be true | `Exhaust`, `RunCount` | Available resins |
| `counts` | Four types of integers | All 0 | 0–999; unsupported types must be 0 | `PerType` | Number of times of receiving awards for each type of resin |
| `original_tier` | `Default` / `Prefer40` / `Only20` | `Default` | 能力声明的 `Tiers` | 全部 | 原粹树脂档位；`Prefer40` 在原粹不足 40 时使用 20 |

### 5.2 C# types

Put it all in `GameTask/Common/Resin/` and don’t rely on the interface.

```csharp
/// <summary>树脂使用设置：领奖类独立任务共用的入参，参数 JSON 中的字段名为 resin_usage。按值对象使用，不原地修改共享实例。</summary>
public sealed record ResinUsage
{
    /// <summary>使用方式。</summary>
    public ResinUsageMode Mode { get; set; } = ResinUsageMode.Exhaust;

    /// <summary>指定领奖次数时的成功领奖次数。</summary>
    public int RunCount { get; set; } = 1;

    /// <summary>刷至耗尽、指定次数时允许使用的树脂。</summary>
    public ResinKindValues<bool> Allowed { get; set; } = new() { Condensed = true, Original = true };

    /// <summary>按树脂分别指定时各类树脂的领奖次数。</summary>
    public ResinKindValues<int> Counts { get; set; } = new();

    /// <summary>原粹树脂档位。</summary>
    public OriginalResinTier OriginalTier { get; set; } = OriginalResinTier.Default;

    /// <summary>深拷贝；存入配置、参数或弹窗草稿时使用，避免共享嵌套实例。</summary>
    public ResinUsage Clone();

    /// <summary>按能力声明校验，只校验当前方式生效的字段。</summary>
    /// <param name="capability">任务能力声明。</param>
    /// <returns>错误说明；合法时为 null。</returns>
    public string? Validate(ResinUsageCapability capability);
}

/// <summary>按树脂种类存放的一组值；属性按使用顺序声明，JSON 键为 condensed、original、transient、fragile。</summary>
public sealed record ResinKindValues<T>
{
    /// <summary>浓缩树脂。</summary>
    public T Condensed { get; set; }

    /// <summary>原粹树脂。</summary>
    public T Original { get; set; }

    /// <summary>须臾树脂。</summary>
    public T Transient { get; set; }

    /// <summary>脆弱树脂。</summary>
    public T Fragile { get; set; }

    /// <summary>按种类读写，供按使用顺序遍历；索引器不参与序列化。</summary>
    public T this[ResinKind kind] { get; set; }
}
```

- Use `record` to obtain structural equality, and directly compare the values ​​when pop-up windows and setting VM determine "whether to modify".
- The enumerations are combined and placed in `ResinEnums.cs`, and the types marked `JsonStringEnumConverter`, `SoloTaskJson` and `AllConfig` are all saved as name strings:

| enumeration | members |
| --- | --- |
| `ResinKind` | `Condensed`, `Original`, `Transient`, `Fragile` (declared in order of use) |
| `ResinUsageMode` | `Exhaust`、`RunCount`、`PerType` |
| `OriginalResinTier` | `Default`、`Prefer40`、`Only20` |
| `ResinKindSupport` | `Unsupported`, `Direct` (used directly when receiving the prize), `Replenish` (supplemented before the war to the original essence) |
| `ResinStopReason` | `TargetReached`、`ResinExhausted`、`NoUsableOption` |

`PuloniaSoloTaskSchema` Generate nested object Schema (`additionalProperties: false`) according to System.Text.Json metadata for `resin_usage`, and the generator does not need to be modified.

### 5.3 Verification

Task `ValidateParam` calls `ResinUsage.Validate(capability)` and returns `Failed(invalid_parameter)` on failure:

1. `mode` is in `Modes` of the capability statement; `original_tier` is in `Tiers`.
2. `Exhaust`, `RunCount`: `allowed` At least one category is enabled; unsupported categories cannot be enabled; locked categories cannot be closed. `RunCount` also requires `run_count` to be 1–999.
3. `PerType`: The number of each category is 0–999, and at least one category is greater than 0; unsupported categories must be 0.

The Schema of the task plan only constrains the type, and the business scope is responsible for the above verification, which is consistent with the current division of labor. The leader's original "Only in the mode of specifying the number of expeditions can the momentary or fragile supplement be enabled" check has been deleted.

### 5.4 Old field mapping

The mapping is concentrated in `ResinUsageLegacyMapper` and is shared by JS compatible properties, `AllConfig` migration, old one-stop operation and import.

**Secret Realm, Netherland**

| old value | new value |
| --- | --- |
| `SpecifyResinUse = false` | `Exhaust`; `allowed` Condensed and original |
| `SpecifyResinUse = true` | `PerType`; `counts` Take four `*ResinUseCount` |
| Secret Realm `OriginalResin40UseCount`, `OriginalResin20UseCount` non-0 | Counted into `counts.original`. When there are only 40, the gear is `Prefer40`, when there are only 20, it is `Only20`; when the gears are not distinguished or mixed with each other, the gear is `Default`, and a warning log is recorded |
| Secret Realm `DomainRoundNum` | Do not enter `resin_usage`, reserved as JS’s additional round limit (5.5) |
| `ResinPriorityList` | Discarded (never takes effect) |

**leader**

| old value | new value |
| --- | --- |
| `SpecifyRunCount = false` | `Exhaust`; `allowed` Original, plus `UseTransientResin`, `UseFragileResin` |
| `SpecifyRunCount = true` | `RunCount`; `run_count = RunCount`; `allowed` Same as above |

**Leyline Flower**

| old value | new value |
| --- | --- |
| `IsResinExhaustionMode = false` | `RunCount`; `run_count = Count`; `allowed` Condensed, pure, plus `UseTransientResin`, `UseFragileResin` |
| Exhaust mode and take a small value | Same as above. "Take the smallest value between automatic times and manual times" is equivalent to "specify the times and end early when the resin is insufficient" |
| Depletion mode and no small value | `Exhaust`; `allowed` Same as above |
| `IsGoToSynthesizer` | Discarded (never takes effect) |

**Synthetic concentrated resin**: `min_resin_to_keep` remains unchanged, values ​​less than or equal to 0 are uniformly regarded as 0.

None of the above mappings lose behavior except for Rift Mix 20 / 40.

### 5.5 JS compatible

- The old attribute names and semantics of `AutoDomainParam`, `AutoStygianOnslaughtParam`, `AutoBossParam`, `AutoLeyLineOutcropParam` remain unchanged, marked `[JsonIgnore]`, as compatible attributes:
  - One-to-one corresponding attributes can be read and written directly `ResinUsage`: `SpecifyResinUse` and four `*ResinUseCount` in Secret Realm and Netherland; `SpecifyRunCount`, `RunCount`, `UseTransientResin`, `UseFragileResin` of the leader.
  - Attributes with combined semantics are first stored in private fields and recorded as "assigned"; the task entry call `param.ResolveResinUsage()` is normalized once according to 5.4. `OriginalResin20UseCount` and `OriginalResin40UseCount` involving the secret realm, and `IsResinExhaustionMode`, `OpenModeCountMin`, `Count`, `UseTransientResin`, and `UseFragileResin` of the Leyline Flower. The script assigns values ​​in any order with the same result.
  - The secret realm's `DomainRoundNum` and construction parameters `domainRoundNum` maintain the existing meaning: limit the number of rounds beyond `resin_usage`, and only take effect for JS and old entrances.
  - `SetResinPriorityList` is retained as a no-op and marked as `[Obsolete]` (it is not actually effective now); `IsGoToSynthesizer` is also retained as an invalid attribute.
- Entries constructed with global configuration (`new AutoDomainParam(0, path)`, `SetAutoStygianOnslaughtConfig`, etc.) are changed to `ResinUsage` of copied configuration.
- The old one-stop `OneDragonTaskItem` uses the `OneDragonFlowConfig` field to set the parameters of the leader and Leyline Flower. After being converted by the same set of compatible attributes, the code does not need to be changed.
- Behavior change: The leader in JS is `SpecifyRunCount = false` and is turned on for a moment or fragile. The original return parameters are invalid. Now press "brush until exhausted and replenish" to execute.
- `dispatcher.runAutoDomainTask`, `runAutoBossTask` The returned dictionary shape remains unchanged (6.3).
- Optional: Register host types such as `ResinUsage`, `ResinUsageMode`, etc. The new script can directly set `param.resinUsage`.

### 5.6 Global configuration (AllConfig)

| Configuration class | New field | Migration source (no longer read after migration) |
| --- | --- | --- |
| `AutoDomainConfig` | `ResinUsage` | `SpecifyResinUse`, four `*ResinUseCount`, `OriginalResin20/40UseCount`; `ResinPriorityList` discard |
| `AutoStygianOnslaughtConfig` | `ResinUsage` | `SpecifyResinUse`, four `*ResinUseCount`; `ResinPriorityList` discard |
| `AutoBossConfig` | `ResinUsage` | `SpecifyRunCount`、`RunCount`、`UseTransientResin`、`UseFragileResin` |
| `AutoLeyLineOutcropConfig` | `ResinUsage` | `Count`, `IsResinExhaustionMode`, `OpenModeCountMin`, `UseTransientResin`, `UseFragileResin`; `IsGoToSynthesizer` Discard |

- `[ObservableProperty] private ResinUsage? _resinUsage;`, no initial value. After `ConfigService.Read` is deserialized, `MigrateLegacyResinUsage()` of each configuration is called in the same place as `AutoPickConfig.MigrateLegacyConfig()`: when it is null, `ResinUsageLegacyMapper` is used to generate it from the old field. This step is also performed for new configurations, and the mapping result of the old field default value is equal to the default value of the capability declaration.
- The old fields remain in the class, the annotation is marked "Only for migration", the interface and tasks are no longer read; the deletion time will be determined separately. `AutoBossConfig` When the specified number of times is turned off, the linkage of the replenishment switch will be cleared and deleted.
- Save: `ConfigChangeTracker` only tracks the `INotifyPropertyChanged` node, `ResinUsage` is a normal value object. After the pop-up window is confirmed, the attribute value is completely replaced and the configuration is saved; no code will modify the `ResinUsage` in the configuration in place.
- `OneDragonFlowConfig` unchanged (verse 3 “don’t do”).

### 5.7 Orchestration layer (Pulonia)

| Location | Change |
| --- | --- |
| `ApplyBossRewardLimit` | `Exhaust` is converted to `RunCount`, `run_count` takes the remaining balance, `allowed` remains unchanged (it will no longer be forced to close after it is exhausted and allows replenishment); `RunCount` takes the smaller value |
| `PuloniaOneDragonSettingChoices` | Mark the `x-resin-usage` form for `resin_usage`, the common field displays the same entry card and pop-up window, and the original nested fields do not appear; delete the descriptions and options of `resin_priority_list`, `domain_round_num`, `is_resin_exhaustion_mode` |
| `PuloniaTaskFieldNames` | Added `resin_usage` → “Resin Usage”; delete replaced keys |
| `PuloniaTaskPlanDocumentViewModel.OneDragon` summary | Use `ResinUsageText.Summary` instead, same as card summary |
| `PuloniaTaskLegacyImporter` | Secret Realm, Nether Realm Copy `AllConfig` Migrated `ResinUsage`; Leader, Leyline Flower’s One-stop Field Sutra `ResinUsageLegacyMapper` Conversion |
| `PuloniaTaskResultInterpreter` | Reward entries changed from `Data.rewards.items` to read (6.3) |
| Physical Plan Proposal Section 3.3 | The rewriting of resin sources is unified into an overall rewriting `resin_usage` |

## 6. Participation Contract

### 6.1 Result data

The `TData` of the four prize-receiving tasks are unified to `ResinClaimData`:

```csharp
/// <summary>领奖类独立任务的结果数据：奖励汇总与树脂使用报告。</summary>
public sealed class ResinClaimData
{
    /// <summary>识别到的奖励；未开启奖励识别时为空。</summary>
    public RewardSummary Rewards { get; set; } = new();

    /// <summary>本次树脂使用情况。</summary>
    public ResinUsageReport Resin { get; set; } = new();
}

/// <summary>一次运行的树脂使用报告。</summary>
public sealed class ResinUsageReport
{
    /// <summary>本次使用方式。</summary>
    public ResinUsageMode Mode { get; set; }

    /// <summary>成功领奖次数。</summary>
    public int ClaimCount { get; set; }

    /// <summary>目标次数：RunCount 为 run_count，PerType 为各类之和，Exhaust 为 null。</summary>
    public int? TargetCount { get; set; }

    /// <summary>各类树脂用于领奖的次数；首领只有原粹。</summary>
    public ResinKindValues<int> Claims { get; set; } = new();

    /// <summary>各类树脂的消耗量：原粹为点数，其余为个数；首领战前补充用掉的须臾、脆弱计入这里，不计入 Claims。</summary>
    public ResinKindValues<int> Consumed { get; set; } = new();

    /// <summary>结束原因。</summary>
    public ResinStopReason StopReason { get; set; }
}
```

Example of `Data` for task plan node results:

```json
{
  "rewards": { "items": [ { "name": "某材料", "count": 3 } ] },
  "resin": {
    "mode": "RunCount",
    "claim_count": 4,
    "target_count": 6,
    "claims": { "condensed": 2, "original": 2, "transient": 0, "fragile": 0 },
    "consumed": { "condensed": 2, "original": 80, "transient": 0, "fragile": 0 },
    "stop_reason": "ResinExhausted"
  }
}
```

Synthesizing concentrated resin does not claim the prize and does not use `ResinClaimData`; it returns `CraftCondensedResinData { int? CraftedCount }` (number of crafting copies; null when crafting with the default quantity and unrecognizable).

### 6.2 Result Type and Message

**According to the resin setting, brushing will return `Succeeded` if completed, and `Unverified` will be returned if it is completed in advance. ** Rewards will only be recorded after the button is clicked successfully. Once the specified goal is reached or the brush is exhausted, the game can be confirmed and completed according to the settings; when the game ends before the settings are reached due to insufficient resin or no available options, the completion cannot be confirmed and the game will be returned by pressing "Executed, Not Verified". When material goals are enabled and all are achieved, `Succeeded` is also returned, and "material goals have been all achieved." is appended to the end of the Message. If `Partial` is not used, there is no reason code. The execution status is written in Message, and the reason is machine-readable in `Data.resin.stop_reason`.

| Situation | Result Type | `stop_reason` | Message Example (Secret Realm) |
| --- | --- | --- | --- |
| Achieved goal | `Succeeded` | `TargetReached` | The secret process has ended: received 6/6 rewards (condensed 2, original 160). |
| Brush until exhausted and claim the reward at least once | `Succeeded` | `ResinExhausted` | The secret process has ended: Received the reward 5 times (condensed 2, original 120), the resin has been used up. |
| Specify the number of times or specify separately. If the target is not reached, it will be insufficient | `Unverified` | `ResinExhausted` | The secret process has ended: 4/6 times of receiving the prize (condensed 2, original 80), the resin is insufficient, and it ends early. |
| There are no options available on the award receiving interface (recognition failure, game restrictions, etc.) | `Unverified` | `NoUsableOption` | The secret process has ended: 4/6 times of receiving awards (condensed 2, original 80), no available resin options were found, and it ended early. |
| The resin allowed at the beginning is insufficient to claim the prize once | `Skipped`, reason code `resin_exhausted` | `ResinExhausted` | The resin is insufficient and the prize has not been started. |

- Boss example: "The boss crusade process has ended: Received rewards 6/6 times (240 original essence, 2 replenished)."
- Specify examples separately: "...: Condensed 2/2, Original 3/4, insufficient resin, ended early."
- Message is generated from `ResinUsageText.Report(report)` and follows each task's existing closing message.
- When no rewards are collected once, the task does not perform any collection, so it remains `Skipped`. `resin_exhausted` Promoted from Leyline Flower’s private constant to `SoloTaskReasons.ResinExhausted`. The "insufficient resin" prompt was recognized when entering the secret realm. Now it ends with an exception. After unification, it will be changed to this line.
- For non-resin reasons such as the backpack is full, the interface has not been reached, etc., the existing `Failed` reason code for each task will still be used, and no report will be attached.

### 6.3 Consumer

| Consumer Side | Changes |
| --- | --- |
| JS `Dispatcher.ToRewardDictionary` | Change the reading to `Data.Rewards`, the shape of the dictionary obtained by the script remains unchanged |
| JS `runAutoLeyLineOutcropTask`, `runAutoStygianOnslaughtTask` | Still returns `Task`, unchanged |
| `PuloniaTaskResultInterpreter` | The reward entry is changed to be read from `rewards.items`; the "Resin Usage" entry is added and displayed with `ResinUsageText.Report` |
| Physical Plan `Data.resin.segments` | The `resin` of each segment is reported directly as the segment result |
| Old one-stop `OneDragonTaskItem` | Only look at the result type, unchanged |

## 7. UI / UX

### 7.1 Entrance: resin card button

The settings page no longer expands the specific controls of the resin, but only puts a card consistent with other settings:

```text
┌──────────────────────────────────────────────────────────┐
│ 树脂使用                                          [设置] │
│ 领奖 6 次 · 原粹 → 须臾                    （摘要，只读） │
└──────────────────────────────────────────────────────────┘
```

- Each host follows its own layout: the independent task page uses the normal setting row in the expansion area; the new one-stop exclusive settings use the `ui:CardControl` and `SoloCard` styles; the old one-stop uses the `ui:CardControl`, spacing and button alignment of the original page. The "Resin Usage" and summary are displayed on the left, and the "Settings" button on the right opens a pop-up window. There is no longer a single entry control for three containers.
- Only the summary and verification prompts share `ResinUsageSummaryTemplate`; it is directly bound to the entry ViewModel and does not look for names or ancestors across `UserControl`. The background, border and layout are the responsibility of the host.
- The summary changes with the settings, and is the same text as the summary at the bottom of the pop-up window and the summary in the task plan document.
- When the current value is illegal (such as a value written by JS or import), the summary shows the reason and a warning icon is displayed, not just the color.
- Keyboard: Tab to focus on the "Settings" button, Enter or Space to open the pop-up window.

Positioning rules: **The card is located after task goal setting and before post-end processing. **

| Entrance | Location |
| --- | --- |
| Automatic Secret Realm (Exclusive) | Combat Strategy → Secret Realm Configuration → **Resin Usage** → Decompose the Holy Relic after the end → Reward Identification |
| Automatic Underworld Battle (exclusive) | Battle strategy → Boss number → Battle team → **Resin usage** → Decompose the holy relic after the end |
| Automatic boss crusade (exclusive) | Combat strategy → Boss → Team → **Resin Usage** → Cumulative number of successful reward claims → Return to the Seven-Day Statue at the end of each round → Reward recognition → Number of retries after the character dies |
| Automatic Leyline Flower (Exclusive) | Skip the preparation process → **Resin Usage** |
| Synthetic concentrated resin (exclusive) | Region where the synthesis station is → **Resin Usage** |
| Independent task page | In each task expansion area, replace the original resin switch, times box, minimum value and other controls and place them in their original positions |
| Old one-stop page | Replaced the "reward resin setting" pop-up layer in the secret card |

### 7.2 Pop-up window structure

![Resin usage entrance and pop-up window prompts: The confirmation prompt will be turned on for a moment when the boss is defeated for a specified number of times and the secret realm is exhausted](images/resin-usage-editor.svg)

```text
┌ 树脂使用 · 自动秘境 ──────────────────────────────── ✕ ┐
│ 使用方式                                               │
│ ◉ 刷至树脂耗尽     按顺序使用允许的树脂，不足一次领奖时结束  │
│ ○ 指定领奖次数     成功领奖达到次数后结束，树脂不足时提前结束│
│ ○ 按树脂分别指定   每种树脂各领奖指定次数                   │
├──────────────────────────────────────────────────────┤
│ 领奖次数                                [   6   − + ]  │ 仅“指定领奖次数”
├──────────────────────────────────────────────────────┤
│ 可用树脂 / 各树脂领奖次数                                │
│ 浓缩树脂   说明                        [开关 或 次数框]   │
│ 原粹树脂   说明                        [开关 或 次数框]   │
│ 须臾树脂   说明                        [开关 或 次数框]   │
│ 脆弱树脂   说明                        [开关 或 次数框]   │
├──────────────────────────────────────────────────────┤
│ 原粹树脂档位   说明（随任务）               [ 默认   ▼ ]  │
├──────────────────────────────────────────────────────┤
│ 刷至树脂耗尽 · 浓缩 → 原粹      （提示）      [确定] [取消] │
└──────────────────────────────────────────────────────┘
```

1. **Title Bar**: "Resin Usage · {任务名}", close the upper right corner.
2. **How ​​to use**: Three single options, each with a line of description.
3. **Number of times to receive prizes**: Appears only when "Specify the number of times to receive prizes".
4. **Resin List**: Fixed four lines, the order is consistent with the order of use. When brushing to exhaustion and specifying the number of times, each row is a switch, and the group title is "Available Resin"; when specifying by resin, each row is a box of times, and the group title is "Number of times each resin can receive rewards."
5. **Original resin level**: drop-down box, always displayed.
6. **Bottom**: The left side is a summary, which will be replaced by prompt text when the setting is invalid; the right side is "OK" and "Cancel".

### 7.3 Interaction rules

1. **Draft Editing**. When the pop-up window opens, the current value is copied; "OK" returns the new value, "Cancel", the close button and Esc all discard modifications without confirming again.
2. **Make sure to update only the page you are on**. Whether it takes effect immediately is determined by the entrance: the task plan node settings still need to be submitted by clicking "Save" in the node pop-up window; the independent task page and the old one-stop page immediately replace the configuration value, and the configuration saving mechanism writes to the disk.
3. **Structure fixed**. All missions show the same three ways, four resin and gear rows, in the same order.
4. **Hide rows that are not related to the current mode**. "Number of times to receive prizes" only appears when the number of times is specified; the resin row switches between the switch and the number of times box.
5. **Unavailable items are grayed out and the reasons are stated, and are not hidden**. The reason is written in the description text, not just in the prompt bubble.
6. **Hidden and grayed out values ​​are retained** and will be restored after switching back. When determined, the overall return value is `ResinUsage`, and the task only reads the fields in which the current method is effective.
7. **The only type available is locked on** (the boss's original).
8. **Cannot be determined** when invalid. When specified separately by resin but all are 0, and none of the available resin categories are opened, a prompt text is displayed at the bottom and "OK" is unavailable.
9. **Open without modification**. The pop-up window will only be written back when "OK" and the value has indeed changed; open the exclusive settings with default parameters and then close them, `CollectChanges` is empty.
10. **Keyboard**. Enter is equivalent to "OK" (when available), Esc is equivalent to "Cancel"; Tab order is consistent with visual order.

### 7.4 Momentary and fragile confirmation prompt

Momentary and fragile are turned off by default. The following two operations will cause the tasks to use up their entire inventory when they are exhausted, pop up a `ThemedMessageBox` confirmation, the owner is resin pop-up, and the default button is "No":

| Trigger | Prompt | Select "Yes" | Select "No" |
| --- | --- | --- | --- |
| When brushing until the resin is exhausted, it will turn on for a moment or fragile | Secret Realm, Netherland, Leyline Flower: "When brushing until the resin is exhausted, the concentration and essence will continue to be insufficient and will continue to use {须臾树脂} until it is used up. Are you sure to turn it on?" <br> Leader: "When brushing until the resin is exhausted, the essence of 40 will continue to be replenished with {须臾树脂} until it is used up. Are you sure to turn it on?" | Keep it on | The switch will resume off |
| Switch to brush until resin is exhausted when turned on for a moment or when fragile | "Enabled {须臾树脂、脆弱树脂}. Brushing until resin is exhausted will continue to use them until they are used up. Do you want to continue using them?" | Stay on | Turn off these switches, the mode will still switch |

- When specifying the number of times to receive awards or specifying each resin, there is an upper limit on the dosage, and there will be no prompt when turning it on.
- No prompt when the pop-up window opens: the saved settings have been confirmed by the user before. Configuration migration, JS, and imported values ​​are not prompted either.
- Prompt is completed via the confirmation delegate passed in when constructing the editor VM, the VM does not create the window directly and can be replaced in unit tests.

### 7.5 Copywriting

| Location | Copywriting |
| --- | --- |
| Entrance card, pop-up window title | Resin usage; pop-up window title is "Resin usage · {任务名}" |
| How to use | Brush until the resin is exhausted / Specify the number of times to claim the prize / Specify separately by resin |
| Method description | Use the allowed resins in order, and it will end when there is less than one time to receive the prize / it will end when the number of successful prizes has been reached, and it will end early when there is insufficient resin / each resin can receive the prize a designated number of times |
| Number of times row | Number of times of receiving rewards; Note: Only counting the number of times of successfully receiving rewards |
| Group title | Available resins (Instructions: Use in order from top to bottom) / Number of times each resin has received awards (Explanation: 0 means do not use this type of resin; when a certain type is insufficient, use the next type) |
| Switch row, use directly | Condensed: used first; Original: used when the concentration is insufficient; Moment: off by default, used when the concentration and originality are insufficient after being turned on; Fragile: turned off by default, used when it is unavailable for a moment after being turned on. When the brush is exhausted, add "until exhausted" at the end of the brief and fragile description |
| Switch row, pre-battle replenishment (boss) | Original Essence: The boss reward has a fixed consumption of 40 Essence Resin; Moment: When the Essence is less than 40, it will be replenished with Essence Resin before the battle; Fragile: If it is unavailable for a moment, it will be replenished with Essence Resin before the battle |
| Times box row | Condensed: used first; Original: used after the concentration is completed; Moment: used after the original is completed; Fragile: used after a moment |
| Task not supported | General: This task cannot use {树脂名}. The ability statement gives exclusive reasons, such as "The boss crusade does not support concentrated resin for the time being" "The boss crusade is only controlled by the number of rewards received" |
| Gear | Original resin gear; Options: Default/Priority 40/Only 20; Description is the ability statement, such as "Use the current gear of the award-receiving interface by default" "The leader is fixed to use 40 original resin" |
| Summary | Brush until the resin is exhausted · Concentrate → Original; receive the award 6 times · Concentrate → Original → Moment; concentrate 2 times → Original 4 times; when the gear is not "default", add "· Original priority 40" or "· Original only 20" |
| Invalid prompt | The number of times has not been filled in / the available resin has not been selected |

Uniform wording: The number of times is always called "the number of times to receive awards", and no longer uses "the number of brushes/challenges/cruises"; the full name of resin is used; "stamina" is not used. Cards, pop-up windows, Pulonia field names, plan document summaries, and result messages all use the same set of copywriting in `ResinUsageText`.

### 7.6 Window and control specifications

| Item | Specifications |
| --- | --- |
| Window | `ResinSettingsDialog : FluentWindow`; `WindowBackdropType="Auto"`, `ExtendsContentIntoTitleBar="True"`, `Background="{DynamicResource ApplicationBackgroundBrush}"`; Width 480, `SizeToContent="Height"`, `ResizeMode="NoResize"`, `WindowStartupLocation="CenterOwner"`; The owner is the current active window (node ​​setting pop-up window, main window, etc.) |
| Number of times to receive prizes | `ui:NumberBox`, 1–999, SmallChange 1, LargeChange 5, Width 150 |
| Number of times for each resin | `ui:NumberBox`, 0–999, the rest are the same as above |
| Gear | `ComboBox`, Width 150 |
| Available resins | `ui:ToggleSwitch` |
| How to use | `RadioButton`, same as `GroupName` |
| Button | "OK" is `ui:Button Appearance="Primary"`, `IsDefault`; "Cancel" `IsCancel` |

`NumberBox` Unifies `SpinButtonPlacementMode=Inline`, `ClearButtonEnabled=False`, `ValidationMode=InvalidInputOverwritten` (out-of-range input fallback). The local style inherits the WPF-UI default style through `BasedOn`, and the spacing between groups and rows follows `SoloTaskSettingsResources.xaml`’s `SoloRow` and `SoloDescription`.

### 7.7 Synthetic concentrated resin

The synthesis task consumes raw resin to produce concentrated resin and does not receive rewards. The entrance card is the same as other tasks, the pop-up window shares the same window frame, and the content is implemented separately:

```text
┌ 树脂使用 · 合成浓缩树脂 ──────────────────────── ✕ ┐
│ 合成方式                                          │
│ ◉ 按默认数量合成   使用合成台默认数量                 │
│ ○ 保留原粹树脂     合成后至少保留指定数量的原粹树脂      │
├─────────────────────────────────────────────────┤
│ 保留数量                           [  40   − + ]  │ 仅“保留原粹树脂”
├─────────────────────────────────────────────────┤
│ 按默认数量合成                       [确定] [取消]  │
└─────────────────────────────────────────────────┘
```

- The parameters remain unchanged and are still `min_resin_to_keep`: "Synthesize according to the default quantity" write 0, "Keep the original resin" write the reserved quantity.
- Reserved quantity 1–999. When switching to "Keep Original Resin", 40 will be prefilled if there was no previous value.
- Old values ​​-1 and 0 are considered "Craft by Default Amount".
- Summary: "Synthesize with default quantity" or "Keep 40 original resin after synthesis".

### 7.8 Accessibility

- Card buttons, radio options, switches, times boxes, and drop-down boxes can all be operated with the keyboard.
- The switch and times boxes are not in the same column as the name, and need to be set to `AutomationProperties.Name` (for example, "Number of times to receive prizes with concentrated resin"); the name of the entrance card contains a summary, such as "Usage of resin: 6 times to receive prizes, Original, Moment".
- The reasons for graying out and invalid prompts are written in text, which is readable on the screen; the status does not just rely on color.

Complete WCAG compliance requires manual testing and professional review using assistive technology. This design only agrees on the above basic items.

### 7.9 Interface

**Pop-up service**: The view model does not directly create windows, and the approach is consistent with `IPuloniaTaskSettingsDialogs`.

```csharp
/// <summary>树脂设置弹窗入口；由视图层实现并注入，视图模型不直接创建窗口。</summary>
public interface IResinSettingsDialogs
{
    /// <summary>打开树脂使用弹窗编辑草稿。</summary>
    /// <param name="taskName">标题中显示的任务名。</param>
    /// <param name="capability">任务能力声明。</param>
    /// <param name="current">当前设置，弹窗内部复制后编辑。</param>
    /// <returns>点击确定时返回新设置；取消时返回 null。</returns>
    ResinUsage? EditResinUsage(string taskName, ResinUsageCapability capability, ResinUsage current);

    /// <summary>打开合成浓缩树脂的树脂设置弹窗。</summary>
    /// <param name="minResinToKeep">当前保留数量；小于等于 0 表示按默认数量合成。</param>
    /// <returns>点击确定时返回新的保留数量（0 表示按默认数量合成）；取消时返回 null。</returns>
    int? EditCraftResin(int minResinToKeep);
}
```

- Implement `ResinSettingsDialogs` on the view layer, create `ResinSettingsDialog`, and pass the confirmation delegate implemented in `ThemedMessageBox` to the editor VM (7.4).
- Registration: `App.xaml.cs` out of `services.AddSingleton<IResinSettingsDialogs, ResinSettingsDialogs>()`.

**Portal VM**: One instance for each portal for card binding.

```csharp
/// <summary>树脂使用入口：在设置页显示摘要，点击后打开弹窗，确定后整体替换设置值。</summary>
public partial class ResinUsageEntryViewModel : ObservableObject
{
    /// <summary>创建入口。</summary>
    /// <param name="taskName">任务名。</param>
    /// <param name="capability">任务能力声明。</param>
    /// <param name="value">当前设置。</param>
    /// <param name="dialogs">弹窗服务；为空时（例如测试）入口不可点击。</param>
    public ResinUsageEntryViewModel(string taskName, ResinUsageCapability capability, ResinUsage value,
        IResinSettingsDialogs? dialogs);

    /// <summary>当前设置；只通过弹窗确定或 Reset 整体替换，变化时发出 PropertyChanged。</summary>
    public ResinUsage Value { get; private set; }

    /// <summary>卡片摘要，只读。</summary>
    public string Summary { get; }

    /// <summary>当前设置不合法时的原因；合法时为 null。</summary>
    public string? Problem { get; }

    /// <summary>打开弹窗；未注入弹窗服务时不可执行。</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit();

    /// <summary>外部来源变化时同步显示，例如另一页面修改了同一份全局配置。</summary>
    /// <param name="value">新的设置。</param>
    public void Reset(ResinUsage value);
}
```

How to access each entrance:

| Entry | Value source | After confirmation |
| --- | --- | --- |
| Exclusive settings VM (four award-winning tasks) | Snapshot `Original["resin_usage"]`, use the default value of the capability if missing | `TrackEdits` forwarded to `Edited`; `CollectChanges` If the median value is different from the snapshot, write the entire `resin_usage`; `EditedParameterNames` replace the original resin field with `resin_usage` |
| Exclusive VM for synthetic concentrated resin | Snapshot `min_resin_to_keep` | VM provides `ResinSummary` and `EditResinCommand` by itself, calls `EditCraftResin`, does not use the entrance VM |
| Pulonia common fields | Node parameters `resin_usage` | Same as exclusive settings |
| `TaskSettingsPageViewModel` | `Config.XxxConfig.ResinUsage` | Overall replacement of configuration properties |
| `OneDragonFlowViewModel` (Secret Realm) | `Config.AutoDomainConfig.ResinUsage` | Same as above; the entrances of both pages subscribe to the attribute changes of the configuration and call `Reset` to keep the display consistent |

- Exclusive setup VM injects `IResinSettingsDialogs` via constructor overload marked with `[ActivatorUtilitiesConstructor]`; retains constructors that only receive `JObject` (headed by `JObject, PuloniaTaskStore?`) for `PuloniaSoloSettingsViewTests` to create with `Activator.CreateInstance`.
- `TaskSettingsPageViewModel` and `OneDragonFlowViewModel` are created by the container and can be constructed and injected.

**Pop-up content**:

```csharp
/// <summary>树脂设置弹窗内容的公共部分，窗口外框只依赖它。</summary>
public interface IResinSettingsDialogContent
{
    /// <summary>标题，例如“树脂使用 · 自动秘境”。</summary>
    string Title { get; }

    /// <summary>底部摘要。</summary>
    string Summary { get; }

    /// <summary>无效时的提示；有效时为 null。</summary>
    string? ValidationMessage { get; }

    /// <summary>“确定”是否可用。</summary>
    bool CanConfirm { get; }
}
```

- `ResinUsageEditorViewModel : ObservableObject, IResinSettingsDialogContent`: The construction parameters are task name, capability statement, current settings and confirmation delegation `Func<ResinConfirmation, Task<bool>>`; the attributes are `Mode`, `RunCount`, `Kinds` (fixed four lines), `TierChoices`, `SelectedTier`; `BuildValue()` returns the new `ResinUsage`.
- `ResinKindRowViewModel` One per line: `Kind`, `DisplayName`, `Description`, `IsAllowed`, `Count`, `IsEditable`, `ShowToggle`, `ShowCount`, `AutomationName`. The editor VM will ask you according to 7.4 when it is opened for a moment and is fragile, and will be restored when "No" is selected.
- `CraftResinEditorViewModel : ObservableObject, IResinSettingsDialogContent`: `KeepResin`, `KeepAmount`, `BuildValue()` return the reserved quantity.

**view**:

- `ResinSettingsDialog`: window frame, title bar, `ContentControl` (`HorizontalContentAlignment`, `VerticalContentAlignment` are set to `Stretch`) and bottom button; `IsEnabled` of “OK” is bound to `CanConfirm` with `Mode=OneWay`. The `DataTemplate` of the two content views are defined in the window's own resources.
- `ResinUsageEditorView`, `CraftResinEditorView`: The pop-up window content is merged into `UserControl.Resources` and `SoloTaskSettingsResources.xaml` respectively. The four-line template is also defined here and does not depend on the parent view resource.
- `ResinSettingsCard`: Entry card, dependent attributes `Summary`, `Problem`, `Command`, merging required resources by itself.
- Read-only attributes (`Summary`, `Problem`, `ValidationMessage`, `Description`, etc.) are all `Mode=OneWay`; only single options, switches, times boxes, and gears use `Mode=TwoWay`. No coding required for post-interaction.

## 8. Execution layer adaptation

### 8.1 Sharing selection rules

```csharp
/// <summary>按树脂使用设置给出下一次领奖的候选树脂并累计进度；纯计算，不操作游戏。</summary>
public sealed class ResinClaimSelector
{
    /// <summary>按本次设置和任务能力创建选择器。</summary>
    public ResinClaimSelector(ResinUsage usage, ResinUsageCapability capability);

    /// <summary>是否已达到目标；刷至耗尽时恒为 false。</summary>
    public bool IsTargetReached { get; }

    /// <summary>领奖弹窗类任务：按使用顺序返回候选，即界面当前提供、本次允许、且仍有剩余次数的树脂。任务按顺序尝试点击。</summary>
    /// <param name="offered">任务识别到的领奖界面可用树脂。</param>
    public IReadOnlyList<ResinKind> Candidates(IReadOnlySet<ResinKind> offered);

    /// <summary>首领讨伐：按使用顺序返回允许用于战前补充的树脂。</summary>
    public IReadOnlyList<ResinKind> ReplenishKinds { get; }

    /// <summary>记录一次成功领奖。</summary>
    /// <param name="kind">用于领奖的树脂。</param>
    /// <param name="originalSpent">本次消耗的原粹点数；非原粹为 0。</param>
    public void RecordClaim(ResinKind kind, int originalSpent);

    /// <summary>记录不属于领奖的消耗，例如首领战前补充。</summary>
    public void RecordConsumed(ResinKind kind, int amount);

    /// <summary>生成本次报告。</summary>
    public ResinUsageReport BuildReport(ResinStopReason reason);
}
```

- Replaced `ResinUseRecord`, the two selection codes copied in Secret Realm and Netherland, and the candidate sorting of Leyline Flower `TryUseRewardResinOnce`.
- "Is it enough after this round for the next time" is judged by the task based on its own recognition; the selector only answers "whether the goal is achieved" and "what are the candidates".
- Gear switching is a game operation and is implemented by tasks. When the original appears among the candidates, the task presses `original_tier` to decide whether to switch first.

### 8.2 Prize-receiving pop-up tasks: Secret Realm, Netherland, Earth Vein Flower

For these three tasks, the resin selection interface pops up when receiving awards, with available resins listed by row, and each has a "Use" button.

- The common operations of the reward pop-up window have been moved from `AutoDomainTask` to `GameTask/Common/Resin/ResinRewardPrompt`: click "Use" in the same row according to the resin name (original `PressUseResin`), read the original consumption (original `GetResinNum`), and switch 20 / 40 (original `SwitchOriginalResinType`). The resin name is changed to `ResinKind`, and the localization matching string is concentrated here.
- Resin that appears in the mission identification popup and is available as `offered`: Original line that says "Supplement" instead of "Use" is not counted.

| Task | Identification | Selection and award | Original position | Whether to continue to the next round | End |
| --- | --- | --- | --- | --- | --- |
| Secret Realm | Original and condensed in the top bar of the prize pop-up window (`ResinStatus`) | Selector candidate → `ResinRewardPrompt.PressUse` | `SwitchTier` | The goal has been achieved, or the allowed concentration and original identified by the top bar are insufficient and there is no opening requirement. Exit when fragile; otherwise continue | Goal achieved; no candidates; when entering the secret realm, it prompts insufficient return `Skipped` |
| Secret Realm | Same Secret Realm | Same Secret Realm (state machine `ResinSelect`) | Reuse `SwitchTier`, check whether the template is applicable to the Secret Realm interface when implementing | Same Secret Realm | Same Secret Realm; also correct 8.4 items 2 and 3 |
| 地脉花 | 开始前打开大地图识别原粹、浓缩；开启须臾或脆弱时在补充面板识别数量 | 每次领奖弹窗：选择器候选 → `PressUse` | “默认”保持双倍活动时切到 40；“优先 40”“只用 20”主动切换 | 按预计算次数逐朵执行 | `Exhaust`：按允许的树脂预计算次数并复查；`RunCount`：取预计算次数与 `run_count` 的较小值；`PerType`：以次数之和为上限；没有候选时停止 |

- Known limitations (secret realm, secluded realm): When the moment or vulnerability is turned on, the prize pop-up window cannot see their remaining balance, and you can only continue to the next round. If there are no candidates for the next prize, you will quit. In the end, you may play one more round. This is also the case now when the "number of designated resins" exceeds the holding capacity.
- Leyline Flower no longer overwrites parameter `Count`, and the precalculated results are placed in task internal variables; precalculation only counts the types opened in `allowed`.

### 8.3 Leader crusade

The reward collection process of the boss crusade is different from the above three tasks. It is adapted separately and does not use `Candidates`:

| Aspects | Secret Realm, Nether Realm, Leyline Flower | Leader Quest |
| --- | --- | --- |
| Award-receiving interface | A pop-up window lists various resins, and they can be "used" line by line | There is only a "Use Original Resin" button in the fixed area of ​​the Flower of Conquest award-winning interface |
| The resin used to receive the award | Condensed, original, momentary, fragile | Only original, fixed 40 |
| Momentary, fragile | Used directly to receive awards in the award pop-up window, it will be recorded as the number of times of receiving awards | Before the war, it is converted to original resin in the "Replenish Original Resin" panel of the big map, and it will be recorded as consumption; receiving awards is still counted as original resin |
| When to judge the resin | When receiving the prize | Before each round of battle: open the big map, press "Restore All" time to reverse the current essence; if the identification fails, leave it to the prize receiving interface |
| Judgment of insufficient | There are no candidates on the award receiving interface | The pre-war original essence is less than 40 and cannot be replenished; or "Replenish Original Resin" appears on the award receiving interface |
| Replenishment quantity | — | ⌊(upper limit − current) / 60⌋ pieces each time to avoid exceeding the upper limit; stop replenishing when it is 0 |
| Original gear | Optional | Fixed 40, gear position gray |
| How to use | Three types | Brushing until exhausted, designated number of times to receive rewards |
| Maximum number of times | `run_count` or `counts` | There is also a cumulative upper limit of `total_run_count_limit` at the orchestration layer, which is truncated by `ApplyBossRewardLimit` before execution |
| Between rounds | Continue or exit in the secret realm | Return to the Seven Heavens Statue, or relocate to the boss nearby |

process:

```text
每轮开战前：
  选择器.IsTargetReached → 结束（TargetReached）
  识别原粹（失败 → 继续开战，由领奖界面兜底）
  原粹 ≥ 40 → 开战
  原粹 < 40：
    依次取 选择器.ReplenishKinds（须臾 → 脆弱，只含 allowed 开启的）
    一个都没有或都不可用 → 结束（ResinExhausted）
    补充 → RecordConsumed(种类, 个数) → 重新识别 → ≥ 40 开战；否则尝试下一种
领奖：
  点击“使用原粹树脂”成功 → RecordClaim(Original, 40) → RewardClaimedCallback
  出现“补充原粹树脂” → 关闭提示 → 结束（ResinExhausted）
```

Code changes:

- `ValidateParam`: Delete "Only in the specified number of expeditions mode can the momentary or fragile supplement be enabled" and use `ResinUsage.Validate` instead.
- `EnsureResinBeforeRound`: Delete the branch of "the non-specified number of times mode ends directly", only check `allowed` whether to add it. When it is exhausted and replenishment is turned on, it will continue to be replenished until the fragility is exhausted (pop-up window confirmed, 7.4).
- `ShouldContinueBeforeRound` is replaced with `IsTargetReached`; `BuildSupplementalResinOptions` is replaced with `ReplenishKinds`.
- Report: `Claims.Original` is the number of times of receiving prizes, `Consumed.Original` is 40 × the number of times of receiving prizes, `Consumed.Transient` and `Consumed.Fragile` are the replenishment numbers used.
- Concentrated resin: The current process only clicks "Use original resin", and the ability is declared as not supported. If you want to support it in the future, you need to first verify in the game whether the enrichment option is available on the boss reward interface.

### 8.4 Problems discovered during the survey

Items 1–7 are handled as recommended (confirmed); item 8 is a new discovery in this version and needs to be verified in the game.

| # | Problem | Solution |
| --- | --- | --- |
| 1 | `resin_priority_list`, `is_go_to_synthesizer` do not take effect; `AutoDomainParam.SetDefault` List reference of shared global configuration (`AutoDomainParam.cs` about 135 lines) | Delete with the contract |
| 2 | Netherland `HandleContinueOrExitState` (`AutoStygianOnslaughtTask.cs` about lines 651–679) uses the “remaining amount of specified times” to determine the last round; in non-specified mode, the list is empty, and the constant judgment is the last round. Will entry into this processor not yet run validation | Ask instead for selector and current round identification results |
| 3 | The return value of `PressUseResin` is ignored in the non-specified mode of the Secret Realm, and the deduction will still be made if it is not clicked; the log prefix of the specified mode is written as "Automatic Secret Realm:" | Corrected when using the selector instead |
| 4 | Leyline Flower `HandleResinExhaustionMode` Directly rewrites the parameters `Count` | Changed to internal variables |
| 5 | The transient and fragile properties of `ResinStatus` are thrown as soon as they are accessed `NotImplementedException` | Delete these two properties |
| 6 | The synthesis task names the original number of variables as `fragileResinCount` (`GoToCraftingBenchTask.cs` about lines 149–164) | The local variables are renamed; the key of `ElementRecognition` `fragileResinCount` comes from the resource package and does not change |
| 7 | The secret realm no longer recognizes the remaining amount when there is no resin selection pop-up window (`AutoDomainTask.cs` TODO about line 1659) | Not within the scope of this design, retain the TODO |
| 8 | Exit directly as long as "Replenish Original Resin" or "Insufficient Quantity" appears in the secret realm reward pop-up window (`AutoDomainTask.cs` approximately 1519–1527 lines), and the same is true for the secret realm (approximately 791–796 lines). The Earth Vein Flower regards "replenishment" as essentially empty, still trying to be concentrated, momentary, and fragile. If the pop-up window of the secret realm also displays "Replenishing the original resin" when the essence is used up, it will no longer be able to be used after the essence is used up. Moment, Fragility | To be verified in the game. Change to: Exit only when the selector cannot provide a candidate in `offered` |

## 9. Layering and files

```text
GameTask/Common/Resin/                 任务层：与界面无关
├─ ResinEnums.cs                       ResinKind、ResinUsageMode、OriginalResinTier、ResinKindSupport、ResinStopReason
├─ ResinKindValues.cs                  按树脂种类存放的值；ResinKinds.InOrder 为固定使用顺序
├─ ResinValueExtensions.cs             ResinUsage、ResinKindValues 的深拷贝 Clone()
├─ ResinUsage.cs                       入参与校验
├─ ResinUsageCapability.cs             能力声明（含 ResinCapabilityHints）
├─ ResinCapabilities.cs                秘境、幽境、地脉花、首领四份能力声明
├─ ResinUsageLegacyMapper.cs           旧字段 → ResinUsage（JS、AllConfig 迁移、旧一条龙共用）
├─ ResinClaimSelector.cs               选择规则
├─ ResinExecutionRules.cs              最后一轮预测、无候选原因、地脉花次数预计算
├─ ResinRewardPrompt.cs                领奖弹窗公共操作（秘境、幽境、地脉花）
├─ ResinClaimResults.cs                正常完成与开始前不足两种结果的统一构造
├─ ResinUsageReport.cs                 出参报告
├─ ResinClaimData.cs                   领奖类任务结果数据
├─ CraftCondensedResinData.cs          合成浓缩树脂结果数据
└─ ResinUsageText.cs                   摘要、报告、说明与确认文案（纯文本，任务 Message、界面、Pulonia 共用）
ViewModel/Resin/
├─ IResinSettingsDialogs.cs            弹窗服务接口
├─ IResinSettingsDialogContent.cs      弹窗内容公共部分
├─ ResinUsageEntryViewModel.cs         入口卡片
├─ ResinUsageConfigBinding.cs          入口与 AllConfig 配置对象的双向同步（独立任务页、旧一条龙页共用）
├─ ResinUsageViewModelSupport.cs       参数快照读取、按任务类型查能力、无 DI 场景获取弹窗服务
├─ ResinUsageEditorViewModel.cs        弹窗内容：领奖任务
├─ ResinKindRowViewModel.cs
├─ ResinTierChoice.cs
├─ ResinConfirmation.cs                确认提示的标题与正文
└─ CraftResinEditorViewModel.cs        弹窗内容：合成浓缩树脂
View/Controls/Resin/
├─ ResinUsageResources.xaml            摘要和校验提示模板；入口容器由各宿主页面定义
├─ ResinUsageEditorView.xaml(.cs)
└─ CraftResinEditorView.xaml(.cs)
View/Windows/
├─ ResinSettingsDialog.xaml(.cs)       弹窗外框
└─ ResinSettingsDialogs.cs             IResinSettingsDialogs 实现
```

Each task class refers to the declaration in `ResinCapabilities` through the static attribute `ResinCapability`; four global configuration classes provide `MigrateLegacyResinUsage()` and `EnsureResinUsage()`.

- The dependency direction is View → ViewModel → GameTask. The task layer describes the game rules through capability statements and does not reference the interface; `ResinUsageText` and `ResinCapabilityHints` only provide text, and the interface is responsible for typesetting.
- Pulonia relies on GameTask and ViewModel, same as now.
- The pop-up window only edits `resin_usage` (combined into `min_resin_to_keep`); the leader’s cumulative reward limit is still set at the orchestration layer and remains in the leader’s exclusive view.

## 10. Decision Record

| # | Question | Conclusion |
| --- | --- | --- |
| D1 | Whether to use Moment and Fragility when the brush is exhausted | Not prohibited. Off by default; confirmation is required to turn it on when brushing is exhausted (7.4) |
| D2 | Replace Rift's 20 / 40 count with "Original Resin Slot" | Adopted. Mix the old values ​​of 20 and 40 times and migrate them to the "default" gear plus the total number of times, and record the warning log |
| D3 | Concentration and originality can be turned off separately | adopted. Enabled by default, behavior is the same as now |
| D4 | The result when the specified number of times is not completed | Returns `Unverified` according to the normal end, and the Message states the execution status (6.2); according to the setting, the brush completion is `Succeeded`; when the reward is not received once, it is `Skipped` |
| D5 | Whether the independent task page is accessed in this period | Accessed in this period; `AllConfig` Add `ResinUsage` and migrate the old fields (5.6) |
| D6 | Complete the methods and gears of each task | Adopted. The Netherworld award receiving interface has been verified to be switchable 20 / 40 |
| D7 | Usage order | Fixed, deleted `resin_priority_list` |
| D8 | Parameters for synthesizing concentrated resin | Keep `min_resin_to_keep`, do not merge into `resin_usage` |
| D9 | Interface form | Pop-up window editing, each page uses the "Resin Usage" card button as the entrance (Section 7) |
| D10 | Old format compatible | Pulonia is not compatible with old formats during development; JS and `AllConfig` remain compatible |
| D11 | Leader crusade | The process of receiving rewards is different and adapted separately (8.3) |

## 11. Step-by-step implementation and verification

| Steps | Content | Behavior Change |
| --- | --- | --- |
| 1 Contract and Task Layer | `GameTask/Common/Resin` All types; the four parameter classes are changed to `resin_usage` and JS compatible attributes are added; ability declaration; secret realm, secluded realm, and leyline flower are changed to selectors and `ResinRewardPrompt`; leaders are adapted according to 8.3; 8.4 Items 1–6 | Parameter JSON structure changes; D1, D6, D7 |
| 2 Global configuration | Four configuration classes are added `ResinUsage` and migration methods; `ConfigService.Read` calls migration; the entry of global configuration construction parameters is changed to copy `ResinUsage` | New fields in configuration files |
| 3 Parameters | `ResinClaimData`, report, Message, reason code; insufficient information when entering the secret realm is changed to `Skipped`; JS `Dispatcher`, `PuloniaTaskResultInterpreter` adaptation; synthesis task parameters | Result data structure changes; D4 |
| 4 Pop-up window and entrance | Pop-up service, window, two content views and VM, entrance card and entrance VM; DI registration | New interface |
| 5 Access to each portal | The five exclusive views are replaced and adjusted according to 7.1; Pulonia common fields, field names, summaries, old configuration import, `ApplyBossRewardLimit`; four tasks on the independent task page; the secret realm entrance of the old one-stop page | New interface |

Verification per step:

- **Compile**: Execute `dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug -nologo -tl:off -clp:ErrorsOnly` in the warehouse root directory. Do not start the main program.
- **Unit Test** (development self-examination, does not replace in-game acceptance):
  - Step 1: `ResinUsage` JSON round-trip and Schema generation; `Validate` Boundaries declared for each ability (including leader original lock); `ResinUsageLegacyMapper` Covering every line of 5.4; `ResinClaimSelector` Sequence, `RunCount` Ending early, `PerType` Jumping to the next category, brushing candidates and leaders at the moment of exhaustion to start `ReplenishKinds`；The result of assigning JS compatible properties in any order is the same.
  - Step 2: `ResinUsage` obtained by JSON migration of the old configuration; the new configuration is equal to the default value of the capability; the save is triggered after the overall replacement.
  - Step 3: The result type, Message and `stop_reason` (6.2) in each case; the dictionary returned by `Dispatcher` remains unchanged.
  - Step 4: Opening the editor VM does not produce modifications; the switching method retains the hidden value; when invalid, `CanConfirm` is false; use a substitute to confirm the two triggers of delegate verification 7.4, select "No" for recovery, and other methods do not prompt. `ResinUsageEditorView`, `CraftResinEditorView` are declared according to each capability × three ways to instantiate under the dark and light theme, `NumberBox`, `ComboBox` does not overflow and has no binding error under the 480 width.
  - Step 5: The complete set of fields of `PuloniaSoloSettingsParityTests` is unchanged from the default; `PuloniaSoloSettingsViewTests` deletes the settings of deleted attributes such as `SpecifyResinUse` and `SpecifyRunCount`, and the entry card is instantiated without binding errors; the use case of `ApplyBossRewardLimit` is changed to a new structure (retain `allowed` after brushing to exhaustion conversion).
- **In-Game Acceptance** (performed by user):
  - Typical combinations of three modes: Secret Realm, Nether Realm, and Leyline Flower, including 20 / 40 gear switching;
  - Farm until exhausted to activate Moment, Vulnerability, and 8.4 item 8;
  - Leader: Specify the number of times, brush until exhausted, each with or without replenishment; the cumulative upper limit is truncated;
  - Double activity of Leyline Flower;
  - After modifying the same secret realm settings on the independent mission page and the old one-stop page, the two places will display the same;
  - The behavior of each task remains unchanged after the old configuration is upgraded (except for the secret realm mixed 20 / 40).

Synchronized maintenance: document list of this directory [README](README.md), [Independent task contract](task-contract.md) (JS contract, reward data, section 5.7, task list), rewritten field table of section [physical plan proposal](pulonia/proposals/resin-plan.md) 3.3.

## 12. Implementation records

### 12.1 Implementation details different from the main text

| Location | Implementation | Reason |
| --- | --- | --- |
| `ResinUsage.Clone()` (5.2) | Changed to extension method `ResinValueExtensions.Clone()`, the calling method remains unchanged | C# does not allow `record` to declare a member named `Clone` |
| `ResinUsage.Allowed`, `Counts` | When JSON is `null`, fall back to the default value (condensation, original on; all times are 0) | Schema allows `null` for reference types to avoid checksum duplication of space-time references |
| `ResinUsageReport`(6.1) | Add `TargetCounts` to record various targets when specifying separately by resin | Generating "condensed 2/2, original 3/4" requires various denominators |
| Capability Statement (4.4) | The four statements are concentrated at `ResinCapabilities`, and `ResinCapability` of the task class points to it | The interface layer and Pulonia do not have to reference other members of the task class when looking up by task type |
| Global configuration (5.6) | Added `EnsureResinUsage()` in addition to the migration method | Configuration instances (snapshot copy, test) that have not been created by `ConfigService.Read` can also get non-null values ​​|
| Precalculation of the frequency of Leyline Flowers | The original estimate is "40 once, and the remainder is no less than 20 and then counted again"; "Only use 20" is the estimate every 20 | Use the old formula to avoid overestimating the number of times and causing wasted runs |
| Judgment of exiting secret realms and secluded realms (8.4 Item 8) | Implemented as recommended: no longer exit directly when the pop-up window "Replenish Original Resin" appears, only exit when the selector cannot provide a candidate | Concentrate, Moment, and Fragility can still be used after the original essence is used up |
| Insufficient resin when entering the secret realm | Changed to `Skipped(resin_exhausted)`; after receiving the reward, return as normal completion | Consistent with 6.2 |
| Pulonia results display | The reward reading path is changed to `rewards.items`, and another "Resin Usage" is displayed | The result data is changed to `ResinClaimData` |
| Common fields (5.7) | `x-resin-usage` morphology is also used in task planning general cards, task creation windows and public parameter templates | These editors will be displayed according to Schema `resin_usage` |
| JS (5.5) | Registered host types `ResinUsage`, `ResinUsageMode`, `OriginalResinTier`, `ResinKind` | Optional options in the text, implemented |
| `ThemedMessageBox` | When `defaultResult` is passed in, the corresponding button is set as the default button and gets the focus after being displayed; if it is not passed, the behavior remains unchanged | The original implementation of `defaultResult` is only used as a return value when the window is closed without clicking the button, and the "default button is No" in 7.4 cannot be implemented. All callers passing in `defaultResult` will be affected |

### 12.2 Verification situation

- Compilation: `dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug -nologo -tl:off -clp:ErrorsOnly` Passed.
- Unit test: During the implementation period, `GameTaskTests/ResinTests` (model, mapping, selector, execution rules, award pop-up window line matching, parameter class, configuration migration) and `ViewModelTests/ResinTests` (editor, portal, host access) were added, and the off-screen layout check of pop-up window content and portal card was added in `PuloniaSoloSettingsViewTests`. The last complete run was 904 passes and 14 failures: 12 were use cases that failed before implementation (OCR, backpack identification, fishing, Torch, relic identification, `CombatStrategyViewTests`); the other 2 were use cases in `PuloniaTaskTriggerHostShutdownTests` and `PuloniaTaskHotkeyTests` where the assertion `Application.Current` was empty, and passed when run alone (see 12.3).
- Unverified: The independent task page and the old one-stop page did not instantiate the whole page off-screen, only the XAML compilation and binding path were confirmed; the keyboard operation of the pop-up window and the owner window, and the execution of each task in the game require manual acceptance (Section 11).

### 12.3 Remaining issues

| # | Problem | Current Situation |
| --- | --- | --- |
| 1 | Running the unit test will evoke the main program | Once the static initialization of `App` is triggered during the test, `UseElevated()` on the `App._host` build chain will call `RuntimeHelper.RestartAsElevated()` without elevating the rights, and start `BetterGI.exe` in the test output directory as an administrator. This path is existing code; it has not yet been determined which test triggers it, nor has it been confirmed whether the pre-implementation test will also trigger |
| 2 | The complete test fails occasionally or the test host crashes | `PuloniaSoloSettingsViewTests` Creates WPF `Application` in the STA thread, and the test with assertion `Application.Current` is empty will affect each other in parallel; this time, a layout check has been added to the test, which will make it easier to encounter when the running time becomes longer. The test host crashed midway through two of the three complete runs. The test was included in the unfinished test case at the time of the crash and the root cause was not confirmed. The possible solution is to put the test that created `Application` into a collection that prohibits parallelism. You need to run the test to verify it. It has not been modified yet |
| 3 | If the secret realm or secluded realm is open for a moment or is vulnerable, you may play one more round | The pop-up window for claiming the prize cannot be seen for a moment or the remaining vulnerability, see 8.2 Known limitations |
| 4 | Secret Realm Switching 20 / 40 Reusing Secret Realm Templates | Whether the template matches the Secret Realm interface requires in-game acceptance |
| 5 | The boss, leyline flower, and synthetic resin area of ​​the old one-stop page | Keep the original interface according to Section 3, and convert it through JS compatible attributes at runtime |
