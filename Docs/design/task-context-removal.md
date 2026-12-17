# Remove TaskContext: explicitly pass GameRuntime according to life cycle

> Status: P0~P4 has been implemented; the instance consistency issues of items 1, 2 and 4 of Section 14 have been completed, and item 3 decided to retain the status quo. For subsequent solutions to notification configuration subscriptions, see 14.8. The solution has been compiled and has not been manually regressed (see Section 15) · 2026-10-18 · Associations: [GameRuntime Design](game-runtime.md), [TaskTriggerDispatcher DI Transformation](task-trigger-dispatcher-di.md), [InputHub Design](input-hub.md), [Real-time Trigger Lifecycle](realtime-trigger.md)

Version 2 changes:

- Added Section 7: Split the saved screenshots in the scheduler into `GameScreenshotService` and merge the duplicate implementation in AutoFishing.
- Added Section 14: Discussion of improvements to the entire set of DI, excluding P0~P4; subsequent implementation progress and review results will be updated in this section.
- The original sections 7~12 are postponed to sections 8~13.

## 1. Conclusion

`TaskContext` contains two life cycle things: process-level configuration forwarding, and running environment information derived from a binding. After being disassembled according to the life cycle, it has no remaining responsibilities and can be deleted as a whole.

| Members | Quotes | Destinations |
| --- | --- | --- |
| `Config` | ~283 | **Do not enter GameRuntime**. The class created by DI is injected `AllConfig`, the new instance is passed in by the creator, and the static code is temporarily read `ConfigService.Config` (Section 5) |
| `SystemInfo` | ~116 | `GameRuntime.SystemInfo`: Built by Provider, created and ended with runtime |
| `Runtime` | 49 | The runtime object is obtained through the constructor parameter; the process-level object is read `GameRuntimeService.Current` |
| `GameHandle` | 31 | `runtime.Window.Handle` |
| `DpiScale` | 21 | `runtime.SystemInfo.DpiScale`, still a snapshot at the time of binding, the semantics remain unchanged |
| `IsInitialized` | 15 | Runtime objects are always true and are deleted directly; process-level objects use `GameRuntimeService.IsRunning` |

**Core Invariants**

- **Runtime objects** (tasks, triggers, script hosts) only use the `GameRuntime` obtained during construction, and never query the "current running environment".
- **Process-level objects** (ViewModels, Services, Masks) are queried to `GameRuntimeService` on each use, and the results are not cached.

This rule replaces the global comparison of `ReferenceEquals(TaskContext.Instance().Runtime, runtime)` in `TaskControl.CreateWait`:
- The runtime object only has its own runtime in hand, and it is impossible to accidentally operate the newly bound environment;
- Notified by `GameRuntime.Stopping` when its own runtime ends.

**Screenshot Service**: `TakeScreenshot()` (Screenshot hotkey) in the scheduler is split into `GameScreenshotService`, and the repeated saving logic in AutoFishing is merged. The scheduler never does file IO (section 7).

**scale**

- 523 direct citations, spread over 180 documents.
- There are 116 files that rely on TaskControl runtime static methods. The two total about 213 files.
- Type changes: 2 new ones (`GameRuntimeExtensions`, `GameScreenshotService`), 2 deleted (`TaskContext`, and `BaseAssets<T>` without subclasses).

Section 14 also sorts out the improvement points of the entire set of DI, which are not within the scope of P0~P4; subsequently, container verification, navigation service deduplication, and instance source convergence of one-stop ViewModel and notification services have been completed.

## 2. Hierarchical structure

```mermaid
flowchart TB
    CFG[("AllConfig")]
    subgraph L5["L5 入口层"]
        UI["ViewModel / View / 热键 / 命令行 / Pulonia"]
    end
    subgraph L4["L4 编排层"]
        GRS["GameRuntimeService"]
        TR["TaskRunner"]
        TTD["TaskTriggerDispatcher"]
        EE["EngineExtend"]
    end
    subgraph L3["L3 运行期业务层"]
        TASK["ISoloTask / Job / 子组件"]
        TRG["ITaskTrigger"]
        HOST["脚本宿主对象"]
        EXT["GameRuntimeExtensions"]
        SS["GameScreenshotService"]
    end
    subgraph L2["L2 运行环境层"]
        GR["GameRuntime"]
    end
    subgraph L1["L1 实现层"]
        PRV["Win32 / WebPage Provider"]
    end
    subgraph L0["L0 基础层"]
        BASE["Region / Bv / SystemControl / TaskControl / InputHub"]
    end
    UI -->|Current| GRS
    UI --> TR
    GRS --> PRV -->|创建| GR
    GRS -->|"Start(runtime)"| TTD -->|"CreateTriggers(runtime, config)"| TRG
    TR -->|"action(runtime, ct)"| TASK
    TR --> EE -->|"InitHost(runtime)"| HOST
    TASK & TRG & HOST -->|持有| GR
    EXT -->|this| GR
    UI -->|"SaveCurrentFrame(runtime)"| SS
    TASK -->|"Save(frame)"| SS
    L3 --> BASE
    CFG -.->|注入| UI
    CFG -.->|注入| TTD
    CFG -.->|创建方传入| TASK
```

| Layers | Members | Lifecycle | How to get GameRuntime |
| --- | --- | --- | --- |
| L5 entry layer | App (DI registration), ViewModel/View, hotkey, command line, Pulonia executor | Process | Inject `GameRuntimeService`, take `Current` when used |
| L4 orchestration layer | `GameRuntimeService`, `TaskRunner`, `TaskTriggerDispatcher`, `EngineExtend` | Process / one run | Generate or receive runtime, delivered to L3 |
| L3 runtime business layer | `ISoloTask`, Job, `ITaskTrigger`, script host object, `CombatScenes` / `PathExecutor` / `TpTask` and other sub-components, `GameRuntimeExtensions`, `GameScreenshotService` (DI singleton, does not hold runtime) | One run / one session | Constructor parameters (extension method through `this` Parameters, screenshot service passes method parameters) |
| L2 operating environment layer | `GameRuntime`, `IGameWindow`, `ISystemInfo`, `GameViewport`, `IGameRuntimeProvider` | One-time binding | — |
| L1 implementation layer | `Win32GameWindow` / `Win32RuntimeProvider`, `WebPageGameWindow` / `WebPageRuntimeProvider` | Process (Provider) / One-time binding (Window) | Created by runtime |
| L0 base layer | `Region` / `ImageRegion` / `CaptureContent`, `Bv` / `RecognitionObject`, `SystemControl` Win32 functions, `TaskControl` pure functions, `InputHub` and backend | Stateless / one frame | Does not touch runtime, only receives parameters |

Dependency rules:

1. Only downward dependencies are allowed.
2. The runtime only enters L3 from L4/L5 through 4 delivery points:
   - `TaskRunner` → task;
   - `TaskTriggerDispatcher.Start` → trigger;
   - `EngineExtend.InitHost` → script host;
   - Hotkey entry → Macros and shortcut tasks.

   After entering L3, continue passing down along the constructor.
3. L3 does not depend on `GameRuntimeService`.
4. L0 does not read any running status. The scale is derived from the input parameter screenshot, or `ISystemInfo` is received explicitly.
5. This transformation does not add `App.GetService` to L3 or L0.

