# Keyboard and mouse monitoring and hotkey reconstruction

> Status: Version 1, pending confirmation · 2026-11-04 · Associations: [InputHub Design](input-hub.md), [Remove TaskContext](task-context-removal.md), [Key Macro](key-macro.md), [Suspended Window](guide-window.md)

## 1. Conclusion

- **Hooks have only one owner. ** Added `GlobalInputMonitor` (DI singleton), which is the only place in the process where keyboard and mouse low-level hooks are installed. It installs and uninstalls hooks by subscription count, runs on a dedicated thread, outputs a uniform `InputEvent`, and has injection markers, auto-repeat markers and physical modifier keys in the event.
- **There is only one registration entry for hotkeys. ** Added `HotkeyService` (DI singleton), which registers global hotkeys and keyboard and mouse monitoring, checks conflicts, performs gate control (game front desk, chat interface), and dispatches actions. `HotKeySettingModel` Only retain the display responsibility of the shortcut page.
- **There is only one copy of the key rules. ** Added `HotKeyRules`, which is used by input controls, hotkey services, key macros, and task plans to determine whether a certain key can be used for a certain hotkey type.
- **Business modules subscribe individually. **Recording, long press F/space burst, JS `KeyMouseHook`, automatic performance and play. Subscribe `GlobalInputMonitor` when needed, unsubscribe when used up. `MouseKeyMonitor`, `KeyboardHook`, `MouseHook`, `GlobalKeyMouseRecord` deleted.
- **Keyboard and mouse monitoring supports key combinations. ** Supports `Ctrl / Shift / Alt / Win + 键盘键`, and `修饰键 + 鼠标侧键`. The modifier key status is based on the physical key recorded by the hook.
- **`HotKeyTextBox` Transformation. ** The control determines the rules according to `HotKeyTypeEnum` instead of the Chinese name; receives preview events in the handledEventsToo method; unpacks `ImeProcessed` and other packaging keys and closes the input method; displays reasons for non-compliant keys; PageUp and PageDown are displayed and saved according to the canonical name.

## 2. Current situation

### 2.1 Calling relationship

```mermaid
flowchart LR
    HPVM["HomePageViewModel<br/>字段 new MouseKeyMonitor()"] -->|运行环境 Started / Stopped| MKM["MouseKeyMonitor"]
    MKM -->|静态 GlobalHook| GMA["Gma Hook.GlobalEvents()"]
    MKM -->|每个事件| GKMR["GlobalKeyMouseRecord.Instance"]
    MKM -->|按键| CHAT["ChatUiHotkeyGuard"]
    MKM -->|按键查表| KH["KeyboardHook.AllKeyboardHooks"]
    MKM -->|侧键查表| MH["MouseHook.AllMouseHooks"]
    MKM -->|长按 F / 空格| HUB["InputHub.Background"]
    HKVM["HotKeyPageViewModel"] --> HSM["HotKeySettingModel"]
    KMHH["KeyMacroHotkeyHost"] --> HSM
    PTTH["PuloniaTaskTriggerHost"] --> HSM
    HSM -->|new 并登记| KH
    HSM -->|new 并登记| MH
    HSM -->|new| HH["HotkeyHook（RegisterHotKey）"]
    QTT["QuickTeleportTrigger"] -->|读 IsPressed| KH
    QTT -->|读 IsPressed| MH
    KMRS["KeyMouseRecordService"] --> GKMR
    JS["脚本 KeyMouseHook"] -->|直接取静态 GlobalHook| GMA
    MUSIC["MusicPlayerInputHook"] -->|自建 WH_KEYBOARD_LL| OS["Windows"]
    GMA --> OS
```

### 2.2 Actual responsibilities of each component

| Class | Location | Creation and Lifecycle | Actual Responsibilities |
| --- | --- | --- | --- |
| `MouseKeyMonitor` | `Core/Monitor/MouseKeyMonitor.cs`, `Wine/MouseKeyMonitor.Wine.cs` | `HomePageViewModel`’s field `new()`. Running environment: `Subscribe` when Started (except web version), `Unsubscribe` when Stopped and Dispose static hook | ① Hold the unique Gma hook of the process (static `GlobalHook`) ② Transfer all events to recording ③ Chat key prediction ④ Key lookup table distribution to hot keys ⑤ Long press F/space burst ⑥ Wine Next poll F/space |
| `KeyboardHook` / `MouseHook` | `Model/` | `HotKeySettingModel` new when registered, registered to `public static Dictionary`, each key can only have one owner | Matching single keys, judging game front desk (`App.GetService`), chat gating, `IsHold` loop, `IsPressed` status |
| `HotKeySettingModel` | `Model/` | Shortcut page, key macro host, and task schedule host all use new to register hotkeys | Page display (name, grouping, filtering, i18n), register two types of hooks, static conflict table, chat gating, one-click macro release special case |
| `HotkeyHook` | `Fischless.HotkeyCapture` | One for each global hotkey `NativeWindow` | `RegisterHotKey` |
| `GlobalKeyMouseRecord` | `Core/Recorder` | `Singleton<T>` | Recording state machine, excluding recording hotkeys, pausing real-time tasks, and error pop-ups. Called by `MouseKeyMonitor` event by event, running even when not recording |
| `KeyMouseRecordService` | `Core/Recorder` | DI singleton | Recording entrance: anti-reentrancy, save file, broadcast status, internal call `GlobalKeyMouseRecord.Instance` |
| `KeyMouseHook` | `Core/Script/Dependence` | Script `new KeyMouseHook()` | Direct Subscription `MouseKeyMonitor.GlobalHook` |
| `MusicPlayerInputHook` | `GameTask/Music/Service` | Follow-up function | Self-built `WH_KEYBOARD_LL`, filter injection events and automatic repetition |
| `ChatUiHotkeyGuard` | `GameTask` | Static class | Block hotkeys while the chat interface is open |

### 2.3 Question

**Responsibility and Coupling**

