# Unification of automatic combat strategies: strategy model, keyboard and mouse recording implementation and strategy selection control

Status: Version 3 (2026-10-23), all review issues have been confirmed (Section 12), and implementation can begin.

Version record:

- Version 1: The selection control is a single-layer grouped list with type filtering.
- The second version is modified according to the review comments:
  - The selection control is changed to a two-level menu. The first level distinguishes between "automatic selection" and "manual specification", and the second level customizes content by category.
  - Do not reuse `CascadeSelector`, create a new dedicated control, and the UI layer is allowed to be more complicated. Section 8 was rewritten in its entirety.
  - The policy directory is changed to a tree shape to supplement the background loading of metadata (Section 5.5).
  - Added "limited subdirectory" for matching by team (section 5.2).
- 3rd edition (this edition): All 7 questions in Section 12 are confirmed, and the text is finalized according to the conclusions; the interface diagram is stored in `images/` and quoted in Section 8.3.

## 1. Conclusion

- **Strategy is still only represented by a string**. The configuration, scheduler, Pulonia parameters, and JS do not change the fields, but only unify the parsing of strings:
  - Added `CombatStrategyKind` and `CombatStrategyResolver.Parse(string) → CombatStrategyRef` to replace the existing 6 name/path conversions;
  - Keyboard and mouse recording are represented by the prefix `keymouse:`.
- **Route by type, no longer by extension**. `ICombatTaskFactory.CanHandle(string)` changed to `Kinds` attribute. Keyboard and mouse recording is also `.json`. Only in this way can it coexist with the JSON strategy.
- **One entrance**. `AutoFightEntryTask` is the only "Parse → Routing → Run" entry. Map tracking, JS `dispatcher.runAutoFightTask`, embedded battles in secret realms and other tasks all call it, and new is no longer directly implemented.
- **Fourth Implementation**. New `AutoFightKeyMouseTask`: Loop playback of recorded macros, detection of death and end of battle between each round, and post-war pickup and reuse of common logic extracted from txt/JSON.
- **A dedicated selection control**. Added `CombatStrategyPicker`, a two-level menu will pop up in the original position after clicking:
  - The first level is divided into two groups: "Automatic selection" (matching by team, automatic combo) and "Manual specification" (text, JSON, keyboard and mouse recording), click to switch. Matching by team can be limited to a certain subdirectory (`auto:子目录`).
  - Second level: The automatic category displays the matching method description, matching scope and status; the manual category is a policy browser that supports search, folder entry step by step, virtualization list, and each line has a subtitle (involving roles, recording duration).
  - The trigger area uses an "auto" label or a type label to differentiate between the two modes.
  - It replaces the existing 11 "Script Repository + Open Directory + ComboBox".
- **Recording as a service**. The recording and saving logic is drawn from `KeyMouseRecordPageViewModel` to `KeyMouseRecordService`, and the recording page, hotkeys, and selection controls are shared. Recording initiated from the control will automatically select a new file after stopping.
- **JS Compatible**. The constructor of `AutoFightParam` and the signatures of `CombatStrategyPath` properties, `dispatcher.runAutoFightTask`, and `keyMouseScript.run/runFile` remain unchanged. There are only two changes: name parsing correction (only json policy names are no longer spelled `.txt`), and a new `keymouse:` prefix.

## 2. Current situation and problems

Existing skeleton:

```
AutoFightEntryTask（auto_fight）
  → CombatTaskFactoryProvider
      → Combo / Json / Txt 工厂
          → AutoComboRunTask / AutoFightJsonTask / AutoFightTask
```

All three implementations implement `ISoloTask<AutoFightParam, NoData>`. The direction is right, the problem is that there is no closure:

| # | Question | Location |
| --- | --- | --- |
| P1 | Routing by extension, all `.json` are given to the JSON policy. Keyboard and mouse recording is also `.json` and cannot be accessed | `JsonCombatTaskFactory.CanHandle` |
| P2 | There are 6 conversions from name to path, and the rules are inconsistent | See the table below |
| P3 | Map tracking and JS do not go through `CombatStrategyResolver`, but directly `GetFactory(path)` | `AutoFightHandler.StartFight`, `Dispatcher.RunAutoFightTask` |
| P4 | Secret realm, leader, secluded realm, and earth-line flower each use `EndsWith(".json")` shunt and directly implement new | `AutoDomainTask` about 258 lines, `AutoBossTask` about 253 lines, `AutoStygianOnslaughtTask` about 175 lines, `AutoLeyLineOutcropTask` about 1297 lines |
| P5 | There are two sets of policy lists: one set recursively reads txt+json, and two indistinguishable items appear with the same name; the other set only reads top-level txt | `AutoFightViewModel.LoadCustomScript`, `PuloniaOneDragonSettingChoices.GetStrategies` |
| P6 | The drop-down box tiles all strategies, and it is difficult to find if there are too many strategies; the type cannot be seen, and it is difficult to distinguish between automatic and manual; "Script Warehouse + Open Directory + ComboBox + DropDownOpened Refresh" is repeated everywhere | 11 places, see Section 8.11 |
| P7 | The recording and saving are written in the page VM (fixed root directory, fixed file name) and cannot be reused elsewhere, and the result of "save completed" cannot be obtained | `KeyMouseRecordPageViewModel.OnStopRecord` |
| P8 | Rewrite in place `e.MouseX` when correcting the angle of view during playback. If the same event list is played back multiple times, deviations will accumulate | MouseMoveBy branch of `KeyMouseMacroPlayer.PlayMacro` |

P2 details:

| Location | How to deal with common names | When the file does not exist |
| --- | --- | --- |
| `AutoFightParam.SetCombatStrategyPath` (Constructor call, JS goes here) | Fixed spelling `.txt` | No check |
| `AutoDomainParam.SetCombatStrategyPath` | Fixed spell `.txt` | No check |
| `AutoFightParam.ResolveStrategyPath` | Find `.json` first, then `.txt` | No check |
| `CombatStrategyResolver.TryResolve` | Same as above; use absolute path directly | Return false |
| `TaskSettingsPageViewModel.GetFightStrategy` | Same as above | Play Toast and return true to indicate failure |
| `AutoFightHandler.GetFightStrategy` | Same as above | Throw exception |

The sixth office handles "automatic selection based on team" (returning to the directory) and combo names (returning unchanged) in the same way.

Consequences: If you write `new AutoFightParam("某个只有 json 的策略")` in JS, you get `...\某个.txt`. When running, it will report "The battle script file does not exist".

## 3. Goals and non-goals

Target:

1. Unify the reference, parsing and routing of policies. In the future, if you add a new implementation, you only need to add a Kind and a factory.
2. Keyboard and mouse recording becomes the fourth combat implementation, and independent automatic combat, map tracking, scheduler, and JS can all be used.
3. A reusable selection control: distinguishes automatic and manual, makes it easy to find even when there are many strategies, and comes with a recording entry and recording page jump.
4. All existing JS calling methods are available.

Non-target (not included in this issue):

- Do not change the combat algorithm of txt, JSON, and combos.
- The txt battle loops (`StartFight`, `FindCombatScriptAndSwitchAvatar`) that come with Secret Realm and Nether Realm will not be migrated, and their distribution will only be changed to Kind.
- "Automatic selection based on team" still only matches txt; JSON and keyboard and mouse do not participate in matching by team.
-Does not change the file format of keyboard and mouse recording.
- The control does not search for pinyin first letters, does not preview or edit strategy content, and does not predict which strategy the current team will match (the running environment needs to identify the team).
- JS does not parse the relative path of the recording file according to the script working directory, and only accepts `keymouse:` relative paths (relative to `User\KeyMouseScript`) or absolute paths.
- Does not handle the problem of static shared state of combat in multiple instances, such as `FightStatusFlag`, `AutoFightSeek.RotationCount`, `KeyMouseMacroPlayer.WorkingArea`. These are designed separately.