## 3. What does each object hold?

| Object | Lifecycle | Held | Not Held |
| --- | --- | --- | --- |
| `GameRuntimeService` | Process | Provider, `Current`, Start/Stop Orchestration, `Started` / `Stopped` | Task, Trigger (different life cycle) |
| `GameRuntime` | One-time binding | `Kind`, `Window`, `Capture`, `Input`, `SystemInfo`, borrowed `DrawingBoard` / `MapState`, `Stopping` | `AllConfig` (user settings belong to the process); "which one is currently" (this is the concept of Service) |
| `ISystemInfo` | One-time binding | Screen geometry, each zoom ratio, `DpiScale` snapshot, regional tree root `DesktopRectArea` | Handle and process (belonging to Window) |
| `IGameWindow` | One-time binding | `Handle`, `ProcessId`, real-time `Viewport`, alive/foreground/minimized state | screenshot, input |
| `TaskTriggerDispatcher` | Process | Timer, trigger slot of this session; `_runtime` (only between Start and Stop) | Screenshot saving and writing to disk (Section 7) |
| `GameScreenshotService` | Process | `AllConfig`, `ILogger` | `GameRuntime` / `GameRuntimeService`: Which running environment to capture and which frame to save are passed in by the caller |
| `ITaskTrigger` | One session | `_runtime`, `AllConfig` | `GameRuntimeService` |
| `TaskRunner` | One run | Lock, stop registration; responsible for handing runtime to action | Task internal status |
| `ISoloTask`/Job/Subcomponent | One run | `_runtime`, and required configuration or Param | `GameRuntimeService` |
| Script host object | One script execution | `_runtime`, `ct` | — |
| `CaptureContent` / `ImageRegion` | One frame | Mat, coordinate conversion chain, inherited `DrawingBoard` | `GameRuntime` (frame is just data) |
| `AllConfig` | Process | User Settings | Runtime Environment (`OnConfigChanged` no longer accesses Runtime) |

### 3.1 GameRuntime

```csharp
/// <summary>
/// 游戏运行环境：一次绑定的产物，由 IGameRuntimeProvider 创建，GameRuntimeService 负责结束。
/// 只做组合；绑定到它的操作见 GameRuntimeExtensions
/// </summary>
public sealed class GameRuntime(
    GameRuntimeKind kind,
    IGameWindow window,
    IGameCapture capture,
    IInputBackend input,
    ISystemInfo systemInfo,
    IMaskWindowDrawingBoard maskWindowDrawingBoard,
    IMaskWindowMapState maskWindowMapState) : IDisposable
{
    /// <summary>解绑开始时取消。不释放：持有者在 Dispose 之后仍会读取它；CTS 没有使用计时器，不释放也不会泄漏</summary>
    private readonly CancellationTokenSource _stopping = new();

    // Kind / Window / Capture / Input / MaskWindowDrawingBoard / MaskWindowMapState 不变

    /// <summary>绑定时画面区域的快照（含 DpiScale）。窗口移动时由调度器同步 CaptureAreaRect</summary>
    public ISystemInfo SystemInfo { get; } = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));

    /// <summary>本运行环境开始解绑时取消。运行期对象据此判断"我的运行环境已结束"</summary>
    public CancellationToken Stopping => _stopping.Token;

    /// <summary>由 GameRuntimeService 在解绑第一步调用，可重复调用</summary>
    internal void SignalStopping() => _stopping.Cancel();

    public void Dispose()
    {
        SignalStopping();
        Capture.Dispose();
        Window.Dispose();
    }
}
```

> Note: `_stopping.Token` can always be read when the CTS is not released, so choose not to release this CTS. `Cancel()` will execute the registered callback synchronously on the UI thread, and the registrant can only perform light operations.

### 3.2 ISystemInfo

- Add `float DpiScale { get; }`, take `viewport.DpiScale`, and record a snapshot when binding, which is consistent with the original `TaskContext.DpiScale`.
- Changed to having the Provider build before launching the screenshotter (`new SystemInfo(window.Viewport, drawingBoard)`). When the resolution is less than 800×600, you can fail as early as possible without having to start the screenshot and then roll back.
- The setter for `CaptureAreaRect` is retained and is still only synchronized by the scheduler when the window is moved. The writing object is changed from `TaskContext.SystemInfo` to `runtime.SystemInfo`.
- Do not add convenience attributes such as `GameHandle` / `DpiScale` to `GameRuntime`: only one entry is reserved for the same fact.

### 3.3 GameRuntimeService

- `StartAsync` is changed to return `Task<GameRuntime?>`: the bound runtime is returned on success, and null is returned on failure. The caller does not need to check `Current` after startup.
- `StopCurrent` calls `runtime.SignalStopping()` immediately after `Current = null`, and then executes it in the original order: StopAll → `dispatcher.Stop` → Release input → Clear mask → Dispose. Delete two `TaskContext.Bind` at the same time.
- `Current` is supported by the volatile field instead, because both the task thread and the Tick thread will read it.

## 4. Delivery of GameRuntime

### 4.1 Independent tasks: TaskRunner hands runtime to action

```csharp
public async Task RunCurrentAsync(Func<GameRuntime, CancellationToken, Task> action,
    bool waitForMainUi = true, CancellationToken requestToken = default)
{
    // …加锁、注册停止回调，与现在一致…
    // 返回本轮使用的运行环境；启动失败时抛 NormalEndException，不再在等待主界面的循环里空转
    var runtime = await AcquireRuntimeAsync(waitForMainUi, runCancellation.Token);
    Init(runtime);                       // 清遮罩、runtime.Window.Activate()
    await action(runtime, runCancellation.Token);
    // finally：End(runtime)；runtime.Stopping 已取消时跳过释放按键
}

/// <summary>拿到运行环境之后再构造任务；是否等待主界面由调用方显式指定</summary>
public Task RunSoloTaskAsync(Func<GameRuntime, ISoloTask> create, bool waitForMainUi = true,
    CancellationToken requestToken = default)
    => RunThreadAsync((runtime, ct) => create(runtime).Start(ct), waitForMainUi, requestToken);
```

```csharp
// 改造前：任务在截图器启动之前就构造好了，构造期读到的是上一次绑定的旧值
await new TaskRunner().RunSoloTaskAsync(new AutoDomainTask(new AutoDomainParam(round, path)));

// 改造后
await new TaskRunner().RunSoloTaskAsync(rt => new AutoDomainTask(rt, _config, new AutoDomainParam(round, path)));
```

- `ISoloTask` The interface remains unchanged.
- `RunSoloTaskAsync` 不再按任务名（"自动七圣召唤"、"自动音游"、"幽境危战"）推断 `waitForMainUi`，改由这 3 个任务的调用方传 `false`。
- The snapshot fields (`_assetScale`, `_dpi`, `_captureRect`, etc.) taken during construction in the task can be retained as they are. The life cycle of the instance is within the runtime, and the snapshot will not expire.
- Pass in `_runtime` when new subcomponent inside the task, such as `new CombatScenes(_runtime)`, `new PathExecutor(_runtime, ct)`, `new TpTask(_runtime, ct)`, `new ReturnMainUiTask(_runtime)`. The original field initializer `= new ReturnMainUiTask()` should be moved to the constructor.