1. `MouseKeyMonitor` A class does six things (see 2.2). Change it every time you add a monitoring purpose. The recording module does not subscribe to it itself, but is called by it event by event.
2. The hook instance exists in the static field, but the life cycle is controlled by the homepage ViewModel: `Unsubscribe` will Dispose the static hook and leave it empty. Script `KeyMouseHook` bypasses this life cycle and reads directly `MouseKeyMonitor.GlobalHook`: When "Disable keyboard and mouse monitoring" is turned on or on the web version instance, the script will install the hook by itself, and no one will uninstall it afterwards. Gma installs the hook on the thread that subscribes to the event for the first time, which is the script thread at this time; low-level hooks require the installation thread to process the message, otherwise each system input will have to wait for a timeout (`LowLevelHooksTimeout`). This situation has not been tested.
3. The service depends on the UI model: `KeyMacroHotkeyHost` and `PuloniaTaskTriggerHost` are services, but new `HotKeySettingModel` (`ObservableObject`, also subscribes to i18n) is used to register hot keys. `HotKeySettingModel.ResetBlockedKeyUpState` is written in `OneKeyFightTask.Instance.KeyUp()`.
4. Key press status is exposed through a publicly writable static dictionary. `QuickTeleportTrigger.IsHotkeyPressed` Look up `KeyboardHook.AllKeyboardHooks` directly and use WinForms `Keys` to parse the WPF key name case-sensitively. There are 25 WPF key names that cannot be parsed in this way, such as `OemPlus` (WinForms is `Oemplus`) and `OemComma`. When binding these keys, the trigger will throw `ArgumentException` (two sets of enumerations of .NET 10 have been used to compare them one by one).
5. A key can only have one listener, so a separate set of `WH_KEYBOARD_LL` (see the class comment of `MusicPlayerInputHook`) is written for automatic performance and playing. There are two sets of keyboard low-level hooks in the process at the same time.
6. Type leakage: Gma’s `MouseEventExtArgs` appears in `Model/MouseHook` and the recorder; keyboard and mouse monitoring borrows `KeyPressedEventArgs` from the global hotkey library as event parameters.

**Behavioral Defects**

7. Auto-repeat: When the keyboard key is pressed, the system continues to send press messages, `KeyboardHook.KeyDown` is triggered every time. Keyboard and mouse monitoring type switch hotkeys (such as auto-pickup switches) will switch back and forth when pressed; `IsHold` hotkeys will cycle through `Task.Run` each time and queue up on `lock (this)`.
8. Side key idling: `MouseHook.MouseDown` unconditionally starts `RunAction` when `IsHold`, and the loop body does nothing and does not sleep when `MousePressed` is null. One-click combat macro, one-click reward collection, and pressing and holding the floating small window to accelerate are all `IsHold` and there is no pressing action. After being bound to the side button, it will occupy one CPU core during the holding period. There is a `KeyPressedEvent != null` judgment on one side of the keyboard and does not have this problem.
9. Injection input is not distinguished: Gma’s event parameters do not have injection tags (the public attributes of `KeyEventArgsExt` and `MouseEventExtArgs` have been checked). The keystrokes sent by BetterGI via SendInput will trigger the keyboard and mouse monitoring hotkeys and will also be recorded.
10. Hotkey actions are executed synchronously in hook callbacks: Gma hooks are installed in the UI thread, and non-`IsHold` hotkey actions are run directly in low-level hook callbacks. Time-consuming actions will slow down the input of the entire system.
11. Key combination processing is inconsistent: In the keyboard and mouse monitoring mode, the input control accepts `Ctrl + X`; when registering on the shortcut key page, `HotKeySettingModel.RegisterHotKey` finds the modifier key and leaves `HotKey` blank and returns it. The value disappears without giving a reason; the key macro page uses Toast to reject; the task plan verification throws `FormatException`.
12. Exclude recording hotkeys by string comparison of `e.KeyCode.ToString() == KeyMouseMacroRecordHotkey`. Key combinations, side mouse buttons, and Enter (saved as `Return` in WPF and `Enter` in WinForms) cannot be excluded. One side of `GlobalHookKeyUp` compares to `Test1Hotkey`, which is a copy error.
13. After turning on "Disable keyboard and mouse monitoring", recording can still start, but only relative mouse movements can be recorded, because keyboard and mouse key events come from `MouseKeyMonitor`, which is not subscribed at this time.
14. The recorder's `MacroEvents` is normal `List`: key events are written in the UI thread, and relative mouse movements are written in the DirectInput/RawInput thread. The two channels may write the same list concurrently.
15. Release does not guarantee delivery: `KeyUp` will only be delivered when in the foreground of the game and not chat-gated. If you switch out of the game and then release it while pressing, the function cannot be stopped. `HotKeySettingModel` For this reason, a special case has been added for the one-click macro.

**Input controls**

16. `HotKeyTextBox` Compare `HotKeyTypeName` with the Chinese name "Global Hot Key" to determine the rule. The same set of rules are written in `HotKeySettingModel`, `KeyMacroHotkeyHost`, `KeyMacroItemViewModel`, and `PuloniaTaskHotkeyValidator`, and they are inconsistent with each other: for example, the shortcut page allows PageUp without modifier keys as a global hotkey, but the task plan does not.
17. The control is rewritten to `OnPreviewKeyDown` and can only receive preview events whose ancestors are not marked Handled. The probe confirmed that `NavigationViewContentPresenter` eats F5 during the preview stage, so F5 cannot be set on all pages.
18. The control does not unpack `Key.ImeProcessed` and `Key.DeadCharProcessed` (`KeyCaptureBox` is unpacked). When the Chinese input method is in Chinese mode, the key may be sent as `ImeProcessed`, and the control will save it as a key, corresponding to VK 229, which will never be matched after registration.
19. Display directly using enumeration names: PageDown is displayed as `Next`, and Enter is displayed as `Return`.
20. Pressing the side key in global hotkey mode will clear the existing value instead of prompting that it is not supported.

### 2.4 PageUp / PageDown troubleshooting

The following checks are based on .NET 10.0.12, and the project uses WPF-UI 4.3.0, WPF-UI.Violeta 4.3.0.15.