## 4. Layering

```mermaid
flowchart TB
    subgraph UI["UI 层"]
        P["CombatStrategyPicker<br/>触发区 + 两级弹出菜单"]
        PV["CombatStrategyPickerViewModel<br/>类别 VM / 浏览器 VM / 行 VM"]
    end
    subgraph Strategy["策略层（纯逻辑，可单测）"]
        R["CombatStrategyResolver<br/>字符串 → CombatStrategyRef"]
        C["CombatStrategyCatalog<br/>扫描目录 → 策略树"]
        M["CombatStrategyMetadataProvider<br/>后台读取副标题"]
    end
    subgraph Rec["录制服务"]
        KS["KeyMouseRecordService<br/>封装 GlobalKeyMouseRecord"]
    end
    subgraph Entry["入口层"]
        EN["AutoFightEntryTask"]
        E1["独立任务页 / 热键 / Pulonia"]
        E2["AutoFightHandler（地图追踪）"]
        E3["Dispatcher（JS）"]
        E4["秘境 / 首领 / 幽境 / 地脉花<br/>（非 txt 分支）"]
    end
    subgraph Exec["执行层"]
        F["CombatTaskFactoryProvider<br/>按 Kind 取工厂"]
        T1["AutoFightTask（txt）"]
        T2["AutoFightJsonTask"]
        T3["AutoComboRunTask"]
        T4["AutoFightKeyMouseTask（新）"]
    end
    subgraph Common["公共能力"]
        CF["AutoFightTask.CheckFightFinish"]
        PK["FightPickupHelper（抽取）"]
        KP["KeyMouseMacroPlayer"]
    end
    P --> PV
    PV --> C
    PV --> M
    PV --> R
    PV --> KS
    E1 --> EN
    E2 --> EN
    E3 --> EN
    E4 --> EN
    EN --> R
    EN --> F
    F --> T1 & T2 & T3 & T4
    T1 & T2 & T4 --> CF
    T1 & T2 & T4 --> PK
    T4 --> KP
```

| Layers | Responsibilities | What not to do |
| --- | --- | --- |
| UI layer | Display, browse, select, initiate recording and jump, write the result back to the bound string | Do not read directories directly, do not parse files, do not directly call `GlobalKeyMouseRecord` |
| Policy layer | Parse strings into types and paths; scan directories to get policy trees; read metadata; generate specification values ​​to be saved | Does not rely on UI or `GameRuntime` |
| Recording service | Start/stop recording, save files, broadcast status and save results | Don’t care who is using the recording results |
| Entry layer | Construct `AutoFightParam`, call `AutoFightEntryTask` | Do not branch by extension, do not directly implement new |
| Execution layer | Press Kind to create implementation and run battle | Does not recognize policy name, only receives resolved path |

New files (see Section 8.7 for UI layer files):

| File | Layer |
| --- | --- |
| `GameTask/AutoFight/Strategy/CombatStrategyKind.cs` | Strategy layer |
| `GameTask/AutoFight/Strategy/CombatStrategyRef.cs` | Strategy layer |
| `GameTask/AutoFight/Strategy/CombatStrategyResolver.cs` (imported and rewritten from the existing file with the same name) | Strategy layer |
| `GameTask/AutoFight/Strategy/CombatStrategyNode.cs` | Strategy layer |
| `GameTask/AutoFight/Strategy/CombatStrategyCatalog.cs` (including `CombatStrategyCatalogSnapshot`) | Strategy layer |
| `GameTask/AutoFight/Strategy/CombatStrategyMetadataProvider.cs` (including `CombatStrategyMetadata`) | Strategy layer |
| `GameTask/AutoFight/AutoFightKeyMouseTask.cs` | Execution layer |
| `GameTask/AutoFight/Factory/KeyMouseCombatTaskFactory.cs` | Execution layer |
| `GameTask/AutoFight/FightPickupHelper.cs` | Public capabilities |
| `Core/Recorder/KeyMouseRecordService.cs`, `ViewModel/Message/KeyMouseRecordMessages.cs` | Recording Service |

## 5. Strategy model

### 5.1 Type

`CombatStrategyKind` is a bit flag enumeration: a single value represents a type, and a combined value represents "which types are allowed". You can write `AllowedKinds="Txt, Json"` directly in XAML.

```csharp
/// <summary>战斗策略类型，决定由哪个战斗实现执行；可按位组合表示允许的类型集合</summary>
[Flags]
public enum CombatStrategyKind
{
    /// <summary>无</summary>
    None = 0,
    /// <summary>根据队伍自动选择：按队伍匹配目录下的全部 txt</summary>
    AutoSelect = 1,
    /// <summary>txt 文本策略</summary>
    Txt = 2,
    /// <summary>JSON 条件策略</summary>
    Json = 4,
    /// <summary>自动连招（LLM 行为树），不对应文件</summary>
    Combo = 8,
    /// <summary>键鼠录制宏</summary>
    KeyMouse = 16,
    /// <summary>全部类型</summary>
    All = AutoSelect | Txt | Json | Combo | KeyMouse,
    /// <summary>不含连招：首领、幽境、地脉花使用</summary>
    WithoutCombo = All & ~Combo,
}
```

AutoSelect and Combo belong to "automatic selection", while Txt, Json, and KeyMouse belong to "manual specification". The first-level grouping of controls is divided according to this.

### 5.2 Quoting strings

| Writing method | Parsed as | Execution path | Description |
| --- | --- | --- | --- |
| Empty, `根据队伍自动选择` | AutoSelect | `User\AutoFight\` | Existing |
| `auto:子目录` | AutoSelect | `User\AutoFight\子目录\` | New. Only match by team in this subdirectory (including lower-level directories) |
| `自动连招（实验）` | Combo | As is | Existing |
| `名称`, `子目录\名称` | Json or Txt | Find `.json` first, then `.txt` | Existing, the priority remains unchanged |
| `名称.txt`, `名称.json` | Txt / Json | Corresponding file | Newly added, used to specify txt when the same name coexists |
| `keymouse:相对路径` | KeyMouse | `User\KeyMouseScript\相对路径`, `.json` can be omitted | New |
| Absolute path: directory | AutoSelect | As is | Existing, JS in use |
| Absolute path: `.txt` | Txt | As is | Existing |
| Absolute path: `.json` | KeyMouse or Json | As-is | See rules below |

The execution side of `auto:子目录` hardly needs to be modified: `TxtCombatTaskFactory` already accepts directories, and `CombatScriptParser.ReadAndParse` recursively reads txt from directories.

Absolute `.json` paths are determined according to the following rules:

1. If it is under `User\KeyMouseScript\`, it is judged as KeyMouse.
2. If it is located under `User\AutoFight\`, it is judged as Json.
3. When neither is true, read the top-level attribute name through streaming, and if there is `macroEvents`, it will be judged as KeyMouse, otherwise it will be judged as Json. This is used to transfer files in the script directory to JS.

Neither `keymouse:` nor `auto:` will conflict with the policy name for two reasons: Windows file names cannot contain `:`; `Path.IsPathRooted("keymouse:...")` is false and will not be mistaken for a drive letter path. The relative path must still be located in the corresponding root directory after being normalized by `Path.GetFullPath`. Those containing `..` that are out of bounds will be deemed not to exist.

The **canonical value** is the shortest way of writing that the parser can uniquely restore to a file. What is written back after the control selects an item is the standard value:

| Selected | Write | Reason |
| --- | --- | --- |
| Match by team·All | `根据队伍自动选择` | Same as now |
| Match by team·Subdirectory | `auto:深渊` | Multi-level subdirectory writing `auto:深渊\12层` |
| txt or json, and there is no other one with the same name | `名称` | Consistent with now, older versions can also read |
| txt, json with the same name exists | `名称.txt` | Without extension, it will be parsed to json |
| json, there is a txt with the same name | `名称` | json has priority; if you write `名称.json`, the old version will be spelled `名称.json.json` |
| Keyboard and mouse | `keymouse:AutoFight\BetterGI_GCM_…` (remove `.json`) | |

`auto:`, `keymouse:` and `名称.txt` are new writing methods. Old versions cannot read them and will report that the policy does not exist. This only affects downgrade use, not upgrades.

**Impotent**: `Parse(Parse(v).Path)` has the same Kind and Path as `Parse(v)`. The entry will write the parsing result back to `param.CombatStrategyPath`, and the Dispatcher and Handler may parse it again, but the result cannot be changed.

### 5.3 CombatStrategyRef

```csharp
/// <summary>解析后的战斗策略引用</summary>
/// <param name="Kind">策略类型（单一值）</param>
/// <param name="Path">执行用路径：文件或目录的绝对路径；连招为固定名称</param>
/// <param name="Value">规范值，界面选中后写回配置的字符串</param>
/// <param name="DisplayName">界面显示名，例如"按队伍匹配"、"深渊 / 12-3上"</param>
/// <param name="Exists">策略文件或目录是否存在；连招恒为 true</param>
public sealed record CombatStrategyRef(
    CombatStrategyKind Kind, string Path, string Value, string DisplayName, bool Exists);
