# BetterGI input layer InputHub design

> Status: Implemented (version 6, Win32 + WebSdk input layer; handles not implemented) · 2026-09-30

Changes in version 6: Macro playback (`KeyMouseMacroPlayer`) is removed from the L0 whitelist and changed to `InputHub.Foreground`. It can also be played back in the web version instance. See 5.1 and Section 8.

Version 5 changes: Web hosting has been implemented by [GameRuntime Design](game-runtime.md), and the WebSdk backend has been streamlined.
- `WebSdkChannel` merged into `WebSdkInputBackend`, the backend also serves as the channel.
- `WebView2InputBridge` only retains the `InstallAsync` entry, adds `GetStatusAsync`, and deletes `InvokeFailed`.
- SDK embeds resources instead.
- The backend is changed to `GameRuntimeService` Attach when binding the running environment, and no longer passes `TaskContext.Init`.
- Relevant paragraphs (3, 5.1, 5.2, 5.7, 5.9, 9.3) have been synchronized.

## 1. Background

BetterGI needs to simulate operations on three platforms:

| Platform | Available outputs |
| --- | --- |
| Windows Genshin Impact | a. SendInput frontend, b. PostMessage backend, c. Handle (only reserved for this issue) |
| Windows Yuanyuanshen | a, b, c (c is reserved for this issue only) |
| Yunyuanshen web version | d. JS SDK, the interface is consistent with the keyboard and mouse |

On the Windows platform, the foreground and backend are always used at the same time, and there is no scenario where the entire system switches from the foreground to the backend. What needs to be switched as a whole are the three sets of outputs (a, b), c, and d.

Current situation (`main`): The business code directly calls `Simulation.SendInput` and `TaskContext.PostMessageSimulator`. There is no unified entrance, so it is impossible to switch to the handle or web page as a whole.

This design is based on `main`. Take only one thing from the `feat/yys` branch: the page injection script `ys-input-inject.js`, which is d’s JS SDK. The C# side calls to the SDK are re-implemented according to this design.

## 2. Goals and non-goals

Target:

- Define a unified input interface based on Windows Genshin Impact keyboard and mouse operations.
- Supports overall switching of three sets of outputs (a, b) / c / d.
- Keep the writing method of "mixed use of foreground and background in the same task".
- The levels are completely separated: the new entrances `InputHub` and `Simulation` are reduced to the original layer, and the business code is no longer directly referenced.
- This issue implements two backends, Win32 and WebSdk; Gamepad only reserves classes and interfaces and does not implement them.

Non-target:

- Web version host: WebView2 window that hosts the Yuanyuanshen page, page life cycle, and screenshots. This design only stipulates how the host accesses the input layer (5.7.5).
- The overall abstraction of the game running environment. `TaskContext` maintains the form of `main`, and the input layer only relies on the window handle.
- Full implementation of the controller: driver, mapping table, perspective calibration.
- Coordinate conversion between 1080P and game area. This part remains in the `Region` system and does not enter the input layer.
- Transformation of `ys-input-inject.js` itself.

## 3. Terminology

| Terminology | Meaning |
| --- | --- |
| Backend | A set of outputs that can be switched as a whole: `Win32` (a,b), `WebSdk` (d), `Gamepad` (c) |
| Channel | The frontend and backend inside the backend. Only the Win32 backend is different, the other two backends are the same instance |
| Original layer | Classes that directly call system APIs, drivers or SDKs without being aware of backend switching |
| Host | The WebView2 window that hosts the Yuanyuanshen web page, responsible for injecting the SDK and connecting to the WebSdk backend |

Correspondence between platform and backend:

| Platform | Backend | Who accesses |
| --- | --- | --- |
| Windows Genshin Impact / Windows Genshin Impact | Win32 (default), Gamepad (reserved) | `Win32RuntimeProvider` Create, `GameRuntimeService` Attach |
| Yunyuanshen web version | WebSdk | `WebPageRuntimeProvider` Create, `GameRuntimeService` Attach |

## 4. Before transformation

### 4.1 Level

```text
业务调用   Task / Trigger / JS 脚本 / Region 点击 / BvPage / Music / AutoFishing
             │                                  │
             │  每个调用点自己选择走哪条路，也常绕过映射层直接调用原始实现
             ├──────────────────────────────────┐
动作映射   InputSimulatorExtension            PostMessageSimulatorExtension
             │                                  │
原始实现   Simulation.SendInput               TaskContext.PostMessageSimulator
           Fischless.InputSimulator           PostMessageSimulator
             │                                  │
系统接口   SendInput                          PostMessage(hWnd)
```

### 4.2 Class diagram

```mermaid
classDiagram
    direction TB

    class Simulation {
        <<static>>
        +InputSimulator SendInput
        +MouseEventSimulator MouseEvent
        +PostMessage(IntPtr hWnd) PostMessageSimulator
        +ReleaseAllKey()
        +IsKeyDown(VK key) bool
    }

    class IInputSimulator {
        <<interface>>
        +IKeyboardSimulator Keyboard
        +IMouseSimulator Mouse
    }
    class InputSimulator

    class IKeyboardSimulator {
        <<interface>>
        +IMouseSimulator Mouse
        +KeyDown(VK key)
        +KeyDown(bool isExtendedKey, VK key)
        +KeyUp(VK key)
        +KeyPress(VK key)
        +TextEntry(string text)
        +ModifiedKeyStroke(...)
        +Sleep(int ms)
    }

    class IMouseSimulator {
        <<interface>>
        +IKeyboardSimulator Keyboard
        +MoveMouseBy(int dx, int dy)
        +MoveMouseTo(double absX, double absY)
        +LeftButtonDown()
        +LeftButtonClick()
        +RightButtonClick()
        +MiddleButtonClick()
        +XButtonClick(int id)
        +VerticalScroll(int clicks)
        +Sleep(int ms)
    }

    class PostMessageSimulator {
        -IntPtr _hWnd
        +KeyDown(VK key)
        +KeyPress(VK key)
        +KeyDownBackground(VK key)
        +KeyPressBackground(VK key)
        +LongKeyPress(VK key)
        +LeftButtonClick()
        +LeftButtonClickBackground()
        +RightButtonClick()
        +Sleep(int ms)
    }

    class TaskContext {
        +IntPtr GameHandle
        +PostMessageSimulator PostMessageSimulator
        +Init(IntPtr hWnd)
    }

    class InputSimulatorExtension {
        <<static>>
        +SimulateAction(InputSimulator self, GIActions action, KeyType type) void
    }

    class PostMessageSimulatorExtension {
        <<static>>
        +SimulateAction(PostMessageSimulator self, GIActions action, KeyType type) PostMessageSimulator
        +SimulateActionBackground(PostMessageSimulator self, GIActions action, KeyType type) PostMessageSimulator
    }

    class SimulateKeyHelper {
        <<static>>
        +ToActionKey(GIActions action) KeyId
    }

    class DesktopRegion {
        -IMouseSimulator mouse
        +DesktopRegionClick(int x, int y, int w, int h)
        +DesktopRegionClick(double cx, double cy)
    }

    class GameCaptureRegion {
        +GameRegion1080PPosClick(double cx, double cy)
        +GameRegionClick(posFunc)
    }

    class GlobalMethod {
        <<static>>
        +KeyPress(string key)
        +MoveMouseBy(int x, int y)
        +Click(int x, int y)
    }

    class ScriptPostMessage {
        -PostMessageSimulator _postMessageSimulator
        +KeyPress(string key)
        +Click()
    }

    class BvPage {
        +IKeyboardSimulator Keyboard
        +IMouseSimulator Mouse
    }

    IInputSimulator <|.. InputSimulator
    InputSimulator --> IKeyboardSimulator
    InputSimulator --> IMouseSimulator
    Simulation --> InputSimulator
    Simulation ..> PostMessageSimulator : 创建
    TaskContext --> PostMessageSimulator
    InputSimulatorExtension ..> InputSimulator
    InputSimulatorExtension ..> SimulateKeyHelper
    PostMessageSimulatorExtension ..> PostMessageSimulator
    PostMessageSimulatorExtension ..> SimulateKeyHelper
    DesktopRegion --> IMouseSimulator : 构造时缓存
    DesktopRegion ..> Simulation : 静态方法直接调用
    GameCaptureRegion ..> DesktopRegion
    GlobalMethod ..> Simulation
    GlobalMethod ..> GameCaptureRegion
    ScriptPostMessage --> PostMessageSimulator : 构造时缓存
    BvPage ..> Simulation
```