| Check | Results |
| --- | --- |
| WPF `Key` Enumeration | `PageUp` has the same value as `Prior` (19), and `PageDown` has the same value as `Next` (20). `ToString()` gets `PageUp`, `Next` respectively |
| Virtual key | `KeyInterop.VirtualKeyFromKey` gets 33, 34, which is consistent with the `Keys.PageUp`, `Keys.Next` received by the hook |
| Save and read | `Next` can be restored to PageDown by `HotKey.FromString` |
| Routing probe | Use real controls to build the same ancestor as the shortcut page: Violeta `NavigationView` → `NavigationViewContentPresenter` → `ScrollViewer` → Violeta `TreeListView`, and then deliver `PreviewKeyDown`. PageUp and PageDown both reach the input box; F5 is marked by `NavigationViewContentPresenter` Handled |
| Library code | Reflection plus IL scans two UI libraries: the controls that override `OnPreviewKeyDown` or hook `PreviewKeyDown` are not on the ancestor chain of the shortcut page |
| Application code | Neither the shortcut page nor the main window has PageUp / PageDown InputBinding |

Conclusion: According to the static deduction and isolation probe of the existing code, PageUp and PageDown should be captured (PageDown will be displayed as `Next`) and registered with a single key. The project agreement prohibits starting the main program, and I failed to reproduce the "unable to set" problem in the real program. Reasons not yet ruled out:

1. The input method takes over the keys, and the control saves `ImeProcessed` as a key (Question 18).
2. PageDown displays as `Next`, which looks like it is not set (Question 19).
3. There are elements in the real visual tree that are not covered by the probe.

Confirmation method: Click on a keyboard and mouse monitoring type input box on the shortcut page, press PageUp and PageDown respectively, and see what is displayed in the box (unchanged / `PageUp`, `Next` / `ImeProcessed` / others) to determine which one it is. The control modifications in Section 4.5 are valid for all three situations.

## 3. Goals and non-goals

Target:

1. The global keyboard and mouse hook has only one owner and is installed on demand; the business module is used through subscription, and the life cycle of the subscription is the life cycle of the monitoring.
2. There is only one service entry for hotkey registration, and the UI model is no longer responsible for registration.
3. Keyboard and mouse monitoring supports key combinations (keyboard keys and mouse side keys can be combined with modifier keys), and input control synchronization is supported.
4. The input control can set all non-reserved keys such as PageUp, PageDown, F5, etc., and the reasons for non-compliant keys will be given.
5. Configuration files, recording files, and JS API remain compatible.

Non-target:

- Does not change the implementation of global hotkeys: still use `RegisterHotKey`, and still use one `HotkeyHook` for each hotkey.
- Do not change the three existing behaviors of keyboard and mouse monitoring hotkeys: taking effect only after the screenshot is started, responding only when the game is in the foreground, and not intercepting keystrokes (keystrokes are passed to the game as usual, as are key combinations).
- Do not change RawInput / DirectInput relative mouse capture, it is already a DI factory (`IRelativeMouseInputMonitorFactory`).
- The hotkey list and action content of `HotKeyPageViewModel` are not adjusted; application hotkeys are still registered when this ViewModel is constructed.
- The left, right, and middle mouse buttons are not supported as hotkeys, and hotkeys that only press modifier keys (such as single-pressing Ctrl) are not supported.

## 4. Design

### 4.1 Layering and dependency direction

```mermaid
flowchart TB
    subgraph UI["界面"]
        TB["HotKeyTextBox"]
        VM["HotKeyPageViewModel / 按键宏页 / 任务计划编辑器"]
    end
    subgraph SVC["服务与业务"]
        HS["HotkeyService"]
        KMRS["KeyMouseRecordService"]
        HKR["HoldKeyRepeatMacro"]
        KMH["脚本 KeyMouseHook"]
        MUS["MusicPlayerInputHook"]
        HOSTS["KeyMacroHotkeyHost / PuloniaTaskTriggerHost / QuickTeleportTrigger"]
    end
    subgraph CORE["Core"]
        GIM["GlobalInputMonitor"]
    end
    subgraph MODEL["Model（值与规则）"]
        HK["HotKey / HotKeyRules"]
    end
    VM --> HS
    HOSTS --> HS
    TB --> HK
    HS --> GIM
    HS --> HK
    KMRS --> GIM
    KMRS --> HK
    HKR --> GIM
    KMH --> GIM
    MUS --> GIM
```

Dependency rules:

- `GlobalInputMonitor` only relies on Win32 and `AllConfig.DisableInputMonitor`, and does not know hotkeys, recording, and game status.
- Only `HotkeyService` knows the hotkey gate controls of "Game Front Desk" and "Chat Interface".
- Business modules do not forward events to each other and subscribe to each other.
- `HotKey`, `HotKeyRules` do not rely on any services, controls and unit tests can be used directly.

### 4.2 GlobalInputMonitor

Files: `Core/Monitor/GlobalInputMonitor.cs`; `InputEvent`, `InputEventKind`, `InputSubscriptionOptions` are small types and are merged into `Core/Monitor/InputEvent.cs`.

```csharp
/// <summary>一次全局键鼠事件</summary>
public readonly record struct InputEvent(
    InputEventKind Kind,
    User32.VK Key,            // 键盘事件的虚拟键，鼠标事件为 0
    MouseButton Button,       // 鼠标按键事件的按键（System.Windows.Input.MouseButton）
    int X,                    // 屏幕坐标，鼠标事件有效
    int Y,
    int WheelDelta,           // 滚轮增量，120 的倍数
    ModifierKeys Modifiers,   // 事件发生时按住的物理修饰键（不含注入）
    bool IsInjected,          // 由 SendInput 等注入
    bool IsRepeat,            // 键盘自动重复
    DateTime UtcTime);        // 在钩子回调里取的时间，录制用它计算时间轴

/// <summary>事件类型</summary>
public enum InputEventKind { KeyDown, KeyUp, MouseDown, MouseUp, MouseMove, MouseWheel }

/// <summary>订阅选项</summary>
/// <param name="IncludeMouseMove">是否接收鼠标移动（高频，只有录制和脚本需要）</param>
/// <param name="IncludeInjected">是否接收注入事件</param>
public sealed record InputSubscriptionOptions(bool IncludeMouseMove = false, bool IncludeInjected = false);

/// <summary>进程唯一的全局键鼠钩子</summary>
public sealed class GlobalInputMonitor : IDisposable
{
    public GlobalInputMonitor(AllConfig config, ILogger<GlobalInputMonitor> logger);

    /// <summary>监听是否可用。禁用键鼠监听或运行在 Wine 上时为 false，此时 Subscribe 返回空订阅</summary>
    public bool IsAvailable { get; }

    /// <summary>当前按住的物理修饰键</summary>
    public ModifierKeys PhysicalModifiers { get; }

    /// <summary>订阅事件。第一个订阅安装钩子，最后一个退订时卸载。handler 在事件线程上调用，不能阻塞</summary>
    public IDisposable Subscribe(Action<InputEvent> handler, InputSubscriptionOptions? options = null);
}
```