### 4.2 Trigger

- `GameTaskManager.CreateTriggers(GameRuntime runtime, AllConfig config)`, each trigger receives these two parameters through the constructor. `ITaskTrigger` The interface remains unchanged.
- The retired trigger (the slot left by the previous session) will receive `OnDisabled` in the first frame of the next session, when it holds the **old** runtime.
  - Constraints: `OnDisabled` can only clean up borrowed process singletons (`DrawingBoard`, `MapState`), and cannot use `Capture`, `Input` or `Window`.
  - Existing implementations (SkillCd, MapMask) already satisfy this constraint.
- The background positioning thread of `MapMaskTrigger` is changed to use `_runtime.Stopping` to determine whether the result is invalid, and no longer relies on `Runtime?` being null.
- The constructor of `CaptureContent` adds `ISystemInfo` parameters, and Tick passes in `runtime.SystemInfo`.

### 4.3 Script

- Added `GameRuntime runtime` parameters to `ScriptProject.ExecuteAsync` and `EngineExtend.InitHost`. Host objects (`genshin`, `dispatcher`, `keyMouseScript`, `pathingScript`, `characterDevelopmentTask`) receive it during construction.
- The process-level services (`AllConfig`, `GameScreenshotService`) required by the host object are also passed in via `InitHost`. For the method when the parameters continue to increase, see 14.4 Item 10.
- `GlobalMethod` Change from static class to one instance per engine, and then register the instance method as a global function. This also removes the static state of `_gameWidth` / `_gameHeight` / `_dpi` shared between multiple scripts.
- The host type of the script itself `new` (`BvPage`, `BvLocator`, `KeyMouseHook`, `CombatScenes`) cannot be injected into the constructor. Processing method:
  - Register a factory object bound to runtime;
  - Define a JS constructor with the same name in the engine to wrap it, and the script writing method remains unchanged.

```csharp
engine.AddHostObject("__bvFactory", new BvFactory(runtime));
engine.Execute("globalThis.BvPage = function (...a) { return __bvFactory.CreatePage(...a); };");
```

### 4.4 Hotkeys and other direct entries

- `HotKeyPageViewModel` Inject `GameRuntimeService`. When the hotkey is triggered, first take the runtime: `if (_runtimeService.Current is not { } runtime) { 提示; return; }`, then pass `runtime` to the downstream, and replace the original `CancellationToken.None` with `runtime.Stopping`.
  - Involving: `TurnAroundMacro`, `QuickEnhanceArtifactMacro`, `QuickBuyTask`, `QuickSereniteaPotTask`, `OneKeyClaimRewardTask`, `OneKeyFightTask`, `TpTask`, `ChooseFOptionTask`, `PathRecorder`.
- The screenshot hotkey is changed to call `_screenshots.SaveCurrentFrame(runtime)` and no longer goes through the scheduler (section 7).
- `KeyMouseMacroPlayer.PlayMacro`, `GlobalKeyMouseRecord.StartRecord` Add runtime parameters, `IsInitialized` move the check to the caller.
- `GeniusInvokationControl` is no longer a singleton for caching assets, instead it is created by `AutoGeniusInvokationTask` at each run.

### 4.5 Pulonia

- The lease record `StartAsync` of `PuloniaGameTaskCoordinator` returns the runtime, and each executor passes `lease.Runtime` to the task.
- If `lease.Runtime.Stopping` has been canceled, the current node fails and the next node is reacquired. In this way, when sessions are reused across nodes, they will not be quietly switched to a new runtime.
- `BeginTaskState` / `CleanupTaskState` Add runtime parameters.

### 4.6 Process-level objects

- Inject `GameRuntimeService`, take `Current` when using. It is necessary to subscribe to `Started` / `Stopped` following binding changes (mask positioning, FPS process number).
- **DI Ring**: `GameRuntimeService` depends on `TaskTriggerDispatcher`, and `TaskTriggerDispatcher` has `OverlayMetricsService` in its construction parameters. Therefore `OverlayMetricsService` cannot inject `GameRuntimeService`.
  - Instead, the scheduler calls `_metricsService.SetGameWindow(runtime.Window / null)` to report at Start/Stop.
  - This is consistent with the existing `ReportGameWindow`"report facts by scheduler" approach.
  - Generalized as a rule: Neither `TaskTriggerDispatcher` nor Provider's construction parameters can depend on `GameRuntimeService`.

## 5. Configuration

Configuration is not part of the runtime environment. If you put `GameRuntime`, it becomes a service bag, and the meaning of "running environment" is also diluted. The source of configuration is distinguished by class form:

| Shape | Configuration Source |
| --- | --- |
| Classes created by DI (ViewModel, Service, Dispatcher) | Read-only injection `AllConfig`; those that need to be saved continue to use the injected `IConfigService` |
| Instance of new by the caller (Task, Job, Trigger, Script Host, Subcomponent) | The constructor receives `AllConfig`, or a narrower configuration section / Param, passed in by the creator |
| There is no code that the creator can pass parameters: static methods, `Singleton<T>`, scripts can directly new Param (language fallback for `BaseTaskParam`) | Temporarily read `ConfigService.Config` (configuration root), do not add a new call point; wait until the module to which it belongs is changed to an instance before injecting |

```csharp
// App.xaml.cs：与 IConfigService.Get() 是同一个实例
services.AddSingleton(sp => sp.GetRequiredService<IConfigService>().Get());
```

- Prerequisite: The side effects of the assignment to static `Config` in `ConfigService.Read()` should be deleted, and only the assignment in `Get()` should be retained to ensure that the instance and static root in DI are always the same object. Currently `Read()` is only called by `Get()`.
- The third line belongs to the follow-up work of configuring DI, about 40 places, mainly the focus recovery switch at `Bv`, `SimulateKeyHelper`, `MapManager`, `ItemIconRecognizerFactory`, `SystemControl`, `PictureInPictureService`, `ChatUiHotkeyGuard`, `ScriptRepoUpdater`, `GameRuntimeExtensions`.
  - Among them, `SimulateKeyHelper` has 343 indirect call points via `SimulateAction`, which is suitable for convergence with InputHub.

## 6. TaskControl and L0 static methods

### 6.1 Split TaskControl

| Stay in `TaskControl` (regardless of operating environment) | Move to `GameRuntimeExtensions` (`this GameRuntime`) |
| --- | --- |
| `Logger`、`TaskSemaphore`、`CaptureGameImage(IGameCapture)`（重试间隔改用 `Thread.Sleep`）、`CaptureGameImageNoRetry` | `CaptureToRectArea`、`Sleep`、`CheckAndSleep`、`Delay`、`TrySuspend`、`SimulateHold*`、`SimulateMouseLeftClickLoopAsync`；原 `GameCaptureRegion` 的 `GameRegionClick` / `Move` / `MoveBy` / `1080PPosClick` / `1080PPosMove`；原 `SystemControl.IsGenshinImpactActiveByProcess`（改名 `IsOperable`） |