Note: `ScriptPostMessage` is `Core.Script.Dependence.Simulator.PostMessage`, which is also `new PostMessage()` in JS.

### 4.3 Question

1. There is no unified entrance. Foreground or background, the calling point directly selects the original class, and cannot be switched to the handle or web page as a whole.
2. I wrote two copies of the action mapping, but the behavior is inconsistent: the foreground supports the middle button and side button, and the background silently ignores it; the foreground `SimulateAction` returns `void`, and the background returns itself.
3. Win32 details leaked: Extended key judgment is scattered in extension methods, `GlobalMethod`, Music and macro playback; whether to send WM_ACTIVATE depends on the caller to choose the `*Background` variant.
4. `ReleaseAllKey` depends on `GetAsyncKeyState` and can only overwrite SendInput. Keys pressed through PostMessage cannot be released.
5. `DesktopRegion`, `AutoSkipTrigger`, and JS `PostMessage` all cache input instances in fields. Once the backend can be switched, these references will expire.
6. Known defects: `MouseSideButton2` and JS’s `VK_XBUTTON2` both send `XButton(0x0001)`; the lParam scan code of `PostMessageSimulator` is hard-coded as `0x1E`.

## 5. After transformation

### 5.1 Hierarchy and dependency rules

```text
L4 业务层    Task / Trigger / JS 脚本 / Region / BvPage / Music / AutoFishing
               │ 只依赖 L3 InputHub 和 L2 接口
L3 入口层    InputHub
               │ Backend / Foreground / Background / Attach / ReleaseAll
L2 抽象层    IInputBackend -> IInputChannel -> IKeyboardInput / IMouseInput
               │ InputChannelBase：按下状态、默认动作映射、warn 限频
L1 后端层    Win32InputBackend     Foreground: SendInputChannel   Background: PostMessageChannel
             WebSdkInputBackend    Foreground = Background = 自身（后端兼任通道）
             GamepadInputBackend   Foreground = Background: GamepadChannel（预留）
               │
L0 原始层    Simulation / Fischless.WindowsInput / PostMessageSimulator
             IWebInputBridge <- WebView2InputBridge -> ys-input-inject.js（页面内）
             手柄驱动（预留，本期不定义）

接入         IGameRuntimeProvider 创建后端 -> GameRuntimeService 绑定时 InputHub.Attach(runtime.Input)
             停止时 InputHub.Attach(new Win32InputBackend(IntPtr.Zero))
```

rule:

- Only the upper layer is allowed to depend on the lower layer. L4 can only see L3 and L2.
- L0 is only referenced by L1. Whitelist:
  - `RelativeMouseMessageHandler`: Forward the user's real mouse displacement on the root instance to the desktop of the desktop clone. This is not a simulation operation of the game and should not follow the backend switch.
- Macro playback (`KeyMouseMacroPlayer`) is a simulated operation of the game, and goes through `InputHub.Foreground` like other business codes, without distinguishing between backends. It turns out that it is in the whitelist as "Win32 Keyboard and Mouse Replay". In the web version instance, the keystrokes will be sent to the desktop foreground. Version 6 has been removed from the whitelist.
- Namespace: `BetterGenshinImpact.Core.Input`, backend is placed in `Core/Input/Backends/{Win32,WebSdk,Gamepad}`.

### 5.2 Class diagram

```mermaid
classDiagram
    direction TB

    class TaskContext {
        +IntPtr GameHandle
        +Init(IntPtr hWnd)
    }

    class InputHub {
        <<static>>
        +IInputBackend Backend
        +IInputChannel Foreground
        +IInputChannel Background
        +Attach(IInputBackend backend)
        +ReleaseAll()
    }

    class IInputBackend {
        <<interface>>
        +InputBackendKind Kind
        +IInputChannel Foreground
        +IInputChannel Background
        +ReleaseAll()
        +Dispose()
    }

    class IInputChannel {
        <<interface>>
        +IKeyboardInput Keyboard
        +IMouseInput Mouse
        +SimulateAction(GIActions action, KeyType type) IInputChannel
        +IsKeyDown(VK key) bool
        +Sleep(int ms) IInputChannel
        +ReleaseAll()
    }

    class IKeyboardInput {
        <<interface>>
        +KeyDown(VK key) IKeyboardInput
        +KeyUp(VK key) IKeyboardInput
        +KeyPress(VK key) IKeyboardInput
        +Sleep(int ms) IKeyboardInput
    }

    class IMouseInput {
        <<interface>>
        +MoveMouseBy(int dx, int dy) IMouseInput
        +MoveMouseTo(double absX, double absY) IMouseInput
        +LeftButtonDown() IMouseInput
        +LeftButtonUp() IMouseInput
        +LeftButtonClick() IMouseInput
        +RightButtonDownUpClick() IMouseInput
        +MiddleButtonDownUpClick() IMouseInput
        +XButtonDownUpClick(int id) IMouseInput
        +VerticalScroll(int clicks) IMouseInput
        +Sleep(int ms) IMouseInput
    }

    class InputChannelBase {
        <<abstract>>
        -HashSet~VK~ _pressed
        +SimulateAction(GIActions action, KeyType type) IInputChannel
        +IsKeyDown(VK key) bool
        +ReleaseAll()
        #OnKeyDown(VK key)*
        #OnKeyUp(VK key)*
        #OnKeyPress(VK key)
        #OnMouseButton(InputMouseButton button, bool down)*
        #OnMouseClick(InputMouseButton button)
        #OnMoveBy(int dx, int dy)*
        #OnMoveTo(double absX, double absY)*
        #OnScroll(int clicks)*
        #WarnUnsupported(string operation)
    }

    class Win32InputBackend {
        +Win32InputBackend(IntPtr hWnd)
    }
    class WebSdkInputBackend {
        +IWebInputBridge Sdk
        +WebSdkInputBackend(IWebInputBridge sdk, Func~RECT~ canvasRect)
        -double RelativeMoveScaleX
        -double RelativeMoveScaleY
    }
    class GamepadInputBackend {
        <<reserved>>
    }

    class SendInputChannel
    class PostMessageChannel {
        -IntPtr _hWnd
        -Point _pointer
    }
    class GamepadChannel {
        <<reserved>>
    }

    class IWebInputBridge {
        <<interface>>
        +Invoke(string method, params object[] args)
    }
    class WebView2InputBridge {
        +InstallAsync(CoreWebView2 core)$ Task~WebView2InputBridge~
        +GetStatusAsync() Task~WebSdkStatus~
    }
    class WebKeyCodes {
        <<static>>
        +TryGetCode(VK vk, out string code) bool
    }
    class YsInputInject {
        <<JavaScript>>
        +keyDown(code)
        +keyUp(code)
        +tapKey(code, holdMs)
        +setAbsPosition(x, y)
        +mouseMove(dx, dy)
        +mouseDown(button)
        +mouseUp(button)
        +click(button, holdMs)
        +scroll(delta)
        +releaseAll()
        +setDefaults(partial)
    }

    class Simulation {
        <<static>>
    }
    class PostMessageSimulator {
        +MakeKeyLParam(VK vk, bool keyUp) nint
        +Activate()
    }
    class SimulateKeyHelper {
        <<static>>
    }

    GameRuntimeService ..> InputHub : 绑定运行环境时 Attach 后端
    InputHub --> IInputBackend : 持有当前后端
    IInputBackend --> IInputChannel : Foreground / Background
    IInputChannel --> IKeyboardInput
    IInputChannel --> IMouseInput

    IInputBackend <|.. Win32InputBackend
    IInputBackend <|.. WebSdkInputBackend
    IInputBackend <|.. GamepadInputBackend

    IInputChannel <|.. InputChannelBase
    IKeyboardInput <|.. InputChannelBase
    IMouseInput <|.. InputChannelBase
    InputChannelBase <|-- SendInputChannel
    InputChannelBase <|-- PostMessageChannel
    InputChannelBase <|-- WebSdkInputBackend : 后端兼任通道
    InputChannelBase <|-- GamepadChannel
    InputChannelBase ..> SimulateKeyHelper : 默认动作映射

    Win32InputBackend *-- SendInputChannel : Foreground
    Win32InputBackend *-- PostMessageChannel : Background
    GamepadInputBackend *-- GamepadChannel : 前后台同一实例

    SendInputChannel ..> Simulation : L0
    PostMessageChannel --> PostMessageSimulator : L0
    WebSdkInputBackend --> IWebInputBridge : L0
    WebSdkInputBackend ..> WebKeyCodes
    IWebInputBridge <|.. WebView2InputBridge
    WebView2InputBridge ..> YsInputInject : PostWebMessageAsJson
```