**accomplish**

- Declared by yourself `SetWindowsHookEx(WH_KEYBOARD_LL / WH_MOUSE_LL)`, refer to `MusicPlayerInputHook` for writing. The injection tags are `KBDLLHOOKSTRUCT.flags & LLKHF_INJECTED` and `MSLLHOOKSTRUCT.flags & LLMHF_INJECTED`; the side keys are distinguished from `mouseData` high-order words to distinguish XButton1 / XButton2; `WM_SYSKEYDOWN` and `WM_SYSKEYUP` are treated as normal keys.
- The hook is always a bystander: the final callback is always `CallNextHookEx`, does not return non-zero, and does not swallow keys.
- Auto-repeat: Maintain the pressed VK collection, and presses in the collection are marked `IsRepeat`.
- Physical modifier keys: only updated with non-injected left and right Ctrl/Shift/Alt/Win events, the left and right keys are merged into the same modifier key. Modifier keys injected by BetterGI (such as LShift used for sprinting in the game) do not affect key combination judgment.
- Mouse movement: only join the queue if there are `IncludeMouseMove` subscriptions.

**thread**

- The hook is installed on a dedicated background thread, which runs the `GetMessage` message loop; it delivers `WM_QUIT` to it when uninstalling.
- The callback only reads the structure, updates the status, gets the time, and then writes to the unbounded Channel.
- A dispatch task reads events from the Channel, calling handlers in order of subscription. If a single handler throws an exception, it will only be logged and will not affect other subscriptions and hooks. If the distribution takes more than 50 ms, a warning will be recorded to facilitate the discovery of blocked subscribers.

**Disabled with Platform**

- `DisableInputMonitor` does not install the hook when starting or running on Wine, `IsAvailable` is false, `Subscribe` returns an empty subscription and logs it once. The original F/space polling on Wine is migrated along with long press bursts (section 4.7).
- Whether it is a web version instance is decided by each subscriber, and the monitoring itself does not care.

### 4.3 HotKey and HotKeyRules

The **HotKey** (`Model/HotKey.cs`) field remains unchanged, still `Key`, `Modifiers`, `MouseButton`. change:

- Side keys can have modifier keys, formatted as `Ctrl + XButton1`. The side keys in the old configuration do not have modifier keys, so reading is not affected.
- Use canonical names when formatting: `Next` is written as `PageDown`, `Return` is written as `Enter`, `Capital` is written as `CapsLock`, `Snapshot` is written as `PrintScreen`. The rest of the keys follow the enumeration name.
- Parsing unchanged. `Enum.Parse(typeof(Key), ...)` Originally accepts both aliases and canonical names, so old configurations can be read as usual, and old versions can also read newly written values.

**HotKeyRules** (`Model/HotKeyRules.cs`, static class)

```csharp
/// <summary>热键键位规则，输入控件、热键服务、按键宏、任务计划共用</summary>
public static class HotKeyRules
{
    /// <summary>键位能否用于该类型。可以时返回 null，否则返回给用户看的原因</summary>
    public static string? Validate(HotKey hotKey, HotKeyTypeEnum type);

    /// <summary>两个注册是否冲突，按 HotkeyService 的实际匹配规则判断</summary>
    public static bool AreConflicting(HotKey first, HotKeyTypeEnum firstType, HotKey second, HotKeyTypeEnum secondType);

    /// <summary>按键事件是否属于这个热键（主键、侧键或其修饰键），录制排除录制热键时使用</summary>
    public static bool IsPartOf(InputEvent inputEvent, HotKey hotKey);
}
```

`IsPartOf` depends on `InputEvent`. If you don't want the Model to reference Core, you can put it in `KeyMouseRecordService` as a private method, and the rule itself will not be affected.

Key rules:

| Key positions | Global hotkeys | Keyboard and mouse monitoring |
| --- | --- | --- |
| Keyboard single keys | F1~F24 (except F12) and keys that do not produce characters (PageUp, Home, arrow keys, etc.) | Any non-modified keys |
| Letters, numbers, symbols, Space | Need to be paired with Ctrl / Alt / Win, just adding Shift is not enough | Can be used alone |
| Modifier keys + keyboard keys | Support | **New** support |
| Mouse side buttons XButton1 / XButton2 | Not supported | Supported |
| Modifier keys + side mouse buttons | Not supported | **New** support |
| Only press modifier keys, left/right/middle mouse buttons | Not supported | Not supported |
| Unmodified Enter, Tab | Not supported (inherit the status quo) | Not supported (inherit the status quo) |
| Unmodified Delete, Backspace, Esc | Input controls are used to clear | Same as left |

The global hotkey column is subject to the current rules of the shortcut key page. The restriction of F12 comes from the task plan verification (F12 is reserved by the system for the debugger).

Conflict rules (continue the current rules and extend to composite keys): When the primary key or side key is the same, a conflict occurs if any of the following conditions is met:

- Modifier keys are exactly the same;
-Either side is a **key and mouse listener without modifier keys** (it does not check for modifier keys and will also trigger when a key combination is pressed).

