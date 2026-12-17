#BetterGI Game Runtime Environment GameRuntime Design

> Status: P1, P2 implemented (version 7) · 2026-10-24 · Prefix: [InputHub design](input-hub.md)

Version 7 changes:

- The Yunyuan Shenzi instance restores the BetterGI main interface, and the title bar is marked with the "Yunyuan Shen·{实例名}" tag.
- The 1920×1080 WebView2 host is fixed to render outside the virtual screen by default; after the running environment is bound, the homepage Banner reuses the latest WGC frame update link of the picture-in-picture, and click "Enter Yuanyuanshen" to move the original host into the screen.
- The main interface is separated from the web host: `Application.MainWindow` is always the BetterGI main window. Closing the web host will still exit the Yuanshen instance.

Changes in version 6 (the maintainer requested alignment with feat/yys' goals, the text has been synchronized, see Section 11 for a summary):

- The instance name parameter is changed to `--instance-name` and registered to the endpoint of the root instance.
- The data directory is changed to `WebView2Data/CloudGame/<实例名>`.
- The page address is fixed at `https://ys.mihoyo.com/cloud/?autobegin=1`, delete `CloudWebConfig`.
- WebView2 disables zooming and closing the status bar, and developer tools are only available under Debug.
- The page is fixedly rendered at 100% and does not scale with the system; the host is changed to host `CoreWebView2Controller` directly, and the WPF `WebView2` control (7.2) is no longer used.
- Macro playback has been changed to use InputHub; the web version skips the local Genshin Impact setting check.

Changes in version 5 (requested by maintainer, text has been synchronized):

- Web version screenshots are changed to use WGC (`GraphicsCapture`) instead of `GraphicsCaptureV2`.
- The host client area is locked to 1920×1080 physical pixels and cannot be resized or maximized.
- The web version instance does not display the main interface, only the host window; closing the host will exit the instance. The changes to the main interface originally prepared for the web version have been deleted.

Changes in version 4: P2 has been implemented, and the differences with the design have been synchronized to the text. See Section 11 "P2 Implementation Instructions" for a summary.

Version 3 changes: Implementation of validation results in Section 15.

- The default address of the page is `https://ys.mihoyo.com/cloud/`.
- The web version instance does not respond to any hotkeys.
- The host disables Chromium's occlusion and background throttling.
- RTC disconnection only stops the screenshot maker.
- Only comments are added for text input without adaptation.
- Configuration sharing issues will be arranged separately by the maintainer.

Version 2 changes:

- P1 optimization:
  - Provider's two startup methods are merged into `AcquireAsync`.
  - WinEventHook is changed to only subscribe to the game process and remove the SKIPOWN flag.
  - `WebPageGameWindow` is changed to inherit `Win32GameWindow`.
  - Start unified switching to UI thread for execution.
  - The screenshot parameters are changed to centralized construction.
- P2 Supplement:
  - The web version instance is changed to "named multiple instances", and WebView data is stored according to the instance name.
  - Supplement the design of host window, screenshots, input streamlining and access.

## 1. Background

BetterGI currently only supports one running environment: a Win32 game window on the local machine (local Genshin Impact or Windows Cloud Genshin Impact client). There is no "running environment" type in the code. The entire program is represented by a `IntPtr GameHandle` and the related responsibilities are scattered everywhere:

| Position | Responsibilities |
| --- | --- |
| `SystemControl` (static) | Find the window, start and close the game, foreground judgment, activation and focus, window geometry |
| `TaskContext.Init(hWnd)` | Write to death `new Win32InputBackend(hWnd)` and `new SystemInfo(hWnd)` |
| `TaskTriggerDispatcher.Start(hWnd, mode, interval)` | Create screenshot, activate window, hang WinEventHook; determine survival, foreground, minimize in Tick |
| `HomePageViewModel.OnStartTriggerAsync` | Start arrangement: HDR off → Find window → Associated startup → `Start(hWnd)` |

Yuanyuanshen web version runs in WebView2, which is different from the Win32 window in four points. The existing hWnd model cannot be connected:

1. The game "process" is BetterGI itself. `GameProcess.HasExited` is always false; when judging the foreground by process name, the BetterGI main window will also be regarded as a game.
2. The input is sent to the cloud via the RTC data channel, no front desk required. But every Sleep / Delay of `TaskControl` will check the foreground and grab the focus.
3. The host window and scheduler are in the same process. Dispatcher's WinEventHook has `WINEVENT_SKIPOWNPROCESS` and cannot receive events from the host window.
4. The screenshot method should be determined by the running environment, but now it can only come from user configuration.

There are several anti-DI writing methods on the startup link:
- `ScriptService.StartGameTask` reversely calls ViewModel through `App.GetService<HomePageViewModel>()`;
- `TaskTriggerDispatcher` Create your own screenshot maker;
- `TaskContext` can be written anywhere.

## 2. Goals and non-goals

Target:

- Collect "window + screenshot + input" into a replaceable unit `GameRuntime`, which is produced by the Provider of each environment.
- Implement two operating environments: Win32Window (existing behavior) and WebPage (Yun Yuanshen web version).
- The web version runs as a named instance, and multiple instances can be opened at the same time. Each instance uses an independent WebView data directory.
- The operating environment is managed by DI. `TaskContext`, `SystemControl`, `InputHub` are retained as static entries and changed to forwarding, and 500+ call points remain unchanged.
- Streamlined `TaskContext` implementation with existing WebSdk input.

Non-target:

- One process drives multiple games at the same time. A process has only one running environment at a time, and multiple processes rely on multiple processes.
- Task delivery and status return between the main instance and the web version instance (`task.*` IPC).
- Split by instance `User/config.json`. To be arranged separately by the maintainer, see Section 15. [Instance, account and route CD overall design] (instance-account-model.md#7-配置)Decided not to split by instance or account.
- For web version text input adaptation, see 7.5.
- Sub-area cropping when the game screen does not fill the WebView.
- Static call points are changed to constructor injection (progressive in P3).

## 3. Terminology

| Terminology | Meaning |
| --- | --- |
| Running environment (`GameRuntime`) | The product of one binding: game window + screenshotter + input backend. Start the screenshot to bind, stop it to unbind |
| Game window (`IGameWindow`) | The top-level Win32 window where the game screen is located; the web version is the host window |
| Screen area (`GameViewport`) | The physical pixel rectangle of the game screen on the screen, which is currently `CaptureAreaRect` |
| Provider (`IGameRuntimeProvider`) | Responsible for obtaining and closing a certain operating environment, output `GameRuntime` |
| Web version instance | Independent BetterGI.exe process started with `--instance webview --instance-name <实例名>` |
| Instance name | Specified by the user before starting the web version instance, used to distinguish the instance from the WebView data directory |
| Host window (`CloudWebHostWindow`) | WPF window hosting the Yun Yuanshen page in the web version instance |

The instance type corresponds to the running environment one-to-one, and no configuration items are required:

| Instance type `BetterGiInstanceType` | Running environment `GameRuntimeKind` | Game |
| --- | --- | --- |
| Primary / ChildSession | Win32Window | Local Genshin Impact, Windows Cloud Genshin Impact |
| WebView | WebPage | Yunyuanshen web version |

Wine does not count as a runtime environment: it is still a Win32 window, retaining the existing `WinePlatformAddon` branch.

## 4. Instance topology

```text
Primary（BetterGI.exe）
├─ GameRuntimeService ─ Win32RuntimeProvider
├─ 调度器 / 任务 / 脚本 / 遮罩
└─ 首页「云原神网页版」卡片 ─ WebViewInstanceStore（实例名列表）
      │ WebViewInstanceLauncher.Launch("小号A")
      ▼
网页版实例「小号A」（BetterGI.exe --instance webview --instance-name 小号A start）
├─ GameRuntimeService ─ WebPageRuntimeProvider
├─ 调度器 / 任务 / 脚本 / 遮罩（功能完整，由命令行驱动）
├─ MainWindow（标题 Tag：云原神 · 小号A；首页显示网页预览）
└─ CloudWebHostWindow ─ WebView2（后台 1920×1080 渲染宿主；数据目录 WebView2Data/CloudGame/小号A）

网页版实例「小号B」……（结构相同，与「小号A」互不影响）
```

- Each process has its own set of operating environment, scheduler and tasks. `TaskContext`, `InputHub`, and `TaskTriggerDispatcher` are all process-level singletons and are naturally isolated.
- The web version instance is registered to Primary (`WebViewConnectionsByProcessId`) through the existing root pipe, and no new IPC operations will be added in this issue.
- Only one instance with the same name can run at the same time, guaranteed by the instance name mutex (7.1).

## 5. Runtime environment abstraction (L2)

### 5.1 Hierarchy and dependency rules

```text
L4 使用方    Task / Trigger / JS 脚本 / Region / 遮罩 / HomePageViewModel / ScriptService
               │ 只依赖 L3 和 L2
L3 编排层    GameRuntimeService（DI 单例）；TaskContext（静态入口，只读转发）
L2 抽象层    GameRuntime = IGameWindow + IGameCapture + IInputBackend；IGameRuntimeProvider
L1 实现层    Win32   ：Win32GameWindow、Win32RuntimeProvider
             WebPage ：WebPageGameWindow（继承 Win32GameWindow）、WebPageRuntimeProvider、CloudWebHostWindow
L0 原始层    SystemControl 的 Win32 函数 / Fischless.GameCapture / InputHub 各后端 / WebView2
```

- Only the upper layer is allowed to depend on the lower layer. The only place where L4 can directly use L1 is the manual window selection: `Win32RuntimeProvider.AttachTo(hWnd)`, and this entry is only displayed in the Win32 instance.
- `IGameCapture` and `IInputBackend` are directly reused without covering a layer.
- Table of contents:
  - The abstraction and implementation are placed in `GameTask/Runtime/{Win32,WebPage}`, and the namespace is `BetterGenshinImpact.GameTask.Runtime`;
  - The host window is placed at `View/Windows/CloudWebHostWindow.xaml`;
  - Instance name storage and launcher are placed at `Service/Instance/`.

### 5.2 Class diagram

```mermaid
classDiagram
    direction TB

    class GameRuntimeService {
        +GameRuntimeKind Kind
        +GameRuntime? Current
        +StartAsync(CancellationToken ct) Task~bool~
        +Start(GameRuntime runtime) bool
        +StopAsync()
        +CloseGame()
        +event Started
        +event Stopped
    }

    class IGameRuntimeProvider {
        <<interface>>
        +GameRuntimeKind Kind
        +AcquireAsync(CancellationToken ct) Task~GameRuntime~
        +CloseGame()
    }

    class GameRuntime {
        <<sealed>>
        +GameRuntimeKind Kind
        +IGameWindow Window
        +IGameCapture Capture
        +IInputBackend Input
    }

    class IGameWindow {
        <<interface>>
        +nint Handle
        +int ProcessId
        +GameViewport Viewport
        +bool IsAlive
        +bool IsForeground
        +bool IsMinimized
        +bool RequiresForeground
        +Activate()
        +event ViewportChanged
    }

    class Win32GameWindow {
        +virtual IsAlive
        +virtual RequiresForeground
        +virtual Activate()
    }

    class WebPageGameWindow {
        +override IsAlive
        +override RequiresForeground
        +override Activate()
    }

    class CloudWebHostWindow {
        +WebView2InputBridge Bridge
        +bool IsGameReady
        +WaitGameReadyAsync(ct) Task~bool~
    }

    GameRuntimeService --> IGameRuntimeProvider : 按实例类型选定
    GameRuntimeService --> GameRuntime : Current
    IGameRuntimeProvider ..> GameRuntime : 产出
    GameRuntime *-- IGameWindow
    GameRuntime *-- IGameCapture
    GameRuntime o-- IInputBackend : 所有权交给 InputHub
    Win32GameWindow ..|> IGameWindow
    WebPageGameWindow --|> Win32GameWindow
    Win32RuntimeProvider ..|> IGameRuntimeProvider
    WebPageRuntimeProvider ..|> IGameRuntimeProvider
    WebPageRuntimeProvider --> CloudWebHostWindow : 持有
    WebPageGameWindow --> CloudWebHostWindow : 观察
```

### 5.3 Interface definition

```csharp
namespace BetterGenshinImpact.GameTask.Runtime;

public enum GameRuntimeKind
{
    /// <summary>本机 Win32 游戏窗口：本地原神、Windows 云原神</summary>
    Win32Window,

    /// <summary>WebView2 承载的云原神网页版</summary>
    WebPage,
}

/// <summary>游戏画面在屏幕上的区域。ScreenRect 为物理像素，尺寸与截图帧一致</summary>
public readonly record struct GameViewport(RECT ScreenRect, float DpiScale)
{
    public int Width => ScreenRect.Width;

    public int Height => ScreenRect.Height;
}

/// <summary>
/// 游戏画面所在的顶层窗口，网页版为宿主窗口。
/// 成员都是实时查询，会在 Tick 所在的线程池线程上调用，实现不能访问 WPF 对象
/// </summary>
public interface IGameWindow : IDisposable
{
    /// <summary>顶层窗口句柄。用于截图、遮罩定位，兼容 TaskContext.GameHandle</summary>
    nint Handle { get; }

    /// <summary>窗口所属进程。网页版为当前 BetterGI 进程</summary>
    int ProcessId { get; }

    GameViewport Viewport { get; }

    /// <summary>Win32：游戏进程未退出；网页版：宿主窗口未关闭且 RTC 通道为 open</summary>
    bool IsAlive { get; }

    /// <summary>前台窗口就是 Handle</summary>
    bool IsForeground { get; }

    bool IsMinimized { get; }

    /// <summary>
    /// 操作游戏是否依赖前台。Win32 为 true（SendInput 只发往前台）；
    /// 网页版为 false（输入经 RTC 发往云端），失焦后任务继续运行
    /// </summary>
    bool RequiresForeground { get; }

    /// <summary>让窗口进入可操作状态。Win32：还原并置前；网页版：只从最小化还原，不抢前台</summary>
    void Activate();

    /// <summary>窗口移动或缩放。只做通知，最新值以 Viewport 为准</summary>
    event EventHandler? ViewportChanged;
}

/// <summary>一次绑定的产物。两种环境的差异都在 Provider 和 IGameWindow 的实现里</summary>
public sealed class GameRuntime(
    GameRuntimeKind kind, IGameWindow window, IGameCapture capture, IInputBackend input) : IDisposable
{
    public GameRuntimeKind Kind { get; } = kind;

    public IGameWindow Window { get; } = window;

    /// <summary>已经 Start 的截图器</summary>
    public IGameCapture Capture { get; } = capture;

    /// <summary>绑定时交给 InputHub.Attach，之后由 InputHub 负责释放</summary>
    public IInputBackend Input { get; } = input;

    /// <summary>释放截图器和窗口监听。不关闭游戏，也不释放 Input</summary>
    public void Dispose()
    {
        Capture.Dispose();
        Window.Dispose();
    }
}

/// <summary>每种运行环境一个实现，注册为 DI 单例</summary>
public interface IGameRuntimeProvider
{
    GameRuntimeKind Kind { get; }

    /// <summary>
    /// 获取运行环境：先附着到正在运行的游戏，没有就按本环境的策略启动后再附着。
    /// Win32：未开启关联启动时给出提示并返回 null。网页版：打开宿主窗口并等待就绪。
    /// 在 UI 线程上调用
    /// </summary>
    Task<GameRuntime?> AcquireAsync(CancellationToken ct);

    /// <summary>关闭游戏。Win32：结束游戏进程；网页版：关闭宿主窗口</summary>
    void CloseGame();
}
```

Public members of `GameRuntimeService`:

| Members | Description |
| --- | --- |
| `Kind` | Determined by the instance type, unchanged within the process |
| `Current` / `IsRunning` | Current operating environment |
| `StartAsync(ct)` | Switch to the UI thread for serial execution; return true directly during runtime; the stop request will wait for the startup to be completed before unbinding |
| `Start(GameRuntime)` | Start with an externally constructed runtime environment, only used for manual window selection |
| `StopAsync()` / `CloseGame()` | Wait for startup to complete and then stop the screenshotter / close the game (forward to Provider) |
| `Started` / `Stopped` | For HomePageViewModel to manage masks and MouseKeyMonitor |
| `IsStarting` / `StartingChanged` | Executing `AcquireAsync` (window search, association startup, web version waiting for login). Accordingly, the home page displays the start button as "Stop", and the web version instance displays the waiting prompt |

## 6. Win32 implementation (P1)

### 6.1 Win32GameWindow

```csharp
/// <summary>在 UI 线程创建（WinEventHook 需要消息循环）</summary>
public class Win32GameWindow : IGameWindow
{
    public Win32GameWindow(nint hWnd);

    public nint Handle { get; }
    public int ProcessId { get; }                       // GetWindowThreadProcessId(Handle)
    public GameViewport Viewport =>                     // 沿用现有算法
        new(SystemControl.GetCaptureRect(Handle), DpiHelper.GetScale(Handle).Y);
    public virtual bool IsAlive => !_process.HasExited;
    public bool IsForeground => User32.GetForegroundWindow() == Handle;
    public bool IsMinimized => User32.IsIconic(Handle);
    public virtual bool RequiresForeground => true;
    public virtual void Activate();                     // 原 SystemControl.ActivateWindow(hWnd)
    public event EventHandler? ViewportChanged;
    public virtual void Dispose();                      // 解除钩子，释放 Process
}
```

WinEventHook was moved here from Dispatcher, and two adjustments were made at the same time:

- `idProcess` passes `ProcessId` and no longer subscribes to the whole system. The current hook will receive LOCATIONCHANGE events from all processes (cursor and caret movements also count), all filtered on the UI thread.
- Remove `WINEVENT_SKIPOWNPROCESS | WINEVENT_SKIPOWNTHREAD`. The hook has been limited to the game process, and these two flags are no longer needed; the web version host and BetterGI are in the same process, and therefore can receive events. Callbacks are still filtered by `hwnd == Handle && idObject == 0`.

### 6.2 Win32RuntimeProvider

| Members | Behavior |
| --- | --- |
| `AcquireAsync` | Turn off HDR as configured, then `FindGenshinImpactHandle`. If it is found, it will be `AttachTo`; if it is not found, if the association startup is enabled, it will be `StartFromLocalAsync` and then `AttachTo`, otherwise it will prompt "Genshin Impact window not found" and return null |
| `AttachTo(hWnd)` | Activate, make sure the window is not minimized, `GameCaptureFactory.Create(配置的 CaptureMode)` and Start, then assemble `GameRuntime`. Enter as `new Win32InputBackend(hWnd)` |
| `CloseGame` | Call `SystemControl.CloseGameProcesses()` (implementation of original `CloseGame`): end the game process of the same Session according to the process name |

The screenshot parameters are centrally constructed by `GameCaptureSettings.From(AllConfig)`, and the generated dictionary is the current dictionary in Dispatcher: `autoFixWin11BitBlt`, `MinUpdateIntervalMs`, `UseCpuConvert`. Both Providers use it.

The original `TaskContext.GetGenshinGameProcessNameList` is moved to `SystemControl.GetGenshinGameProcessNameList()`, because the windowing function `FindGenshinImpactHandle` is still there, and `DialogueOptionVoiceDiagnosticService` also uses it directly:
- When the Win32 window is bound, `Win32GameWindow.ProcessName` is returned;
- Otherwise the candidate process name is returned.

`StartFromLocalAsync` is also left at `SystemControl`, as the L0 function is called by the Provider.

## 7. Web version implementation (P2)

### 7.1 Named instances

Instance name rules are uniformly verified by `WebViewInstanceStore`:

- The length is 1~32 after removing the leading and trailing blanks;
- does not contain `\ / : * ? " < > |` and control characters, does not end with `.` (thus also excluding `.` and `..`);
- It cannot be a Windows reserved name (CON, PRN, AUX, NUL, COM1~9, LPT1~9). Judging based on the part before the first `.`, `CON.txt` is also rejected;
- It is not case sensitive and cannot have the same name.

This set of rules is equivalent to `WebViewInstanceName` of feat/yys. The only difference is the trailing space: feat/yys is directly rejected, but is accepted after being removed here.

`WebViewInstanceStore` Also responsible for storing:

| Members | Description |
| --- | --- |
| `Root` | `<exe目录>/WebView2Data/CloudGame`, consistent with feat/yys. `WebView2Data` itself is the user data directory shared by HtmlMask and other functions. They will not use the `CloudGame` subdirectory. The user data of each instance is independent of each other |
| `List()` | List the subdirectories with legal names under `Root`. The directory is the only storage for instance names. No additional index files are created |
| `GetDataFolder(name)` | `Root/<name>`, as the WebView2 user data directory for this instance |
| `Create(name)` / `Delete(name)` | Create new directory / Delete directory. Deletion is only available when the instance is not running, and the UI requires a second confirmation |
| `IsRunning(name)` | `Mutex.TryOpenExisting(MutexName(name))` |
| `MutexName(name)` | `Local\BetterGI.WebView.<小写实例名的 SHA-256 前 16 位>`. Hashing is used to avoid illegal characters and case differences |

Startup parameters and instance identity:

- The parameter of `WebViewInstanceLauncher.Launch(name)` is `--instance webview --instance-name <name> start`, and the path is `Environment.ProcessPath`. When running in dotnet dll mode, refer to `ChildSessionProcessLauncher.CreateBetterGiStartInfo`. Parameter names are consistent with feat/yys.
- `CommandLineOptions` Strip `--instance-name` as you did `--instance` and save as `InstanceName`. `InstanceContext` Added `InstanceName`, only WebView instances have value.
- `InstanceBootstrap` Do two additional things on the WebView instance:
  - Prompt and exit when there is no `--instance-name` or the name is illegal;
  - Obtain the instance name mutex (always held in the process). When it is occupied, it will prompt "Instance "name" is already running" and exit. When it is `--restart-from-pid`, wait up to 15 seconds to let the old process restarted in the application exit first; when the old process exits without releasing it, it will be treated as acquired (`AbandonedMutexException`).
  - Prompt to use WinForms MessageBox, which is the same as the explanation method when the App fails to start.
- `WebViewInstanceLauncher.Launch` Only starts existing instances (the directory exists) and is not running. `IConfigService.Flush()` must be set before starting, which is consistent with the desktop clone.
- `SystemControl.RestartApplication` appends `--instance-name` to the WebView instance.
- Log ID `BgiInstance` with instance name, such as `WebView(小号A):S1:P1234:T…`.
- The instance name is registered with `connection.open` (`ConnectionOpenRequest.InstanceName`) to the root instance, and `InstanceEndpoint.InstanceName` and `webview.list` are written to sort by instance name. Primary and other instances can therefore identify the web version instance by name.
  - The root instance is not judged by name, and mutual exclusion with the same name is only guaranteed by the mutex. When restarting within the application, the connection of the old process may not have been cleared by the root, and new processes may be mistakenly rejected if the root is reset.

The web version instance creates MainWindow in the same way as the desktop clone, and then starts the web page running environment by `ApplicationHostService.HandleWebViewActivation`:

- Always navigate to the homepage first and call `HomePageViewModel.HandleActivation` → `GameRuntimeService.StartAsync`, regardless of whether there is a `start` parameter (e.g. in-app restart). The host window is created in `StartAsync` but no longer replaces `Application.MainWindow`.
- One-stop and configuration group use normal page navigation; the command line name of the configuration group is still given directly to `ScriptControlViewModel`.
- These commands are automatically started by `TaskRunner` when obtaining the running environment. They go through the same serial `StartAsync` as the automatic startup above and will not be bound repeatedly.

### 7.2 Host window CloudWebHostWindow

constraint:

- Ordinary WPF `Window` using the system title bar instead of self-drawn title bar (such as FluentWindow + ExtendsContentIntoTitleBar). The self-drawn title bar belongs to the Win32 client area, will be cut into the screen, and the coordinates will be offset.
- WebView2 fills the client area without leaving margins or toolbars.
- The page is rendered at 100% and does not follow the system scaling:
  - WebView2 defaults to monitor DPI setting `RasterizationScale`. When zoomed in at 150%, the page viewport is only 1280×720 CSS pixels, and the page's own floating menu, login box, etc. will be enlarged accordingly, and the page layout on different machines is also different.
  - The host closes `ShouldDetectMonitorScaleChanges`, fixes `RasterizationScale` to 1, and `BoundsMode = UseRawPixels` and `Bounds` are physical pixels in the client area. The page viewport is therefore always 1920×1080 CSS pixels, with `devicePixelRatio` being 1.
  - WPF's `WebView2` control is not public `CoreWebView2Controller` and cannot do this, so the host does not use this control, but uses `CoreWebView2Environment.CreateCoreWebView2ControllerAsync(Handle)` to host it directly on the window handle. The host is responsible for: updating `Bounds` when the size of the client area changes, `NotifyParentWindowPositionChanged` when the window is moved, `MoveFocus` when the window is activated (otherwise keyboard input will not enter the page when logging in), and `Close` when closing.
  - The title bar and border belong to the non-client area and are still drawn by the system according to DPI, which does not affect the screenshot.
- The client area is locked to 1920×1080 physical pixels and does not scale with DPI. Screenshots and image recognition work directly at 1080P:
  - `ResizeMode="CanMinimize"`: Cannot be dragged to resize or maximize;
  - Use `SetWindowPos` in `SourceInitialized` to set the outer frame size (current frame + 1920×1080) without using DIP conversion to avoid rounding errors; when setting it for the first time, press `Screen.FromHandle` to center the physical pixel workspace. If the workspace cannot fit in the workspace, mark warn and the window will exceed the screen;
  - Relock in `OnDpiChanged` (drag to a monitor with a different DPI) because WPF scales the window by DIP.
- No Topmost. The existing WGC does not crop the client area of ​​the Topmost window.
- The web host is not `Application.MainWindow`. It remains displayed when started but moves outside the virtual desktop, allowing WebView2/WGC to retain a stable 1080P rendering surface; after the user clicks "Enter Yunyuanshen" on the home page Banner, the host moves back to the screen where the main window is located and gains focus.
- The host title is "Yun Yuanshen · {实例名}". Close the host window to exit the instance (`Closed` in `BeginInvoke(Application.Shutdown)`), and `CloseGame` will also come here.
- Home Page Banner no longer calls the page snapshot API of WebView2 separately. After the runtime environment is bound, it reads the latest WGC frame in `GameRuntime.Capture` just like picture-in-picture, and updates `WriteableBitmap` in place following `CompositionTarget.Rendering`; it just displays the zoom, without changing the WebView2 viewport and the 1920×1080 screenshot used by the automation. Preview frames are not copied when leaving the home page or minimizing the main window.

initialization:

1. Create `CoreWebView2Environment`, the user data directory is `WebViewInstanceStore.GetDataFolder(实例名)`, and disable occlusion and background frequency reduction through `AdditionalBrowserArguments`:
   ```text
   --disable-features=CalculateNativeWinOcclusion
   --disable-backgrounding-occluded-windows
   --disable-renderer-backgrounding
   --disable-background-timer-throttling
   ```
   - The first two items allow the host to render as usual when occluded, otherwise WGC will always get the old frame (7.4).
   - The last two items allow the page to remain in the background without lowering its priority or limiting the timer. SDK's `tapKey` / `click` use `setTimeout` to control the holding time. After the current limit, the key timing will be lengthened.
   - The data directory of each instance is independent, and these parameters will not conflict with the WebView2 environment of functions such as HtmlMask.
2. `controller = await environment.CreateCoreWebView2ControllerAsync(Handle)`, then set (`ConfigureController`). The page must fill the 1920×1080 client area at a 1:1 ratio, and the screenshot must be consistent with the input coordinates:
   - `ShouldDetectMonitorScaleChanges = false`, `RasterizationScale = 1`, `BoundsMode = UseRawPixels`: do not follow the system scaling (see above);
   - `IsZoomControlEnabled = false`, `ZoomFactor = 1`: Disable Ctrl + scroll wheel / Ctrl + +/- zoom (consistent with feat/yys, the same below);
   - `IsStatusBarEnabled = false`: The link status bar in the lower left corner will be cut into the screen;
   - `AreDevToolsEnabled = RuntimeHelper.IsDebug`: Developer tools are only available under Debug;
   - `IsWebMessageEnabled = true`: The input bridge relies on WebMessage and is explicitly enabled.
3. `bridge = await WebView2InputBridge.InstallAsync(core)`: Inject the SDK and distribution scripts, then return to the bridge (7.5).
4. Navigate to fixed address `https://ys.mihoyo.com/cloud/?autobegin=1` (constant `CloudGameUrl`, same as feat/yys). `autobegin=1` Let the game start automatically after the page is loaded. There is no need to manually click "Start Game". No configuration items are provided: `config.json` is shared by all instances and cannot be distinguished by instance.

Readiness check:

- Use DispatcherTimer to call `bridge.GetStatusAsync()` every second. When `rtcDataChannelState == "open"` and `gameDataStarted == true`, `IsGameReady` is true.
- After being ready, it will be judged as disconnected if it is not ready three times in a row (about 3 seconds) to avoid stopping the task if a single query fails.
- After disconnecting, only the screenshot maker is stopped (Tick found `IsAlive == false`), the page is not automatically refreshed, and the page is not automatically rebindd. The web version instance does not respond to hotkeys; users can retry starting from the main interface. If the page itself cannot be restored, then close the host and restart the instance from the Primary.
- `IsGameReady` is saved with a volatile field. The Tick thread reads it via `WebPageGameWindow.IsAlive`.
- `WaitGameReadyAsync(ct)` Wait until ready, no short timeout as logging in and queuing can take several minutes. Returns true when ready, returns false when the host is closed, and throws `OperationCanceledException` when canceled. For reasons of not being ready (for example, page update causing the ClientCore module not to be found), only a Debug log will be recorded when there is a change.
- When initialization fails (for example, WebView2 Runtime is not installed), an error message pops up and the window is closed, and the waiting startup returns.

### 7.3 Running environment: WebPageGameWindow and WebPageRuntimeProvider

The host is a real top-level Win32 window, and WebView covers the client area, so `WebPageGameWindow` inherits `Win32GameWindow` and only overwrites three members:

```csharp
public sealed class WebPageGameWindow(CloudWebHostWindow host) : Win32GameWindow(host.Handle)
{
    /// <summary>宿主关闭后 IsGameReady 为 false</summary>
    public override bool IsAlive => host.IsGameReady;

    public override bool RequiresForeground => false;

    /// <summary>只从最小化还原，不抢前台</summary>
    public override void Activate()
    {
        if (IsMinimized)
        {
            User32.ShowWindow(Handle, ShowWindowCommand.SW_RESTORE);
        }
    }
}
```

The following members are directly inherited and do not need to be implemented separately:
- `Viewport`, `IsForeground`, `IsMinimized`, `ProcessId` (i.e. the current process);
- `ViewportChanged`: The hook is limited to the current process to receive host events.

`WebPageGameWindow` also subscribes to the host's Closing event, in which it calls `InputHub.ReleaseAll()` (input-hub.md 5.7.5 step 5). Closing is triggered on the UI thread, and the bridge will deliver `releaseAll`(7.5) directly, which can be delivered before the page is destroyed.

`AcquireAsync` Call `window.Activate()` once when ready: WGC cannot get the frame when the host is minimized, and the screen size does not meet the requirements of `SystemInfo`.

`WebPageRuntimeProvider.AcquireAsync`：

```text
1. host = 已有宿主 ?? 新建 CloudWebHostWindow，移到虚拟屏幕外并 Show()   Provider 持有宿主
2. await host.WaitGameReadyAsync(ct)                           日志：等待云原神就绪（登录 / 排队）
3. window  = new WebPageGameWindow(host)
   capture = new GraphicsCapture(); capture.Start(host.Handle, GameCaptureSettings.From(config))
             与 Win32 路径一样在 UI 线程上创建（帧池用 Direct3D11CaptureFramePool.Create）
   input   = new WebSdkInputBackend(host.Bridge, () => window.Viewport.ScreenRect)
4. return new GameRuntime(GameRuntimeKind.WebPage, window, capture, input)
```

`CloseGame` Close the host window (switched to the UI thread via Dispatcher). The host will exit the instance when it is closed. `GameRuntime.Dispose` Do not close the host, which is consistent with "stopping the screenshot without closing the local game".

### 7.4 Screenshots

- Fixed using WGC (`GraphicsCapture`, not `GraphicsCaptureV2`) to take a screenshot of the host window handle. The parameter is `GameCaptureSettings.From(config)`, and `CaptureMode` is not read.
  - The reason why `CaptureMode` is not read is because `config.json` is shared by all instances. Changing it on the web version instance will affect the Primary.
  - Although the web version instance displays the main interface, the screenshot mode configuration is still a shared configuration and cannot be rewritten by a single Yuanyuanshin instance.
- `Fischless.GameCapture` No changes. The existing WGC already cuts out the client area from the window, and the constraints of 7.2 ensure that the client area is the 1920×1080 game screen.
- The host and BetterGI are in the same process, and WGC can use `CreateForWindow` to intercept the window of this process. The content of WebView2 is rendered in the host's sub-HWND and synthesized into the host window by DWM. Actual measurement is required to confirm that it can be intercepted (13.2 #3).
- WGC returns cached frames when there are no new frames. If Chromium stops rendering when the host is occluded, the task will get the old image without knowing it. Therefore, the host disables occlusion frame reduction through browser parameters (7.2). For testing, see 13.2 #5.
- Banner and automation reuse the same WGC `IGameCapture`; Banner only reads and caches the latest frame for UI display, and does not create a second WebView2 screenshot chain.

### 7.5 Input: access and streamlining

The content of `Resources/JavaScript/ys-input-inject.js` is the same as that of `E:\HuiTask\云原神\_analysis\ys-input-inject.js`, except for the newline characters. But there are no packaging items in csproj, and the script cannot be found after publishing.

There are currently 5 files in `Core/Input/Backends/WebSdk/`, which have been reduced to 4:

| File | Adjustment |
| --- | --- |
| `WebSdkChannel.cs` | Delete, merge content into `WebSdkInputBackend` |
| `WebSdkInputBackend.cs` | changed to `WebSdkInputBackend : InputChannelBase, IInputBackend`. Itself is a channel, `Foreground` and `Background` both return `this`; `ReleaseAll()` implements two interfaces at the same time. Reserve the `Sdk` attribute as an extension port |
| `WebView2InputBridge.cs` | Added `static Task<WebView2InputBridge> InstallAsync(CoreWebView2 core)`, responsible for injecting the SDK and `BootstrapScript` in embedded resources; added `GetStatusAsync()`; changed delivery to non-blocking; deleted `InvokeFailed` |
| `IWebInputBridge.cs` | Keep a single `Invoke` method and correct the obsolete script path in the comments |
| `WebKeyCodes.cs` | unchanged |

Key points of bridge implementation:

- Inject: `ys-input-inject.js` set to `EmbeddedResource` (LogicalName `BetterGenshinImpact.Resources.JavaScript.ys-input-inject.js`), `InstallAsync` inject it with `AddScriptToExecuteOnDocumentCreatedAsync` and `BootstrapScript`. The host only needs to call this one method, and the constructor and `BootstrapScript` are changed to private.
  - The injection script will also be executed in the sub-frame, but the sub-frame does not have `chrome.webview`: the original text of the SDK remains unchanged, and is wrapped with a layer of `if (window.top === window)`; the distribution script also only takes effect in the top-level document.
- Call: Other threads are changed from `Dispatcher.Invoke` to `Dispatcher.BeginInvoke`, and delivery is made directly on the UI thread.
  - Calls with the same priority are executed according to FIFO, and the order within the same thread remains unchanged;
  - The task thread will no longer block, nor will it deadlock while the UI thread is waiting for tasks synchronously;
  - The UI thread delivers directly to ensure that the `releaseAll` issued in the host Closing can be delivered before the page is destroyed;
  - Delivery failure (for example, the page has been closed) is captured in the UI thread and warns at a limited frequency; when the bridge is released, `Invoke` is thrown synchronously with `InvalidOperationException`, consistent with the original contract.
- Status: `GetStatusAsync()` Execute `ExecuteScriptAsync`, wrap `window.__ysInputInject?.status()` with try/catch in the page, return `WebSdkStatus(RtcDataChannelState, GameDataStarted, Error)`, of which `IsReady => RtcDataChannelState == "open" && GameDataStarted == true` is returned.
- Error: Deleting `InvokeFailed` event. It now has no subscribers, and page disconnects are detected by status polling instead. The call error reported by the page is limited to warn.

Extension method:

- For capabilities that cannot be expressed by the keyboard and mouse interface, call `WebSdkInputBackend.Sdk.Invoke(方法名, 参数)` directly without changing the interface.
- Text input is not suitable for this issue, only add comments on `GlobalMethod.InputText`. The note states three points:
  - In the web version, writing to the local clipboard does not work on the cloud;
  - If necessary, you can change "Write to local clipboard" to `Sdk.Invoke("sendClipboard", text)`, or call `Sdk.Invoke("sendIme", text)` directly;
  - Neither method has been tested in practice.
- The relative movement and roller coefficients TODO in `WebSdkInputBackend` are retained and calibrated together during the P2 test.

Access: `WebPageRuntimeProvider` creates the backend, `GameRuntimeService` is responsible for `InputHub.Attach`. After landing, 5.7.5 and 5.9 of input-hub.md will be updated simultaneously.

### 7.6 Interface

A new "Yun Yuanshen Web Version" card is added to the homepage of Primary, which is only displayed at `IsRoot`:
- Instance name drop-down box, the data comes from `WebViewInstanceStore.List()`, and `IsRunning` is used to mark the running instance ("Name (Running)");
- Four buttons: Refresh, Start, Create (`PromptDialog` Enter name and verify), Delete (`ThemedMessageBox.QuestionAsync` Confirm twice).
- Disable startup and deletion while the instance is running. The running status is updated when you enter the homepage, start the instance 3 seconds later, and click refresh.

Primary's homepage: During the startup process of the screenshot maker (`GameRuntimeService.IsStarting`), the start button displays "Stop"; the stop button submits a stop request and is unbound after the startup is completed (it will be given up directly after the acquisition is completed and will no longer be bound).

Web version example:

- Display the complete BetterGI main interface, with the "Yun Yuanshen·{实例名}" tag in the title bar; hide the ordinary Banner, use a 16:9 frame that fills the content width, and display a real-time preview after entering the game and binding WGC.
- Yun Yuanshen's screen does not cover the global dark mask or block background; smaller titles and status text are used in the lower left corner, and only a small range of shadow is added to the text itself.
- Click "Enter Yuanyuanshen" in the Banner to open the original web page host that maintains 1920×1080 for login, queuing and direct operations; closing the host will end the instance.
- The web version prohibits the creation of independent `PictureInPictureWindow`; only its screenshot frame is reused to `WriteableBitmap` display link.
- The task is determined by the startup parameters: the screenshot is started by default (the real-time trigger works as usual), and the one-stop, configuration group, and task progress are triggered by the corresponding command line parameters.
- Shared configurations such as "Start Genshin Impact at the same time" will still be displayed and take effect according to the original logic, and the boundaries will be determined by subsequent UI design.
- Does not respond to any hotkeys, including global hotkeys and keyboard and mouse monitoring:
  - `HotKeyPageViewModel.IsHotKeyEnabled` is false in the web version instance, skip all `RegisterHotKey`; the hotkey page only displays the shared configuration;
  - Hotkey configuration is shared by all instances and can only be edited in Primary;
  - This also avoids the problem that global hotkeys in the same Session can only be registered by the instance started first.

## 8. Lifecycle, Ownership and DI

```text
启动（首页按钮 / TaskRunner.AcquireRuntimeAsync / 命令行 start）
  GameRuntimeService.StartAsync(ct)             切到 UI 线程；串行；已在运行时返回 true
    1. runtime = await provider.AcquireAsync(ct)    期间 IsStarting = true；返回 null 时整体返回 false
       获取期间收到停止请求（stopVersion 变化）：释放 runtime，返回 false，不绑定
    2. TaskContext.Instance().Bind(runtime)         由 Viewport 构建 SystemInfo，记录 DpiScale 快照
    3. InputHub.Attach(runtime.Input)
    4. dispatcher.Start(runtime, interval)          加载触发器，订阅 ViewportChanged，启动定时器
    5. 触发 Started                                  HomePageViewModel 显示遮罩；Win32 实例订阅 MouseKeyMonitor
    第 2~4 步任一步抛异常：回滚已完成的步骤，然后 runtime.Dispose()

停止（按钮 / Tick 发现 !IsAlive 或截图器停止 / 切换截图模式）
  GameRuntimeService.StopAsync()
    0. 等待 _startLock；停止请求之前排队的 StartAsync 跳过绑定
    1. TaskStopService.StopAll(RuntimeStopped)      只转发停止信号，各运行取消自己拥有的 CTS
    2. dispatcher.Stop()
    3. InputHub.ReleaseAll()，然后 Attach 未绑定后端     显式释放旧后端输入，再切换
    4. TaskContext.Instance().Bind(null)
    5. runtime.Dispose()
    6. 触发 Stopped                                  HomePageViewModel 隐藏遮罩，停止 Banner 预览，取消订阅
```

| Resources | Creator | Releaser |
| --- | --- | --- |
| `GameRuntime` | Provider | `GameRuntimeService.StopAsync` |
| `IGameCapture`、`IGameWindow` | Provider | `GameRuntime.Dispose` |
| `IInputBackend` | Provider | `InputHub` (when replaced) |
| `CloudWebHostWindow` | `WebPageRuntimeProvider` | User closed / `CloseGame`, exited the instance after closing |
| `WebView2InputBridge` | `CloudWebHostWindow` | When the host is closed |
| Instance name mutex | `InstanceBootstrap` | Process exit |

```csharp
services.AddSingleton<Win32RuntimeProvider>();
services.AddSingleton<IGameRuntimeProvider>(sp => sp.GetRequiredService<Win32RuntimeProvider>());
services.AddSingleton<IGameRuntimeProvider, WebPageRuntimeProvider>();
services.AddTransient<CloudWebHostWindow>();
services.AddSingleton<Func<CloudWebHostWindow>>(sp => () => sp.GetRequiredService<CloudWebHostWindow>());
services.AddSingleton<GameRuntimeService>();
services.AddSingleton<WebViewInstanceStore>();
services.AddSingleton<WebViewInstanceLauncher>();
```

`GameRuntimeService` Injection via constructor:
- `IEnumerable<IGameRuntimeProvider>`, press `InstanceType == WebView ? WebPage : Win32Window` to select;
- `InstanceBootstrap`、`TaskTriggerDispatcher`、`IConfigService`、`ILogger<GameRuntimeService>`。

`HomePageViewModel` will definitely be created at startup: in Primary, `ApplicationHostService` always navigates to the homepage first; the web version instance has no page, and `HandleWebViewActivation` takes it out directly from DI. So the mask is managed by it, and `GameRuntimeService` does not depend on any View.

## 9. TaskContext split

The number of uses is counted as `TaskContext.Instance().成员`.

| Members | Usage | Processing | Destination |
| --- | --- | --- | --- |
| `Init(IntPtr)` | 1 place (Dispatcher.Start) | Delete | `internal Bind(GameRuntime?)`, only called by `GameRuntimeService` |
| `IsInitialized { set; }` | Read 17 places / 16 files; write 1 place externally (HomePageViewModel.Stop) | Change to read-only | `=> Runtime is not null` |
| `GameHandle { set; }` | 34 / 24 | Changed to private set, compatible with retention | Recorded when Bind, retain the latest handle after unbinding (the same as before transformation); new code uses `Runtime.Window` |
| `DpiScale { set; }` | 27 / 22 | Change to private set | Record snapshot when Bind |
| `SystemInfo { set; }` | 119 / 64 | Changed to private set | Built by Viewport when Bind |
| `GetGenshinGameProcessNameList()` | 3 places, all in SystemControl | Move out | See 6.2 |
| `LinkedStartGenshinTime` | Write 1; the only read is in GameLoading.cs:80, which has been commented | Delete | This state is unreadable |
| `CurrentScriptProject` | Write 1 place, read 3 places (Http, Notification, HtmlMaskWindow) | Move out | `RunnerContext.CurrentScriptProject`, life cycle unchanged |
| `Config` | 296 / 120 | Persistent | Forwarding configuration only. Without Obsolete, avoid generating 296 warnings; P3 migration |
| `Instance()` | 506 / 173 | Reserved | Static Entry |

```csharp
public class TaskContext
{
    public static TaskContext Instance() { /* 不变 */ }

    /// <summary>当前运行环境。截图器未启动时为 null</summary>
    public GameRuntime? Runtime { get; private set; }

    public bool IsInitialized => Runtime is not null;

    /// <summary>最近一次绑定的窗口句柄，解绑后保留。兼容旧调用点，新代码请使用 Runtime.Window</summary>
    public IntPtr GameHandle { get; private set; }

    /// <summary>绑定时的快照。解绑后保留最后一次的值，与现状一致</summary>
    public float DpiScale { get; private set; }

    /// <summary>绑定时由 Viewport 构建。解绑后保留最后一次的值，与现状一致</summary>
    public ISystemInfo SystemInfo { get; private set; }

    /// <summary>只是转发 ConfigService.Config。新代码请注入 IConfigService</summary>
    public AllConfig Config => /* 不变 */;

    internal void Bind(GameRuntime? runtime)
    {
        if (runtime is not null)
        {
            var viewport = runtime.Window.Viewport;
            SystemInfo = new SystemInfo(viewport); // 分辨率不合规时抛异常，Runtime 保持不变
            DpiScale = viewport.DpiScale;
            GameHandle = runtime.Window.Handle;
        }

        Runtime = runtime;
    }
}
```

`ISystemInfo` Delete `GameProcess`, `GameProcessName`, `GameProcessId` simultaneously. There are a total of 5 uses of these three members, which were changed to `Window.IsAlive`, `Win32GameWindow` and `Window.ProcessId` respectively. The constructor of `SystemInfo` is changed to `SystemInfo(GameViewport)`, and the original minimization check is moved to `AttachTo`.

## 10. Call point modification

| Location | After Renovation | Period |
| --- | --- | --- |
| `HomePageViewModel` Start/stop/manual window selection | Call `GameRuntimeService`; mask and MouseKeyMonitor are processed in Started / Stopped; delete `_hWnd` and `OnUiTaskStartTick` (`UiTaskStartTickEvent` is only triggered in the comment code) | P1 |
| `ScriptService.StartGameTask`, `ArtifactOcrDialog` | Change to `App.GetService<GameRuntimeService>()` and call `StartAsync()`, no longer get the ViewModel in reverse. `StartGameTask` is a static method, and there is also `TaskRunner` that is directly new in the caller. It cannot be constructed and injected, and P3 will process it | P1 |
| `SystemControl.CloseGame()` | Reserved as static entry, forwarded to `GameRuntimeService.CloseGame()`. The call points (`ScriptService`:419, `OneDragonFlowViewModel`3) do not change, because `OneDragonFlowViewModel` will also be directly new by `TaskSettingsPageViewModel` and cannot be constructed and injected | P1 |
| `TaskTriggerDispatcher.Start` | `Start(GameRuntime, interval)`: Only responsible for loading triggers, subscribing to ViewportChanged, and starting timers; screenshotters and hooks are removed | P1 |
| `TaskTriggerDispatcher.Tick` | Check `Window.IsAlive` every frame; minimize and foreground judgment are changed to use members of `Window`; when `RequiresForeground == false`, all triggers are also executed when out of focus; the mask whitelist is changed to "the foreground belongs to this process or game process, or is Idle" | P1 |
| `TaskTriggerDispatcher.SyncMaskWindowPosition` / `GlobalGameCapture` | Change to `Window.Viewport` and `Runtime.Capture` respectively | P1 |
| `OverlayMetricsService`:411 | Use `Window.IsAlive` / `Window.ProcessId` | P1 |
| `SystemControl.ActivateWindow()` | Forwarded to `Runtime.Window.Activate()`, it will still throw "Please start BetterGI first" when it is not started | P1 |
| `SystemControl.IsGenshinImpactActive / Minimized` | Do not change, continue to press `TaskContext.GameHandle` to judge. During binding, the result is consistent with `Window`; after unbinding, `GameHandle` retains the old value, and the behavior of keyboard and mouse monitoring hotkeys is the same as before the transformation | — |
| `SystemControl.IsGenshinImpactActiveByProcess` | `RequiresForeground == false` Returns true, otherwise the original logic is maintained. Its 9 call points actually ask "Can I operate the game now?" | P1 |
| `SystemControl.StartFromLocalAsync` / `CloseGameProcesses` (implementation of original `CloseGame`) | Retained as L0 function, called by `Win32RuntimeProvider` | P1 |
| `TaskControl.CheckAndActivateGameWindow` | `RequiresForeground == false`, only called when minimized `Activate()` | P1 |
| `CommandLineOptions` / `InstanceContext` / `InstanceBootstrap` | Support `--instance-name`, get instance name mutex | P2 |
| `ConnectionOpenRequest` / `InstanceEndpoint` / `InstanceRequestHandler` / `InstanceService` | Register and display instance name, `webview.list` Sort by instance name | P2 |
| `KeyMouseMacroPlayer` | Change to `InputHub.Foreground`, and can also be played back in the web version (input-hub.md version 6) | P2 |
| `MaskWindow` / `HomePageViewModel` | The web version skips the local Genshin Impact registry setting check and installation directory reading | P2 |
| `SystemControl.RestartApplication`, `App.xaml.cs` Log ID | Bring instance name | P2 |
| `BetterGenshinImpact.csproj` | Set `ys-input-inject.js` to EmbeddedResource | P2 |
| `GlobalMethod.InputText` | Just add comments to explain the alternative to the web version (7.5) | P2 |
| `HotKeyPageViewModel` | No hotkeys are registered in the web version instance (secret) | P2 |
| `ApplicationHostService` | All instances create a MainWindow; the web version takes an additional `HandleWebViewActivation` (7.1) | P2 |
| `HomePage` | Primary's "Yun Yuanshen web version" card; web version's 1080P page preview Banner; start button changed `IsTriggerButtonChecked` (7.6) | P2 |

The following call points do not need to be changed:
- `MaskWindow` / `HtmlMaskWindow` positioning;
- `DpiHelper`, `AssertUtils.CheckGameResolution`, `LogScreenResolution` for each task;
- `KeyMouseHook`；
- `GameCaptureRegion` → `DesktopRegion` Click the link;
- Picture-in-picture positioning (Win32 instance only; web version does not create a picture-in-picture window).

They only use GameHandle to do geometric calculations. The web version of Handle is also a real top-level window, and WebView covers the client area, so the calculated results are consistent with Viewport. The coordinate conversion in the web version is just an arithmetic round trip between 0~65535 and screen pixels, and is not affected by multiple monitors.

## 11. Migration steps

P1: Pure refactor, Win32 only implementation, unchanged behavior except for the differences listed in 12.1.

1. Added new L2 types: `GameRuntimeKind`, `GameViewport`, `IGameWindow`, `GameRuntime`, `IGameRuntimeProvider`.
2. Added `Win32GameWindow` (including 6.1 hook adjustment), `Win32RuntimeProvider`, and `GameCaptureSettings`.
3. Add `GameRuntimeService` and complete DI registration. Home, `ScriptService`, `OneDragonFlowViewModel` call it instead.
4. Contract `TaskContext` and `ISystemInfo` as per Section 9.
5. Modify Dispatcher, `SystemControl`, `TaskControl` as per Section 10.
6. Compile and then return as per 13.1.

P1 implementation instructions:
- Steps 1~5 have been completed and the solution has been compiled and passed. Manual regression for 13.1 has not yet been performed.
- P1 only registered `Win32RuntimeProvider`. `GameRuntimeService` When the WebPage Provider corresponding to the WebView instance cannot be found, a warning will be logged and fall back to Win32, with the same behavior as before the transformation. This rollback is marked `TODO(P2)`, and P2 is deleted after registration `WebPageRuntimeProvider`.

P2: Web version.

1. Instance naming: `--instance-name` parameters, `InstanceName`, mutex, restart parameters, log identifier.
2. `WebViewInstanceStore`, `WebViewInstanceLauncher`, and Primary homepage card.
3. Press 7.5 to simplify the input and change the script to embed resources.
4. `CloudWebHostWindow`: Initialization, injection, readiness detection.
5. `WebPageGameWindow`, `WebPageRuntimeProvider`, and complete DI registration.
6. Web version instance interface (7.6).
7. Test according to 13.2, and calibrate the relative movement and roller coefficient.

P2 implementation instructions:
- Steps 1~6 have been completed, the solution compilation passed, and the unit test of command line parsing (`InstanceIpcProtocolTests`) passed. Manual testing and coefficient calibration of step 7 have not yet been performed.
- The Win32 fallback of P1 has been removed: when the corresponding Provider cannot be found, `GameRuntimeService` will throw an exception directly.
- Differences from the design (the text has been synchronized):
  - When a stop request is received during the acquisition, it will be given up directly after the acquisition is completed without binding (the original design is to bind and then unbind, which has the same effect, but the mask will not flash and the trigger will not be loaded). To end the wait immediately for the web version, just close the host window.
  - The bridge is delivered directly on the UI thread, and only other threads use `BeginInvoke` (7.5), otherwise `releaseAll` in Closing cannot deliver the page.
  - SDK injection outsourcing `if (window.top === window)`, distribution script only takes effect in top-level documents (7.5).
  - The web version instance without `start` parameter will also automatically open the host (7.1).
- Adjustments to the 7th edition (the text has been synchronized):
  - The web version instance restores MainWindow, and the title bar displays the instance Tag; the host no longer covers `Application.MainWindow`.
  - The host is moved outside the virtual screen by default to maintain 1920×1080 rendering. After entering the game, the homepage reuses the WGC/picture-in-picture frame update link to display the preview. Click the button to open the original host.
- Adjustments to the 5th edition (the text has been synchronized):
  - Screenshot changed from `GraphicsCaptureV2` to `GraphicsCapture` (7.3, 7.4).
  - The host is changed from "Lock 16:9, minimum 1280×720" to fixed 1920×1080 physical pixels in the client area, `ResizeMode="CanMinimize"`, and is re-locked after the DPI changes (7.2). Removed the use of `WindowAspectRatioBehavior`, the handling of `WS_MAXIMIZEBOX` and the cover-up of `StateChanged`.
  - The web version instance does not create a MainWindow, the host becomes `Application.MainWindow`, and the instance exits when it is closed; the command line task is driven by `ApplicationHostService.HandleWebViewActivation` (7.1, 7.2). The original "close with main window" tombstone has been removed.
  - Removed invisible web version interface changes: MainWindow badge (`MainWindowViewModel.IsWebViewInstance` / `InstanceName`), homepage hidden Win32 settings and "Waiting for Yun Yuanshen to be ready" prompt, hotkey page InfoBar.
  - There is no interface to restart the screenshot after the RTC is disconnected. You need to shut down the host and restart from the Primary (7.2).
- New files:
  - `GameTask/Runtime/WebPage/{WebPageGameWindow,WebPageRuntimeProvider}.cs`
  - `View/Windows/CloudWebHostWindow.xaml(.cs)`
  - `Service/Instance/{WebViewInstanceStore,WebViewInstanceLauncher}.cs`
  - `Model/CloudWebInstanceItem.cs`
- Delete file: `Core/Input/Backends/WebSdk/WebSdkChannel.cs`.
- Version 6 adjustments (aligned with feat/yys' goals, text synced):
  - The startup parameter `--name` is changed to `--instance-name`; the instance name is registered to the endpoint of the root instance (7.1).
  - Data directory changed from `WebView2Instances/<name>` to `WebView2Data/CloudGame/<name>` (7.1). The old directory will not be migrated, and the login status inside needs to be logged in again.
  - Address changed to fixed `https://ys.mihoyo.com/cloud/?autobegin=1`, deleted `CloudWebConfig` (7.2). `CloudWebConfig` fields that have been saved to `config.json` are ignored when reading.
  - Added WebView2 settings: disable zooming, turn off the status bar, and developer tools are only available under Debug (7.2).
  - Macro playback is changed to use InputHub; the web version skips local Genshin Impact settings check (Section 10).

P3: Gradual convergence.

- The new code is changed to inject `GameRuntimeService` and take dependencies from `GameRuntime`; `GlobalGameCapture` and `TaskContext.GameHandle` are gradually offline.
- The call point of `TaskContext.Config` is changed to inject `IConfigService`.
- `CurrentScriptProject` Change to pass in the permissions of the project when `EngineExtend.InitHost` creates Http / Notification / HtmlMask.

## 12. Behavioral changes

### 12.1 Win32 (after P1)

- The trigger frequency check (must be greater than 0) is advanced before obtaining the running environment. If the configuration is illegal, the game will not be started first.
- (P2) During the acquisition of the running environment (such as when starting the game in association) the start button on the homepage is displayed as "Stop". After clicking to submit a stop request, the game will still start, but the screenshotter will not bind. It turns out that during this period the button was displayed as "Start" and could not be aborted.
- After stopping, `InputHub` switch back to a Win32 backend with an unbound window: foreground input is still available, and background input only warns.
- When the foreground is another BetterGI instance, the mask of this instance will be hidden. It turns out that if the process name is "BetterGI", the top masks of multiple instances will be stacked together.
- WinEventHook only receives events from the game process, and the number of callbacks on the UI thread is significantly reduced.
- Tick check `IsAlive` every frame (originally only checked when out of focus or screenshotter stopped).
- The DPI value remains unchanged and is still the snapshot when binding.

### 12.2 Differences between web version and Win32

| Scene | Web version |
| --- | --- |
| Host is out of focus | Screenshots and all triggers work as usual, mask is hidden |
| Sleep / Delay in task | Do not check the foreground, do not grab focus; automatically restore when the host is minimized |
| `ActivateWindow()` | Only restore from minimized, without bringing to front |
| Screenshot mode | Fixed WGC (`GraphicsCapture`), ignore screenshot mode configuration |
| Screen size | The client area is fixed at 1920×1080 physical pixels and cannot be resized; the page is fixed at 100% rendering and does not follow the system scaling |
| Interface | Complete BetterGI main interface; the title Tag identifies the instance, and the home page Banner reuses the latest WGC frame to display the preview; does not create a small picture-in-picture window; close the web page host and exit the instance |
| Game exit determination | The host window is closed, or the RTC channel is not ready for about 3 seconds. After that, it only stops the screenshot maker and does not automatically refresh the page or rebind |
| Hotkeys | Does not respond to any hotkeys |
| Text input `inputText` | Not adapted, writing to the local clipboard is invalid for the cloud |
| Masked FPS metric | Does not reflect game framerate because the page is rendered in WebView2's own process |
| Local Genshin Impact settings check | Skip (registry checks such as brightness, sensitivity, minimap, etc., and installation directory reading). The game settings of the web version are saved in the cloud |
| Log in, queue, and enter the game | Click "Enter Yunyuan Shen" from the Banner to complete it in the original 1080P host; after binding, the in-game process is the same as Win32 |

## 13. Manual testing

### 13.1 Win32 Return (P1)

| # | Scene | Focus |
| --- | --- | --- |
| 1 | Game is running, start/stop screenshotter | Mask shows and hides, triggers are normal |
| 2 | The game is not running, turn on and off the associated startup separately | Start and bind the game when turned on; prompt "Genshin Impact window not found" when turned off |
| 3 | Manual window selection | Bind to selected window |
| 4 | Switch to screenshot mode during operation | Automatically restart and the new mode will take effect |
| 5 | Move and zoom the game window | Mask following |
| 6 | Close the game while running | The screenshot maker automatically stops |
| 7 | To remove the focus during the task, switch `RestoreFocusOnLostEnabled` separately | Take back the focus when it is turned on, pause and try again when it is turned off |
| 8 | Without manually starting the screenshot, run the scheduling group directly | `TaskRunner` Automatically start the screenshot, and the mask will display normally |
| 9 | "Close the game" after the dragon is over | The game is closed and the screenshot maker stops |
| 10 | Start the screenshotter in the desktop clone instance | The behavior is the same as before the transformation |

### 13.2 Web version (P2)

| # | Scene | Focus |
| --- | --- | --- |
| 1 | New instance names: illegal characters, reserved names, and existing names that differ only in upper and lower case | are all rejected and the reasons are given |
| 2 | Start instance "A" | Display the main interface with the "Yun Yuanshen · A" Tag; the Banner displays the waiting state during login/queuing, and a preview appears after entering the game and binding WGC; the page viewport is still 1920×1080; data is written `WebView2Data/CloudGame/A` |
| 3 | 100% and 150% zoomed monitors, and dragging the host between the two | The client area is always 1920×1080 physical pixels; the screenshot size and mask position are consistent with the screen, and the game screen is captured instead of a black screen |
| 4 | After reading the picture, click, move the keyboard, and rotate the perspective | The coordinates are accurate and the keys do not get stuck |
| 5 | The host is out of focus and completely blocked by other windows | The task continues and the screenshot does not freeze |
| 6 | Host minimization | The next Sleep of the task automatically restores the window |
| 7 | Close the host window while the task is running | There are no stuck keys, and the instance process exits |
| 8 | Run instances "A", "B" and Primary at the same time | Log in to different accounts, and tasks, masks, and inputs will not interfere with each other |
| 9 | Start "A" again when instance "A" is running | Primary disables the start button; when manually started from the command line, it prompts that it is already running |
| 10 | Restart through the settings page in instance "A" | After restarting, it is still "A", and the login status is retained |
| 11 | Delete the non-running instance "B" | After the second confirmation, the directory is deleted and no longer appears in the list |
| 12 | Pressing a hotkey while the web instance's host window is in the foreground | The web instance is unresponsive; Primary's hotkeys work as usual |
| 13 | The RTC is disconnected during operation (for example, the network is disconnected or the machine is kicked after hanging up for a long time) | The screenshot maker will stop after about 3 seconds, and the page will remain as it is without automatic refresh |
| 14 | Use the command line to start the web version instance and come with one-stop/configuration group parameters | Automatically bind after entering the game and perform corresponding tasks |
| 15 | Press Ctrl + scroll wheel, Ctrl + +/-, F12 in the host | The page does not zoom; the Release build cannot open the developer tools |
| 17 | Open the host under 100% and 150% zoom respectively, and drag between two monitors with different zooms; check in the developer tools under Debug `devicePixelRatio`, `innerWidth` | are always 1 and 1920, and the page layout is the same as 100%; the login box can be entered using the keyboard; the drop-down box is in the correct position after moving the window |
| 16 | Running the configuration group and AutoBoss macro route containing keyboard and mouse scripts in the web version | The input falls to the page, and the desktop front window cannot receive the keys |

## 14. Decision Record

| Issue | Decision | Reason |
| --- | --- | --- |
| Naming | `GameRuntime` / `IGameWindow` / `GameViewport` / `IGameRuntimeProvider` / `GameRuntimeService`, realizing naming by carrier | Session, Host, Instance, and Launcher in the warehouse have been occupied; naming by carrier can cover Windows Yuanyuanshin |
| The granularity of the running environment | Win32Window and WebPage | The binding methods of local Genshin Impact and Windows Cloud Genshin Impact are the same |
| Should GameRuntime use classes or interfaces | sealed composite classes | The differences are all in Provider and IGameWindow |
| Provider startup interface | Only one `AcquireAsync` is reserved | The "start if not found" strategy belongs to each environment, and the orchestration layer does not need to branch by environment |
| Web version window | `WebPageGameWindow` Inherited `Win32GameWindow` | The host is the real top-level window. Geometry, front desk, and hooks can all be reused, and only three members are overwritten |
| WinEventHook | Subscribe by game process, remove the SKIPOWN flag | One implementation is applicable to both environments, and no longer receives system-wide events |
| Start which thread to execute | Unified switch to the UI thread | Both the host window and WinEventHook rely on the message loop, and `TaskRunner` may start the screenshotter from the background thread |
| How to choose the running environment | Determined by the instance type | The web version must run in an independent instance |
| Multiple instances | Run multiple processes by instance name, each process has a running environment | Process-level singleton is naturally isolated; `WebView2InputBridge` needs to be in the same process as WebView2 |
| Instance name storage | One directory for each instance, no index file | The data directory itself is the only source of instance names, and there will be no inconsistency |
| Mutex with the same name | Named mutex, no IPC | Does not depend on whether the Primary is online, and no need to change the protocol |
| Screenshot method | The web version has a fixed WGC (`GraphicsCapture`), determined by the Provider | The maintainer specifies WGC instead of V2; the screenshot mode configuration is shared by all instances and cannot be modified by the web version instance |
| Host size | Client area fixed at 1920×1080 physical pixels | Confirmed by the maintainer; image recognition works directly at 1080P, no scaling required |
| Page scaling | Fixed `RasterizationScale = 1`, does not follow the system; no WPF `WebView2` control is used for this, directly hosted `CoreWebView2Controller` | Maintainer request; WPF control does not expose the Controller. It can also be done by using `ZoomFactor = 1/DPI` to offset, but there will be rounding errors in the scaling, and it will not affect the right-click menu, scroll bars, etc.; private fields taken by reflection will become invalid with the SDK upgrade |
| Web version interface | Displays the complete main interface and instance tag; the host renders in the background, and the Banner displays a thumbnail preview, and the instance is still exited when the host is closed | The main interface is responsible for configuration and status, and the original 1080P host is responsible for login, operation, screenshots, and input |
| Screen cropping | No cropping, agree that the WebView fills the client area | Reuse the client area cropping of the existing WGC, and the old call points that only do geometric calculations do not need to be changed |
| Defocus strategy | Statement by `IGameWindow.RequiresForeground` | Whether to rely on the foreground is a property of the input channel, not a property of the task |
| WebSdk backend | The backend serves as a channel, script injection and status query are integrated into the bridge | The number of files is reduced from 5 to 4, and the host only needs to call one method |
| SDK call delivery | `BeginInvoke` Non-blocking | The call itself is fire-and-forget; FIFO guarantees order and avoids deadlock |
| How to detect page disconnection | Status polling, delete `InvokeFailed` event | This event has no subscribers; polling can also cover the situation where there is no input for a long time |
| Static entry | Reserved, changed to read-only forwarding | 500+ call points, one-time migration is risky |
| TaskContext.DpiScale | Binding snapshot | Consistent with status quo |
| Input backend ownership | Handed to InputHub; Attach an unbound backend when stopped | Follow InputHub's "replace and release" rule |
| Host window ownership | Held by Provider, GameRuntime does not close it | Stopping the screenshotter should not close the game |
| Page address | Fixed `https://ys.mihoyo.com/cloud/?autobegin=1`, no configuration provided | The maintainer requires alignment with feat/yys; automatically starts the game, and the configuration file is shared by all instances |
| Instance name parameters and data directory | `--instance-name`, `WebView2Data/CloudGame/<name>` | The maintainer requires alignment with feat/yys |
| Instance name registration | Write the endpoint of the root instance, but the root will not be judged | The name is visible to Primary; the judgment is given to the mutex to avoid being mistakenly rejected when restarting within the application |
| Macro playback | Go `InputHub.Foreground`, no distinction between backends | Maintainer requirements; Macro playback is a simulated operation of the game |
| Hotkeys for web version instances | All unresponsive | Confirmed by maintainer; avoid cross-instance conflicts of global hotkeys |
| Occlusion and background underclocking | Disabled through browser parameters | Underclocking will affect automation: WGC will get old frames, and the SDK's key timing will be stretched |
| RTC disconnection | Only stop the screenshot maker and state it in the code comments | Confirmed by the maintainer; automatic reconnection involves page status, which will not be done in this issue |
| Text input | Add comments only | This function may not be used |

## 15. Remaining matters

All issues to be confirmed in version 2 have been implemented, and the conclusions can be found in Section 14. The remaining one will be arranged separately by the maintainer and will not be handled by this design:

- Configuration sharing: All instances read and write the same `User/config.json`, there is no cross-process lock, and what is written later will overwrite what is written first. This situation is more likely to occur when multiple web version instances are running at the same time.
  - 2026-10-31 [Instance, Account and Route CD Overall Design Section 7](instance-account-model.md#7-配置)Conclusion: There is only one copy of the general configuration, which remains weakly consistent and is not split by instance or account. Settings that need to be differentiated by account are expressed in Pulonia plans and settings schemes; the only thing saved by instance is the current account of the instance of Pulonia.
