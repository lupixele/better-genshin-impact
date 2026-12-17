# Real-time trigger life cycle and start-stop design

> Status: Implemented (Version 2) · 2026-09-30 · Associations: [Configuration Persistence Link](config-persistence.md), [GameRuntime](game-runtime.md), [Mask Window](mask-window.md)

## 0. One sentence explanation

The trigger instance is created once when the screenshotter is started and is not destroyed or rebuilt afterwards. The original "clear/reintroduce" is changed to adding or deleting a "activated list during the task". The scheduler determines which triggers to run according to this list (according to user configuration when not in the task) every frame.

- When will the instance be destroyed: It will only be discarded when the screenshot is stopped. A new instance will be created next time the screenshot is started. This is the same as now. Starting and ending tasks, adding and clearing triggers through scripts, and modifying configurations will no longer destroy or recreate instances. Instances that are still enabled in the previous session receive `OnDisabled` in the first frame of the new session and clear the content left on the mask.
- How does the trigger know that it is turned on or off: The scheduler compares "should this frame run" with the previous frame every frame, and does not call the trigger's `OnEnabled` or `OnDisabled` at the same time. The initialization and closing logic originally scattered in `Init()` and external code are all moved into these two methods.
- Impact on original functions: Usage and effects remain basically unchanged, the JS interface remains unchanged, and the rules for pause and full stop during tasks also remain unchanged. The perceptible differences can be found in 7.2: Triggers that are temporarily enabled in a task will no longer get stuck when the task ends or is paused. The rest are bug fixes and minor changes in the timing of taking effect.

## 1. Background

The real-time trigger (`ITaskTrigger`) is driven by `TaskTriggerDispatcher`. Execute Tick every 50ms: capture a frame, and then call `OnCapture` of each trigger in order. There are 9 triggers available:

| Class | Name | Priority | User Switch | Description |
| --- | --- | --- | --- | --- |
| `TestTrigger` | RecognitionTest | 9999 | None, always closed | Development use |
| `GameLoadingTrigger` | GameLoading | 999 | `GenshinStartConfig.AutoEnterGameEnabled` | Automatically open the door; can run in the background; enter the main interface or stop after 5 minutes |
| `AutoPickTrigger` | AutoPick | 30 | `AutoPickConfig.Enabled` | Script can be enabled and can take parameters |
| `AutoEatTrigger` | AutoEat | 25 | `AutoEatConfig.Enabled` | Script enabled |
| `QuickTeleportTrigger` | QuickTeleport | 21 | `QuickTeleportConfig.Enabled` | |
| `AutoSkipTrigger` | AutoSkip | 20 | `AutoSkipConfig.Enabled` | The script can be enabled and can take parameters; it can run in the background |
| `AutoFishingTrigger` | AutoFish | 15 | `AutoFishingConfig.Enabled` | Exclusive after entering the fishing interface |
| `SkillCdTrigger` | SkillCd | 10 | `SkillCdConfig.Enabled` | |
| `MapMaskTrigger` | MapMask | 1 | `MapMaskConfig.Enabled` | |

## 2. Current situation problem

### 2.1 Clearing means destroying, restoring means rebuilding everything.

```mermaid
flowchart TD
    S["启动截图器<br/>Dispatcher.Start"] --> L1["LoadInitialTriggers<br/>new 9 个实例，逐个 Init()"]
    L1 --> IDLE["空闲：按用户配置运行"]
    IDLE --> TI["TaskRunner.Init<br/>ClearTriggers：清空字典和列表"]
    TI --> TASK["任务中：列表为空"]
    TASK --> AT["AddTrigger(name, 参数)<br/>new 一个实例放进字典"]
    AT --> CV["ConvertToTriggerList(true)<br/>字典里全部重新 Init()，再全部强制启用"]
    CV --> TASK
    TASK --> TE["TaskRunner.End<br/>ClearTriggers，然后 SetTriggers(LoadInitialTriggers())"]
    TE --> L2["再 new 9 个实例"]
    L2 --> IDLE
```

1. The life cycle of an instance is tied to "whether it is enabled": it can only be deleted from the list, and it can only be restored by new. All 9 instances are rebuilt at the end of each mission.
2. Rebuilding has side effects: `AutoFishingTrigger` The behavior tree is built according to the current configuration in the constructor, so when the phishing configuration takes effect depends on whether any tasks have been run in the future. The Starward notification in `GameLoadingTrigger.Init()` is also executed repeatedly with reconstruction, see 2.4.
3. The finishing logic is scattered outside: `TaskRunner.Init` resets the large map state for MapMask, and calls `DrawContent.ClearAll()` in multiple places to erase the residual drawing of the trigger.
4. The same data comes from two sources: static `GameTaskManager.TriggerDictionary` and Dispatcher’s `_triggers`. `DialogueOptionVoiceDiagnosticService` The dictionary is read. During the task, the dictionary is empty and AutoSkip cannot be obtained.
5. `AddTrigger` will set all triggers in the dictionary to `IsEnabled = true`. The setter of `SkillCdTrigger.IsEnabled` will write back the user configuration. Currently, it is only because the dictionary is always cleared first that there is no problem.
6. There is no undo entry for temporarily activated triggers in tasks: AutoEat added to the automatic secret realm and AutoPick added to the Leyline Flower will remain until the end of the current project.

### 2.2 Call `Init()` as soon as the configuration changes

```mermaid
flowchart LR
    UI["UI 线程<br/>设置页开关"] --> PC["PropertyChanged"]
    TK["任务线程<br/>AutoFishingTask 等"] --> PC
    CAP["截图线程<br/>SkillCd 联机自关"] --> PC
    PC --> TR["ConfigChangeTracker"]
    TR --> SV["防抖保存"]
    TR --> RF["RefreshTriggerConfigs(sender)<br/>按 sender 类型查表"]
    RF --> INIT["对应触发器 Init()<br/>不持有列表锁"]
    RF --> CA["DrawContent.ClearAll()<br/>同步切到 UI 线程"]
    INIT -. 并发 .- OC["Tick 线程上的 OnCapture"]
```