Therefore, `F` (listener) conflicts with `Ctrl + F` (any type); `Ctrl + F` (listener) does not conflict with `Alt + F` (global). Under this rule, each keystroke hits at most one registration.

### 4.4 HotkeyService

File: `Service/Hotkey/HotkeyService.cs`; `HotkeyRequest` and `HotkeyRegistration` are subcategories and are merged into `Service/Hotkey/HotkeyRegistration.cs`.

```csharp
/// <summary>热键注册请求</summary>
/// <param name="Owner">注册方标识：应用热键用配置属性名，按键宏用 "KeyMacro/宏名"</param>
public sealed record HotkeyRequest(string Owner, HotKey HotKey, HotKeyTypeEnum Type)
{
    /// <summary>按下。全局热键在收到 WM_HOTKEY 时调用</summary>
    public Action? Pressed { get; init; }

    /// <summary>松开。只有键鼠监听有；交付过 Pressed 才会交付</summary>
    public Action? Released { get; init; }

    /// <summary>按住期间反复调用 Pressed（原 IsHold），只用于键鼠监听</summary>
    public bool RepeatWhileHeld { get; init; }

    /// <summary>全局热键加 MOD_NOREPEAT</summary>
    public bool SuppressRepeat { get; init; }
}

/// <summary>一次注册的句柄，Dispose 即注销</summary>
public sealed class HotkeyRegistration : IDisposable
{
    public string Owner { get; }
    public bool IsActive { get; }     // 注册成功且仍有效
    public string? Error { get; }     // 失败原因，成功时为 null
    public bool IsPressed { get; }    // 当前是否按住，只用于键鼠监听
    public void Dispose();            // 可重复调用
}

/// <summary>全局热键与键鼠监听热键的唯一注册入口</summary>
public sealed class HotkeyService : IDisposable
{
    public HotkeyService(GlobalInputMonitor monitor, GameRuntimeService runtimeService, AllConfig config, ILogger<HotkeyService> logger);

    /// <summary>注册热键，须在 UI 线程调用。失败时返回的句柄 IsActive 为 false，Error 为原因</summary>
    public HotkeyRegistration Register(HotkeyRequest request);

    /// <summary>按注册方查询是否按住，快速传送的 tick 热键使用</summary>
    public bool IsPressed(string owner);

    /// <summary>与应用快捷键配置预先比对冲突（原 HotKeySettingModel.ConflictsWithHotKeyConfig）</summary>
    public bool ConflictsWithHotKeyConfig(HotKey hotKey, HotKeyTypeEnum type);
}
```

**Registration Process**

1. The web version instance (`InstanceBootstrap.Current.Context.IsWebView`) returns the error "Yun Yuanshen web version instance does not respond to shortcut keys". Currently this judgment is scattered between `HotKeyPageViewModel.IsHotKeyEnabled` and `KeyMacroHotkeyHost.IsHotkeyAvailable`.
2. Empty hotkey returns an inactive handle without error.
3. If `HotKeyRules.Validate` fails, the reason is returned.
4. Return "This shortcut key is already used by other functions, task schedules or key macros" when it conflicts with an activated registration.
5. Global hotkey: new `HotkeyHook` and call `RegisterHotKey`. If there is a conflict at the system level, its error will be returned.
6. Keyboard and mouse monitoring: Add to matching table. The matching table uses a copy-on-write snapshot, and the event thread only reads the snapshot without locking.

`Register` and `Dispose` must be called on the UI thread because the window of `HotkeyHook` has thread affinity. This is the same requirement as `HotKeySettingModel` now.

**Keyboard and mouse monitoring matching**

The subscription option is `IncludeInjected = false` and skips the `IsRepeat` events.

- When pressing the main button or side button:
  1. First find a registration with the same primary key and the same modifier key as the current physical modifier key;
  2. If it cannot be found, search for a registration with the same primary key and no modifier keys. Single-key hotkeys therefore still ignore modifier keys and are still triggered when the player holds down Shift or Alt, just like now.
- Modifier keys themselves do not trigger any hotkeys when pressed.
- Registration of hit while pressed is delivered `Released` when releasing a primary or side key, regardless of the order in which the modifier keys are released.
- When the game is in the foreground, each key press calls `ChatUiHotkeyGuard.PrimeFromChatKey` first, the same as `MouseKeyMonitor` is now done.

**Gating and Pairing**

- Keyboard and mouse monitoring determines two things when pressed: the game is in the foreground (`SystemControl.IsGameForeground(runtimeService.Current?.Window)`), and `ChatUiHotkeyGuard.ShouldBlockHotkey(owner)` is false. It is not delivered when not satisfied and is not recorded as a hold.
- Global hotkeys only judge chat gating, same as now.
- Matching rules: After delivering `Pressed`, you must release `Released` and no longer check the front desk and chat interface. When logging out or the running environment is stopped, the registration that is still pressed will be reissued `Released`. This rule replaces the one-click macro special case in `HotKeySettingModel`.

**RepeatWhileHeld**

- Delivering `Pressed` starts a loop that calls `Pressed` repeatedly while held; ends when released or logged off. Checked every 10 ms while blocked by chat interface, same as now.
- Only start one loop per press; don't start if `Pressed` is null (fixes issue 8).
- Now using this option are: long press to rotate the perspective, quickly strengthen the holy relic, quick purchase, quick teleportation tick hotkey, etc. One-click combat macro, one-click to receive rewards, and press and hold the floating small window to accelerate only use `Released`, you don’t need it.

**thread**

- `Pressed` / `Released` are delivered to the UI thread for execution using `Dispatcher.BeginInvoke`. All current actions are also executed on the UI thread (both Gma hooks and `WM_HOTKEY` are on the UI thread). The difference is that they are changed to asynchronous and no longer block hook callbacks.
- The loop holding burst runs on the thread pool, same as `Task.Run` now.
- `IsPressed` is updated with the event on the event thread. Before the action is executed, `QuickTeleportTrigger` reads the true status.

**life cycle**