```csharp
/// <summary>
/// 绑定到某个运行环境的任务操作：截图、等待、按 1080P 坐标点击。
/// 只认传入的这个运行环境，不查询"当前"
/// </summary>
public static class GameRuntimeExtensions
{
    /// <summary>截取一帧并派生为 1080P 区域树。运行环境已停止时按正常中断处理</summary>
    public static ImageRegion CaptureToRectArea(this GameRuntime runtime)
    {
        if (runtime.Stopping.IsCancellationRequested)
        {
            throw new NormalEndException("游戏运行环境已停止");
        }

        var image = TaskControl.CaptureGameImage(runtime.Capture);
        return new CaptureContent(image, 0, 0, runtime.SystemInfo).CaptureRectArea;
    }

    /// <summary>等待边界：本运行环境已停止或游戏已退出时中断</summary>
    private static GameTaskWait CreateWait(GameRuntime runtime, CancellationToken ct) =>
        new(() => !runtime.Stopping.IsCancellationRequested && runtime.Window.IsAlive, ct);

    // Sleep / Delay / TrySuspend 的逻辑不变，焦点恢复改用 runtime.Window 和 runtime.Window.Handle
}
```

The replacement of the call site is mechanical and only requires the `_runtime.` prefix:

| Before renovation | After renovation |
| --- | --- |
| `CaptureToRectArea()` | `_runtime.CaptureToRectArea()` |
| `await Delay(300, ct)` / `Sleep(500)` | `await _runtime.Delay(300, ct)` / `_runtime.Sleep(500)` |
| `GameCaptureRegion.GameRegion1080PPosClick(x, y)` | `_runtime.GameRegion1080PPosClick(x, y)` |
| `SystemControl.ActivateWindow()` | `_runtime.Window.Activate()` |
| `SystemControl.IsGenshinImpactActive()` / `IsGenshinImpactMinimized()` | `_runtime.Window.IsForeground` / `_runtime.Window.IsMinimized` |

### 6.2 Other L0 static methods

| Location | Change of law |
| --- | --- |
| `Bv.*`, `ResinRecognition`, `ElementRecognition`, `CameraOrientation(.FromGia).DrawDirection`, `BvFlow` | The scale is derived from the full frame screenshot of the input parameter (normalized to 1080P), consistent with `CaptureAssetsCache`; explicitly received when the input parameter is not the entire frame `ISystemInfo` |
| `BvLocator.WithRoi` | Passed in `ISystemInfo` when created by `BvPage` (holding runtime) |
| `GridParams.Templates` | Only save the ROI under 1080P, and press `runtime.SystemInfo.AssetScale` to zoom where used. The current type initializer will permanently solidify the first AssetScale, and access before the first binding will throw `TypeInitializationException` |
| Overloads of `GameTaskManager.LoadAssetImage(feat, name)`, `RecognitionAssets` that read TaskContext | Delete, the caller uses `ISystemInfo` or width and height overloads instead |
| Static `AssetScale`, `AutoBossTask.LoadRecognitionObject` of `AvatarRecognition` / `AvatarSpecialActions` | Change to instance members, or receive `ISystemInfo` |
| `SystemControl.GetGenshinGameProcessNameList` | Receive `IGameWindow?` parameter |
| Keyboard and mouse hook gate control (`KeyboardHook`, `MouseHook`, `MouseKeyMonitor`) | Added `SystemControl.IsGameForeground(IGameWindow? window)`: Look at `IsForeground` when there is a window, and judge by the foreground process name when there is no window |
| `DpiHelper.ScaleY`, `AssertUtils`, `MaskButton` (no caller) | The first two receive window handles or runtime parameters; `MaskButton` are deleted directly |
| `Region.DoubleClick` | Use `Thread.Sleep(60)` between clicks instead. `Region` belongs to L0 and does not hold runtime |
| `AllConfig.OnConfigChanged` | Remove access to Runtime. Instead, `MaskWindowViewModel` subscribes to the changes in `MaskWindowConfig` and calls `IMaskWindowDrawingBoard.ClearAll()` |

## 7. Screenshot service: removed from the scheduler

### 7.1 Current situation

- `TaskTriggerDispatcher.TakeScreenshot()` is the only implementation of the screenshot hotkey. Fetching frames, creating directories, UID masking, and writing PNGs are all done by itself.
  - For this purpose the scheduler reserves a private `GameCapture` property only for its use, and also reads the configuration of `TaskContext` and `SystemInfo`.
  - These have nothing to do with "scheduling triggers per frame".
- AutoFishing's `ScreenshotVisitor.SaveScreenshot` copies the same section of occlusion and disk writing logic, and is used by keyframe screenshots and error screenshots. There are two problems with this copy:
  - **Occlusion position offset**: The input is an area that has been normalized to 1080P, but the scale is calculated using `SystemInfo.ScaleTo1080PRatio`. When the game resolution is higher than 1080P, the occlusion rectangle is tilted to the upper left and part of the UID will be exposed.
  - **Reading the released frame**: `Clone` and writing to disk are both executed in `new Task(...).Start()`. `TakeScreenshot` The behavior node will Dispose the previous frame in the next round, and the background task may read the released Mat; no one will observe the disk writing exception.

### 7.2 Design

```csharp
/// <summary>
/// 游戏截图的保存：取帧、按配置遮挡 UID、在后台写入 log\screenshot。
/// 不依赖 GameRuntimeService：截哪个运行环境由调用方传入，因此任何层都可以注入它，不会形成 DI 环
/// </summary>
public sealed class GameScreenshotService(AllConfig config, ILogger<GameScreenshotService> logger)
{
    /// <summary>截取指定运行环境的当前画面（原始分辨率）并保存。截图热键使用</summary>
    public void SaveCurrentFrame(GameRuntime runtime);

    /// <summary>
    /// 保存一帧已有画面。在调用线程上复制后立即返回，写盘在后台进行；
    /// 调用方保留 frame 的所有权，返回后即可释放
    /// </summary>
    public void Save(Mat frame, string? fileName = null);
}
```

- UID occlusion uses the existing occlusion rectangle, but changes the proportion to be calculated based on the size of the frame itself: `Math.Min(frame.Width / 1920d, frame.Height / 1080d)`.
  - Applies to both native resolution frames and frames normalized to 1080P, no longer dependent on `SystemInfo`.