```

### 5.4 CombatStrategyResolver

```csharp
/// <summary>把战斗策略引用字符串解析为类型与路径，全仓唯一的解析实现</summary>
public static class CombatStrategyResolver
{
    /// <summary>根据队伍自动选择的固定名称</summary>
    public const string AutoSelectName = "根据队伍自动选择";

    /// <summary>按队伍匹配限定子目录的前缀</summary>
    public const string AutoScopePrefix = "auto:";

    /// <summary>键鼠录制策略前缀</summary>
    public const string KeyMousePrefix = "keymouse:";

    /// <summary>解析引用字符串，不抛异常；不存在时 Exists 为 false，Path 仍按规则给出</summary>
    public static CombatStrategyRef Parse(string? value);

    /// <summary>解析并要求存在，不存在时抛出 FileNotFoundException</summary>
    public static CombatStrategyRef Resolve(string? value);
}
```

All existing conversions are changed to call `Parse` or `Resolve`:

| Existing | Processing |
| --- | --- |
| `AutoFightParam.SetCombatStrategyPath` | The method signature remains unchanged and is changed internally to `CombatStrategyPath = Parse(name).Path`. Fix the problem in P2 that "only json policy names are spelled `.txt`" |
| `AutoDomainParam.SetCombatStrategyPath` | Same as above |
| `AutoFightParam.ResolveStrategyPath` | JS can be accessed and is reserved as a forwarding method. The returned type has one more value `"keymouse"` |
| `CombatStrategyResolver.TryResolve` | Delete, the caller uses `Parse(...).Exists` |
| `TaskSettingsPageViewModel.GetFightStrategy` | Keep the Toast prompt and change it internally to `Parse` |
| `AutoFightHandler.GetFightStrategy` | Delete and change to the unified entrance (section 6.3) |
| `SoloTaskSettingsViewModel.ToStrategyName` | changed to `Parse(v).Value` |

### 5.5 Policy Directory and Metadata

**Strategy Tree**. The second level of the control is to browse by folder, so the result of the directory scan is a tree, not a tiled list.

```csharp
/// <summary>策略目录树中的一个节点：文件夹或策略文件；构建后不再修改，可跨线程传递</summary>
public sealed class CombatStrategyNode
{
    /// <summary>显示名：文件夹名，或不含扩展名的文件名</summary>
    public required string Name { get; init; }

    /// <summary>相对所属根目录的路径，用于搜索、显示和重新定位</summary>
    public required string RelativePath { get; init; }

    /// <summary>是否为文件夹</summary>
    public bool IsFolder { get; init; }

    /// <summary>策略引用；文件夹为 null</summary>
    public CombatStrategyRef? Strategy { get; init; }

    /// <summary>创建时间（UTC），键鼠录制按它倒序排列</summary>
    public DateTime CreationTimeUtc { get; init; }

    /// <summary>最后修改时间（UTC），用于"最近修改"排序和元数据缓存失效</summary>
    public DateTime LastWriteTimeUtc { get; init; }

    /// <summary>子节点，文件夹在前；文件为空列表</summary>
    public IReadOnlyList<CombatStrategyNode> Children { get; init; } = [];

    /// <summary>子树中的策略文件总数；文件为 1</summary>
    public int FileCount { get; init; }
}
```

```csharp
/// <summary>一次目录扫描的结果，不可变</summary>
/// <param name="Roots">手动类别的根节点，键为 Txt / Json / KeyMouse 中被允许的类型</param>
/// <param name="AutoMatchScopes">按队伍匹配可选的范围：根目录，以及含 txt 的各级子目录</param>
public sealed record CombatStrategyCatalogSnapshot(
    IReadOnlyDictionary<CombatStrategyKind, CombatStrategyNode> Roots,
    IReadOnlyList<CombatStrategyNode> AutoMatchScopes);

/// <summary>扫描战斗策略目录，供选择控件和 Pulonia 参数编辑使用</summary>
public static class CombatStrategyCatalog
{
    /// <summary>在线程池扫描目录，只读文件名和时间，不读内容；目录不存在时返回空树，不创建目录</summary>
    public static Task<CombatStrategyCatalogSnapshot> LoadAsync(CombatStrategyKind allowedKinds, CancellationToken ct);

    /// <summary>按深度优先平铺子树中的策略文件</summary>
    public static IEnumerable<CombatStrategyNode> Flatten(CombatStrategyNode root);
}
```

- txt and json come from `User\AutoFight`, keyboard and mouse recording come from `User\KeyMouseScript`, both are recursive subdirectories.
- Use `Directory.EnumerateFileSystemEntries` with `EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }`.
- Subdirectories without any policy files do not appear in the tree.
- Replaced `AutoFightViewModel.LoadCustomScript` (combat part) and `PuloniaOneDragonSettingChoices.GetStrategies`, thus fixing P5.

**Metadata**. The subtitle of each line of the list needs to read the file content and load it separately in the background without blocking the list display.

```csharp
/// <summary>策略文件的附加信息，用于列表副标题和提示</summary>
/// <param name="Summary">副标题：txt/json 为涉及角色，键鼠为时长与事件数</param>
/// <param name="Error">解析失败原因；成功时为 null</param>
public sealed record CombatStrategyMetadata(string Summary, string? Error);