`HotkeyService` Subscribe by yourself `GameRuntimeService.Started` / `Stopped`: Subscribe to `GlobalInputMonitor` when the running environment is started and is not the web version, unsubscribe and reissue `Released` when it stops. The registration itself does not change with the running environment. The hotkeys are automatically restored after the screenshot is restarted, which is the same as the current `KeyboardHook` dictionary resident effect.

### 4.5 HotKeyTextBox

**property**

- `Hotkey` (`HotKey`, default bidirectional) remains unchanged.
- Added `HotKeyType` (`HotKeyTypeEnum`), replacing `HotKeyTypeName`. Change XAML everywhere to `HotKeyType="{Binding …, Mode=OneWay}"`:
  - `HotkeyPage.xaml`, `GuideWindowSettingsPage.xaml` Binding `HotKeySettingModel.HotKeyType` (existing);
  - `KeyMacroPage.xaml` binds `KeyMacroItemViewModel` to the new `HotKeyType` (returns `Definition.EffectiveHotkeyType` and notifies the existing notification `HotKeyTypeName` together);
  - `PuloniaTaskTriggerView.xaml` Binds `PuloniaTaskTriggerEditorViewModel.HotkeyType` (existing).
- `HotKeyTypeName` / `HotkeyTypeName` on each ViewModel that are only used by controls are deleted.

**Key capture**

1. Use `AddHandler(PreviewKeyDownEvent, …, handledEventsToo: true)` in the constructor to receive keystrokes, and ancestors can also receive them if they mark Handled in the preview phase (solve F5). Use `PreviewMouseDownEvent` in the same way as the mouse.
2. Enter `InputMethod.SetIsInputMethodEnabled(this, false)` in the constructor and unpack `Key.System`, `Key.ImeProcessed`, and `Key.DeadCharProcessed`. The writing method is the same as `KeyCaptureBox`.
3. When the modifier key is pressed, the preview displays `Ctrl + Shift + …`; when all modifier keys are released and the main key is not pressed, the original display is restored (requires processing `PreviewKeyUp`).
4. Unmodified Delete / Backspace / Esc to clear.
5. Other keys are composed of `new HotKey(key, Keyboard.Modifiers)` and handed over to `HotKeyRules.Validate`:
   - Pass: write `Hotkey`;
   - Failed: retain the original value and display the reason in the box, such as "Global hotkeys need to be paired with Ctrl / Alt / Win". The original value will be restored after losing focus.
6. Side keys: composed of `new HotKey(Key.None, Keyboard.Modifiers, button)`, same verification; in global hotkey mode, "Global hotkeys do not support mouse side keys" is displayed, and the original value is no longer cleared. Mark `e.Handled = true` after processing to avoid side keys triggering the page to go back.
7. "Please press the shortcut key..." is displayed when the focus is obtained, and `Hotkey.ToString()` is displayed when the focus is lost.

**Copywriting**

- The shortcut page description text "Keyboard and mouse monitoring: supports any keyboard single key and mouse side keys" is changed to include key combinations. This text is the key of `{i18n:T …}`, and the translation needs to be updated simultaneously after changes.
- The "Keyboard and mouse monitoring does not support key combinations" prompts on the key macro page and task plan editor are updated together with ToolTip.

**Duplicate rules deleted**

- Key combination judgment in `HotKeySettingModel.RegisterHotKey`;
- Toast in `KeyMacroItemViewModel.HotKey` setter is rejected;
- Judgment of "combination keys/side keys are not supported" in `KeyMacroHotkeyHost` (returned to error from `HotkeyService`);
- The two types of key branches in `PuloniaTaskHotkeyValidator` are changed to call `HotKeyRules.Validate`, and `FormatException` is still thrown with the reason.

### 4.6 Recording

`KeyMouseRecordService` merges `GlobalKeyMouseRecord` and deletes the latter’s singleton.

- **Start**: In addition to the existing checks, when `GlobalInputMonitor.IsAvailable` is false, it will prompt "Keyboard and mouse monitoring is disabled and cannot be recorded" and return false (fixes issue 13). Countdown, pause real-time tasks, relative mouse subscription, main interface detection timer, and error pop-up windows are all imported as they are.
- **Subscribe**: Subscribe to `GlobalInputMonitor` after the countdown ends, the options are `IncludeMouseMove = true`, `IncludeInjected = false`; unsubscribe when stopped. Recording no longer depends on whether the homepage is subscribed to monitor.
- **Duplication removal**: Replace `_keyDownState` with `InputEvent.IsRepeat`.
- **Exclude recording hotkeys**: Read `KeyMouseMacroRecordHotkey` and its type from the configuration, use `HotKeyRules.IsPartOf` to exclude the pressing and releasing of its main key and side key. Global hotkey types also work, since `RegisterHotKey` does not affect low-level hooks seeing key presses. When stopping, delete the modifier key press event that does not correspond to the release at the end of the recording to avoid keeping the modifier key pressed during playback. The comparison error of `Test1Hotkey` disappears.
- **Concurrency**: Key events (listening event thread) and relative mouse movements (DirectInput / RawInput thread) are both written to `KeyMouseRecorder` through the same lock (fixes issue 14).
- **Recorder**: Method for `KeyMouseRecorder` changed to receive `InputEvent`. The output fields and values ​​remain unchanged: `KeyCode` is the virtual key integer; `MouseButton` uses `Button.ToString()`, and the names of WPF `MouseButton` (Left, Right, Middle, XButton1, XButton2) are the same as the original WinForms `MouseButtons` names; the scroll wheel is still a multiple of 120.
- The logic of "wait 300 ms before starting to prevent shortcut keys from being entered" in hotkeys is retained.

### 4.7 Long press F / space burst

Split out `HoldKeyRepeatMacro` (`GameTask/Macro/HoldKeyRepeatMacro.cs`, DI singleton) from `MouseKeyMonitor`, and migrate the logic as it is, including polling under Wine (original `MouseKeyMonitor.Wine.cs`).

- `HomePageViewModel` is changed to call its `Start()` / `Stop()` at the location where it originally called `_mouseKeyMonitor.Subscribe` / `Unsubscribe`, and the wiring method remains unchanged.
- Subscription options `IncludeInjected = false`. The burst itself is sent via `InputHub.Background` (PostMessage) without going through low-level hooks and will not trigger itself.