- Copying is completed synchronously on the calling thread. The background task is only responsible for writing to disk, catching exceptions and recording logs within the task.
- Directory `log\screenshot\`, file name rule, occlusion switch `CommonConfig.ScreenshotUidCoverEnabled` all appear here only once.
- Registered as DI singleton: `services.AddSingleton<GameScreenshotService>()`.

| Caller | Before transformation | After transformation |
| --- | --- | --- |
| Screenshot hotkey (`HotKeyPageViewModel`) | `_taskTriggerDispatcher.TakeScreenshot()` | `if (_runtimeService.Current is { } runtime) _screenshots.SaveCurrentFrame(runtime);`, prompt when the screenshot maker is not started |
| AutoFishing keyframe screenshot (`ScreenshotVisitor`) | Static `ScreenshotVisitor.SaveScreenshot(region, name)` | Constructor receives `GameScreenshotService`, calls `Save(region.SrcMat, name)` |
| AutoFishing error screenshots (behavior nodes such as `GetFishBoxArea`, `Fishing`, etc.) | Same as above | Same as above. The service is passed in with the constructor of `AutoFishingTask` and is provided by the creator like runtime |

- `TaskTriggerDispatcher` Delete `TakeScreenshot()` and private `GameCapture` properties and no longer rely on screenshot-related configurations.
- Each frame acquisition (`runtime.Capture.Capture()` in Tick) is the job of the scheduler and is retained in the scheduler.
- The trigger does not save screenshots: `SaveScreenshotOnKeyTick` in the parameter of `AutoFishingTrigger` is always false. So neither the scheduler nor `CreateTriggers` need this service.
- Level: The service only relies on `AllConfig`, logs and `GameRuntime` parameters of L2, and is classified into L3. It can be used by L5 hotkeys and L3 tasks, and the dependency direction remains unchanged.

## 8. Life cycle

```text
绑定  Provider：new SystemInfo(viewport)（分辨率不合规时在这里失败）→ 启动截图器 → new GameRuntime
      Service ：InputHub.Attach(runtime.Input) → dispatcher.Start(runtime) → Current = runtime → Started
解绑  Service ：Current = null → runtime.SignalStopping() → StopAll(RuntimeStopped) → dispatcher.Stop
              → 释放输入 → 清空遮罩 → runtime.Dispose() → Stopped
```

- The runtime object throws `NormalEndException("游戏运行环境已停止")` during the next screenshot or wait after the runtime ends, and the TaskRunner ends it with a normal interrupt.
- The existing release race condition of "release the screenshotter immediately after the cancellation signal is sent" remains unchanged and will not be handled this time, which is consistent with the conclusion in section 5 of task-trigger-dispatcher-di.md.

## 9. Migration steps

Compilation passes at the end of each step. The old API was retained until P4 when it was removed.

**P0 base (behavior unchanged, can be merged separately)**

1. `ISystemInfo` / `SystemInfo` increases by `DpiScale` and synchronizes with `FakeSystemInfo`.
2. `GameRuntime` adds `SystemInfo` and `Stopping`; the two Providers are changed to build `SystemInfo` first.
3. `GameRuntimeService`: `StartAsync` returns to runtime; `StopCurrent` calls `SignalStopping` first. During the transition period, `TaskContext.Bind` is changed to directly quote `runtime.SystemInfo` to avoid having two copies at the same time.
4. Register `AllConfig`; delete the static assignment in `ConfigService.Read`.
5. Added `GameRuntimeExtensions`. The old static methods of the transitional TaskControl are forwarded to the extension methods on `TaskContext.Instance().Runtime!`.
6. Mark `TaskContext` with `[Obsolete]`, and the remaining call points will be listed in the form of CS0618 warning.

**P1 Delivery Point**:
- `TaskRunner` / `StartGameTask` / `RunSoloTaskAsync` and their callers (29 places, 11 files);
- `TaskTriggerDispatcher` / `CreateTriggers` / `CaptureContent`；
- `ScriptProject` / `EngineExtend` / `ScriptGroupProject`；
- Hotkey entry; Pulonia lease;
- Screenshot service (Section 7): Registered `GameScreenshotService`, screenshot hotkey changed to invoke it, removed scheduler's `TakeScreenshot()`.

**P2 runtime business**: divided into batches according to directory, and each batch must be compiled and passed.
- The order is `Common/Job` → `AutoFight` → `AutoPathing` / `AutoTrackPath` → `AutoDomain` / `AutoBoss` / `AutoLeyLineOutcrop` / `AutoStygianOnslaught` → each trigger → remaining tasks → script host.
- When processing `AutoFishing`, replace `ScreenshotVisitor` and the error screenshot with `GameScreenshotService`, and delete `ScreenshotVisitor.SaveScreenshot`.

**P3 process level**: ViewModel, View, Service, Recorder, Mask.

**P4 Ending**:
- Handle L0 static methods as per Section 6.2.
- Removed old runtime static methods of TaskControl, static click methods of `GameCaptureRegion`, `TaskContext`, `BaseAssets<T>`.
- Run `dotnet build BetterGenshinImpact.sln -c Debug`.

Replacement control:

| Old way of writing | Runtime objects (L3) | Process level objects (L4/L5) |
| --- | --- | --- |
| `TaskContext.Instance().Runtime` | `_runtime` | `_runtimeService.Current` (Need to call short) |
| `.IsInitialized` | Delete; use the closing code instead `!_runtime.Stopping.IsCancellationRequested` | `_runtimeService.IsRunning` |
| `.GameHandle` | `_runtime.Window.Handle` | `_runtimeService.Current?.Window.Handle` |
| `.DpiScale` / `.SystemInfo.X` | `_runtime.SystemInfo.DpiScale` / `.X` | `Current?.SystemInfo…` |
| `.Config.X` | `_config.X` (passed in by the creator) | `_config.X` (injected) |

## 10. Behavioral changes

1. **"Unbound" in process-level objects means "no game"**, and the last handle, DPI and SystemInfo will no longer be used.
   - Affected areas: HtmlMaskWindow's positioning and focus, MaskWindowViewModel's 1080P ratio and FPS process number, CustomHtmlMaskService.
   - After stopping the screenshot maker, the mask will be hidden, and the user will basically not feel it.
2. "Game in the foreground" judgment for **Keyboard and Mouse Hook Hotkeys**: Look at `Window.IsForeground` when there is a running environment, and judge by the foreground process name when there is not.
   - Original behavior: Always false before starting the screenshotter for the first time, and using the old handle after stopping it.
3. **TpTask/ChooseFOptionTask/PathRecorder triggered directly by hotkeys**:
   - Prompt and return when screenshotter is not started. Originally an NRE would be thrown during field initialization.
   - It will be canceled when the screenshot maker stops while running. Originally, `CancellationToken.None` was used.
4. **After the screenshot maker is stopped**, the next screenshot of the task ends with a normal interruption. It turns out that `InvalidOperationException("截图器未初始化!")` is thrown and is recorded as a task execution exception.
5. If **`StartGameTask` fails to start**, the task will be ended directly. It turns out that it keeps idling in the `waitForMainUi` loop until it is cancelled.
6. **`waitForMainUi`** is passed in explicitly by the caller; `Region.DoubleClick` Pause and focus are no longer checked between two clicks.
7. **UID occlusion in AutoFishing screenshots**: The position is restored correctly when the game resolution is higher than 1080P. It turns out that the offset of the blocking rectangle will expose part of the UID.
8. **Screenshot and write to disk**:
   - Hotkey screenshots are changed to background writing to disk, and hotkey callbacks no longer wait for PNG encoding.
   - All screenshots are copied before returning, and released frames will no longer be read.
   - A log will be recorded if disk writing fails.

## 11. Risks

| Risks | Countermeasures |
| --- | --- |
| Script API compatibility: JS direct new host type, and `GameCaptureRegion.GameRegion*` static methods that may be called by scripts | Use factory objects + JS constructors with the same name to keep the writing method unchanged (4.3). Before implementation, you need to check the actual usage of these static methods against the script warehouse |
| Static caching across runs or across bindings | Itemized in Section 6.2. Only after changing all to instance members or parameters can you delete `TaskContext` |
| Retirement trigger holds old runtime | Constraint `OnDisabled` Do cleanup only (4.2). Key checks during code review |
| DI ring | Reported by the scheduler, see 4.6 for rules. The implementation is based on whether the container build passes |
| Manual window selection: Resolution verification reaches `AttachTo` in advance | Need to check whether HomePageViewModel catches the exception here and gives a prompt |

## 12. Not within this scope

- **InputHub (at 642)**: Runtime code can already use `_runtime.Input` directly, but the convergence of the InputHub static entry will be arranged separately. The key reading of `SimulateKeyHelper` will be processed together.
- **`RunnerContext` Singleton**: includes pause status, pickup count, `CombatScenes` cache.
- **DI-ization**: `TaskRunner` / `TaskSemaphore` entering DI, and final offline configuration of static root `ConfigService.Config`.
- **Stop Coordination**: When stopping, wait for in-progress tasks and Ticks to exit before releasing resources.
- **DI improvement items in Section 14**: Not ranked in P0~P4; will be implemented independently in the future, see Section 14 for progress.

## 13. Decision Record

| Issue | Decision | Reason |
| --- | --- | --- |
| Whether GameRuntime holds the configuration | No | The life cycles of the two are different; putting it in will turn the runtime into a service bag |
| How runtime objects get the running environment | Constructor parameters | Dependencies are visible; unit tests can use fake Window / Capture to construct runtime |
| How to judge "My environment has ended" | `GameRuntime.Stopping` | Only look at the runtime you hold, instead of comparing it with the global "current" |
| Where to put the operations bound to the runtime | Extension method defined as `GameRuntime` | The call point only needs to be mechanically replaced; `GameRuntime` itself remains pure composition |
| Where to place DpiScale | `ISystemInfo` | SystemInfo is originally the binding snapshot of Viewport, and its semantics are consistent with the original |
| SystemInfo built by | Provider, before starting the screenshotter | Fail early on resolution non-compliance, no rollback required |
| When the task is constructed | After getting the runtime, through the factory delegate | The old value bound last time will not be read during the construction period |
| Whether to use environmental context such as AsyncLocal | Not used | Essentially an implicit singleton, dependencies are still invisible |
| Whether to introduce DI Scope / task factory service | Not used | Tasks are always new, and explicit parameter passing is the easiest |
| Whether the screenshot service depends on GameRuntimeService | No dependence, the running environment or frame is passed in by the caller | Can be injected by any layer and will not form a DI loop; it also conforms to the invariant of "runtime objects do not query the current environment" |
| How to calculate UID occlusion ratio | Calculated based on frame size | Applicable to both original frame and 1080P normalized frame, does not depend on `SystemInfo`; incidentally corrects the offset of AutoFishing at high resolution |
| Whether to remove each frame collected together | Do not remove it, keep it in the scheduler | This is the scheduler's job; removing it will only add one more layer of forwarding |

## 14. DI system improvement and implementation progress (except P0~P4)

This section records the problems discovered when sorting out the entire set of DI, as well as the independent transformation progress after P0~P4. Numbering continues between sections. 2026-10-18 Items 1, 2, and the instance consistency transformation of item 4 have been completed; item 3 will retain the status quo as decided. `I18nService` Originally there was only one instance, allowing the same object to be registered into DI after creation during the startup phase, without requiring migration to create an entry. The subscription direction of the notification service to the configuration still belongs to item 11. See 14.8 for subsequent solutions.

### 14.1 Container configuration

| # | Issues | Status | Current Implementation | Follow-up Suggestions |
| --- | --- | --- | --- | --- |
| 1 | No verification when building | Completed | `App` calls `UseDefaultServiceProvider`, opens `ValidateOnBuild` / `ValidateScopes` in `#if DEBUG`, and no longer relies on whether the environment name is Development | The verification only checks the constructor dependencies visible to the container, does not execute the service constructor, and does not enter the lambda factory or call `App.GetService`. The callback in non-Debug builds is empty and these two options are not enabled |
| 2 | Repeated registration for navigation service | Completed | `INavigationService` Only one place reserved `AddSingleton<INavigationService, NavigationService>()` | This item has been closed |
| 3 | The registration phase has side effects | Keep the status quo and do not schedule | `ConfigureServices` will read and write configurations, prepare the inference runtime, and switch the interface language, while `_host` is a static field, and these operations will be performed when the type is initialized | Retain the current initialization position and order; other DI transformations are not based on splitting this stage |
| 4 | Instances of the same type are inconsistent | Completed | `TaskSettingsPageViewModel` Change to constructor injection `OneDragonFlowViewModel`, share the registered singleton of `AddView` with the one-stop page; `NotificationService` Delete the static cache and constructor assignment, `Instance()` only forward to the container, and the managed service registration also reuses the singleton. `I18nService`’s private constructor and static `Instance` guarantee unique creation, and `AddSingleton(i18nService)` registers this object | Subject to consistent instances and clear ownership, it is not required that all objects must be constructed by the container. `NotificationService` Created and managed by the container; `I18nService` The process singleton created for the startup phase is retained and the container provides the same instance. For specific boundaries, see 14.8 |

