# TaskTriggerDispatcher Dependency Injection Transformation Design

> Status: Lite version has been implemented, compiled and passed · 2026-10-01 · Association: [GameRuntime Design](game-runtime.md), [Real-time Trigger Life Cycle and Start-Stop Design](realtime-trigger.md)

## 1. Current situation and decision-making

Before the transformation, `TaskTriggerDispatcher` was registered as a DI singleton, and `GameRuntimeService` and some ViewModels were also injected into it. But the scheduler still writes static `_instance` at construction time, and other code accesses it through `Instance()`, `InstanceNullable()`, and `GlobalGameCapture`. This makes the creation order implicit in the global state, and the dependencies cannot be seen from the constructor.

**Recommendation: Do local convergence first. It is expected to modify 9 existing classes and add 0 new classes/interfaces. ** Retain the process-level DI singleton and remove `_instance` maintained by the scheduler; existing DI callers are injected instead, old tasks are temporarily retained at the compatible entrance, and screenshot access returns to `GameRuntime`.

The previous version included the entire creation chain of `TaskRunner`, recorder, and script host into DI, and the scope was relatively large. Before the transformation, **14 files directly used the static entry of the scheduler**; only `new TaskRunner()` was distributed in **8 files** (not counting comments). Completely deleting the static API will continue to affect the upper call chain, and the cost cannot be estimated only based on the direct call point.

This time, we prioritize solving the two problems of inconsistent instance sources and dependence on the scheduler for screenshots, and accept that there are still implicit dependencies in the old code. There is no need to change the way all objects are created in order to have consistent calling methods.

The current code has implemented the screenshotter ownership: `Win32RuntimeProvider.AttachTo()` creates and starts the screenshotter, `GameRuntime.Capture` holds it, and `GameRuntime.Dispose()` releases it. This structure will be used this time, focusing on converging access paths.

The session here is **BetterGI's period of time from binding the game to unbinding**. Stopping and restarting the screenshotter in the same game process will generate a new `GameRuntime` and screenshotter; the end of a script or independent task will not end the session.

| Objects | Lifecycle and Ownership |
| --- | --- |
| `GameRuntimeService` | Process-level DI singleton, unified orchestration of session start, stop and failure rollback |
| `TaskTriggerDispatcher` | Process-level DI singleton, released with the container; binds the current running environment every time it starts, and unbinds it when it stops |
| `GameRuntime` | A game running session; created by Provider, held by `GameRuntimeService.Current`, released when stopped |
| `IGameCapture` | Belongs to this `GameRuntime`, created and released with the session; not a DI singleton, nor owned by the scheduler |

Just inject existing concrete classes directly; reuse `IGameCapture`. No new `ScreenshotService`, `CaptureSession`, scheduler interface, or DI Scope. `TakeScreenshot()` remains in the scheduler this time, and the ownership of the screenshot maker still belongs to `GameRuntime`.

## 2. Before and after transformation

### Before changes

```mermaid
classDiagram
    direction LR
    class TaskTriggerDispatcher {
        -TaskTriggerDispatcher _instance$
        +Instance() TaskTriggerDispatcher$
        +InstanceNullable() TaskTriggerDispatcher$
        +IGameCapture GlobalGameCapture$
        -GameRuntime _runtime
    }
    class GameRuntimeService {
        +GameRuntime Current
    }
    class GameRuntime {
        +IGameCapture Capture
    }
    class TaskRunner
    class Dispatcher
    class NotificationService

    GameRuntimeService --> TaskTriggerDispatcher : DI 注入
    GameRuntimeService --> GameRuntime : 持有
    GameRuntime *-- IGameCapture
    TaskRunner ..> TaskTriggerDispatcher : Instance()
    Dispatcher ..> TaskTriggerDispatcher : Instance()
    NotificationService ..> TaskTriggerDispatcher : GlobalGameCapture
```

### After this change

```mermaid
classDiagram
    direction LR
    class TaskTriggerDispatcher {
        -GameRuntime _runtime
        +Instance() TaskTriggerDispatcher$
        +InstanceNullable() TaskTriggerDispatcher$
        +Start(runtime, interval)
        +Stop()
        +BeginTask()
        +EndTask()
        +AddTrigger(name, options)
        +ClearTriggers()
    }
    class GameRuntimeService {
        +GameRuntime Current
    }
    class GameRuntime {
        +IGameCapture Capture
    }
    class ScriptService
    class TaskRunner
    class NotificationService
    class ServiceProvider

    GameRuntimeService --> TaskTriggerDispatcher : DI 注入并启停
    GameRuntimeService --> GameRuntime : 持有当前会话
    GameRuntime *-- IGameCapture : 拥有并释放
    TaskTriggerDispatcher --> GameRuntime : 运行期间引用
    ServiceProvider --> TaskTriggerDispatcher : DI 创建唯一实例
    ScriptService --> TaskTriggerDispatcher : 构造注入
    TaskRunner ..> TaskTriggerDispatcher : 暂用兼容入口
    TaskTriggerDispatcher ..> ServiceProvider : 仅静态兼容入口查询
    NotificationService --> GameRuntimeService : 构造注入
```