### 4.8 Script KeyMouseHook

- `ScriptHostTypeFactory.CreateKeyMouseHook` 从容器取 `GlobalInputMonitor` 传给构造函数，脚本里仍写 `new KeyMouseHook()`。
- Subscription options `IncludeMouseMove = true`, `IncludeInjected = true`. Gma does not filter injected events, leaving injected events as they are now (see D2).
- The callback parameter string remains unchanged: KeyCode callback passes `((Keys)vk).ToString()`; KeyData callback passes `((Keys)vk | 修饰键标志).ToString()`, the modifier key flag is calculated from the state recorded by the hook; the name of the mouse button is the same as Section 4.6; the coordinate conversion remains unchanged.
- Internal event queues and background processors are retained.
- When the listener is unavailable, the script cannot receive events and a warning will be logged during construction (see D1).

### 4.9 Automatic playing and playing

`MusicPlayerInputHook` is changed to subscribe to `GlobalInputMonitor` (`IncludeInjected = false`, skip `IsRepeat`), and `KeyPressed` / `KeyReleased(Keys)` events and `Start` / `Stop` / `IsRunning` are retained externally. It turns out that the event is triggered in the UI thread. Now use `Dispatcher.BeginInvoke` inside the class to transfer back to the UI thread. The caller does not need to change. `Start()` Return false when the listener is unavailable, which is consistent with the current return value when hook installation fails.

### 4.10 Comparison of calling methods

| Scene | Now | After transformation |
| --- | --- | --- |
| Application shortcut keys | `new HotKeySettingModel(...)`, `model.RegisterHotKey()` | The model only stores display data and actions; `HotKeyPageViewModel` calls `_hotkeyService.Register(model.CreateRequest())`, and stores the handle on `Registration` of the model; when it fails, clear it and display Toast `Error` |
| Key macro, task schedule hotkey | Same as above | Direct `_hotkeyService.Register(new HotkeyRequest(...))`, failed to read `Error` |
| Check whether to press and hold | `KeyboardHook.AllKeyboardHooks[(Keys)Enum.Parse(...)].IsPressed` | `_hotkeyService.IsPressed(nameof(HotKeyConfig.QuickTeleportTickHotkey))` |
| Recording | `MouseKeyMonitor` Call event by event `GlobalKeyMouseRecord.Instance` | `KeyMouseRecordService` Subscribe by yourself during recording |
| Script monitoring | `MouseKeyMonitor.GlobalHook.KeyDown += ...` | `_monitor.Subscribe(...)` |
| Add a new monitoring purpose | Modify `MouseKeyMonitor` | Inject `GlobalInputMonitor`, `Subscribe`, use up `Dispose` |

Whether `QuickTeleportTrigger` can be directly injected into `HotkeyService` depends on how the trigger is created (see [real-time trigger life cycle](realtime-trigger.md)); if it cannot be injected, it is passed in by the creator.

## 5. Compatibility

**Configuration**

- The "shortcut key string + Type string" format of `HotKeyConfig` remains unchanged, and the two values ​​of `HotKeyTypeEnum` remain unchanged.
- Newly written canonical names: `PageDown` (original `Next`), `Enter` (original `Return`), `CapsLock` (original `Capital`), `PrintScreen` (original `Snapshot`). Both the old and new names are defined names of WPF `Key`, and the old and new versions can read each other.
- The key combinations monitored by keyboard and mouse are new values. When rolling back to an old version, the old code discovered that the modifier key would clear the hotkey and save the null value.

**Key macro and task schedule file**: The hotkey field is also a `HotKey` string, and the rules are the same as above.

**Recording file**: fields and values ​​remain unchanged (section 4.6).

**JS API**: Methods, parameters, and callback strings are unchanged (section 4.8).

**BEHAVIORAL CHANGES**

| Change | Impact |
| --- | --- |
| Keyboard and mouse monitoring hotkeys are no longer triggered repeatedly by automatic repetition when pressed | Switch-type functions are only switched once when pressed; press-and-hold functions are only delivered once. `KeyMacroRunner.OnKeyDown` already has `_keyHeld` judged, `OneKeyFightTask.KeyDown` already has `_cts` judged, and repeated calls are ignored |
| BetterGI keys sent via SendInput no longer trigger hotkeys and are no longer recorded | Hotkeys, recording, long press bursts, and follow-up; script `KeyMouseHook` unchanged |
| The hotkey action is instead delivered to the UI thread for execution, and is not executed synchronously in the hook callback | Still in the UI thread; the sequence of keyboard events may differ by one message cycle |
| After pressing and releasing to deliver, it will be delivered | Release after switching out of the game can also stop pressing and holding functions; delete one-click macro special case |
| Press and hold the side button no longer idles | Fixed issue 8 |
| After disabling keyboard and mouse monitoring, the recording prompt cannot be started; script `KeyMouseHook` and follow-up cannot receive events | See D1 |
| The global hotkey rules of the task schedule are relaxed to be consistent with the shortcut key page, such as allowing unmodified PageUp | See D3 |
| Can set F5 | Fix issue 17 |
| During the transformation (between steps 2 and 3), there will be both old and new sets of hooks in the process | In step 3, delete `MouseKeyMonitor` and then restore it to one set |

## 6. Implementation steps

After each step of compilation is passed, proceed to the next step. For the compilation command, see `AGENTS.md`.