### 14.2 Service positioning

There are currently 58 `App.GetService` calls, distributed in 45 C# files (2026-10-18, statistics `BetterGenshinImpact` directory, excluding the entire line of comments, including this new notification service static forwarding entry).

| # | Problem | Current Situation | Suggestions |
| --- | --- | --- | --- |
| 5 | The business code fetches data from the ViewModel | JS `Dispatcher`, `Genshin`, `OneDragonTaskItem`. A total of 5 business judgments are passed through `App.GetService<TaskSettingsPageViewModel>()` calling `GetFightStrategy`; `FishingHandler` The original invalid judgment has been removed with the migration of TaskContext. In addition, `InstanceService` will call `HomePageViewModel.HandleActivation`, and `ApplicationHostService` will call `ScriptControlViewModel`, all services are reversely dependent on ViewModel | Extract these business logic into services (such as combat strategy analysis, command line activation). Both ViewModel and business code depend on this service, and the dependence direction goes back to View → ViewModel → Service. The mutual acquisition between ViewModels belongs to the same layer and has low priority; the one-stop instance convergence of item 4 does not eliminate these business dependencies |
| 6 | Inject `IServiceProvider` in order to delay parsing | `ChildSessionService` use it to obtain transient `ChildSessionWindow`; `RelativeMouseMessageHandler` use it to obtain `ChildSessionService` | Change to `Func<ChildSessionWindow>` (consistent with `MaskWindow` and `CloudWebHostWindow`) and `Lazy<ChildSessionService>` respectively. The dependency relationship is clear at a glance on the constructor |
| 7 | The ways to break circular dependencies are not uniform | There are currently four types: writable delegate attributes (`WebPageRuntimeProvider.StopCaptureBeforeCloseAsync = StopAsync`), events (`UiTaskStopTickEvent`), lambda delayed parsing (`InferenceBenchmarkCoordinator`), injection `IServiceProvider` | unified as "the lower layer sends events and the upper layer subscribes". For example, Provider exposes the host shutdown event, which is subscribed by `GameRuntimeService`. The method is consistent with `UiTaskStopTickEvent`, and the writable delegate attribute is removed at the same time |