Note:
- `XxxButtonDownUpClick` in `IMouseInput` is the abbreviation in the class diagram. It is actually `Down` / `Up` / `Click` three methods with the same names as Fischless.
- `<<reserved>>` indicates that only reserved implementations are available in this period, see 5.8.
- `YsInputInject` is `ys-input-inject.js` exposed on the page and `window.__ysInputInject`. Only the functions used in this design are listed in the figure.

### 5.3 Interface definition

```csharp
namespace BetterGenshinImpact.Core.Input;

public enum InputBackendKind { Win32, WebSdk, Gamepad }

public interface IInputBackend : IDisposable
{
    InputBackendKind Kind { get; }
    IInputChannel Foreground { get; }
    IInputChannel Background { get; }   // WebSdk / Gamepad：与 Foreground 是同一实例
    void ReleaseAll();
}

public interface IInputChannel
{
    IKeyboardInput Keyboard { get; }
    IMouseInput Mouse { get; }
    IInputChannel SimulateAction(GIActions action, KeyType type = KeyType.KeyPress);
    bool IsKeyDown(User32.VK key);      // 含鼠标键 VK_LBUTTON 等
    IInputChannel Sleep(int ms);
    void ReleaseAll();
}

public interface IKeyboardInput
{
    IKeyboardInput KeyDown(User32.VK key);
    IKeyboardInput KeyUp(User32.VK key);
    IKeyboardInput KeyPress(User32.VK key);
    IKeyboardInput Sleep(int ms);
}

public interface IMouseInput
{
    IMouseInput MoveMouseBy(int dx, int dy);
    IMouseInput MoveMouseTo(double absX, double absY);   // 与 Fischless 相同：桌面绝对坐标，0~65535 归一化
    IMouseInput LeftButtonDown();
    IMouseInput LeftButtonUp();
    IMouseInput LeftButtonClick();
    IMouseInput RightButtonDown();
    IMouseInput RightButtonUp();
    IMouseInput RightButtonClick();
    IMouseInput MiddleButtonDown();
    IMouseInput MiddleButtonUp();
    IMouseInput MiddleButtonClick();
    IMouseInput XButtonDown(int buttonId);
    IMouseInput XButtonUp(int buttonId);
    IMouseInput XButtonClick(int buttonId);
    IMouseInput VerticalScroll(int scrollAmountInClicks);
    IMouseInput Sleep(int ms);
}

public static class InputHub
{
    // 未 Attach 时：未绑定窗口的 Win32 后端，前台可用，后台 warn
    private static volatile IInputBackend _backend = new Win32InputBackend(IntPtr.Zero);

    public static IInputBackend Backend => _backend;
    public static IInputChannel Foreground => _backend.Foreground;
    public static IInputChannel Background => _backend.Background;

    /// <summary>替换当前后端并 Dispose 旧后端；停止流程负责在替换前显式 ReleaseAll</summary>
    public static void Attach(IInputBackend backend);

    public static void ReleaseAll() => _backend.ReleaseAll();
}
```

Interface method names inherit from Fischless and existing extension methods. When migrating, you only need to change the calling object, and the method name does not need to be changed.

The following Fischless members are not included in the new interface, and the C# side has searched and confirmed that there are no business calls: extended key overloading `KeyDown(bool?, VK)`, etc. (handled internally by the channel instead), `TextEntry`, `ModifiedKeyStroke`, `*DoubleClick`, `HorizontalScroll`, `MoveMouseToPositionOnVirtualDesktop`, and mutual jumps between `Keyboard` and `Mouse`.

### 5.4 InputChannelBase

- A class that simultaneously implements `IInputChannel`, `IKeyboardInput`, `IMouseInput`, `Keyboard` and `Mouse` all returns `this`. Among the three interfaces, `Sleep` is implemented using explicit interfaces.
- Pressed state: lock maintenance `HashSet<VK>`, the mouse button is recorded as `VK_LBUTTON`, etc. `ReleaseAll` Press this record and lift it up one by one (failure of a single key will not affect other keys), `IsKeyDown` This record will also be checked by default.
- Mouse button VK: `Keyboard.KeyDown/KeyUp/KeyPress` Press the corresponding mouse button when receiving `VK_LBUTTON`, `VK_RBUTTON`, `VK_MBUTTON`, `VK_XBUTTON1`, `VK_XBUTTON2`. The string keys of `GlobalMethod` and `Avatar` therefore no longer judge mouse keys respectively.
- Default `SimulateAction`: `GIActions` gets `KeyId` via `SimulateKeyHelper.ToActionKey`, and then falls to the atomic operation of keyboard or mouse. The logic of the existing two sets of extension methods is merged here, and side key 2 is changed to `XButton2`.
- `OnKeyPress` / `OnMouseClick` The default implementation is `Down` + `Up`. Subclasses can override to maintain their respective timings: SendInput sends press and lift in one call; PostMessage sends WM_CHAR with a click interval of 100 ms; WebSdk hands the page press and hold.
- `KeyType.Hold` means press, wait for 1000 ms, and lift, which is consistent with the existing one.
- Call `WarnUnsupported(operation)` when an unsupported operation is encountered, and then return `this` directly. Warn will only be issued once in 10 seconds for the same operation.
- The mouse button enumeration is named `InputMouseButton { Left, Right, Middle, X1, X2 }` to avoid duplicate names with WPF’s `System.Windows.Input.MouseButton` and Fischless’s `MouseButton`.