/// <summary>在后台读取策略元数据；进程内按路径和最后修改时间缓存</summary>
public static class CombatStrategyMetadataProvider
{
    /// <summary>读取一批文件的元数据，单次最多 200 个，并行度 2；已缓存且未修改的直接返回</summary>
    public static Task<IReadOnlyDictionary<string, CombatStrategyMetadata>> GetAsync(
        IReadOnlyList<CombatStrategyNode> files, CancellationToken ct);
}
```

| Type | Subtitle | Reading method |
| --- | --- | --- |
| txt | Involving characters, such as "Zhongli·Manye·Bennett·Xiangling" | `CombatScriptParser.Parse(path).AvatarNames`; in case of failure, `Error` is abnormal information |
| json | Author and involved roles, such as "Author XX·Navilet·Funina" | `Info.Author` and `GetCharacterNames()` of `JsonCombatStrategyParser.ParseFile(path)` |
| Keyboard and mouse | "Duration 1:23 · 412 events" | `Utf8JsonReader` Streaming reading `macroEvents`, take the last `time`; if the file exceeds 5 MB, only the file size will be displayed |

The parallelism limit is 2 because the game may be running when the control is opened and should not occupy the CPU. txt parsing failure will only print a warning log in the current "Automatic selection based on team", which is difficult for users to find; the subtitle directly displays the error, and the problem can be exposed in advance.

## 6. Unified execution interface

### 6.1 The contract remains unchanged

All implementations continue to implement `ISoloTask<AutoFightParam, NoData>`, and the results are agreed to follow the status quo:

- Normal completion returns `Unverified`;
- Return `Skipped` when the team does not match the strategy;
- When the strategy does not exist, `Failed(StrategyNotFound)` is returned from the entrance;
- Throw `OperationCanceledException` when canceling;
- `RetryException` Throw it up as it is, and PathExecutor will rerun the current path segment.

### 6.2 Factory

```csharp
/// <summary>战斗策略工厂接口</summary>
public interface ICombatTaskFactory
{
    /// <summary>本工厂处理的策略类型，可按位组合</summary>
    CombatStrategyKind Kinds { get; }

    /// <summary>创建对应策略类型的战斗任务；战斗参数在调用 RunAsync 时传入</summary>
    ISoloTask<AutoFightParam, NoData> CreateTask(GameRuntime runtime, AllConfig config);
}
```

| Factory | Kinds | Implementation |
| --- | --- | --- |
| `TxtCombatTaskFactory` | `AutoSelect \| Txt` | `AutoFightTask` |
| `JsonCombatTaskFactory` | `Json` | `AutoFightJsonTask` |
| `ComboCombatTaskFactory` | `Combo` | `AutoComboRunTask` |
| `KeyMouseCombatTaskFactory`(New) | `KeyMouse` | `AutoFightKeyMouseTask` |

Changes in `CombatTaskFactoryProvider`:

- Changed to `GetFactory(CombatStrategyKind kind)`, the registration order no longer affects the results.
- Remove public `RegisterFactory`. There are no external calls in the warehouse, and the underlying `List` is not thread-safe; instead it is fixedly registered in the static structure.

### 6.3 Unified entrance

`AutoFightEntryTask.RunAsync` Process:

1. `var s = CombatStrategyResolver.Parse(param.CombatStrategyPath)`; `!s.Exists` returns `Failed(StrategyNotFound)`.
2. `param.CombatStrategyPath = s.Path`。
3. `CombatTaskFactoryProvider.GetFactory(s.Kind).CreateTask(_runtime, _config).RunAsync(param, ct)`。

Caller transformation:

| caller | now | changed to |
| --- | --- | --- |
| Independent task page, hotkeys, Pulonia | `AutoFightEntryTask` | Unchanged |
| `AutoFightHandler.StartFight` (map tracking fight) | Parse the path yourself, and then `GetFactory(path)` | call `new AutoFightEntryTask(...).RunAsync`. An exception is thrown when the result is `Failed`, maintaining the original semantics of "throwing an exception if the strategy does not exist" |
| `Dispatcher.RunAutoFightTask`（JS） | `GetFactory(path)` | Same as above; `StrategyNotFound` throw exception, other failures will be logged (`LogIfFailed`) |
| Secret Realm, Boss, Netherworld, Leyline Flower | `EndsWith(".json")` Diversion | Change to `Parse(...).Kind` Diversion: Txt and AutoSelect keep the original logic; other types go to `AutoFightEntryTask`, and the parameters follow the existing JSON branch (turn off the built-in end detection and pickup, and end the battle by external cancellation). The secret realm’s combo branches remain unchanged |

### 6.4 Types available for each entrance

| Entrance | Automatic selection | txt | JSON | Combo moves | Keyboard and mouse |
| --- | --- | --- | --- | --- | --- |
| Independent automatic battle, map tracking, scheduler, JS | ✓ | ✓ | ✓ | ✓ | ✓ (new) |
| Auto Secret Realm | ✓ | ✓ | ✓ | ✓ | ✓ (New) |
| Boss, Netherworld, Leyline Flower | ✓ | ✓ | ✓ | ✗ | ✓(New) |

Select the `AllowedKinds` of the control and set it according to this table.

## 7. Implementation of keyboard and mouse recording battles

### 7.1 Documentation

- The format remains unchanged, still `KeyMouseScript`. This model has been serialized using System.Text.Json, and reading and writing continue to use STJ and `KeyMouseRecorder.JsonOptions`.
- Recordings in the entire `User\KeyMouseScript\` directory can be selected.
- The recording initiated from the control is saved to `User\KeyMouseScript\AutoFight\`, and the file naming rules remain unchanged. The saved reference value is in the shape of `keymouse:AutoFight\BetterGI_GCM_202610231530001234`.

### 7.2 Execution process

```
AutoFightKeyMouseTask.RunAsync(param, ct)
 1. 读文件并用 STJ 反序列化，按当前截图区域和 DPI 做一次 Adapt
    事件为空时返回 Skipped("empty_macro")
 2. 建立令牌：
    fightCts 关联 ct，按 param.Timeout 设置 CancelAfter
    finally 中 Cancel 并 Dispose
 3. 准备战斗状态：
    FightStartTime = Now；ResetSkipCheckCounter()
    SetCurrentAutoFightParam(param)
    FightStatusFlag = true（游泳检测依赖它）
    按需启动 ExperienceDetector，与 txt 相同
 4. 循环：
    a. PlayMacro(runtime, events, fightCts.Token)
    b. InputHub.ReleaseAll()                      宏可能停在按键按下的状态
    c. 外部 ct 已取消时抛 OperationCanceledException
       只有 fightCts 被取消，说明超时，结束循环
    d. 等待 100ms 再截图，然后 Avatar.ThrowWhenDefeated(...)
       阵亡或游泳时抛 RetryException，原样上抛
    e. 开启结束检测时调用 CheckFightFinish(DelayTime, DetectDelayTime)
       返回 true 时结束循环；没开结束检测就继续下一轮
 5. finally：
    ReleaseAll；FightStatusFlag = false
    停止经验检测；ClearCurrentAutoFightParam()
 6. 战后拾取：FightPickupHelper
    需要队伍时才调用 GetCombatScenesWithRetry，用完释放
 7. 返回 Unverified("战斗结束")