### 14.3 Static entry classification

Static entries do not have to be eliminated all, and they are divided into three categories according to the nature of the state. The `TaskContext` dealt with in this design belongs to the third category.

| Categories | Examples (number of citations) | Suggestions |
| --- | --- | --- |
| Environmental cross-cutting: there is no business state, the caller does not care about the specific instance | `App.GetLogger`(84), `Notify.Event`(33), `I18nService.Instance`, get `IStringLocalizer`, `WeakReferenceMessenger` | can continue to be used as a static entry. Classes created by DI are changed to constructor injection, and classes created by new continue to use static entries; the only instance of I18n is created and registered during the startup phase, see 14.8 |
| Resource-heavy singleton: the state is the model or cache, which has nothing to do with a certain run | `OcrFactory.Paddle`, etc. (67), `YoloManager`, `ScriptRepoUpdater` | Static entries can be retained; new code injection interface is convenient for replacement during testing |
| Life cycle sensitive: the state belongs to a certain binding or a certain run | `InputHub` (642), `RunnerContext` (66), `TaskControl.TaskSemaphore`, `ChatUiHotkeyGuard`, `HtmlMaskWindow.CloseAll`, `PictureInPictureService`, `TaskTriggerDispatcher.Instance()` | Needs convergence: either passed explicitly with the runtime or operation, or included in the DI singleton and driven by the orchestration layer |

### 14.4 Life cycle modeling

| # | Problem | Current Situation | Suggestions |
| --- | --- | --- | --- |
| 8 | "One run" has no corresponding object | `RunnerContext` Save pause status, pick up pause count, `CombatScenes` cache, `IsContinuousRunGroup`, and the current script project, but it is a process singleton, relying on calling `Clear()` reset before and after each run | `TaskRunner` Create a running object each time it runs, and hand it to the action together with the runtime. The approach is consistent with this design of explicitly passing runtime, and is suitable for implementation after this design is implemented |
| 9 | `TaskRunner` not in DI | 29 `new TaskRunner()` in total. It uses `App.GetService` internally to get `TaskStopService` and `GameRuntimeService`. The global task lock is a static field `TaskControl.TaskSemaphore`, which is directly referenced by the scheduler, Pulonia, and inference benchmark | Register `TaskRunner` as a DI singleton, holding task locks, `TaskStopService` and `GameRuntimeService`, and the caller injects it instead. Task locks are no longer static fields |
| 10 | The creation of the script host is not in DI | `EngineExtend.InitHost` is a static method. The process-level services (scheduler, configuration, screenshot service) required by the host can only be obtained by passing parameters layer by layer or service location | Change to DI singleton host factory: process-level services are injected through the constructor, `Create(engine, runtime, ct)` only receives parameters that are available for each execution. The "process-level dependency injection, runtime object parameter passing" model is also applicable to `CreateTriggers`. When the dependency of the trigger continues to increase, it will be changed to a factory service |

It is not recommended to use DI Scope to mean "bind once" or "run once":
- Tasks are always new, and Scope will not inject dependencies into them;
- To use Scope, you have to register the task into the container, which is very different from the current situation.

### 14.5 Configuration