`Init()` does four things at the same time, so as long as the configuration changes, the entire configuration can only be called again:

| Responsibilities | Examples |
| --- | --- |
| Copy configuration to trigger | `IsEnabled = _config.Enabled`, `IsBackgroundRunning = _config.RunBackgroundEnabled` |
| Calculate derived data | AutoPick reads 5 list files by pattern, AutoSkip reads 3 keywords JSON |
| Reset running status | SkillCd clears frame buffer and all CD timings |
| Finishing when closing | MapMask hides points, SkillCd clears text, AutoSkip releases options and waits |

Problems caused by this:

1. Forced enablement is overwritten: Path tracing forcibly enables AutoPick. At this time, as long as there is a change in `AutoPickConfig`, `Init()` will change `IsEnabled` back to the user's switch.
2. Irrelevant options will also reset the status: if you change any option of SkillCd, or edit the CD correction rules (full refresh is called here), the CD timing will be cleared.
3. Thread unsafe: `Init()` executes synchronously on the thread that triggered the change, which may be the UI, task or screenshot thread, and does not hold the list lock, concurrently with `OnCapture`. SkillCd will execute `IsEnabled = false` when it detects that it is online. This sentence will re-enter `Init()` in its own `OnCapture`, and then call `ClearAll()` while holding two locks, waiting for the UI thread synchronously.
4. The lookup table only recognizes the sub-configuration object itself: nested objects and collection elements (such as the rules in `CustomCdList`) will not be refreshed when they change. When adding a new trigger, remember to register the mapping.
5. The cleaning scope is too large: any trigger configuration change, `ClearAll()` will also clear the content of the task drawing.

### 2.3 Pausing pickup will block the entire Tick

`RunnerContext.StopAutoPick()` Increase the count by 1. `AutoPickTrigger.OnCapture` executes `while (...) Thread.Sleep(1000)` when it is found that the count is greater than 0, and keeps `_locker` and `_triggerListLocker` during sleep.

- The effect of "all triggers stop when picking is paused" is actually a side effect of blocking, and only appears when AutoPick is enabled.
- Basic Tick work such as window following, mask hiding, and picture-in-picture will also be stopped at the same time.
- During this period, other threads calling `AddTrigger` and `ClearTriggers` will wait for the lock.

### 2.4 "Record game duration" is hung on the automatic door opening trigger

The code for "Using Starward to record game time" in "Start Genshin Impact at the same time" on the home page is written in `GameLoadingTrigger.Init()`. When the switch is on and the Starward protocol is registered, `starward://playtime/{区服}` is called. `Init()` is executed at two timings, so the notification is also sent out at these two timings:

- Every time you start the screenshot maker: manual start, automatic start by scheduler or one-stop, command line start, automatic restart after switching screenshot mode. The game window now exists.
- End of each independent mission: `TaskRunner.End` Rebuild all triggers.

question:

1. The number of notifications depends on how many screenshots have been started and how many tasks have been run, and has nothing to do with the game process. Calling without `pid` or [Starward received](https://github.com/Scighost/Starward/blob/main/src/Starward/Features/PlayTime/PlayTimeRecordService.cs) will start a process and search for the game by process name every 2 seconds. If it cannot be found, it will wait up to ten seconds. Game processes that are already recording will be skipped, so the duration will not be counted twice, but each call will start up one more Starward process.
2. It has nothing to do with automatic door opening: turning off "Automatically enter the game" will still notify you.
3. The regional server only determines from `InstallPath`: the installation path is not configured, or when the exe is not `GenshinImpact.exe` or `YuanShen.exe`, no notification will be given. The condition of the registry cheat is `GameServer == null`, and the initial value of the field is `""`, so the cheat will never be executed.

## 3. Goals and non-goals

Target:

- There is only one instance of each trigger within each screenshot session (from starting the screenshot to stopping the screenshot).
- Stops all user-enabled triggers during a task and only runs those explicitly enabled by the task and script.
- A temporarily enabled trigger in a task ends with the task that enabled it.
- Configuration changes no longer call triggers, triggers read real-time configuration every frame.
- All triggers are stopped when paused, but Tick is not blocked.
- JS interface unchanged: `dispatcher.addTimer`, `addTrigger`, `clearAllTriggers` and `RealtimeTimer`.

Non-target:

- The identification and operation logic of each trigger remains unchanged.
- The judgment of screenshot, window, and mask in Tick is not changed. These are handled by [GameRuntime](game-runtime.md) and [Mask Window](mask-window.md) respectively.
- Without expanding the scope of scripts that can be enabled, there are still only AutoPick, AutoSkip, and AutoEat.
- Do not change the pause interface of `RunnerContext`, nor change `SkillCdTrigger.Suspend/Resume`: AutoCombo only runs in the task, and SkillCd is originally disabled during the task.
- Do not change `ConfigChangeTracker` and save the link.

## 4. Design

### 4.1 Rules: Who is running at each frame

```mermaid
flowchart TD
    A["每帧，对每个触发器"] --> B{"正在执行任务？"}
    B -- 否 --> C{"用户开启了？<br/>IsEnabledByConfig"}
    B -- 是 --> D{"启用名单里有它？"}
    C -- 是 --> ON["启用，没有参数"]
    C -- 否 --> OFF["停用"]
    D -- 有 --> ON2["启用，参数取最后加入的那一条"]
    D -- 没有 --> OFF
    ON --> P{"暂停计数 > 0？"}
    ON2 --> P
    P -- 是 --> SKIP["本帧不运行，状态保留"]
    P -- 否 --> RUN["运行 OnCapture"]
```

There is only one rule in the entire design, which uses three pieces of data:

| Data | Who will change | Description |
| --- | --- | --- |
| Task mark | `TaskRunner`: `BeginTask()` at the beginning, `EndTask()` at the end | Both methods will clear the activation list |
| Enable list | `AddTrigger` adds one, `ClearTriggers` clears, `AddTrigger` revokes its own lease when the returned lease is `Dispose` | Each record "which trigger + parameter" is only effective during the task |
| Pause count | `RunnerContext.StopAutoPick` / `ResumeAutoPick`, the same as now | When greater than 0, all triggers will not run in this frame |

The lease is the `IDisposable` you get when you join the list. Calling `Dispose` will delete your entry from the list. Callers (such as JS scripts) that do not need to cancel midway can ignore it, and the list will be cleared entirely at the next `ClearTriggers` or at the end of the task.

### 4.2 Class diagram

Before transformation:

```mermaid
classDiagram
    direction LR
    class ITaskTrigger {
        <<接口>>
        +string Name
        +bool IsEnabled
        +int Priority
        +bool IsExclusive
        +bool IsBackgroundRunning
        +Init()
        +OnCapture(CaptureContent content)
    }
    class TaskTriggerDispatcher {
        -List~ITaskTrigger~ _triggers
        -object _triggerListLocker
        +Start(GameRuntime runtime, int interval)
        +ClearTriggers()
        +SetTriggers(List~ITaskTrigger~ list)
        +AddTrigger(string name, object externalConfig) bool
        -Tick()
    }
    class GameTaskManager {
        <<静态>>
        +ConcurrentDictionary TriggerDictionary
        +LoadInitialTriggers() List~ITaskTrigger~
        +ConvertToTriggerList(bool allEnabled) List~ITaskTrigger~
        +AddTrigger(string name, object externalConfig) bool
        +ClearTriggers()
        +RefreshTriggerConfigs()
        +RefreshTriggerConfigs(object changedConfig)
    }
    class AllConfig {
        -OnConfigChanged(object sender)
    }
    class AutoPickTrigger {
        +Init()
        +OnCapture(CaptureContent content)
    }
    TaskTriggerDispatcher --> GameTaskManager : 取列表
    GameTaskManager --> ITaskTrigger : new、Init、强制启用
    AllConfig ..> GameTaskManager : 配置变化时刷新
    ITaskTrigger <|.. AutoPickTrigger
```

After transformation:

```mermaid
classDiagram
    direction LR
    class ITaskTrigger {
        <<修改的接口>>
        +string Name
        +int Priority
        +bool IsEnabledByConfig
        +bool IsExclusive
        +bool IsBackgroundRunning
        +OnEnabled(object options)
        +OnDisabled()
        +OnCapture(CaptureContent content)
    }
    class TaskTriggerDispatcher {
        <<修改>>
        -List~TriggerSlot~ _slots
        -List~TriggerLease~ _leases
        -List~TriggerSlot~ _retiredSlots
        -bool _inTask
        -object _leaseLock
        +InstanceNullable()$
        +Start(GameRuntime runtime, int interval)
        +BeginTask()
        +EndTask()
        +AddTrigger(string name, object options) IDisposable
        +ClearTriggers()
        +GetTrigger~T~() T
        -SyncTriggerStates()
        -Tick()
    }
    class TriggerSlot {
        <<新增，私有嵌套类>>
        +ITaskTrigger Trigger
        +bool IsActive
        +object Options
    }
    class TriggerLease {
        <<新增，私有嵌套类>>
        +Type TriggerType
        +object Options
        +Dispose()
    }
    class GameTaskManager {
        <<精简>>
        +CreateTriggers() List~ITaskTrigger~
        +LoadAssetImage()
    }
    class RunnerContext {
        <<不变>>
        +int AutoPickTriggerStopCount
        +StopAutoPick(int time)
        +ResumeAutoPick(int time)
    }
    class AutoPickTrigger {
        <<修改>>
        +ReloadLists()$
        -EnsureLists(AutoPickConfig config)
    }
    class Win32RuntimeProvider {
        <<修改>>
        +AttachTo(nint hWnd) GameRuntime
    }
    class StarwardPlaytime {
        <<新增，静态类>>
        +TryRecord(IGameWindow window, GenshinStartConfig config)$
    }
    Win32RuntimeProvider ..> StarwardPlaytime : 绑定游戏后通知
    TaskTriggerDispatcher *-- TriggerSlot : 每个触发器一个
    TaskTriggerDispatcher *-- TriggerLease : 启用名单
    TriggerSlot --> ITaskTrigger
    TaskTriggerDispatcher ..> GameTaskManager : Start 时创建实例
    TaskTriggerDispatcher ..> RunnerContext : 每帧读暂停计数
    ITaskTrigger <|.. AutoPickTrigger
```

In the trigger part, only two private nested classes in `TaskTriggerDispatcher` are added. In addition, a static class is separated from `GameLoadingTrigger` and is responsible for Starward notification:

| Class | Function |
| --- | --- |
| `TriggerSlot` | Wrap a trigger instance and record whether it was enabled in the previous frame and which parameters were used to determine whether the status has changed |
| `TriggerLease` | Enable an item in the list, delete yourself from the list when `Dispose`, repeated calls have no side effects |
| `StarwardPlaytime` | After binding the game process, Starward is notified of the recording duration. Each game process is only notified once (4.8) |

### 4.3 Interface

```csharp
public interface ITaskTrigger
{
    string Name { get; }
    int Priority { get; }
    GameUiCategory SupportedGameUiCategory => GameUiCategory.Unknown;

    /// <summary>用户是否开启。每帧读取，实现里直接读配置，不缓存</summary>
    bool IsEnabledByConfig { get; }

    /// <summary>运行时状态，由触发器自己维护</summary>
    bool IsExclusive { get; }

    /// <summary>实时读取配置</summary>
    bool IsBackgroundRunning => false;

    /// <summary>停用 → 启用。options 是脚本传入的参数，没有则为 null。原 Init() 中的初始化放在这里</summary>
    void OnEnabled(object? options) { }

    /// <summary>启用 → 停用。原 Init() 中关闭时的收尾、以及外部替它做的清理放在这里</summary>
    void OnDisabled() { }

    void OnCapture(CaptureContent content);
}
```

Compared to now:

- `IsEnabled { get; set; }` replaced by read-only `IsEnabledByConfig`. Triggers no longer save the enabled state themselves, and whether to run is determined by the scheduler.
- `Init()` is split into `OnEnabled` and `OnDisabled`, which are only called when the status changes.
- `OnCapture` is only called when enabled and not paused. The original `if (IsEnabled)` judgments inside the trigger can be deleted.

```csharp
public class TaskTriggerDispatcher
{
    /// <summary>任务开始：进入任务模式，清空启用名单。用户开启的触发器下一帧停用</summary>
    public void BeginTask();

    /// <summary>任务结束：退出任务模式，清空启用名单。下一帧按用户配置恢复。重复调用无副作用</summary>
    public void EndTask();

    /// <summary>
    /// 任务期间启用一个触发器，只接受 "AutoPick"、"AutoSkip"、"AutoEat"。
    /// 返回租约，Dispose 时撤销这一条；名称不支持时返回 null
    /// </summary>
    public IDisposable? AddTrigger(string name, object? options = null);

    /// <summary>清空启用名单。不销毁任何实例</summary>
    public void ClearTriggers();

    /// <summary>取当前截图会话中的触发器实例，供诊断等只读场景使用</summary>
    public T? GetTrigger<T>() where T : class, ITaskTrigger;

    /// <summary>调度器还没创建时返回 null，供 TaskRunner.End、诊断服务等"可能早于截图器"的调用方使用</summary>
    public static TaskTriggerDispatcher? InstanceNullable();
}
```

- `ClearTriggers`, `AddTrigger` retain the original name and calling location, and the meaning changes from "delete instance/new instance" to "clear list/add to list".
- `TaskRunner.End` The first step is to call `EndTask()`, which is earlier than the judgment of "whether the screenshotter has been initialized". When the screenshot maker is stopped in the middle of a mission, it will not stay in mission mode.
- Delete `SetTriggers`.
- Use bool to mark the task: `TaskControl.TaskSemaphore` It is guaranteed that there is only one task at the same time.

### 4.4 Trigger status and Tick

```mermaid
stateDiagram-v2
    state "停用" as Off
    state "启用" as On
    [*] --> Off: 启动截图器，创建实例
    Off --> On: 本帧判定为启用 / OnEnabled(options)
    On --> Off: 本帧判定为停用 / OnDisabled()
    On --> On: 参数变了 / OnDisabled() + OnEnabled(新参数)
    Off --> [*]: 停止截图器，丢弃实例
    On --> [*]: 停止截图器，丢弃实例
```

Pause is not a state: pause is just that `OnCapture` is not called in this frame and `OnDisabled` is not triggered, so the internal state of the trigger remains the same as when it is blocked now.

```mermaid
sequenceDiagram
    participant Timer as 定时器（50ms）
    participant D as TaskTriggerDispatcher
    participant T as 触发器
    Timer->>D: Tick（持有 _locker，保证串行）
    D->>D: 在 _leaseLock 里拷贝任务标记、启用名单和上一会话留下的实例
    D->>T: 上一会话中仍启用的实例 OnDisabled()
    loop 每个触发器（SyncTriggerStates）
        D->>D: 按 4.1 的规则算出本帧状态和参数
        alt 与上一帧不同
            D->>T: 原来启用则 OnDisabled()
            D->>T: 现在启用则 OnEnabled(options)
        end
    end
    D->>D: 不在任务中且有触发器停用（用户关闭）时，ClearAll() 一次
    D->>D: 截图器、最小化、前台检查，截图（同现在）
    alt 暂停计数 > 0
        D->>D: 不调用任何 OnCapture
    else
        D->>T: OnCapture（按独占、后台、UI 类别过滤，同现在）
    end
```

rule:

1. `OnEnabled`, `OnDisabled`, `OnCapture` are only executed in Tick. Tick is guaranteed to be serialized by `_locker`, so there is no need to lock them inside the trigger.
2. Status synchronization is placed at the beginning of Tick, and returns earlier than "minimized, not in the foreground". When the game is in the background, deactivating it can end it in time.
3. Parameters are compared by reference.
4. Exceptions thrown by the callback are only logged and do not affect other triggers, and the status is migrated as usual.
5. `OnCapture` does not hold `_leaseLock` during execution, delete `_triggerListLocker`. When other threads change the list, they only wait for the addition or deletion of the list once, and do not wait for the Tick.
6. The trigger is not processed when stopping the screenshot maker (`Stop` may be called during the exit process, which is not suitable for switching the UI thread at this time). Next time `Start` will create a new set of instances, all of which will be disabled initially; the old instance will be put into `_retiredSlots`, and the first frame of the new session will call `OnDisabled` which is still enabled, clear the remaining SkillCd text, MapMask points, etc., and then enable the new instance according to the rules.
7. `ClearAll()` is only executed when "not in the task and a trigger changes from enabled to disabled", corresponding to the original "clear the canvas when the trigger configuration is changed". Cleaning up at the beginning and end of the task is still the responsibility of `TaskRunner`. When revoking the lease, the canvas will be cleared to avoid erasing the content drawn by the task or the script itself.

### 4.5 Pause

The pause count and 5 call points remain unchanged, only the position of the check is changed: from the Sleep loop in `AutoPickTrigger.OnCapture` to Tick. When the count is greater than 0, no trigger's `OnCapture` is called in this frame.

| Call point | Writing method |
| --- | --- |
| Pause hotkey `TaskControl.TrySuspend` | `StopAutoPick()` / `ResumeAutoPick()`, unchanged |
| Fight, teleport, go to the Adventurers Association (`PathExecutor` ×2, `AutoFightHandler`) | `StopAutoPickRunTask(task, 5)`, unchanged |
| Select F option `ChooseFOptionTask` | `StopAutoPick()` / `ResumeAutoPick()`, unchanged |

The effect is the same as before, all triggers are stopped. There are only two differences: it will take effect regardless of whether AutoPick is enabled; the basic work of Tick runs as usual. The name of `AutoPickTriggerStopCount` is retained, and the comment is changed to "Pause counting of all real-time triggers". `RunnerContext.Clear()` Clearing the count at the beginning and end of the task does not change anything.

### 4.6 Configuration changes

Configuration changes no longer call any triggers. Here are the four destinations for `Init()`:

| Responsibilities | New Places to Go |
| --- | --- |
| Copy configuration to trigger | Delete. `IsEnabledByConfig`, `IsBackgroundRunning`, etc. read the configuration directly every time |
| Calculate derived data | The AutoPick list is cached by key in `OnCapture` and will be reread only when the key changes; the AutoSkip keyword is read in `OnEnabled` |
| Reset running status | `OnEnabled` |
| Ending at closing | `OnDisabled` |

The AutoPick list cache is written directly in `AutoPickTrigger` without adding a new class:

```csharp
private static int _listVersion;

/// <summary>名单文件被界面修改后调用，下一次 OnCapture 重读</summary>
public static void ReloadLists() => Interlocked.Increment(ref _listVersion);

/// <summary>在 OnCapture 识别到拾取键之后、用到名单之前调用</summary>
private void EnsureLists(AutoPickConfig config)
{
    var key = (config.Mode, config.BlacklistModePickEnabled, config.WhitelistModeDoNotPickEnabled,
               Volatile.Read(ref _listVersion));
    if (_loadedListKey == key)
    {
        return;
    }

    _loadedListKey = key;
    LoadLists(config); // 与原 Init() 相同：按模式读 5 个文件，整体替换 4 个集合
}
```

Pop-up windows that fail to read are instead issued with `UIDispatcherHelper.BeginInvoke` to avoid waiting for the user to click OK in the Tick. The failed results are also cached by keys, and the same key is only played once.

Call point:

| Location | Before Renovation | After Renovation |
| --- | --- | --- |
| `AllConfig.OnConfigChanged` | `RefreshTriggerConfigs(sender)`, then save | Only save; when `sender` is `MaskWindowConfig` `ClearAll()`, retain the effect of "clearing old graphics when switching recognition result display" |
| `TriggerSettingsPageViewModel.OnAutoPickModeChanged` | `RefreshTriggerConfigs()` | Delete. Pickup mode is already part of the cache key |
| `TriggerSettingsPageViewModel.OnEditSkillCdConfig` | `RefreshTriggerConfigs()` | Delete. SkillCd originally reads in real time every time `CustomCdList` |
| `AutoPickConfigWindowViewModelBase` Save | `RefreshTriggerConfigs()` | `AutoPickTrigger.ReloadLists()` |
| `AutoPickBlackListViewModel`, `AutoPickWhiteListViewModel` Save | `RefreshTriggerConfigs()` | Delete. The two windows write `pick_*_lists.json`, and the trigger reads `.txt`. This refresh will not affect the list |

After the user closes a trigger, it is deactivated the next frame. Deactivating that frame is done by the scheduler `ClearAll()` once, and the effect is the same as the current "clear the canvas when changing the configuration". When the lease is revoked during a task and the canvas is cleared, the content drawn by the task or script itself will not be affected.

The pop-up window for AutoSkip keyword reading failure is also changed to `BeginInvoke`: the keyword is read in `OnEnabled` and also runs in Tick.

### 4.7 Script parameters (options)

options is now `externalConfig` in `AddTrigger(name, externalConfig)`, only JS script will pass:

| Trigger | options type | JS writing method | Function |
| --- | --- | --- | --- |
| AutoPick | `AutoPickExternalConfig` | `new RealtimeTimer("AutoPick", { forceInteraction: true })` | Press the F key directly without reading the text |
| AutoSkip | `AutoSkipConfig` (script's own instance of new) | `new RealtimeTimer("AutoSkip", cfg)` | Use this configuration instead of the global AutoSkip configuration, do not read the keyword file |
| AutoEat | None | `new RealtimeTimer("AutoEat")` | |

Now parameters can only be passed in through the constructor, and when enabled with parameters, you can only new a new instance. After the transformation, the parameters are recorded in the list, and the same instance is used at `OnEnabled(options)`. After the list is cleared, it returns to the global configuration.

同一个触发器在名单里有多条时，用最后加入的那一条。触发器保持启用、但参数变了的时候，按"先 `OnDisabled` 再 `OnEnabled(新参数)`"处理，运行状态随之重置，与现在"替换成新实例"的效果相同。这只会在脚本内部出现，例如脚本对同一个触发器先后调用两次 `addTrigger` 并传了不同参数。

The `AutoSkipConfig.Enabled` passed in by the script does not participate in the judgment, which is consistent with the effect of forced enablement now.

### 4.8 Record game duration (Starward)

This function records the duration of the game process and has nothing to do with triggers. The notification is moved from `GameLoadingTrigger` to the location bound to the game process, and each game process is notified only once:

```mermaid
flowchart LR
    A["Win32RuntimeProvider.AttachTo<br/>绑定游戏窗口"] --> B{"开启了记录游戏时间<br/>且已注册 Starward 协议？"}
    B -- 否 --> X["不通知"]
    B -- 是 --> C{"这个游戏进程<br/>已经通知过？"}
    C -- 是 --> X
    C -- 否 --> D["按游戏 exe 识别区服"]
    D --> E["starward://playtime/区服?pid=进程ID"]
```

| Item | Rules |
| --- | --- |
| Timing | `Win32RuntimeProvider.AttachTo` Assemble `GameRuntime` and then call `StarwardPlaytime.TryRecord(window, config.GenshinStartConfig)`. Automatic search, association startup, and manual window selection all pass here, but the web version does not pass |
| Conditions | The same as now, only looking at whether `RecordGameTimeEnabled` and the protocol are registered, not whether the game is started by BetterGI or whether automatic entry into the game is enabled |
| Deduplication | Remember the game process ID of the last notification, if it is the same, skip it. The notification will not be repeated when the task ends or the screenshot is restarted; if the process ID changes after the game is restarted, it will be notified again. The process ID is not recorded when the protocol is not registered, and it can be added later if it is registered |
| Regional server | Get the exe path (`QueryFullProcessImageName`, `PROCESS_QUERY_LIMITED_INFORMATION`) from the bound game process, and return to `InstallPath` if it cannot be obtained. `GenshinImpact.exe` is the international server; `YuanShen.exe` read `channel` in the same directory as `config.ini`, 1 is the official server, and 14 is the B server; if you still cannot determine, read the registration form (official server, B server). Other exes (such as Yun Yuanshen) do not notify, consistent with now |
| Parameters | With `pid`, Starward records directly by process ID and no longer polls by process name |
| Thread | `Process.Start` is placed in the thread pool for execution without blocking the UI thread |

`StarwardPlaytime` is placed in `GameTask/Runtime/Win32/`. `StartStarward`, `GetGameServerRegistry`, `IsStarwardProtocolRegistered` in `GameLoadingTrigger`, as well as the district server identification code and related fields, are all moved into this class.

## 5. Modification of each trigger

| Trigger | `IsEnabledByConfig` | `OnEnabled(options)` | `OnDisabled()` | Others |
| --- | --- | --- | --- | --- |
| AutoPick | `AutoPickConfig.Enabled` | Save options | Clear options | Change the list to `EnsureLists` Key cache; delete the Sleep loop during pause |
| AutoSkip | `AutoSkipConfig.Enabled` (global) | If options is `AutoSkipConfig`, use it, otherwise use global configuration; read keywords when using global configuration, clear keywords when using script configuration | `ReleaseChooseOptionWait`, `ResetPageCloseRecognition` (logic in the original `IsEnabled` setter) | `IsBackgroundRunning` Read the current configuration in real time |
| AutoFish | `AutoFishingConfig.Enabled` | Build a behavior tree (code in the original constructor) according to the current configuration, `IsExclusive = false` | `IsExclusive = false` | Delete the judgment of `IsEnabled` in the behavior tree |
| QuickTeleport | `QuickTeleportConfig.Enabled` | | `IsExclusive = false` | |
| AutoEat | `AutoEatConfig.Enabled` | The timing field is cleared (consistent with the original instance reconstruction) | | |
| SkillCd | `SkillCdConfig.Enabled` | Clear the frame cache and CD status (the first half of the original `Init()`), proceed within `_stateLock` to avoid synchronization with the background team | Clear the CD text, release the frame cache | Delete the setter that writes back the configuration; directly write `SkillCdConfig.Enabled = false` when online, and the next frame will be naturally deactivated; delete `_wasEnabled` |
| MapMask | `MapMaskConfig.Enabled` | `_active = true` | `_active = false`; Release the `Mat` to be calculated, reset the large map state and two viewports (the closed branch of the original `Init()`) | When the UI thread applies updates, it changes to `_active` (originally `_config.Enabled`), and the late calculation results after being deactivated during the task will also be discarded |
| GameLoading | `AutoEnterGameEnabled && !_finished` | | | Delete static `GlobalEnabled`, change auto-stop to `_finished = true`; Starward notification is moved out (4.8), `Init()` will no longer be initialized after deletion |
| RecognitionTest | `false` | | `IsExclusive = false` | |

It turns out that some running fields are cleared by "rebuilding the instance after the task ends". After the instance is no longer rebuilt, these fields will be checked one by one during transformation, and those that need to be cleared will be put in `OnEnabled`. The calling timing of `OnEnabled` is consistent with the original rebuilding timing: when it is re-enabled according to user configuration after the task is completed.

## 6. Call point comparison

| Location | Before Renovation | After Renovation |
| --- | --- | --- |
| `TaskTriggerDispatcher.Start` | `_triggers = LoadInitialTriggers()`; set `GameLoadingTrigger.GlobalEnabled` | `_slots` generated by `GameTaskManager.CreateTriggers()` |
| `Win32RuntimeProvider.AttachTo` | None | Call `StarwardPlaytime.TryRecord(window, config.GenshinStartConfig)` after assembling `GameRuntime` |
| `TaskRunner.Init` | `ClearTriggers()`; reset `IsInBigMapUi` | `BeginTask()`; retain the synchronous reset of `IsInBigMapUi`. `MapMask.OnDisabled` will also be reset, but you have to wait for the next frame. The synchronous reset here ensures that the mask has been restored before the first click of the task. Click penetration |
| `TaskRunner.End` | `ClearTriggers()` + `SetTriggers(LoadInitialTriggers())` | The first step `InstanceNullable()?.EndTask()`, earlier than the judgment of whether the screenshotter is initialized |
| `PathExecutor` comes with AutoSkip when entering the plot | `new AutoSkipTrigger(自定义配置)` + `Init()`, call `OnCapture` | `Init()` to `OnEnabled(null)`, and the rest remains unchanged. This instance does not go through the scheduler |
| `ScriptService` Every execution of each item | `ClearTriggers()` | Unchanged (meaning changes to clear list) |
| `ScriptGroupProject` Path tracing | `AddTrigger("AutoPick", null)` | Unchanged, ignore the return value |
| JS `Dispatcher.addTimer` / `clearAllTriggers` | `ClearTriggers()` + `AddTrigger` / `ClearTriggers()` | Unchanged |
| JS `Dispatcher.addTrigger` | `if (!AddTrigger(...)) throw` | `if (AddTrigger(...) is null) throw` |
| `AutoDomainTask` | `AddTrigger("AutoEat", null)` in `Init()` | Use `using` in `Start` to hold the lease, which will be revoked when returning to the secret realm |
| `AutoLeyLineOutcropTask` | `PrepareForLeyLineRun` in `AddTrigger("AutoPick", null)` | Lease saved to field, in `Start` of `finally` in `Dispose` |
| `DialogueOptionVoiceDiagnosticService` | `TriggerDictionary?.GetValueOrDefault("AutoSkip")` | `GetTrigger<AutoSkipTrigger>()`, you can also get it during the mission |
| `GameTaskManager` | Static dictionary and its methods of adding, deleting and refreshing | Only retain `CreateTriggers()` (the original `LoadInitialTriggers` removes `Init`) and `LoadAssetImage` series |

## 7. Comparison before and after the change

### 7.1 One scheduler execution (JS project, automatic secret realm is called in the script)

Before transformation:

```mermaid
sequenceDiagram
    participant TR as TaskRunner
    participant SS as ScriptService
    participant D as TaskTriggerDispatcher
    participant GM as GameTaskManager
    participant JS as JS 脚本
    TR->>D: Init：ClearTriggers()
    D->>GM: 清空字典，列表清空
    SS->>D: 每个项目 ClearTriggers()
    JS->>D: addTimer(AutoPick, 参数)
    D->>GM: AddTrigger：new AutoPickTrigger(参数)
    GM-->>D: 字典全部 Init 并强制启用
    JS->>D: runAutoDomainTask 内部 AddTrigger(AutoEat)
    GM-->>D: 再次全部 Init，AutoPick 也被重新 Init
    Note over D: AutoEat 一直留到项目结束
    TR->>D: End：ClearTriggers + SetTriggers(LoadInitialTriggers())
    GM-->>D: new 9 个实例
```

After transformation:

```mermaid
sequenceDiagram
    participant TR as TaskRunner
    participant SS as ScriptService
    participant D as TaskTriggerDispatcher
    participant JS as JS 脚本
    participant AD as 自动秘境
    TR->>D: BeginTask()：进入任务模式，清空名单
    Note over D: 下一帧用户开启的触发器 OnDisabled
    SS->>D: 每个项目 ClearTriggers()：清空名单
    JS->>D: addTimer(AutoPick, 参数)：清空名单，加入 AutoPick
    Note over D: 下一帧 AutoPick.OnEnabled(参数)
    JS->>AD: runAutoDomainTask
    AD->>D: using AddTrigger("AutoEat")
    AD-->>D: 秘境返回，撤销 AutoEat
    Note over D: 下一帧 AutoEat.OnDisabled，AutoPick 不受影响
    TR->>D: EndTask()：退出任务模式，清空名单
    Note over D: 下一帧按用户配置 OnEnabled
```

### 7.2 Behavioral changes

| Scene | Before renovation | After renovation |
| --- | --- | --- |
| AutoEat enabled in the automatic secret realm, AutoPick enabled in the Leyline Flower | Leave until the end of the project | End with their respective tasks |
| Pause picking (hotkey, combat, teleport, select F) | When AutoPick is enabled, the entire Tick is stuck and all triggers are stopped | All triggers are stopped, regardless of whether AutoPick is enabled; window following and mask display are as normal |
| There is a change during the task `AutoPickConfig` (such as being modified by the code) | AutoPick enabled for path tracing is changed back to the user switch | Not affected |
| Modify SkillCd options or CD correction rules | Clear CD timing | Not clear |
| Turn on "Record game duration" | Notify once every time the screenshot is started and every task ends, without process ID | Notify once for each game process, with process ID; regional servers can also be identified when the installation path is not configured |
| Switch "Automatic door opening" | Turning off will not take effect until the end of the next task, turning it on requires restarting the screenshot maker | Taking effect on the next frame (those that have stopped themselves will not be re-enabled) |
| User switch trigger | Synchronous effect | Effective next frame, no more than 50ms |
| Modify other options of AutoSkip | Reread keyword files | Do not reread; these files have no interface editing entry, you can reread them by closing and opening them again |
| Modify fishing configuration | It will not take effect until the next task is completed | It will take effect the next time automatic phishing is enabled (turn it off and on again, or after the task ends) |
| Stop the screenshot and then start it again | The last skill CD text and big map points may remain | Clean the first frame of the new session |

The rest of the behavior remains unchanged: all triggers activated by the user during the task are stopped and restored after the task is completed; the script's `addTimer`, `addTrigger`, `clearAllTriggers` usage and effects are the same; path tracking automatic picking, fishing exclusive, background running, and UI category filtering remain unchanged.

### 7.3 Code level

| Aspects | Before renovation | After renovation |
| --- | --- | --- |
| Instances | 9 are rebuilt at the end of each mission | 9 are created each time the screenshotter is started |
| Data Source | Static Dictionary + Dispatcher List | Dispatcher's `_slots` |
| Enter / End task | `ClearTriggers()` / Clear + `LoadInitialTriggers()` | `BeginTask()` / `EndTask()` |
| Script enabled | new instance, all re- `Init()` and forced enabled | Add to list |
| External parameters | Passed in by the constructor | Recorded in the list, used when `OnEnabled` |
| Configuration change | `RefreshTriggerConfigs(sender)` → `Init()` + `ClearAll()` | Save only; trigger reads configuration every frame |
| Pause | AutoPick Hold Lock Sleep | Tick Read count, skip `OnCapture` |
| Threads | `Init()` executes on multiple threads, concurrently with `OnCapture` | All callbacks of triggers are executed only in Tick |
| Lock | `OnCapture` Held during `_triggerListLocker` | Only held when copying list `_leaseLock` |
| Canvas cleaning | Any trigger configuration change will be `ClearAll()` | The frame that is not in the task and has a trigger deactivated `ClearAll()`; each trigger will clear its own content in `OnDisabled` |
| Across screenshot sessions | The old instance is discarded directly | The old instance receives `OnDisabled` in the first frame of the new session and cleans up the residue |

## 8. Change list

Done in a branch, compilation passes, manual tests from section 9 haven't been run yet.

| Documentation | Changes |
| --- | --- |
| `GameTask/ITaskTrigger.cs` | Press 4.3 to modify the interface |
| 9 Triggers | Modified by Section 5 |
| `GameTask/TaskTriggerDispatcher.cs` | New `TriggerSlot`, `TriggerLease`, `BeginTask`, `EndTask`, `GetTrigger`, `InstanceNullable`, `SyncTriggerStates`; `AddTrigger` Return to lease; Tick by 4.4 to execute and check pause count; Delete `SetTriggers`, `_triggers`, `_triggerListLocker` |
| `GameTask/GameTaskManager.cs` | Only keep `CreateTriggers()` and `LoadAssetImage` series |
| `GameTask/Runtime/Win32/StarwardPlaytime.cs` | New (4.8) |
| `GameTask/Runtime/Win32/Win32RuntimeProvider.cs` | Call `StarwardPlaytime.TryRecord` in `AttachTo` |
| `TaskRunner`, JS `Dispatcher`, `AutoDomainTask`, `AutoLeyLineOutcropTask`, `PathExecutor`, `DialogueOptionVoiceDiagnosticService` | Modified as per Section 6 |
| `AllConfig` and 5 ViewModel | Modify by 4.6 |
| `RunnerContext` | `AutoPickTriggerStopCount`'s comment changed to "Pause counting of all real-time triggers" |
| [config-persistence.md](config-persistence.md) | Section 4.2 marked as superseded by this article |

## 9. Manual testing

| # | Scene | Focus |
| --- | --- | --- |
| 1 | Start the screenshot maker and turn each trigger on and off one by one | The next frame will take effect; after closing, the residual drawing will be cleared and the MapMask points will be hidden |
| 2 | Open SkillCd, adjust other SkillCd options and edit correction rules | CD timer does not clear |
| 3 | Switch the picking mode; modify the black and white list and save | The next pick will be executed according to the new list |
| 4 | Turn on AutoPick, SkillCd, and MapMask, and run the automatic secret realm | All will stop during the task; resume after the end, and SkillCd will restart the timer |
| 5 | The scheduler runs path tracking, after combat and teleportation | During this period, all triggers are paused and resumed after about 5 seconds; when paused, the game window is moved and the mask follows |
| 6 | Press the pause hotkey during the mission, and then release | There will be no pickup, plot, etc. operations during the pause; resume after releasing |
| 7 | JS: `addTimer(AutoPick, {forceInteraction:true})`, then `runAutoDomainTask` | Forced picking up and automatic taking of medicine in the secret realm take effect at the same time; after the secret realm ends, automatic taking of medicine stops, and forced pickup still takes effect |
| 8 | JS:`clearAllTriggers()` | All triggers enabled by the script are stopped |
| 9 | Turn on "record game duration": run 3 tasks continuously, then stop and start the screenshot; then restart the game | The same game process will only be notified once, and then notified again after restarting the game; the duration record can be seen in Starward |
| 10 | Turn on SkillCd while online | Automatically close and prompt, the settings page switch will be turned off simultaneously, no exception or lag |
| 11 | Enter the fishing interface and then exit | Be exclusive and start fishing when entering, and other triggers will be restored after exiting |
| 12 | Turn on AutoSkip voice diagnostics when the task is running | Can read the status of AutoSkip |
| 13 | Stop and then start the screenshot maker | No residual drawing, the trigger is re-enabled according to user configuration |

## 10. Decision Record

| Issue | Decision | Reason |
| --- | --- | --- |
| Instance life cycle | Consistent with the screenshot session | The boundaries between tasks and scripts only affect whether to run, and the instance should not be destroyed and rebuilt |
| Replace clearing and reintroduction | Task mark + enable list | Only one layer of rules; most of the original `ClearTriggers` and `AddTrigger` call points do not need to be changed |
| Whether to enable | Calculation per frame | There are only 9 triggers, the calculation amount is negligible; no subscription configuration is required, and there are no missing brushes, re-entrancy and concurrency problems |
| When the state is reset | Enable and disable callbacks on changes | Only executed when the state actually changes, the timing is consistent with the original reconstruction |
| During the task | All triggers activated by the user are stopped | Same as now |
| Pause | Use the existing count, stop all triggers, and change to non-blocking | Keep the original effect, the call point remains unchanged |
| Temporarily activated scope | Ends with the task that activates it | Automatic secret realm and Leyline flower lease revocation |
| Parameter changes | Deactivate and then enable | Consistent with the effect of the original replacement instance |
| New type | Two private nested classes in Dispatcher, plus `StarwardPlaytime` | The list cache is written in `AutoPickTrigger`, and the use of `RunnerContext` is suspended |
| Record the game duration | Notify when binding the game process, once for each process, with process ID | What is recorded is the duration of the game process, and has nothing to do with the trigger life cycle |
| Callback thread | Only executed in Tick | No locking required inside the trigger |
| Canvas cleaning | Only when the user closes the trigger `ClearAll()` | Corresponds to the original "clear the canvas when the trigger configuration is changed"; the start and end of the task are cleaned by `TaskRunner`, and the lease is unclear to avoid erasing the task's own drawing |
| Across screenshot sessions | The old instance is in the first frame of the new session `OnDisabled` | `Stop` It may be called in the exit process, and it is not suitable to switch the UI thread there; if it is placed in the next frame, it will still be called back only in Tick |
| The state of the big map at the beginning of the mission | `TaskRunner.Init` Preserve synchronization reset | Deactivation has to wait for the next frame, and the click penetration of the mask must be restored before the first click of the mission |
| Pop-up window in Tick | If list and keyword reading fails, use `BeginInvoke` pop-up window | Reading is changed to be executed in Tick. The synchronized pop-up window will loop the screenshots and wait for the user to click OK |