The scheduler only uses session references between `Start(GameRuntime, ...)` and `Stop()` and does not reversely inject `GameRuntimeService` to avoid the two forming a DI loop. `GameRuntime` Only combines windows, screenshots and input, and is not responsible for querying the container, nor does it act as a scheduler entry.

| Aspects | Before renovation | After renovation |
| --- | --- | --- |
| Get the scheduler | DI registration exists at the same time as `_instance`, and static fields are written during construction | The container is the only source of instances; DI caller injection, old entries only forward |
| Screenshot ownership | Already owned by `GameRuntime`, but there is a scheduler forwarding entry | Maintain ownership, the caller directly uses the session screenshotter |
| Scheduler Responsibilities | Trigger scheduling, public screenshots, and save screenshots | Delete the public screenshots entry; temporarily retain the method of saving screenshots |
| Not started state | Determine whether a static instance exists for some calls | The instance can be created in advance; whether it has been started depends on the session status |

## 3. Classes expected to change

### Modified: 9 classes / 9 files

| Class (file) | Specific changes | Scope involved |
| --- | --- | --- |
| `TaskTriggerDispatcher` | Internal logs and service dependencies are changed to constructor injection; delete `_instance`, and the two static methods are changed to compatible forwarding; delete `GlobalGameCapture`, `GameCapture` are changed to private | Core adjustment, scheduling rules are not changed |
| `ScriptService` | Construct the injection scheduler and replace its own `ClearTriggers()` call; do not continue to pass parameters to the script project | Within this class |
| `HotKeyPageViewModel` | Construct the injection scheduler and call it by hotkey `TakeScreenshot()` | Within this class |
| `DialogueOptionVoiceDiagnosticService` | Construct the injection scheduler, change `BuildDecisionText()` to an instance method, and call `GetTrigger<AutoSkipTrigger>()` | Within this class |
| `NotificationService` | Construct injection `GameRuntimeService`, screenshot from the current session | Within this class, other static entries of the notification service will not be changed |
| `TaskControl` | `CaptureToRectArea()` Get the screenshot maker from `TaskContext.Instance().Runtime.Capture` | The method signature remains unchanged and the upper layer remains unchanged |
| `PictureInPictureWindow` | Obtain the current session screenshot from the existing `TaskContext`; skip if there is no session | Small changes to the screenshot location, without changing the window creation chain |
| `LinneaMiningTask` | Change the screenshot source to the current session | Minor changes to the screenshot location |
| Phishing behavior `TakeScreenshot`（`AutoFishing/Behaviours.PartII.cs`） | Change the screenshot source to the current session | Minor changes to the screenshot location |

The first 4 classes adjust scheduling dependencies, and the last 5 classes adjust screenshot sources. Existing DI registrations remain unchanged, and the construction parameters are completed by the container; there is no need to add a new factory or modify all upper-level constructors.

### No changes this time / postponed

| Class or call chain | Cause and treatment |
| --- | --- |
| `App`, `GameRuntime`, `GameRuntimeService`, `Win32RuntimeProvider`, `IGameCapture` | DI registration and screenshot session ownership are already available, no need to change the structure this time |
| `TaskSettingsPageViewModel` | Already injected into the scheduler, keeping the status quo |
| `TaskRunner`, `AutoDomainTask`, `AutoLeyLineOutcropTask` | Temporarily use the compatible entry, retain the existing `new`, task closing and lease usage |
| `GlobalKeyMouseRecord` and its callers | Temporarily use the compatible entrance, without modifying the recorder, hotkey page and `MouseKeyMonitor`’s recording dependencies |
| `ScriptGroupProject`, JS `Dispatcher`, `ScriptProject`, `EngineExtend` | The first two classes temporarily use the compatibility entry, and do not modify the entire script creation chain to pass a scheduler |
| `MusicPageViewModel`, `OneDragonFlowViewModel`, `KeyMouseRecordPageViewModel`, `FeedWindowViewModel`, `MapEditorWebBridge`, `RedeemCodeManager`, `OneDragonTaskItem` | Avoid modifications due to changes in the task constructor |

**Trade-off: This is a partial DI transformation, not a complete clearing of static access. ** Compatible queries remain only in the two old entries of the scheduler and do not spread `App.GetService` to business code. The old screenshot path has been reused `TaskContext`; the new code uses constructor injection or explicit parameters, and no static call points are added.

## 4. Usage examples