```

- Step 4d meets the requirements of AGENTS: there must be a delay after keyboard and mouse operations and before image recognition.
- Timeout is implemented using `CancelAfter`, and long macro playback can be stopped in the middle.
- How to distinguish external cancellation and timeout: whether external `ct` has been cancelled.

### 7.3 Parameters applicable

| `AutoFightParam` field | Processing in keyboard and mouse implementation |
| --- | --- |
| `Timeout` | takes effect as the upper limit of the total duration |
| `FightFinishDetectEnabled`, `FinishDetectConfig` | Valid, detected once after each round of playback. Quick detection parameters (`FastCheck*`, `CheckAfterSwitchAvatar`) rely on "substitution" and are not applicable |
| `FinishDetectConfig.RotateFindEnemyEnabled` | Forced close. Rotating enemy hunting will change the viewing angle, and recording macros can only correct deviations within ±8° |
| `EnableCombatTargeting` | Forced close. The enemy tracking loop will click the middle mouse button concurrently, which conflicts with the recorded input |
| Manyo/Qin pickup, `ExpBasedPickupEnabled`, `PickDropsAfterFight*` | Valid, go `FightPickupHelper` |
| `BattleThresholdForLoot` | Not applicable (no "battle times"), deemed to be satisfied |
| `ActionSchedulerByCd`, `Guardian*`, `BurstEnabled`, `CheckBeforeBurst`, `IsFirstCheck` | Not applicable, ignore |

When `FightFinishDetectEnabled` is false, it loops until timeout or external cancellation. This is consistent with the behavior of txt. Entrances to external battles such as secret realms also rely on this semantics. If you want to play back only once, you can use the keyboard and mouse script item of the scheduler or `keyMouseScript.run`.

### 7.4 Modifications to existing code

- `KeyMouseMacroPlayer.PlayMacro`: Use local variables for perspective correction instead of writing back `e.MouseX` (Fix P8).
- `FightPickupHelper`: The post-war picking of txt (`AutoFightTask` about 628-870 lines) and JSON (`AutoFightJsonTask.PostFightPickup`) is basically the same. After line-by-line comparison, they are merged into one file and are shared by the three implementations. This step only extracts, does not change the behavior, and can be submitted separately.

### 7.5 Risks

- The recording macro depends on the starting position and perspective, while the direction of the map tracking battle point is not fixed, and the effect depends on the recording quality. The interface prompts "Suitable for scenes with fixed positions, such as secret realms and bosses."
- Only detect deaths between rounds. The interface prompts that it is recommended that a single-segment macro should not exceed 20 seconds.
- During concurrent playback of multiple instances, `KeyMouseMacroPlayer.WorkingArea` is a shared static state. This is a non-target and is only recorded here.

## 8. Strategy selection control CombatStrategyPicker

### 8.1 Selection

| Plan | Conclusion | Reasons |
| --- | --- | --- |
| Group ComboBox | No | Still single-layer tile, the list will be very long when there are many strategies; the search box and operation button cannot be placed |
| Reuse `CascadeSelector` | No | See below |
| **New special control: two-level menu that pops up in situ** | Adopt | The first level distinguishes automatic/manual and type, and the second level customizes content by category; when closed, the placeholder is the same as ComboBox |
| Modal selection window | No | Too heavy; the scheduler configuration group and Pulonia settings themselves are modal windows and will be covered with another layer |

Reasons for not reusing `CascadeSelector` (read `View/Controls/CascadeSelector.xaml(.cs)`):

- The data is `Dictionary<string, List<string>>`, the entry can only be a string, and the type label, subtitle, and warning status cannot be placed.
- Fixed two columns, the second level has no folder hierarchy, and no search, sort, empty status and bottom column operations.
- The selection logic is written in the `SelectionChanged` event, and it is closed when selected; the first level cannot carry the "automatic mode description and scope".
- Both lists are set to `ScrollViewer.CanContentScroll="False"`, which will turn off virtualization and will get stuck if there are too many entries.
- Pulonia's two parameter templates use it, and major changes will affect them.

Parts that can be used: the visual style of Popup (`StaysOpen=False`) with rounded borders and shadows; the method of intercepting the window wheel during Popup opening to prevent scroll penetration. Wheel interception is rewritten as Behavior.

### 8.2 Two-level structure

```
第一级：类别                 第二级：内容
── 自动选择 ──
  按队伍匹配           →  说明 + 匹配范围（全部文本策略 / 子目录）
  自动连招（实验）     →  说明 + 建树状态
── 手动指定 ──
  文本策略     128     →  策略浏览器：搜索、面包屑、文件夹、策略
  JSON 策略      6     →  策略浏览器
  键鼠录制      23     →  策略浏览器，底栏带录制入口