1. **Rules and controls** (does not depend on subsequent steps): `HotKey` Canonical name, `HotKeyRules` (key combinations are still prohibited for keyboard and mouse monitoring in this step), `HotKeyTextBox` Modification and verification of four XAML bindings, key macros and task plans are replaced with `HotKeyRules`. This step solves the PageUp/PageDown display and input method issues, as well as the inability to set F5.
2. **Monitoring and Hotkey Service**: Added `GlobalInputMonitor`, `HotkeyService`; migrated `HotKeyPageViewModel`, `KeyMacroHotkeyHost`, `PuloniaTaskTriggerHost`, `QuickTeleportTrigger`; deleted the registration part of `KeyboardHook`, `MouseHook` and `HotKeySettingModel`; `MouseKeyMonitor` Remove hotkey distribution and chat prediction; `HotKeyRules` Release the keyboard and mouse to monitor key combinations. Synchronously modify the use cases referenced in `PuloniaTaskHotkeyTests` `KeyboardHook` / `MouseHook` / `HotKeySettingModel.RegisterHotKey`.
3. **Recording and bursting**: `KeyMouseRecordService` merge `GlobalKeyMouseRecord`, `KeyMouseRecorder` and use `InputEvent`; remove `HoldKeyRepeatMacro`; delete `MouseKeyMonitor` and its Wine branch class.
4. **Script and follow-up**: Migrate `KeyMouseHook`, `MusicPlayerInputHook`; delete `MouseKeyHook` package reference and unused `HotkeyHolder`.

## 7. Verification

Automatic: execute the compilation command in `AGENTS.md` at each step; run the unit test project after step 2.

Manually (requires user to execute in real environment):

| # | Scenario | Expectation |
| --- | --- | --- |
| 1 | Shortcut page, floating window setting page, button macro page, task schedule hotkey: press PageUp, PageDown in keyboard and mouse monitoring mode | Display `PageUp`, `PageDown`; triggered when the game foreground is pressed |
| 2 | Keyboard and mouse monitoring settings `Ctrl + PageUp`, `Alt + F`, `Ctrl + XButton1` | Only triggered when the modifier keys are consistent; single-clicking PageUp will not trigger `Ctrl + PageUp` |
| 3 | Keyboard and mouse monitoring single key `F`, hold down Shift and press F | Still trigger |
| 4 | Set `Ctrl + F` (any type) when there is already `F` (monitoring) | Prompt conflict |
| 5 | In global hotkey mode, press A, press the side key, and single-press F12 | Not accepted, the reason is displayed in the box, and the original value is retained |
| 6 | Set letter keys in Chinese input method mode | Get letter keys instead of `ImeProcessed` |
| 7 | Setting F5 | Can be set |
| 8 | Press and hold the "auto-pickup switch" of the keyboard and mouse monitoring type for 2 seconds | Switch only once |
| 9 | One-click combat macro, one-click to receive rewards, press and hold the floating small window to accelerate, bind keyboard keys and side keys respectively; press and hold to exit the game and then release | Stop after releasing; there is no obvious CPU usage while holding the side button |
| 10 | Fast teleport tick hotkey binding `OemPlus` | Fast teleport takes effect when pressed and there are no exceptions in the log |
| 11 | Press the hotkey after opening the game chat interface | Blocked; "Start and Stop BetterGI" is not affected |
| 12 | Record a segment when the hotkeys are single keys, key combinations, side keys, and Enter | There are no recorded hotkeys in the recording file, and there are no unreleased modifier keys at the end |
| 13 | Run a foreground key macro during recording | Key presses issued by the macro do not enter the recording |
| 14 | Start recording after turning on "Disable keyboard and mouse monitoring" | Prompt cannot start |
| 15 | JS script uses all callbacks of `KeyMouseHook` | The callback string and coordinates are the same as before the transformation |
| 16 | Long press F/Space to fire continuously; same test under Wine | Same as before transformation |
| 17 | Automatic playing and playing | The same as before the transformation |
| 18 | Stop and restart the screenshot maker | Restore keyboard and mouse monitoring hotkeys |
| 19 | Yunyuanshen web version instance | Not responding to shortcut keys |

## 8. Decision Record

| Issue | Decision | Reason |
| --- | --- | --- |
| Hook implementation | Declare `WH_KEYBOARD_LL` / `WH_MOUSE_LL` yourself, and finally remove the MouseKeyHook package | Markers need to be injected, and Gma has no event parameters; Gma installs the hook on the thread that subscribes to the event for the first time, and the thread is uncontrollable. The alternative SharpHook requires the introduction of native libraries, and the benefits are insufficient |
| Hook thread | Dedicated thread plus message loop, callbacks are only queued | Not affected by busy UI thread. The alternative "Still installed in the UI thread" has smaller changes, but input to the entire system will be delayed when the UI freezes |
| Action execution thread | Posted to UI thread | Existing actions are executed in the UI thread, consistent, and the action code does not need to be changed |
| Single-key monitoring and modifier keys | Single-key ignores the modifier keys, and key combinations require the modifier keys to be exactly the same | In the game, you often hold down Shift / Alt for operation, and changing the single-key to exact match will cause the existing hotkeys to malfunction |
| Conflict rules | Use the current rules and extend them to key combinations | Ensure that each key press hits at most one registration, and matching does not require priority |
| Source of modifier keys | Only look at physical keys | LShift, etc. injected by BetterGI should not change the key combination judgment |
| Global hotkey implementation | Unchanged | Non-target, existing implementation available |
| Storage format | The string format remains unchanged, only the alias is changed | The old and new versions can read each other |
| `HotKeySettingModel` | Keep it as a display model and delete the registration responsibility | Both the shortcut key page and the floating window settings page are bound to it, and the overall replacement benefit is small |

## 9. To be confirmed

| # | Question | Suggestion |
| --- | --- | --- |
| D1 | Does "Disable keyboard and mouse listening" prevent scripts `KeyMouseHook` and follow-up from receiving events at the same time | Yes. Turning on this switch is usually to prevent low-level hooks from being installed in the process. Now scripts and follow-ups will bypass it |
| D2 | Script `KeyMouseHook` Whether to continue to receive BetterGI's own injection events | Continue to receive and keep the JS behavior unchanged; optional parameters can be added in the future |
| D3 | Whether the global hotkey rules of the task plan are relaxed to be consistent with the shortcut key page | Yes, only one copy of the rules is kept |
| D4 | Whether the keyboard and mouse monitoring hotkeys still only take effect after the screenshot is started | Maintain the status quo |
| D5 | The phenomenon of PageUp / PageDown in real programs | Please follow the method in Section 2.4 to tell the content displayed in the input box |