The following example expresses the dependency direction and omits the original business logic.

### Already have DI caller injected directly

```csharp
// App.xaml.cs：保持唯一注册
services.AddSingleton<TaskTriggerDispatcher>();

// GameRuntimeService / Provider 沿用已有注册。
// GameRuntime 和 IGameCapture 由 Provider 按会话创建，不在根容器注册。

public partial class ScriptService
{
    private readonly TaskTriggerDispatcher _triggers;

    public ScriptService(TaskTriggerDispatcher triggers)
    {
        _triggers = triggers;
    }

    // 每个脚本项目执行前，原来的静态调用改用 _triggers.ClearTriggers()。
}
```

The scheduler's own `ILogger<TaskTriggerDispatcher>`, `OverlayMetricsService`, and `CustomHtmlMaskService` are also changed to constructor injection. The constructor only assembles dependencies and timers, but does not start a session; the scheduler does not reverse-inject `GameRuntimeService`.

### Old callers retain compatible entries

```csharp
// 以下方法位于 TaskTriggerDispatcher；删除 _instance 及构造时的静态赋值。
// 仅供旧调用方兼容，返回 DI 容器中的同一个实例，不自行创建或缓存。
public static TaskTriggerDispatcher Instance() =>
    App.GetService<TaskTriggerDispatcher>()
    ?? throw new InvalidOperationException("调度器未注册");

public static TaskTriggerDispatcher? InstanceNullable() =>
    App.GetService<TaskTriggerDispatcher>();

// TaskRunner、JS Dispatcher、录制器等旧调用点暂时保持原样。
TaskTriggerDispatcher.Instance().BeginTask();
```

This kind of forwarding still belongs to service locator (Service Locator). It just transfers the source of the instance to DI. It cannot be said that the caller has completed the injection. Access is allowed after the container is initialized; `InstanceNullable()` may trigger the container to create an instance for the first time and no longer indicates "whether the screenshot is started." `EndTask()` remains callable when not started, `GetTrigger<T>()` returns null if there is no trigger yet.

### Read the screenshot of this session

```csharp
public sealed class CaptureCaller(GameRuntimeService runtimes)
{
    public bool TryCapture()
    {
        var runtime = runtimes.Current;
        if (runtime is null) return false;

        using var frame = runtime.Capture.Capture();
        if (frame is null) return false;

        // 使用本次会话的画面；frame.Frame 随 frame 一起释放。
        return true;
    }
}
```

Long-lived services read `Current` per operation and cannot cache `Current.Capture` at construction time. Tasks belonging to a session can receive a fixed `GameRuntime` and be canceled with the session to avoid restarting and switching to a new game session. The caller releases the screenshot frame but does not release the borrowed screenshotter.

The above screenshot example only shows dependencies and frame ownership; when concurrency is stopped, the following life cycle constraints must be met, and nulling itself cannot prevent the object from being released.

## 5. Life cycle and implementation boundaries

### Session Boundary

- **Start**: Provider creates and starts Snippet → Assemble `GameRuntime` → Service binding context and input → `dispatcher.Start(runtime)`. In the event of failure, the creator or the taken-over Service will be rolled back to avoid missing or repeated releases.
- **Stop**: Cancel the task by `GameRuntimeService`, stop scheduling and release `GameRuntime`. The scheduler only unbinds and does not release the screenshotter.
- **Pause Scheduling**: `StopTimer()` during recording only pauses the Tick; the screenshot session is still valid. The independent task `EndTask()` also does not release the session.

Existing `Stop()` releases the session immediately after issuing a cancellation request and stopping the timer, and has not yet waited for the completion of the in-transit task/Tick. This is an existing release race condition that is not included in the DI adjustments for this nine categories and cannot be claimed to have been resolved. Subsequent stop coordination should be designed separately: reject new work, asynchronously wait for the session user to exit before releasing, to avoid deadlock caused by UI synchronization waiting or Tick waiting itself.

### Implementation and verification

1. Modify the construction dependency and static compatible implementation of `TaskTriggerDispatcher` and retain the existing registration.
2. Modify the 3 scheduling callers and 5 screenshot callers in the table, and delete the public screenshotter entry.
3. Check that only static dispatch calls of the 6 old classes are retained in the table, without adding scattered container queries, duplicate instances or circular dependencies.
4. `dotnet build BetterGenshinImpact.sln -c Debug` Passed: 0 errors, 628 warnings. There is no need to actually run the program as required by the project.

When modifying an old task in the future, simply change its dependency to pass in parameters; delete the static entry after the compatible calls naturally converge, and do not open a round of full reconstruction to clear the number of calls.

The trigger start and stop lists, leases, and per-frame scheduling rules follow the existing design. This time, existing comments are retained, and the modified C# files are all UTF-8 without BOM.