```

rule:

1. **The first level only switches, not selects**. Selection only occurs at the second level. In this way, the boundary between automatic and manual is clear, and the configuration will not be changed by mistake when switching categories.
2. **Click to switch, no hover switching**. There is a search box and scrolling list in the second level. When the mouse is moved diagonally, it is easy to accidentally touch the hover switch.
3. Only show categories included in `AllowedKinds`. Empty categories are also displayed (count 0), and guidance is given for the second level.
4. txt and json with the same name belong to different categories and are naturally separated. There is no need to distinguish them by labels in a list.
5. At the second level, you can enter the folder step by step, and the current location is represented by breadcrumbs. The menu itself always has only two levels, and the size of the pop-up layer is fixed and will not become wider with the levels.
6. The interface calls "Match by Team". The stored value is still `根据队伍自动选择` and will not be changed.

### 8.3 Appearance

![Two-level menu indication](images/auto-fight-strategy-picker.svg)

**Trigger Area**: Width 240, Height 32, aligned with existing ComboBox. Left label distinction mode:

| Status | Display |
| --- | --- |
| Match by team, all | `[自动] 按队伍匹配` |
| Match by team, subdirectory | `[自动] 按队伍匹配 · 深渊` |
| Automatic combo | `[自动] 自动连招（实验）`. When the tree is not established, a warning icon is added to the right, and the prompt text explains the reason |
| Manual | `[txt] 深渊 / 12-3上`. The type label has a solid background; the directory part uses a secondary text color, and the name is omitted from the middle if it is too long |
| The current value is invalid | `[!] 旧策略名（不存在）`, warning color, retain the original value |
| Recording (initiated by this control) | `[●] 录制中… 点击停止` |

The "Auto" label is a stroke style, and the type label is a solid style. Both have text at the same time and are not distinguished by color alone. Hover tooltips display the canonical value, full path, and subtitle.

**Pop-up layer**: 600 × 460, left column 160, right column 440. By default, it is displayed below the trigger area, and Popup automatically flips it to the top when there is not enough space; the maximum height does not exceed the work area of ​​the screen where it is located.

```
┌──────────────┬──────────────────────────────────────────┐
│ 自动选择      │ 🔍 在文本策略中搜索…            [名称 ▾] │
│  按队伍匹配   │ 文本策略 › 深渊 › 12层                    │
│  自动连招     ├──────────────────────────────────────────┤
│ 手动指定      │ 📁 上半                             8  › │
│▌文本策略  128 │ 📁 下半                             6  › │
│  JSON 策略  6 │ ✓ 钟离万叶班尼特香菱                 txt │
│  键鼠录制  23 │   钟离 · 万叶 · 班尼特 · 香菱            │
│               │   那维莱特-芙宁娜                    txt │
│               │   那维莱特 · 芙宁娜 · 万叶 · 白术        │
│               │   旧版雷国                    [解析失败] │
│               │   第 3 行：未知指令 aim                  │
├──────────────┴──────────────────────────────────────────┤
│ 📁 打开目录    📦 脚本仓库                               │
└─────────────────────────────────────────────────────────┘
```

### 8.4 Level 2: Policy Browser (Manual Category)

**Top**: Search box and sorting toggle.

- There are two kinds of sorting: "Name" and "Recently Modified". txt and json are sorted by name by default; keyboard and mouse recording are sorted by creation time in reverse order by default, consistent with the recording page.

**Breadcrumbs**: `文本策略 › 深渊 › 12层`, each paragraph is clickable.

**List**:

- Folders first. Each line displays the folder name, subtree policy number and `›`, click to enter.
- Strategy at the end, two lines: name plus type tag, subtitle from metadata. Lines that failed to parse will display a "Parse Failed" label, with a subtitle indicating the reason for the error, but can still be selected (consistent with the current behavior, an error will be reported at runtime).
- The currently selected strategy is marked ✓ and highlighted.
- Use `ListBox` plus `VirtualizingStackPanel` (`VirtualizationMode=Recycling`), and set `ScrollViewer.CanContentScroll="True"`. Setting this property to False disables virtualization.

**Locate when opening**: Enter the folder where it is located based on the current value, select the item and scroll to the visible area. When the current value expires, it stops in the root directory, and a line of warning "Current value does not exist: xxx" is fixed at the top.

**search**:

- 150ms anti-shake after input. Case-insensitive matching is performed by name and relative path in the entire subtree of the current category. The results are displayed in tiles and the subtitle is replaced with a relative path.
- During the search, the breadcrumbs are changed to "Search results · N items"; after clearing, return to the folder before the search.
- The counts of each category at the first level are synchronized to the number of matches. When there are no results in the current category, "2 items found in JSON policy" will be displayed. Click to jump directly.
- The search is done on a memory snapshot, without accessing disk.
- There is also a "see only parsing failure" filter. Enter from the warning on the team matching page (section 8.5). The results are displayed in the same way as the search. Clear and exit.

**Empty state**:

- Text/JSON: Displays "No policy yet. Put file into directory, or subscribe from script repository", and two buttons.
- Keyboard and mouse recording: "Not recorded yet" is displayed, as well as the recording button.

**Bottom Bar**:

| Category | Button |
| --- | --- |
| Text, JSON | Open directory (open the currently browsed folder), script warehouse |
| Keyboard and mouse recording | Open directory, ⏺ record new, recording management → |

"Recording Management" jumps to `KeyMouseRecordPage`. When the host window is not the main window (the scheduler configuration group and Pulonia settings are both modal windows, and the main window cannot be operated at this time) this button is hidden and the recording button is retained.

### 8.5 Level 2: Automatic Category

**Match by Team**:

- Description: Identify the current team when starting a battle, and select the one with the most matching characters from the text strategies in the range below; JSON strategies and keyboard and mouse recording are not involved.
- Matching range list, click on a row to select and close:
  - `全部文本策略 · 128`
  - Each subdirectory containing txt, such as `📁 深渊 · 24`, select it and write `auto:深渊`. Multi-level subdirectories are displayed in tree-like indentation, and the number is the total number of txt files in the subtree.
- When there are files within the scope that failed to parse, "3 text policies failed to parse and will be skipped when matching" is displayed. Click to jump to the text policy category and turn on the "See only parsing failures" filter.
- This page will trigger metadata loading of txt files within the range, with a single upper limit of 200. The number of parsing failures beyond the limit will not be counted and noted.

**Auto combo (experimental)**:

- Note: To use the LLM behavior tree to automatically perform moves, you need to run "Automatic combo tree building" first.
- Status reading `AutoComboRuntime.Session`: Display team members when a tree has been established; display a warning when a tree has not been established.
- "Use auto combo" button. The selection is also allowed before the tree is established, and will be prompted by `ComboCombatTaskFactory` when running, which is consistent with the current behavior.

### 8.6 Keyboard, focus and accessibility

| Keys | Behavior |
| --- | --- |
| Trigger area Enter / Space / Alt+↓ | Open |
| ↑ ↓ | Move within the current column |
| → | Left column: The focus moves to the right column. Right column folder: enter |
| ← / Backspace | Right column: Return to the previous level; when the root directory is already in the root directory, the focus returns to the left column |
| Enter | Right column: Folder entry, policy or range row selected and closed |
| Enter characters directly on the list | Jump focus to the search box with this character |
| Esc | Clear the search box if it is not empty, otherwise close |
| Tab | Left column → Search box → List → Bottom column, loop |

- When opened, the focus for manual categories is in the search box and the focus for automatic categories is on the first row.
- After closing, the focus returns to the trigger area.
- `AutomationProperties.Name`：
  - Trigger zone: "Combat strategy: {模式} {名称}";
  - Left column: "Strategy category"; right column list: "{类别}, {当前文件夹}".
- Type labels, "auto" labels, and warnings all have text and don't just rely on color.

### 8.7 Component structure

```mermaid
classDiagram
    direction LR
    class CombatStrategyPicker {
        +string? Strategy
        +CombatStrategyKind AllowedKinds
    }
    class CombatStrategyPickerViewModel {
        +CombatStrategyRef? Current
        +bool IsOpen
        +ObservableCollection~StrategyCategoryViewModel~ Categories
        +StrategyCategoryViewModel? SelectedCategory
        +string SearchText
        +bool IsRecording
        +bool CanNavigate
        +SetCurrent(string? value)
        +RefreshAsync()
    }
    class StrategyCategoryViewModel {
        <<abstract>>
        +CombatStrategyKind Kind
        +string Title
        +bool IsAuto
        +int Count
        +int? MatchCount
    }
    class AutoMatchCategoryViewModel {
        +ObservableCollection~AutoMatchScopeViewModel~ Scopes
        +int ParseErrorCount
    }
    class ComboCategoryViewModel {
        +bool IsTreeBuilt
        +string StatusText
    }
    class StrategyBrowserViewModel {
        +ObservableCollection~StrategyEntryViewModel~ Entries
        +ObservableCollection~CombatStrategyNode~ Breadcrumb
        +StrategySortMode SortMode
        +bool IsSearching
        +Enter(StrategyEntryViewModel entry)
        +GoUp()
        +ApplySearch(string text)
        +ShowErrorsOnly()
    }
    class StrategyEntryViewModel {
        +CombatStrategyNode Node
        +string? Subtitle
        +bool HasError
        +bool IsCurrent
    }
    CombatStrategyPicker --> CombatStrategyPickerViewModel
    CombatStrategyPickerViewModel o-- StrategyCategoryViewModel
    StrategyCategoryViewModel <|-- AutoMatchCategoryViewModel
    StrategyCategoryViewModel <|-- ComboCategoryViewModel
    StrategyCategoryViewModel <|-- StrategyBrowserViewModel
    StrategyBrowserViewModel o-- StrategyEntryViewModel