### 5.5 Win32 Channel Behavior

| Operations | SendInputChannel (frontend) | PostMessageChannel (backend) |
| --- | --- | --- |
| Keyboard | Packaging `Simulation.SendInput.Keyboard`. The extended flags are judged according to the real keyboard (L0's `ExtendedKeys`): arrow keys, Insert / Delete / Home / End / PageUp / PageDown, right Ctrl / right Alt, small keyboard `/`, NumLock, Break, PrintScreen, left and right Win, menu keys have extended flags; left Alt, left Ctrl, generally referred to Alt / Ctrl and other keys do not. Not using Fischless's `IsExtendedKey`, which counts left Alt and generic Alt/Ctrl as extended keys, see Section 8 | Wrapping `PostMessageSimulator`. When the game is not in the foreground, WM_ACTIVATE is reissued first; lParam is calculated as 5.6 |
| `SimulateAction` | Default implementation | Default implementation |
| `IsKeyDown` | Overwritten to `GetAsyncKeyState`, consistent with current situation | Press record |
| `MoveMouseBy` | Send as is | warn |
| `MoveMouseTo` | Send as is (0~65535) | Converted to client area coordinates, recorded as lParam for subsequent clicks, without moving the real cursor |
| Left click/right click | Send as is | PostMessage; if `MoveMouseTo` has not been called, it will be used (16,16) |
| Middle button / Side button / Scroll wheel | Send as is | warn |
| `ReleaseAll` | Press the record to lift, then use `Simulation.ReleaseAllKey()` to get the bottom | Press the record to send WM_KEYUP / WM_*BUTTONUP |

When `hWnd` is `IntPtr.Zero` (not Attach), all operations on the background channel are warned.

`Region.BackgroundClick` You need to borrow the real cursor. This type of combination operation is completed by combining two external channels (moving the cursor in the foreground and clicking in the background), and does not enter `PostMessageChannel`.

### 5.6 PostMessage keyboard lParam correction

Current situation: The lParam of all keys are hard-coded as `0x1E0001` (pressed) and `0xC01E0001` (raised), that is, the scan code is fixed to `0x1E` (A key).

After correction:

```text
scan       = MapVirtualKey(vk, MAPVK_VK_TO_VSC) & 0xFF
WM_KEYDOWN = 1 | (scan << 16)                           // 重复次数 1
WM_CHAR    = 1 | (scan << 16)
WM_KEYUP   = 1 | (scan << 16) | (1 << 30) | (1 << 31)   // 之前为按下 + 状态转换
```

- Changed to L0: `PostMessageSimulator` Added `MakeKeyLParam(VK vk, bool keyUp)`, replacing all hard-coded constants.
- The extended key bit (bit 24) is set by `ExtendedKeys`, which is the same as the extended flag rule of the foreground channel: `WM_KEYDOWN = ... | (1 << 24)` (when the key is extended).
- Only change lParam. The wParam of `WM_CHAR` is still a VK value instead of a character code and will not change this time. Mouse messages are not affected.

### 5.7 WebSdk backend

#### 5.7.1 Composition

| Layer | File | Description |
| --- | --- | --- |
| L1 | `Core/Input/Backends/WebSdk/WebSdkInputBackend.cs` | The backend serves as the channel (inherits `InputChannelBase`), and both front and backends return themselves; translate channel operations into SDK function calls |
| L1 | `Core/Input/Backends/WebSdk/WebKeyCodes.cs` | Mapping table from `VK` to `KeyboardEvent.code`, the content is taken from `feat/yys`’s `ToCode` |
| L0 | `Core/Input/Backends/WebSdk/IWebInputBridge.cs` | Universal calling interface: `Invoke(method, args)` |
| L0 | `Core/Input/Backends/WebSdk/WebView2InputBridge.cs` | WebView2 implementation: inject SDK and page-side distribution script, delivery call, query SDK status |
| L0 | `Resources/JavaScript/ys-input-inject.js` | Copied as-is from `feat/yys`, csproj set to `EmbeddedResource`, read-injected by `InstallAsync` |

How the SDK works: The script gets the `ClientCore` module inside the Yuanyuanshen page through webpack, directly calls its keyboard and mouse methods, and sends it to the cloud through the RTC data channel. It does not dispatch DOM events and does not require Pointer Lock. The SDK itself saves the pointer position (`setAbsPosition`), and mouse buttons and relative movements use this position by default.

#### 5.7.2 Calling protocol

There is only one general method on the C# side: call any function on `window.__ysInputInject` by function name.

```csharp
public interface IWebInputBridge
{
    /// <summary>
    /// 调用页面 SDK window.__ysInputInject[method](...args)。
    /// 不等待执行结果，页面侧按到达顺序串行执行；失败通过实现类的事件回报。
    /// 可选参数请直接省略，不要传 null：JSON 的 null 不会触发 JS 的参数默认值。
    /// </summary>
    void Invoke(string method, params object[] args);
}
```

Message format:

```text
C# -> 页面   { "channel": "bgi.input", "method": "tapKey", "args": ["KeyF"] }
页面 -> C#   { "channel": "bgi.input.error", "method": "tapKey", "error": "rtc data channel is not open: closed" }   // 只在失败时发送
```

Page side distribution script (`WebView2InputBridge.BootstrapScript`):

```js
(() => {
  if (window.__bgiInputBridge) return;
  window.__bgiInputBridge = true;
  let queue = Promise.resolve();
  window.chrome.webview.addEventListener("message", ({ data }) => {
    if (!data || data.channel !== "bgi.input") return;
    const { method, args = [] } = data;
    // 串行执行：tapKey、click 等是异步函数，并发执行会打乱按键顺序
    queue = queue
      .then(() => {
        const sdk = window.__ysInputInject;
        if (!sdk || !Object.hasOwn(sdk, method) || typeof sdk[method] !== "function") {
          throw new Error(`unknown sdk method: ${method}`);
        }
        return sdk[method](...args);
      })
      .catch(e => window.chrome.webview.postMessage({
        channel: "bgi.input.error", method, error: String(e?.message ?? e)
      }));
  });
})();
```

`WebView2InputBridge`：

- Entry: `static Task<WebView2InputBridge> InstallAsync(CoreWebView2 core)`, called in the UI thread and before the first navigation. It injects the SDK embedded in the resource (outsourced `if (window.top === window)`, only executed in the top-level document) and the distribution script, and then returns the bridge. The constructor and dispatch script are private.
- `Invoke`: Serialized into the above JSON, call `PostWebMessageAsJson` without waiting for page execution. Direct delivery on the UI thread, other threads use `Dispatcher.BeginInvoke` (same priority FIFO, task thread does not block). If the delivery fails, the frequency is limited to warn; when the bridge is released, `InvalidOperationException` is thrown simultaneously.
- `GetStatusAsync()`: Execute `window.__ysInputInject?.status()` in the page (exceptions are converted into error fields), and return `WebSdkStatus(RtcDataChannelState, GameDataStarted, Error)`. `IsReady` means that the RTC is open and the game has been entered. The host polls once every second to determine readiness and disconnection.
- Frequent warning logs will be generated after receiving `bgi.input.error`. The original `InvokeFailed` event had no subscribers and was deleted. The page disconnection was discovered by status polling instead.

flexibility:

- When adding or adjusting SDK functions, the C# bridge and distribution scripts do not need to be modified.
- `WebSdkInputBackend.Sdk` Externally exposed bridge. If you encounter needs that cannot be expressed by the keyboard and mouse interface, you can directly call other functions of the SDK, such as `sendIme` (text input), `setDefaults` (adjust the holding time), `look`:

  ```csharp
  if (InputHub.Backend is WebSdkInputBackend web)
  {
      web.Sdk.Invoke("setDefaults", new { keyHoldMs = 80 });
  }
  ```

#### 5.7.3 Operation mapping

| Channel operation | SDK call | Description |
| --- | --- | --- |
| `KeyDown(vk)` | `keyDown(code)` | `code` mapped by `WebKeyCodes`, key outside the table warn |
| `KeyUp(vk)` | `keyUp(code)` | |
| `KeyPress(vk)` | `tapKey(code)` | Press and hold the SDK’s `keyHoldMs`, default 60 ms |
| `MoveMouseBy(dx, dy)` | `mouseMove(dx * sx, dy * sy)` | The position uses the current position of the SDK; `sx` and `sy` are the deviation coefficients, see 5.7.4 |
| `MoveMouseTo(absX, absY)` | `setAbsPosition(x, y)`, then `mouseMove(0, 0)` | `x`, `y` are 0~1 in the screen |
| Left / Right / Middle key Down, Up | `mouseDown(button)` / `mouseUp(button)` | `button` is `"left"`, `"right"`, `"middle"` |
| Left / Right / Middle Click | `click(button)` | Press and hold duration using SDK’s `clickHoldMs`, default 35 ms |
| Side keys | Not called, warn | SDK not supported |
| `VerticalScroll(n)` | `scroll(n * 120)` | The direction and step length have not been measured, see 5.7.4 |
| `ReleaseAll()` | `releaseAll()` | Clear local press records at the same time |
| `SimulateAction` | Default implementation | Operations falling above |
| `IsKeyDown` | No call | Check local press records |

#### 5.7.4 Implementation Points

```csharp
// 第 5 版起并入 WebSdkInputBackend : InputChannelBase, IInputBackend，下面的内容不变
internal sealed class WebSdkChannel(IWebInputBridge sdk, Func<RECT> canvasRect) : InputChannelBase
{
    // TODO(云原神网页版)：鼠标相对移动的偏差值尚未实测，暂按 1:1 透传。
    // dx/dy 原样作为 ClientCore.mouseMove 的 rel 参数发送，与桌面端 SendInput 的相对位移是否等价尚未验证。
    // 调用方传入前通常已乘过 TaskContext.DpiScale，标定时需要一并考虑。
    // 实测后只调整这两个系数，不要在业务代码里补偿。
    private const double RelativeMoveScaleX = 1.0;
    private const double RelativeMoveScaleY = 1.0;

    protected override void OnKeyDown(User32.VK vk) => InvokeKey("keyDown", vk);
    protected override void OnKeyUp(User32.VK vk) => InvokeKey("keyUp", vk);
    protected override void OnKeyPress(User32.VK vk) => InvokeKey("tapKey", vk);

    protected override void OnMoveBy(int dx, int dy) =>
        sdk.Invoke("mouseMove", dx * RelativeMoveScaleX, dy * RelativeMoveScaleY);

    protected override void OnMoveTo(double absX, double absY)
    {
        var (x, y) = ToCanvas(absX, absY, canvasRect());
        sdk.Invoke("setAbsPosition", x, y);   // 位置由 SDK 保存，后续按键和相对移动都使用它
        sdk.Invoke("mouseMove", 0, 0);
    }

    // TODO(云原神网页版)：滚轮的方向和步长尚未实测，暂按 Windows 的 120/格 透传。
    protected override void OnScroll(int clicks) => sdk.Invoke("scroll", clicks * 120);

    // OnMouseButton / OnMouseClick / ReleaseAll 略，按 5.7.3 映射

    private void InvokeKey(string method, User32.VK vk)
    {
        if (WebKeyCodes.TryGetCode(vk, out var code)) sdk.Invoke(method, code);
        else WarnUnsupported($"按键 {vk}");
    }
}
```

- Coordinates: `MoveMouseTo` What is received is the desktop coordinates 0~65535. First press `PrimaryScreen.WorkingArea` to convert to physical pixels (consistent with the normalization method of `DesktopRegion`), then normalize relative to `canvasRect()` and truncate to 0~1. `canvasRect` Provided by the host, it is the physical pixel rectangle of the game screen on the screen, which should be consistent with the screenshot area. 1080P conversion is still done by the `Region` system, just like the desktop version.
- Timing: `Invoke` The page has not been executed yet when returning. The page is executed serially, `tapKey` / `click` will be pressed and held in the page for a period of time, and subsequent instructions are queued to wait. When accessing a picture after pressing a button, the delay should take into account the holding time on the page.
- Exception: Keys and side keys outside the mapping table are ignored after warning. SDK execution failure (such as the RTC data channel is not opened) is reported by the page, and the bridge frequency limiter displays a warn. When the bridge is released, `Invoke` is thrown directly to `InvalidOperationException`, and `ReleaseAll` will swallow this exception.

#### 5.7.5 Host access (implemented by GameRuntime)

The host is `CloudWebHostWindow`, and access is implemented by [game-runtime.md](game-runtime.md) Section 7. The input layer does not depend on other implementations of the host:

1. `CloudWebHostWindow` Calls `bridge = await WebView2InputBridge.InstallAsync(core)` after CoreWebView2 is initialized and before the first navigation.
2. `WebPageRuntimeProvider` Create `new WebSdkInputBackend(host.Bridge, () => window.Viewport.ScreenRect)` after the game is ready, and the screen area is consistent with the screenshot area.
3. `GameRuntimeService` 绑定时调用 `InputHub.Attach(runtime.Input)`。
4. When the page is disconnected, it is discovered by the host polling `GetStatusAsync()` that the screenshot maker stops and does not automatically reconnect.
5. `WebPageGameWindow` calls `InputHub.ReleaseAll()` when the host is Closing; Closing is triggered on the UI thread, and `releaseAll` will be delivered directly.

#### 5.7.6 SDK known issues

The `getLocationFromCode` of `ys-input-inject.js` treats all codes ending with `Left` / `Right` as left and right modifier keys, and the `location` of `ArrowLeft`, `ArrowRight`, `BracketLeft`, `BracketRight` will be 1 or 2, not 0. According to the non-target agreement, the script will not be changed this time. Whether it affects cloud recognition needs to be tested in practice.

### 5.8 Reserved backend: Gamepad

`GamepadInputBackend` + `GamepadChannel` This issue only builds classes and does not implement:

- Implement L2 interface, `Foreground` and `Background` return the same channel instance.
- All operations go to `WarnUnsupported("手柄后端未实现")` and return to `this`. `ReleaseAll` and `Dispose` are empty implementations.
- It is not created anywhere in this issue, and there are no configuration items.

Conventions to be followed during implementation (positions have been reserved at the interface level and will not be done in this issue): Overwrite `SimulateAction` to directly map GIActions to controller input; reverse the key position configuration of the keyboard keys and map them to GIActions; `MoveMouseBy` is mapped to the right joystick, which is a blocking call; both the original mouse button and `MoveMouseTo` are warned and then ignored. The reason for the last one is that the coordinate click consists of two steps: "move + left click". If you only ignore movement, the left click will be mapped to a normal attack.

### 5.9 Life cycle and switching

```text
进程启动
   └─ InputHub 持有 Win32InputBackend(IntPtr.Zero)      // 前台可用，后台 warn

GameRuntimeService 绑定运行环境（见 game-runtime.md 第 8 节）
   ├─ Win32：   InputHub.Attach(new Win32InputBackend(hWnd))
   └─ 网页版：  InputHub.Attach(new WebSdkInputBackend(bridge, () => window.Viewport.ScreenRect))

GameRuntimeService 解绑运行环境
   ├─ InputHub.ReleaseAll()
   └─ InputHub.Attach(new Win32InputBackend(IntPtr.Zero))

InputHub.Attach(backend)
   1. 替换当前后端
   2. 旧后端 Dispose()
```

- Switching between: (a,b), c, d is `Attach` a new backend without setting up another `Switch`. Only called when no tasks are running.
- Ownership: `InputHub` Holds the current backend, releases the old backend when replacing. External resources such as bridges are held by the creator (host), and the backend's `Dispose` does not release them.
- When not attached: Corresponds to the current situation. Now `Simulation.SendInput` is available at any time, while `PostMessageSimulator` was null before `Init`; after the transformation, the frontend is still available, and the background warns, and the null reference exception is no longer thrown.
- Reference rules: Channel references can be held within a single task. Objects that survive across tasks cannot be cached and must be fetched from `InputHub` each time, including static fields, DI singletons, Region trees, and Triggers.
- Thread: Use `volatile` plus `Interlocked.Exchange` for backend reference, and press the status to lock.
- Multiple instances: Each BetterGI process has its own copy of `InputHub` status and does not affect each other.

## 6. Comparison of calling methods

| Scene | Before renovation | After renovation |
| --- | --- | --- |
| Foreground action | `Simulation.SendInput.SimulateAction(GIActions.Jump)` | `InputHub.Foreground.SimulateAction(GIActions.Jump)` |
| Long press at the front desk | `Simulation.SendInput.SimulateAction(GIActions.ElementalSkill, KeyType.Hold)` | `InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.Hold)` |
| Front desk button | `Simulation.SendInput.Keyboard.KeyPress(VK.VK_ESCAPE)` | `InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE)` |
| Extension keys | `Simulation.SendInput.Keyboard.KeyDown(false, VK.VK_CONTROL)` | `InputHub.Foreground.Keyboard.KeyDown(VK.VK_CONTROL)` |
| Perspective | `Simulation.SendInput.Mouse.MoveMouseBy(dx, 0)` | `InputHub.Foreground.Mouse.MoveMouseBy(dx, 0)` |
| Desktop absolute positioning | `Simulation.SendInput.Mouse.MoveMouseTo(x, y).LeftButtonClick()` | `InputHub.Foreground.Mouse.MoveMouseTo(x, y).LeftButtonClick()` |
| Keyboard jumps to mouse | `Simulation.SendInput.Keyboard.Mouse.MiddleButtonClick()` | `InputHub.Foreground.Mouse.MiddleButtonClick()` |
| Key status | `Simulation.IsKeyDown(vk)` | `InputHub.Foreground.IsKeyDown(vk)` |
| Background action | `TaskContext.Instance().PostMessageSimulator.SimulateAction(GIActions.OpenMap)` | `InputHub.Background.SimulateAction(GIActions.OpenMap)` |
| Background action (activated) | `_postMessageSimulator.SimulateActionBackground(GIActions.PickUpOrInteract)` | `InputHub.Background.SimulateAction(GIActions.PickUpOrInteract)` |
|Background button (activation) | `_postMessageSimulator.KeyPressBackground(VK.VK_SPACE)` | `InputHub.Background.Keyboard.KeyPress(VK.VK_SPACE)` |
| Background click | `TaskContext.Instance().PostMessageSimulator.LeftButtonClickBackground()` | `InputHub.Background.Mouse.LeftButtonClick()` |
| Mixed use of front and backend | `PostMessageSimulator.SimulateAction(MoveLeft, KeyDown)` plus `SendInput.Mouse.MiddleButtonClick()` | `InputHub.Background.SimulateAction(MoveLeft, KeyDown)` plus `InputHub.Foreground.Mouse.MiddleButtonClick()` |
| Release | `Simulation.ReleaseAllKey()` | `InputHub.ReleaseAll()` |
| 1080P click | `GameCaptureRegion.GameRegion1080PPosClick(x, y)` | Unchanged; internal `DesktopRegion` changed to `InputHub.Foreground.Mouse` |
| JS script | `keyPress("VK_E")`, `new PostMessage().KeyPress("VK_E")` | The script remains unchanged; `GlobalMethod` goes to Foreground, JS `PostMessage` goes to Background |
| JS `BvPage` | `page.Keyboard` type is `IKeyboardSimulator`, `page.Mouse` type is `IMouseSimulator` | Replaced with `IKeyboardInput`, `IMouseInput` respectively, pointing to `InputHub.Foreground`; common methods have the same name, see Section 8 for uncollected members |

In the web version, `Foreground` and `Background` are the same channel. There is no need to change the writing method of the above table. The background call will automatically fall to the SDK.

## 7. Migration steps

Based on `main`, the entry is directly replaced and forwarding is not retained.

1. Added `Core/Input`: L3, L2, Win32 backend, WebSdk backend (all files of 5.7.1), and Gamepad reserved classes. Copy `ys-input-inject.js` from `feat/yys` and set it to `PreserveNewest` in csproj. `Microsoft.Web.WebView2` has already been referenced on `main` and no new dependencies are added.
2. Modify the infrastructure from bottom to top:

   | Location | Change of law |
   | --- | --- |
   | `PostMessageSimulator` | Press 5.6 to correct the keyboard lParam |
   | `TaskContext` | `Init(hWnd)` Change `PostMessageSimulator = Simulation.PostMessage(GameHandle)` to `InputHub.Attach(new Win32InputBackend(hWnd))` and delete the `PostMessageSimulator` attribute. Signature unchanged |
   | `DesktopRegion` | Remove `IMouseSimulator` fields and construction parameters, and replace static and instance methods with `InputHub.Foreground.Mouse` |
   | `Region.BackgroundClick` | Move the real cursor in the foreground, click in the background, and then move it back to the original position |
   | `GlobalMethod` | Go to `InputHub.Foreground`, remove the extended key branch, and fix `VK_XBUTTON2`. `InputText` Add annotations, content below |
   | JS `PostMessage` host | Get `InputHub.Background` every time it is called, remove the cache during construction |
   | `BvFlow` service, `BvPage` | Go to `InputHub.Foreground`; `BvPage.Keyboard` / `Mouse` directly change to the new interface type |
   | Music | The two transports wrap `InputHub.Foreground` / `Background` respectively, and are taken each time they are called |
   | AutoFishing | Construct injection changed from `IInputSimulator` to `IInputChannel`; `FakeInputSimulator` in single test was changed to `FakeInputChannel` |
   | `AutoSkipTrigger` | Remove the `_postMessageSimulator` field and get `InputHub.Background` every time it is called |
   | `MouseKeyMonitor` | Long press Space / F burst timer changed from `Simulation.PostMessage(_hWnd)` to `InputHub.Background` |
   | `ClickExtension`, `BvSimpleOperation.FindFAndPress`, `GridScroller`, `AutoArtifactSalvageTask.OpenInventory` | The parameter and return value types are replaced by `IInputChannel` / `IKeyboardInput` / `IMouseInput` |
   | Cache the field of `Simulation.SendInput` | `private readonly InputSimulator input = Simulation.SendInput;` to attribute `private IInputChannel input => InputHub.Foreground;`, and take the current channel for each access |

   `InputText`'s comments:

   ```csharp
   // 通过剪贴板 + Ctrl+V 输入文字，只面向键鼠后端。
   // 手柄场景用不到文字输入，这里不做手柄适配；将来如果需要，请单独实现，不要依赖 Ctrl 的映射。
   ```

3. Replace business call points in batches with regular expressions (the number is the number of text matches, including definitions and comments, and is only for estimating workload):

   | Find | Replace | Divisor |
   | --- | --- | --- |
   | `Simulation.SendInput.SimulateAction(` | `InputHub.Foreground.SimulateAction(` | 318 |
   | `Simulation.SendInput.Keyboard.Mouse.` | `InputHub.Foreground.Mouse.` | A small amount |
   | `Simulation.SendInput.Keyboard.` | `InputHub.Foreground.Keyboard.` | 105 |
   | `Simulation.SendInput.Mouse.` | `InputHub.Foreground.Mouse.` | 208 |
   | `Simulation.IsKeyDown(` | `InputHub.Foreground.IsKeyDown(` | 3 |
   | `TaskContext.Instance().PostMessageSimulator.SimulateAction(` | `InputHub.Background.SimulateAction(` | 20 |
   | `TaskContext.Instance().PostMessageSimulator.Key(Press\|Down\|Up)Background(` | `InputHub.Background.Keyboard.Key$1(` | 27 |
   | `Simulation.ReleaseAllKey()` | `InputHub.ReleaseAll()` | 37 |

   Calls that hold `PostMessageSimulator` through local variables or fields require manual modification, such as most calls for `AutoSkipTrigger`. Extension key reloading `KeyDown(false, vk)` will cause compilation failure after replacement. Please change it to single parameter according to Section 6.

4. Delete the `InputSimulatorExtension`, `PostMessageSimulatorExtension` and `DesktopRegion(IMouseSimulator)` constructors. `Simulation` Reserved, used as L0.
5. Keep the hierarchy (optional): Add a source code scanning single test, requiring `Simulation`, `PostMessageSimulator`, `Fischless.WindowsInput` to only appear in `Core/Input/Backends/Win32/**` and whitelist files.

Implementation results: Steps 1~4 have been completed, but step 5 has not been done. In the business code, only whitelist files and comments are left for types `Simulation`, `PostMessageSimulator`, and `Fischless.WindowsInput`. There is an unused `using Fischless.WindowsInput;` in `OverrideController` and `KeyBindingTextBox`, which has nothing to do with analog input and has not been changed.

## 8. Behavior changes under Windows

- The background channel automatically reissues WM_ACTIVATE when the game is not in the foreground. Previously only the `*Background` variant was issued.
- `InputHub.ReleaseAll()` will additionally release keys pressed via PostMessage.
- When the background channel encounters the middle button, side button, movement, and scroll wheel, it is changed from silent ignore to warn (limited frequency).
- The return value of frontend `SimulateAction` is changed from `void` to the channel itself, which is source code compatible.
- Fixed the issue where side button 2 actually sends `XButton1`.
- The lParam scan code of PostMessage keyboard message is changed to key calculation, which was previously fixed to `0x1E`.
- `DesktopRegion(IMouseSimulator)` Constructor removed. Parameter-less constructs and `(w, h)` constructs in JS are not affected.
- JS visible `BvPage.Keyboard` / `Mouse` is replaced by a new interface, and the script can use fewer members: extended key overloading, `TextEntry`, `ModifiedKeyStroke`, `*DoubleClick`, `HorizontalScroll`, and mutual jump between keyboard and mouse. Acceptance confirmed.
- The front-end extension flag is changed to be judged based on the real keyboard. It turns out there are two inconsistent sets of rules, each half wrong:
  - The keys in the `SimulateAction`, `GlobalMethod`, Music and `IsExtendedKey` lists do not have the extension flag. Left Alt is therefore correct, arrow keys, Insert, etc. may be recognized as keypad keys.
  - Other directly sent call points (pickup key, secret realm movement key, `Avatar.KeyDown(string)`, etc.) are automatically judged by Fischless. Arrow keys etc. are therefore correct, left Alt, generally Alt/Ctrl will be recognized as right Alt/right Ctrl.

  Now both paths use `ExtendedKeys`, and the behavior is consistent with the real keyboard. Among the default key positions, only the left Alt of "calling out the mouse" is in the original list. It goes to `SimulateAction` without any extension flags before and after, so there is no change in the default configuration; only users who have changed it to the above keys will be affected.
- The background PostMessage key message sets the 24th bit of lParam for the extended key, which was always 0 before.
- The keyboard interface handles mouse button presses when receiving a mouse button VK. `TaskControl.TrySuspend` All pressed keys will be released when paused, and the mouse keys held down by the user will now be released; previously, invalid keyboard messages were sent to the mouse keys.
- `InputHub.Attach` Do not perform global key release; rollback after runtime environment stop or binding failure will be explicit `ReleaseAll` before replacing the backend.
- (Version 6) Macro playback changed `InputHub.Foreground`:
  - Extension flag changed to `ExtendedKeys`. Originally, the keys in the `IsExtendedKey` list were forced to not have the extension flag, and the other keys also did not have it, which is equivalent to not having all the keys; now the arrow keys, Insert, etc. have the extension flag, but the left Alt still does not. Only recorded macros containing these expanded keys are affected.
  - Side keys are still ignored, consistent with the original.

## 9. Manual testing

### 9.1 PostMessage scanning code correction

Only affects keyboard messages sent via PostMessage, the mouse is not affected. Run each of the following on Windows Genshin Impact and Windows Genshin Impact, because the Genshin Impact client handles key messages differently from the local client.

| # | Scene | Covered keys | Focus |
| --- | --- | --- | --- |
| 1 | Automatic plot (`AutoSkipTrigger`), tested when background running is turned on and off, and when the game window is not in the foreground | Space, interaction keys (default F or customized), W, S | Dialogue can be advanced; "Select the first option", "Random option" and the default strategy can be selected; Interaction keys can be triggered when there are no bubbles |
| 2 | Automatic performance, select PostMessage background as input mode | 21 keys used in the performance | Every note is correct, no sound is missed; there are no stuck keys after the end |
| 3 | Receive the Dust Song Pot reward (`GoToSereniteaPotTask`) | M, W / A / S, press and release, X, Esc | The map can be opened; press and hold to move to stop; run at least one cave with movement adjustment |
| 4 | Receive mail, experience points, travel notes, and go to the Adventurers Association | Esc, F1, F4 | The interface can be opened and closed normally |
| 5 | Dialogue options (`ChooseTalkOptionTask`) | Space | Dialogue can advance |
| 6 | Custom key position: Bind "Open Map" to Tab, F area key, a symbol key (such as `;`), and then run item 3 | Non-letter keys | It can be triggered in the background. Previously, the scan code was fixed to the A key, and non-letter keys were most likely to expose differences |
| 7 | JS script `new PostMessage()` | `KeyPress`, `KeyDown` → sleep → `KeyUp` | Single click and long press both take effect, and the key will not get stuck after releasing |

### 9.2 Other Behavior Changes (Windows)

| # | Scene | Focus |
| --- | --- | --- |
| 1 | Switch to other windows when running the Chenge Pot task | The background button will still take effect after reissuing WM_ACTIVATE and will not steal the focus |
| 2 | JS script stops the script directly after `new PostMessage().KeyDown("VK_W")` | The character stops moving and confirms that `ReleaseAll` releases the key pressed by PostMessage |
| 3 | Bind an action to mouse side button 2, and then use `keyPress("VK_XBUTTON2")` to test again | The game received side button 2, not side button 1 |
| 4 | JS script calls `Keyboard.KeyPress`, `Mouse.LeftButtonClick`, `Mouse.MoveMouseBy` of `BvPage` | The behavior is the same as before the transformation |
| 5 | Enable the "long press Space/F Burst" macro, long press Space and F in the game | Burst is normal, release and stop |
| 6 | Extension flags: ① Bind the pickup key to the arrow keys or Insert to run automatic pickup; ② Bind the "forward move" to the arrow keys to run a path tracing; ③ Default left Alt to call out the mouse task (such as a one-stop task that requires clicking on the interface); ④ Scripts `keyPress("VK_LEFT")` and `new PostMessage().KeyPress("VK_LEFT")` | The game recognizes the corresponding keys instead of the small keyboard keys or right Alt |
| 7 | Use the shortcut key to pause the task while it is running, and hold down the left mouse button during the pause | The left button is released after the pause, and the task continues normally after resuming |
| 8 | Play back a keyboard and mouse macro containing WASD, left Alt, direction keys and camera rotation | The same as before the transformation; the direction keys are recognized as direction keys instead of keypad keys |

### 9.3 Yunyuanshen web version (after host access)

| # | Scene | Focus |
| --- | --- | --- |
| 1 | Keyboard: WASD move, space, F, Esc, numeric keys to cut people, Shift sprint, direction keys | The response is correct, the keys do not get stuck after releasing; the direction keys also verify the `location` problem of 5.7.6 |
| 2 | Viewing angle: `moveMouseBy(500, 0)`, or run a path tracing that relies on `CameraRotateTask`, and compare the rotated angle with the desktop | Used to calibrate `RelativeMoveScaleX` / `RelativeMoveScaleY` |
| 3 | Coordinate click: `GameRegion1080PPosClick` Click the interface button, such as Paimon menu item, backpack grid | Click position is accurate |
| 4 | Scroll wheel: scrolling in the backpack and store list | The direction and step length are consistent with the desktop version, used to confirm the 5.7.4 scroll wheel TODO |
| 5 | Original backend call: automatic plot, Chensong Pot task | fell to SDK via `Background` channel, the behavior is consistent with the frontend call |
| 6 | Send input after disconnecting from the network or refreshing the page | There is an SDK error in the log (frequency limiter); after about 3 seconds, the host determines that it is disconnected and the screenshot maker stops |
| 7 | Side key | Only warn, without interrupting the task |
| 8 | Macro playback: keyboard and mouse scripts, JS `keyMouseScript.run`, and AutoBoss macro routes in the configuration group | The input falls on the page, and the desktop front window does not receive any keystrokes |

## 10. Decision Record

| Issue | Decision | Reason |
| --- | --- | --- |
| Switch unit | Backend: (a,b) / c / d; frontend and backend are channels inside the backend | Win32's frontend and backend are always used at the same time |
| Entrance | New categories `InputHub`, `Simulation` downgraded to L0 | Levels completely separated |
| Old entrance | Direct replacement without forwarding | Avoid misrepresentation, such as `SendInput.SimulateAction` actually accessing the handle or web page |
| Migration Baseline | `main` | `feat/yys` Only JS SDK available |
| Running environment | No running environment abstraction is introduced, `TaskContext` maintains the form of `main`; the input layer only relies on the window handle, and the web version is accessed by the host | The overall running environment design has not yet been aligned |
| Switching method | `InputHub.Attach(IInputBackend)`, do not set `Switch(kind)` | Each backend has different construction parameters (handle, bridge), it is easiest to directly pass the instance |
| Coordinates | `MoveMouseTo` retains the absolute coordinates of the desktop; 1080P conversion remains in `Region` system | The keyboard and mouse layer does not sense the game resolution, and the input will also be used outside the game |
| Unsupported operations | Ignore after warn (frequency limit) and no exception will be thrown | All backends are unified |
| Method name | Inherit Fischless and existing extension method names | Migrate only the calling object |
| Unused entry names | `GameInput`, `Simulation.Foreground`, `VirtualInput`, `SimInput`, etc. | `GameInput` has the same name as the Microsoft GDK API; `Simulation.Foreground` will cause the original layer and the abstract layer to be squeezed into the same class |
| JS visible types of `BvPage` | Directly replaced by new interfaces | Accepting fewer available members on the script side |
| PostMessage scan code | Fixed together this time | The scan code written to `0x1E` is a clear defect |
| Extension flag | Based on the real keyboard judgment (`ExtendedKeys`), the front-end SendInput is shared with the background PostMessage | The original "never" and Fischless automatic judgment are each half wrong: the former makes the wrong direction keys, etc., and the latter makes the wrong left Alt |
| `InputCaps` | Delete | Warn for unsupported operations, no caller needs query capability |
| Handle | Only reserved classes and interfaces, no implementation | This issue only implements Win32 and WebSdk |
| The original mouse button on the handle | Ignore after warn | Otherwise the coordinate click of "move + left button" will become a basic attack |
| `InputText` | No controller adaptation, add a note to remind | This scene has nothing to do with the controller |
| SDK calling protocol | Universal `Invoke(method, args)`, page-side serial distribution | C# and distribution scripts do not change with the increase or decrease of SDK functions; special needs can directly call other SDK functions |
| Web version pointer position | Saved by SDK (`setAbsPosition`), C# does not maintain it repeatedly | SDK keys and relative movements use it by default |
| Press and hold duration | Use SDK default value (`keyHoldMs` 60 ms, `clickHoldMs` 35 ms), adjust by `setDefaults` if necessary | Do not repeat definition on C# side |
| Web version relative movement, scroll wheel | Reserved coefficient, temporarily 1:1 transparent transmission, add TODO comments | Not yet tested |

## 11. To be confirmed

1. Text input in the web version. `GlobalMethod.InputText` Use the local clipboard and Ctrl+V to implement it. Whether the cloud can get the local clipboard has not been verified. The SDK provides `sendIme`, which can be called through `WebSdkInputBackend.Sdk.Invoke("sendIme", text)` without changing the interface. Should I go this route for the web version in `InputText`?