| # | Problem | Current Situation | Suggestions |
| --- | --- | --- | --- |
| 11 | The configuration object in turn calls the service | `AllConfig.OnNotificationPropertyChanged` still calls `NotificationService.Instance().RefreshNotifiers()`; item 4 only changes the static entry to container forwarding, but does not remove the configuration's reverse call to the service. `OnConfigChanged` The logic of clearing the mask has been moved out (see 6.2) | The service subscribes to the configuration segment it cares about, `AllConfig` is only responsible for "saving any changes"; the subscription is placed in the service startup phase and is released when it is stopped or released |
| 12 | Prerequisites for multi-account split configuration | All instances share a copy of `User/config.json` (game-runtime.md Section 15) | After all configuration reads are changed to obtain `AllConfig` through DI, splitting the configuration by instance only requires changing the registration location. This is also why the third line of Section 5 (static code reading configuration) is worth continuing to converge on. Note: [Instance, Account and Route CD Overall Design Section 7 section](instance-account-model.md#7-配置) has decided not to split by instance or account `config.json`, and instead uses the Pulonia plan and setup scheme for per-account setup |

### 14.6 Suggested order

- Items 1 and 2 have been completed; Debug Host will verify the dependency graph visible to the container when building.
- Item 3 retains the status quo and is no longer scheduled; instance consistency for item 4 has been completed, `I18nService` retains a unique static instance and registers the same object.
- Items 7 and 11 are adjacent to the boundary of this design and are suitable to be done after P4.
- Items 8, 9, and 10 are the main bodies of the next round of "running object" modeling. It is best to design the three together.
- Items 5 and 6 continue to be evaluated separately to sort out the business logic and delayed resolution dependencies in ViewModel respectively.

### 14.7 This round of code review and verification (2026-10-18)

- **Scope**: Uncommitted changes in this round of `App.xaml.cs`, `NotificationService.cs`, `OneDragonFlowViewModel.cs`, `TaskSettingsPageViewModel.cs`, focusing on checking registration, instance reuse and initialization timing. No issues introduced in this round of changes that need to be fixed were found.
- **Instance reuse**: `AddView` Register the one-stop page and ViewModel as singletons; after the task setting page is changed to injection, it shares the same configuration selection and task list. The concrete type registration of `NotificationService` and the factory registration of `IHostedService` point to the same instance, and the static entry no longer saves another instance reference.
- **Compile**: `dotnet build BetterGenshinImpact.sln -c Debug` passed, 0 errors; still existing package and code analysis warnings.
- **Dependency graph verification**: Reuse the current service registration in the temporary verification program outside the warehouse. The pre-created instance uses a non-executable factory placeholder. After turning on `ValidateOnBuild` / `ValidateScopes`, the Host is built and passed. No Host, BetterGI, or game is started, and no application service constructor is executed. This validation does not cover registration phase side effects, factory internal resolution, and runtime service location.
- **Follow-up item**: Configure subscription direction (item 11) is still not implemented; the actual interaction of the one-stop page with the hotkey sharing state has not been manually returned. I18n was originally listed as a must-migrate creation entry, but is now revised to retain the status quo in accordance with the instance consistency principle of 14.8.

### 14.8 NotificationService and I18nService closing solutions

Constraints: Keep the registration phase initialization of item 3 and do not rearrange configuration, logging, inference runtime, and language initialization. This does not prevent the clarity of the instance sources and life cycles of the following two services. The following adjustments to the notification service are still follow-up plans and have not yet been modified and implemented.

**NotificationService: The container owns the instance, and the service manages the configuration subscription by itself. **

1. Keep the current `AddSingleton<NotificationService>()` and the managed service registration of the reused instance through `GetRequiredService<NotificationService>()`. The caller created by DI is injected directly; `Instance()` can continue to be used as a compatible forwarding entry without restoring the static cache. `Notify.Event(...)` can also be retained without requiring all tasks to be rewritten to eliminate static calls.
2. Remove the event subscription of the notification configuration from `AllConfig.InitEvent()` and remove the call to the notification service from `OnNotificationPropertyChanged`. `AllConfig` Continue to let `ConfigChangeTracker` track the notification configuration and request to save; the notifier refresh is driven by the service independent subscription `NotificationConfig.PropertyChanged`, and the configuration object no longer references the notification service.
3. `StartAsync` is responsible for establishing a subscription and applying the latest configuration at that time. Place the hosting service registration of the notification service before `ApplicationHostService` so that the notifier is ready before activating the page or command line task; the ordinary services it depends on can still be registered later without the need to construct it in advance. This also allows the normal reverse order stop process to stop the task entry first and then stop the notification service.
4. The configuration event only registers refresh requests. The refresh process is executed serially and merges continuous changes to avoid synchronously waiting for the sending lease of the old notifier in the configuration setter or UI thread. Keep the batch update semantics of `SuppressRefreshNotifiers()`, and refresh them uniformly after the outermost layer is completed; WeChat Clawbot needs to be forced to refresh even if the credentials have not changed, and cannot only rely on attribute event judgment.
5. When stopping, first unsubscribe, reject new refreshes and new sends, then cancel the token owned by the service, wait for the completion of received refreshes and sends, and finally release the notifier, `HttpClient` and CTS. Cleanup needs to be idempotent, direct `Dispose`, failed startup and normal stop must all be covered; the notifier cannot be registered again during cleanup. Lease protection for send multiplexing `NotifierManager`, coordination of refresh, stop, and in-flight sends should be verified together.
6. Currently `AllConfig.NotificationConfig` is an automatic attribute without change notification, and the solution follows the convention of modifying the same configuration segment during runtime. If you support overall replacement or hot reloading in the future, you must add an observable replacement entry and allow the service to unsubscribe from the old configuration and subscribe to the new configuration. You cannot assume that subscribing to the root object can capture the replacement.

After completing steps 2~6, item 11 is closed. Verification should cover configuration changes before starting, modifications after starting, batch submission, modifications after stopping, and resource release when refreshing and sending are concurrent.

**I18nService: Keep the existing unique instance, DI registers the same object. **

- Currently `private I18nService()` plus `Instance { get; } = new()` is guaranteed to be uniquely created; `App` obtains the object, calls `ChangeLanguage`, and then executes `services.AddSingleton(i18nService)`. Static calling and construction injection get the same object. There is no state split in this part, and there is no need to create another instance for DI.
- Keep this initialization chain and make it clear that it is process-level infrastructure. It does not rely on other DI services and does not require instance resources to be released by the container; registering the created instance complies with the current life cycle.
- The ViewModel created by DI is injected first into `I18nService`, such as the existing `CommonSettingsPageViewModel`. `TExtension`, enumeration conversion and directly created display models can continue to be used `Instance`; binding `Revision` and execution `Translate` must come from the same instance, and switching languages ​​continues to execute on the UI thread.
- Do not change `Instance` to `App.GetService<I18nService>()`: currently `ConfigureServices` is used before `_host` is built, which will in turn read the unassigned `_host`. Instance consistency is solved here by explicitly registering the same object, without introducing a second static cache, temporary container or initialization callback.

The acceptance basis for item 4 is that the page, static compatible entry and container resolution use the same instance; I18n currently meets this requirement. Item 11 is subject to the configuration object no longer calling the notification service in reverse, and the two are tracked separately.

## 15. Implementation instructions

Completed: `TaskContext`, `BaseAssets<T>`, `MaskButton`, `AutoFightContext` (all commented code) have been deleted, and `TaskContext` is no longer referenced in the code. `dotnet build BetterGenshinImpact.sln -c Debug` Passed; the failure set of the unit test is the same as before the transformation, and the failures are all environment-dependent use cases (keyboard and mouse permissions, torch, OCR materials, etc.). No manual regression has been done yet.

Differences from design:

- **Pulonia**: The operating environment is handed over to the executor via `PuloniaTaskExecutionContext.Runtime`, and the operating environment of the node lease is filled in by `PuloniaTaskService`. The executor calls `context.TryGetRuntime(...)` and the node fails when the running environment is empty or stopped.
- **Combat command and combo behavior tree nodes**: The parsing results will be reused across runs, so the running environment is not held and is taken from `avatar.Runtime` during execution. `CombatScenes.FromAvatars` When taking over a role, the running environment will be re-binded.
- **`GlobalMethod`**: Only methods that require the running environment or game size are changed to instance methods, and pure input methods are still static.
- **`ActionFactory`**: Changed from static cache to instance held by `PathExecutor`, Handler is no longer reused across runs.
- `App.GetService<GameRuntimeService>()`** in **L5: `KeyboardHook`, `MouseHook`, `MouseKeyMonitor` and several windows (`HtmlMaskWindow`, `PictureInPictureWindow`, `AutoComboTreeWindow`, `ArtifactOcrDialog`) that are directly newed by static services do not have injection entries. They are obtained in this way for the time being, and comments are added to the code.
- **Configuration Root**: There are about 55 readings in static methods, parameter classes, and ViewModels directly new on the page `ConfigService.Config!`, and comments are added to the code (the third line of Section 5).
- **`GameTaskWait`**: No running environment required, no changes.

To be followed up:

1. Manual return: start and stop screenshotter, stop screenshotter during mission, hotkeys (screenshot, one-click battle, quick teleport), JS scripts (`new BvPage()`, `CombatScenes`, `GameCaptureRegion.GameRegion1080PPosClick`, `setGameMetrics`), Pulonia account switching.
2. JS packaging is implemented with `Proxy`. `new`, static members and global functions are compatible; the writing method of `instanceof` for these types in the script has not been verified.
3. Behavioral changes:
   - Clicks on `Avatar.MoveBy` and automatic secrets no longer go through `GlobalMethod`, so they are not affected by script `setGameMetrics`.
   - There is no screenshot service for fishing in map tracking. When keyframe screenshots are enabled, only a warning will be recorded and the screenshot will no longer be saved.
4. In finally of `WalkToFTask`, `_runtime.Sleep(50)` will throw an exception when the running environment stops and skip the KeyUp of the sprint key. The unbinding process has released all the keys, and the impact is limited. It can be changed to `Thread.Sleep`.
5. Leakage that existed before the transformation: `CombatScenes.GetCombatScenesWithRetry` The scene created when the recognition failed was not released; `OneKeyFightTask` The scene that was replaced was not released either.
6. Script `Dispatcher` still gets `TaskSettingsPageViewModel` from the container (14.2 item 5).

### 15.1 Fixes after code review

- **JS static API compatibility**: Complete `GameRegionClick`, `GameRegionMove`, `GameRegionMoveBy` in `ScriptHostTypeFactory` and Proxy, retain the five old coordinate entries and be case compatible; use real V8, factory surrogate verification entries and parameter forwarding without input side effects.
- **Validation**: Solution Debug compilation passed (0 errors); `RuntimeBoundHostTypesTests` of 5 use cases passed. BetterGI or action game not started.