```

File (View is placed in `View/Controls/CombatStrategy/`, ViewModel is placed in the new directory `ViewModel/Controls/CombatStrategy/`):

| Documentation | Responsibilities |
| --- | --- |
| `CombatStrategyPicker.xaml(.cs)` | Trigger area and Popup host; dependency properties `Strategy` (default two-way binding), `AllowedKinds` (default `All`) |
| `CombatStrategyPickerPanel.xaml(.cs)` | Pop-up layer: left column with category list grouped by `IsAuto`, right column `ContentControl` and bottom column |
| `StrategyBrowserView.xaml(.cs)` | Right column: Strategy Browser |
| `AutoMatchView.xaml(.cs)`, `ComboView.xaml(.cs)` | Right column: two automatic categories |
| `CombatStrategyPickerResources.xaml` | Row templates, type labels and "auto" label styles, implicit DataTemplate by category VM type matching |
| `PopupScrollIsolationBehavior.cs` | Intercept the window scroll wheel during Popup opening and only scroll the list under the mouse |
| `TypeToSearchBehavior.cs` | When entering characters in the list, transfer the focus and characters to the search box |
| `CombatStrategyPickerViewModel.cs` | Root VM: current value, switch, category set, search term, recording status, jump |
| `StrategyCategoryViewModel.cs` | Category base class |
| `AutoMatchCategoryViewModel.cs` (including subcategory `AutoMatchScopeViewModel`) | Match by team |
| `ComboCategoryViewModel.cs` | Automatic combo |
| `StrategyBrowserViewModel.cs` (with enum `StrategySortMode`) | Browser: current folder, breadcrumbs, sorting, search, metadata requests |
| `StrategyEntryViewModel.cs` | A line in the browser |

Agreement:

- In the right column, select DataTemplate according to the runtime type of `SelectedCategory`. To add a category, you only need to add a VM and a View.
- Category VM does not directly modify the current value. A callback is passed in during construction. After selection, the root VM will uniformly set `Current`, write back the dependency properties, and close the Popup.
- The code post only does two things: synchronization between dependency properties and VM (call `SetCurrent` when `Strategy` changes, write back to `Strategy` after VM is selected); notify VM to mount and release in `Loaded`/`Unloaded`.
- Other interactions are implemented using Behaviors and bindings:
  - Popup's `Opened`/`Closed` calls VM commands through `EventTrigger` + `InvokeCommandAction`;
  - Use `KeyBinding` for keys;
  - ToggleButton's `IsChecked` and `IsOpen` are bidirectionally bound.
- The control is written in XAML and requires no-parameter construction. VM is created by the control itself, one for each instance, and is not registered as a DI singleton. `KeyMouseRecordService` and `INavigationService` are obtained through `App.GetService`.

### 8.8 Data loading and threads

1. **Open**:
   - The root VM cancels the last load (Cancel and Dispose the old CTS), creates a new CTS, and calls `CombatStrategyCatalog.LoadAsync`.
   - If the last snapshot already exists, it will be displayed directly first, and then replaced after loading is completed; when it is opened for the first time, the right column will display Loading.
2. **Application Snapshot**: Update the category count in the UI thread; the browser relocates the folder according to the previous `RelativePath`, and returns to the root directory when the folder no longer exists.
3. **Metadata**:
   - After the browser entry changes (entering the folder, searching, sorting), request metadata for the policy files in it, up to 200 at a time, and fill in the subtitles according to the path after returning to the UI thread.
   - Use a separate CTS for each request, canceling the previous one on the next request or when the Popup is closed.
4. **Close**: Cancel all unfinished loads and retain the snapshot for immediate display the next time you open it.
5. **Uninstall**: Cancel and release all CTS when the control is `Unloaded`, and cancel the message subscription. The controls in the settings page may be repeatedly Loaded/Unloaded with CardExpander or page switching, and subscriptions must be mounted and released in pairs.
6. **Exception**: When background loading fails, a Warning log is recorded. The right column displays "Failed to read directory: Reason" and a retry button, and is not thrown to the UI thread.

Scale estimation: Scan thousands of file names within 100 milliseconds; search linearly in memory with anti-shake; list virtualization; metadata batched, concurrency limited, and cached. With many policies, the main cost is metadata, which is only for the batch of files currently being seen.

### 8.9 Recording process

```mermaid
sequenceDiagram
    participant U as 用户
    participant P as Picker VM
    participant S as KeyMouseRecordService
    participant G as GlobalKeyMouseRecord
    U->>P: 键鼠录制类别中点击"录制新的"
    P->>P: 关闭 Popup
    P->>S: StartAsync(subFolder: "AutoFight", requester: this)
    alt 未启动截图器
        S-->>P: false，弹 Toast 提示
    else
        S->>G: StartRecord(runtime)，激活游戏，倒计时 3 秒
        S-->>P: 广播 RecordState(Recording)
    end
    U->>S: 游戏内按录制热键，或回到 BGI 点击触发区
    S->>G: StopRecord()
    S->>S: 写入 User\KeyMouseScript\AutoFight\BetterGI_GCM_{时间}.json
    S-->>P: 广播 RecordSaved(path, requester)
    P->>P: requester 是自己时，在 UI 线程写入 Strategy = keymouse:…
    P->>U: Snackbar：已保存并选用，可在录制管理中重命名
```

- The naming dialog box will not pop up after stopping to prevent the modal window from occupying the focus of the game.
- When the pop-up layer is opened again, it will automatically stop at "Keyboard and Mouse Recording › AutoFight" and the new file will be highlighted.
- When the control that initiated the recording is unloaded (for example, the configuration window is closed), the file is saved as usual, but will not be automatically selected.
- While recording is in progress, the record buttons of all controls are disabled.
- When the recording hotkey is not configured, the prompt next to the recording button is "Keyboard and mouse recording hotkeys can be configured in the hotkey settings."

### 8.10 KeyMouseRecordService

```csharp
/// <summary>键鼠录制服务：录制页、热键、策略选择控件共用，DI 单例</summary>
public sealed class KeyMouseRecordService
{
    /// <summary>是否正在录制</summary>
    public bool IsRecording { get; }

    /// <summary>开始录制；没有运行环境时提示并返回 false</summary>
    /// <param name="subFolder">保存子目录（相对 User\KeyMouseScript），为空时保存到根目录</param>
    /// <param name="requester">发起方，保存完成的消息里原样带回</param>
    public Task<bool> StartAsync(string? subFolder = null, object? requester = null);

    /// <summary>停止录制并保存，返回保存路径；不在录制中时返回 null</summary>
    public string? Stop();
}
```

- Internally encapsulated `GlobalKeyMouseRecord.Instance` and `GameRuntimeService`, the file naming rules remain unchanged.
- Two messages are broadcast via `WeakReferenceMessenger`: `KeyMouseRecordStateChangedMessage(bool IsRecording)` and `KeyMouseRecordSavedMessage(string Path, object? Requester)`. The service is a singleton, and weak reference messages are used to prevent it from holding control instances and avoid leaks.
- The hotkey callback may not be on the UI thread, and the service uniformly sends messages through `UIDispatcherHelper.Invoke`.
- The recording hotkeys for `KeyMouseRecordPageViewModel` and `HotKeyPageViewModel` are changed to call services, and the page refreshes the list and `IsRecording` through messages.

### 8.11 Replacement List

| # | Position | Binding | AllowedKinds |
| --- | --- | --- | --- |
| 1 | `TaskSettingsPage.xaml` Auto-battle (about 446 lines) | `Config.AutoFightConfig.StrategyName` | `All` |
| 2 | `TaskSettingsPage.xaml` Automatic secret realm (about 1409 lines) | `Config.AutoFightConfig.StrategyName` | `All` |
| 3 | `TaskSettingsPage.xaml` Chief’s expedition (about line 1879) | `Config.AutoBossConfig.StrategyName` | `WithoutCombo` |
| 4 | `TaskSettingsPage.xaml` War in the Netherworld (about line 2211) | `Config.AutoStygianOnslaughtConfig.StrategyName` | `WithoutCombo` |
| 5 | `TaskSettingsPage.xaml` Leyline Flower (about 2835 lines) | `Config.AutoLeyLineOutcropConfig.FightConfig.StrategyName` | `WithoutCombo` |
| 6 | `ScriptGroupConfigView.xaml` (about 978 lines) | `PathingConfig.AutoFightConfig.StrategyName` | `All` |
| 7 | `OneDragonFlowPage.xaml` (about 1203 lines) | `SelectedConfig.AutoBossStrategyName` | `WithoutCombo` |
| 8 | `AutoDomainSettingsView.xaml` | `StrategyName` | `All` |
| 9 | `AutoBossSettingsView.xaml` | `StrategyName` | `WithoutCombo` |
| 10 | `AutoStygianOnslaughtSettingsView.xaml` | `StrategyName` | `WithoutCombo` |
| 11 | Pulonia parameter field `strategy_name` / `combat_strategy_path` | Field value | Secret realm and auto-battle are `All`, the rest are `WithoutCombo` |

Item 11 involves two editors, both of which have been changed to a new "combat strategy" field form, instead of using a general drop-down:

- Mission parameter editing: `CombatStrategy` is added to `PuloniaTaskParameterEditorKind` of `PuloniaTaskParameterFieldViewModel`, parallel to the existing `Choice`.
- One-stop parameter field: `PuloniaOneDragonParameterResources.xaml` Next to the `IsChoice` template in about 57 lines, a new `IsCombatStrategy` form is added.

Remove after replacement:

- `CombatStrategyList`, `CombatStrategyListWithoutCombo`, `BuildCombatStrategyList*` in `AutoFightViewModel`, and the `"Combat"` branch of `OnStrategyDropDownOpened`. The `StrategyList` summoned by the Seven Saints is reserved.
- The "Script Repository" and "Open Directory" buttons on these lines are already in the bottom bar of the popup layer.
- `PuloniaOneDragonSettingChoices.GetStrategies`, and its option mapping to `strategy_name`, `combat_strategy_path`.

### 8.12 Risk

- **Chinese input in Popup**: The Popup of `StaysOpen=False` is not the active window, and the TextBox inside may not be able to input Chinese in some input methods. The first step in implementation is verification. If that doesn't work, change the host from Popup to a borderless slave window (closed at `WindowStyle=None`, `ShowActivated=True`, `Deactivated`). The panel and VM do not need to be changed. This is one of the reasons why the panels are made individually `CombatStrategyPickerPanel`.
- **Jump to recording page**: `KeyMouseRecordPage` is a nested submenu item. Whether `INavigationService.Navigate(typeof(KeyMouseRecordPage))` can hit it has not yet been verified; if it cannot hit it, use `INavigationWindow.Navigate` instead.
- **Number of instances on page**: The standalone task page has 5 controls. They only load the directory when the popup layer is open, and only do `Parse` once when it is closed (checking whether a single file exists), and the overhead is negligible.

## 9. JS compatible

| JS Usage | Now | After |
| --- | --- | --- |
| `new AutoFightParam()` | Use global strategy | Unchanged |
| `new AutoFightParam("名称")` | Fixed spelling `.txt`, failed when there is only json | Find json first and then txt (fixed) |
| `new AutoFightParam("名称.txt")` | spelled as `名称.txt.txt`, failed | Support |
| `new AutoFightParam("keymouse:xxx")` | Not supported | New |
| `new AutoFightParam("auto:子目录")` | Not supported | New |
| `new AutoFightParam(绝对路径, config)` | Routing by extension | Routing by Kind; keyboard and mouse files can be directly transferred to the absolute path and determined by content |
| `param.CombatStrategyPath = "..."` | used directly as a path | parsed by the entry during runtime, all writing methods in Section 5.2 are accepted |
| `AutoFightParam.ResolveStrategyPath(name)` | Return `(path, "json"/"txt"/"combo")` | Reserved for forwarding, one more type `"keymouse"` |
| `dispatcher.runAutoFightTask(param)` | Throw an exception when the strategy does not exist | Still throw an exception; log other failures |
| `dispatcher.runCombatScript(...)` | | unchanged |
| `keyMouseScript.run(json)` / `runFile(path)` | Single playback | Unchanged |

Example:

```js
// 用录制的键鼠宏打一场，开启战斗结束检测
const param = new AutoFightParam("keymouse:AutoFight\\BetterGI_GCM_202610231530001234");
param.FightFinishDetectEnabled = true;
await dispatcher.runAutoFightTask(param);
```

## 10. Implementation steps

Each step can be compiled and submitted separately.

| Steps | Content | Main Documents | Behavioral Changes |
| --- | --- | --- | --- |
| 1. Policy analysis | Added Kind, Ref, Resolver; `AutoFightParam`, `AutoDomainParam`, `GetFightStrategy`, `ToStrategyName` Use Resolver instead | `GameTask/AutoFight/Strategy/*`, `AutoFightParam.cs`, `AutoDomainParam.cs`, `TaskSettingsPageViewModel.cs`, `SoloTaskSettingsViewModel.cs` | Fix json policy name resolution; support explicit extension |
| 2. Route closing | The factory is changed to `Kinds`; Provider presses Kind to get the factory; Handler and Dispatcher enter the entrance; four tasks such as the secret realm are divided according to Kind | `Factory/*`, `AutoFightEntryTask.cs`, `AutoFightHandler.cs`, `Dispatcher.cs`, four task categories | None |
| 3. Picking and extraction | Added `FightPickupHelper`, txt and JSON call it instead | `AutoFightTask.cs`, `AutoFightJsonTask.cs`, `FightPickupHelper.cs` | None |
| 4. Keyboard and mouse implementation | `AutoFightKeyMouseTask`, `KeyMouseCombatTaskFactory`; fix the problem of `PlayMacro` rewriting events | See Section 7 | New features |
| 5. Recording service | `KeyMouseRecordService` and messages; recording page, hotkey switch to service | `Core/Recorder/*`, `KeyMouseRecordPageViewModel.cs`, `HotKeyPageViewModel.cs`, `App.xaml.cs` | None |
| 6. Policy Directory | `CombatStrategyNode`, `CombatStrategyCatalog`, `CombatStrategyMetadataProvider` | `GameTask/AutoFight/Strategy/*` | None |
| 7. Select controls | View, VM, and Behavior in Section 8.7; first access the automatic battle on the independent task page to verify Chinese input, keyboard operation and recording process | `View/Controls/CombatStrategy/*`, `ViewModel/Controls/CombatStrategy/*` | New interface (one place) |
| 8. Comprehensive replacement | Replace the remaining 10 places; Pulonia adds combat strategy field form; delete old list code | Files listed in Section 8.11 | New interface |

## 11. Verification

- Unit tests (`Test/BetterGenshinImpact.UnitTest/GameTaskTests/AutoFightTests/`):
  - `CombatStrategyResolverTests`: Covers every row of the table in Section 5.2, as well as idempotent, `..` out-of-bounds, same-name priority, and content determination.
  - `CombatStrategyCatalogTests`: Verify tree structure, empty directory pruning, canonical values, counting and sorting in temporary directory.
  - `CombatStrategyMetadataProviderTests`: txt/json role extraction, parsing failure, keyboard and mouse duration, cache invalidation based on modification time.
  - The search, entry, return, and relocation of the browser VM do not depend on WPF and are also written as single tests.
- Compile: `dotnet build BetterGenshinImpact.sln -c Debug`.
- Manual verification:
  - Controls: Create 1000 txt (5 layers of subdirectories) and 300 keyboard and mouse recordings in the temporary directory, check opening speed, scrolling, search, metadata loading; all keystrokes in Section 8.6; Chinese input method search; hide "Recording Management" in the modal window; display of invalid current values.
  - Selection and saving of 11 controls, the saved values ​​comply with the specification values ​​in Section 5.2.
  - Automatically selected after recording from the control.
  - Performance of keyboard and mouse combat when end detection is turned on and off; keyboard and mouse combat is used during map tracking.
  - JS examples for Section 9.

## 12. Decision Record

| # | Question | Conclusion | Text position |
| --- | --- | --- | --- |
| 1 | How to end the keyboard and mouse battle when the end detection is turned off | Loop playback until timeout or external cancellation, consistent with txt | Section 7.3 |
| 2 | Keyboard and mouse recording category display range | Display the entire `User\KeyMouseScript`, recursive subdirectory | Section 7.1, Section 5.5 |
| 3 | Keyboard and mouse recording prefix | `keymouse:` | Section 5.2 |
| 4 | Whether the boss, Netherworld, and Leyline Flower are open for keyboard and mouse | All are open, and the battle is ended by canceling each task externally. The combo is still not open, these three tasks are not connected to the combo | Section 6.4 |
| 5 | Whether JS parses the recording file according to the script working directory | Not required. JS Pass `keymouse:` Relative or absolute path | Section 9 |
| 6 | Whether matching by team supports limited subdirectories | Supported, written as `auto:子目录`, multi-level possible | Section 5.2, Section 8.5 |
| 7 | First-level switching method | Click to switch, no hover switching | Section 8.2 |
