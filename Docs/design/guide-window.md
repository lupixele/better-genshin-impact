# Floating window (strategy window) design

Status: Implementing (2nd edition, 2026-10-29). The first version of the code has been completed and passed compilation and view loading checks, pending in-game verification (Section 15 Acceptance Scenario, 17.3 Actual Measurement Items). Changes from version 2 are listed in 17.4.
Related documents: [Infrastructure Unification (WebView2 see Section 8)](infrastructure-foundation.md) · [Mask Window](mask-window.md) · [Real-time Trigger](realtime-trigger.md) · [Independent Task Contract](task-contract.md) · [Configuration Persistence](config-persistence.md) · [GameRuntime](game-runtime.md) · [Instance Capability Boundary](instance-capability-boundaries.md)
Reference project: [GuideMate](https://github.com/vibub/GuideMate) (MIT license, Windows strategy video following tool). This article refers to its interaction and proven technical routes without reusing code.

## 1. Goal

An independent small window on the top of the webpage is provided in BetterGI, allowing players to watch strategy videos while playing in Genshin Impact (mainly at Station B). Most operations are completed through shortcut keys, without switching windows, grabbing game focus, or interfering with BetterGI's automation.

| Terminology | Meaning |
| --- | --- |
| Small window | The top web page window of this function `GuideWindow`, the interface name is "floating small window" |
| Window Bar | Custom title bar at the top of the small window, 24 DIP high, only displayed on mouseover or interactive mode |
| Hover interaction | The default state when mouse penetration is not enabled: the window bar is displayed when the mouse is on the small window, the opacity is 100%, and the web page can be clicked directly |
| Mouse penetration | The small window does not accept the mouse, click on the game below |
| Interactive mode | The state of temporarily using the keyboard and mouse to fully operate the web page: cancel the penetration, allow the small window to gain focus; restore the original state after the end, and return the focus to the game |
| Immersive mode | Trigger the full screen of the B station web page, leaving only the video screen in the small window |
| Playback Bridge | The script (`guide-bridge.js`) injected into the page and the `GuidePlayerBridge` on the host side are responsible for reporting the playback status and executing playback commands |
| Subtitle floating window | An independent transparent top window that displays the subtitles of the current video |
| Video records | Viewing position, duration and speed saved by video identification |
| Game Window | The Genshin Impact window currently bound to `GameRuntime`. No game window when screenshotter is not launched |

## 2. Scope

Comparison of requirements and design chapters:

| Requirements | Design Location |
| --- | --- |
| 1.1 Floating small window | 6.1, 6.2 |
| 1.2 Web browsing, B station adaptation | 6.3, Section 7 |
| 1.3 Play, pause, fast forward and rewind, double speed, volume, cut set | Section 7, 8 |
| 1.4 Drag, zoom, transparency, always on top | 6.3, 6.4 |
| 1.5 Mouse Penetration | 6.1, 6.5 |
| 1.6 Interaction Mode | 6.1 |
| 1.7 Don’t steal the focus of the game | 6.5 |
| 1.8 Shortcut Key Control | Section 8 |
| 1.9 Temporary acceleration | 8.3 |
| 1.10 Immersion Mode | 6.6, 7.3 |
| When not penetrated: hover to display the window bar, opacity 100%; hide the window bar after leaving, restore the set opacity | 6.2, 6.3 |
| 2.1 Automatic display and hiding | 9.1 |
| 2.2 Remember window status | 6.4, 12.2 |
| 2.3 Video Progress Memory | Section 10 |
| 2.4 Collection | Section 10, 6.3 |
| 2.5 Copy the B site link and open it quickly | 9.4 |
| 2.6 Automatically hide the control bar | 6.2 |
| 2.7 Intelligent Transparency | 5.6 |
| 2.8 Multiple monitors, following game windows | 6.4 |
| Three mask map linkage | 9.3 |
| Three Task Status Linkage | 9.2 |
| Three independent subtitles | Section 11 |
| Four unified setting entrance; setting and collection entrance on the small window window bar | Section 12, 6.3 |
| Second independent WebView2, integrated into existing WebView2 management | 5.2 |

Does not include:

- Navigation aid (matching minimap locations with SIFT). According to the demand, it will not be designed or implemented in this period.
- In the reference project, local video playback, subtitle file import, B station barrage moved to the desktop, mouse X-ray transparent hole, strategy screen arrow recognition, Chrome login synchronization.
- Multiple tabs, download videos, bypass website login and membership restrictions.
- Used in Yuanyuanshen web version instance, desktop clone and other sub-instances (Q3).
- Displayed when the game is exclusive to full screen. As with existing overlays, pinned windows cannot be placed over an exclusive full-screen frame.

## 3. Reference project comparison

The accompanying quote is highly coincident with this requirement. The item-by-item comparison is as follows:

| How to quote | This design | Reasons |
| --- | --- | --- |
| Use `WebView2CompositionControl` to host web pages, WPF elements can be stacked on web pages | Adopt (5.1) | Window bar overlay, full window transparency, and hover detection all rely on it |
| The default hotkey is the `Ctrl+Alt+…` combination | Four common operations use the keyboard and mouse monitoring of the direction keys by default, and the rest are not bound (8.1) | Consistent with the in-game operating habit of watching the guide while controlling the playback |
| Press and hold temporary double speed, you can share a key with a normal operation, press 400 ms to distinguish between long and short presses | Press and hold keys independently, reuse the existing "press and hold" shortcut keys (8.3) | The existing keyboard and mouse monitor existing press and release events; sharing long and short presses will increase states and accidental touches, which is not done in the first version |
| Support mouse side keys | Use existing shortcut keys to support side keys | Already |
| Fixed emergency recovery key that cannot be deleted | No shortcut keys are used, and the two paths of the tray menu and the settings page button are retained (6.1) | Both the tray and the settings page can restore the small window when the mouse penetrates |
| Immersive mode uses its own CSS to fill the video | Station B directly triggers the full screen of the web page, and other websites fall back to CSS focus (6.6) | It is required to specify the full screen of the web page of Station B, and the player controls and barrage behavior are consistent with the website |
| Restore progress when opening from favorites or history, and use the website's own progress when opening a web page directly | Adopted (10.3) | Avoid overwriting each other with the "last seen" of station B |
| Automatically turn on Chinese subtitles, and synchronize subtitles to independent floating windows | Adopt (Section 11) | Correspond to "independent subtitles" |
| Bottom 3 DIP progress line; short prompt after hotkey operation | Adopted (6.7) | Progress can still be seen when the window bar is hidden, and there is feedback for hotkey operations |
| Customized dragging, dragging to the edge of the screen does not trigger Windows snapping | Adopt: turn off the system zoom box, customize eight-way zoom (6.4) | Same as left |
| Scale to video ratio while immersed | Adopt (6.4) | Avoid black borders |
| Small windows do not appear in Alt+Tab | Use (`WS_EX_TOOLWINDOW`) | Do not interfere with switching windows |
| Automatically pause or fade when battle words appear in subtitles | Not used, switch to smart transparency by pressing the mouse pointer (5.6) | Genshin Impact only displays the pointer when you need to click on the interface, and fading by the pointer does not require image recognition, which is more reliable than subtitle keywords |
| Independent data directory, updater, tray | Not applicable; tray reuse BetterGI's | Small window is a feature of BetterGI |

## 4. Current situation: reusable parts

| Capabilities | Existing implementations | Usage of small windows |
| --- | --- | --- |
| WebView2 unified management | `WebViewEnvironments`, `WebViewProfiles`, `WebViewSetup.InitializeAsync`; `WebViewEnvironmentProvider.GetAreas` Automatically register storage area according to Profile | Add environment and profile, and the corresponding entries will automatically appear in the storage space window (5.2) |
| Shortcut keys | `HotKeyConfig` Each item is the two strings of "shortcut key + type"; `HotKeySettingModel` Register uniformly and check for cross-type conflicts. Global hotkeys (`RegisterHotKey`) support key combinations, but there is no release event; keyboard and mouse monitoring only supports single keys and side mouse buttons, and `isHold` sometimes has press and release events (this is the case for one-click combat macros). `HotKeyPageViewModel` is a singleton, all hotkeys are registered when constructing the homepage | Added "suspended small window" group (section 8) |
| Block hotkeys during chat | `ChatUiHotkeyGuard`: Block global hotkeys when the game chat box is open | Automatically take effect |
| Game Window | `GameRuntimeService.Started/Stopped/Current`; `IGameWindow.IsForeground/IsMinimized/ViewportChanged`. There are no events in the foreground and minimization, and they are only polled in the scheduler Tick | The small window itself monitors the system foreground and minimization events (5.4) |
| Mask host | `IMaskWindowHost.StateChanged`; When the game returns to the foreground or moves, it will be `BringWindowToTop` mask | After the mask is pinned to the top, the small window will be pinned to the top again (6.5) |
| Top penetration window | `HtmlMaskWindow` (`AllowsTransparency` + WebView2); `MusicGuidedWindow` (`WS_EX_TRANSPARENT \| WS_EX_LAYERED \| WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE`); `WindowClickThroughBehavior` | Reference and reuse |
| Window position | `WindowResizeBehavior`: Save according to physical pixels, use `SetWindowPos(SWP_NOACTIVATE)` to restore, `EnsureVisiblePosition` to clip back to the visible work area | Reuse position correction rules |
| DPI | Process-level Per-Monitor awareness, window calls `InitializeDpiAwareness()`; `DpiHelper.GetScale(hwnd)` | Small windows and subtitle floating windows do not call `InitializeDpiAwareness()`: The position and size are saved in physical pixels, set with `SetWindowPos`, and the interface unit is converted to the window’s `TransformToDevice.M11` (6.4) |
| Task Mode | Both `TaskRunner.Init/End` and Pulonia Coordinator call `TaskTriggerDispatcher.BeginTask/EndTask`, but no events | Add events (9.2) |
| Map point details | `MaskMapPointInfoPopupViewModel.UrlList` and `OpenUrl` (open with system browser) | Added "small window playback" (9.3) |
| Clipboard | `MainWindowViewModel.OnActivated`: Read the clipboard when the main window is activated and give it to the script to import and redeem the code | Add a third processor (9.4) |
| User data | `User/` is managed by the business module; `AtomicFile.WriteAllText` is written atomically; `MusicStateStore` is a reference stored by directory | Collections and history are placed in `User/GuideWindow/` (10.2) |
| Configuration | Sub-configuration of `AllConfig` automatically subscribes to changes, 500 ms anti-shake saving, full serialization each time | Only preferences and window geometry are displayed, and playback progress is not displayed |
| Tray menu | Tray `ContextMenu` in `MainWindow.xaml`, some items are displayed according to `IsPrimaryInstance` | Add "suspended small window" submenu |

Picture-in-picture (`PictureInPictureWindow`) is another feature: showing the game screen while the game is in the background. It does not affect each other with the small window, and is distinguished by the "suspended small window" on the interface.

## 5. Solution selection

### 5.1 Web Control

| Dimensions | A. `WebView2CompositionControl` (adopted) | B. Existing `WebView2` (based on HwndHost) |
| --- | --- | --- |
| The window bar overlaps the top of the web page | Yes, it is a normal WPF element | No (airspace problem). The window bar can only be placed outside the web page area, or another following window can be opened |
| Whole window transparency | `AllowsTransparency` + `Window.Opacity` | Requires `WS_EX_LAYERED` + `SetLayeredWindowAttributes`, whether it takes effect on the child window of the browser process has not been verified |
| Hover detection | WPF's `MouseEnter/MouseLeave` | The web page area cannot receive WPF mouse events and can only poll the cursor |
| Frame rate and usage | Official description may be lower than HwndHost (GraphicsCapture is used internally to capture frames) | Native |
| DRM video | cannot play | OK |
| SDK | Requires upgrade from 1.0.2592.51 (implemented with 1.0.4258.31) | Unchanged |
| Reference projects | Used in the same scenario | None |

Use A. Bilibili’s ordinary videos do not use DRM. Window bar overlay, hover display, and full window transparency are all common WPF capabilities in A. The interface can be written in a window according to MVVM. Frame rate and occupancy serve as pass conditions for step 0 technical verification (17.3). Fall back to B when the standard is not met: the window bar is changed to an independent window following the small window, and the transparency is changed to use the layered window attribute.

Supporting changes:

- `Microsoft.Web.WebView2` Upgrade to 1.0.4258.31 (same stable version as the reference project, no lower than 1.0.2957.106). It will be updated automatically during runtime, and the existing initialization failure prompt will be used when it is out of date.
- The target framework of BetterGI is already `net10.0-windows10.0.22621.0`, including the Windows SDK projection that the control depends on, and does not need to be changed.
- The parameter type of `WebViewSetup.InitializeAsync` is changed from `WebView2` to `IWebView2` implemented by both controls. Existing callers do not need to change.
- After the upgrade, the web page, script HTML mask and Yuanyuanshen host window in the software will be returned (the latter uses `CoreWebView2Controller` directly).

### 5.2 Independent WebView2 environment

| Dimensions | A. Add environment `Guide` (adopted) | B. Add Profile in environment `App` |
| --- | --- | --- |
| Browser process | Independent, video decoding or crash will not affect update log, script mask and other pages | Shared with `App` |
| Browser parameters | You can set the constant parameters required by this function | Only empty parameters of `App` can be used |
| Data Directory | `Data/WebView2/Guide/` | `Data/WebView2/App/EBWebView/WV2Profile_guide` |
| Occupy | One more set of browser processes, which only exist when the small window is open | Less |
| Included in management | Automatically registered as a storage area and grouped with existing web page data | Same as left |

Use A, corresponding to the "second independent WebView2" in the requirement. The definition is as follows:

```csharp
// WebViewEnvironmentDefinition.cs 的 WebViewEnvironments 中
/// <summary>
/// 悬浮小窗：独立浏览器进程。允许没有用户手势的媒体播放，快捷键播放、按钮切集后续播不会被自动播放策略拦截
/// </summary>
public static readonly WebViewEnvironmentDefinition Guide = new("Guide", "悬浮小窗")
{
    BrowserArguments = "--autoplay-policy=no-user-gesture-required",
};

// WebViewProfile.cs 的 WebViewProfiles 中
/// <summary>
/// 悬浮小窗网页：清理时只清缓存，保留 B 站等网站的登录
/// </summary>
public static readonly WebViewProfile Guide = new(WebViewEnvironments.Guide, WebViewProfile.DefaultProfileName, "悬浮小窗 · 网页缓存")
{
    Description = "悬浮小窗中网页的缓存，保留 B 站等网站的登录和网页设置",
};
```

- Add `WebViewEnvironments.All` and `WebViewProfiles.All` to the two items respectively. Startup verification, each process only creates an environment once, creates logs, and the storage area "floating window · web cache" (cleaned at next startup, participates in one-click cleaning) are all completed by existing mechanisms, and no new storage area provider is required.
- Browser parameters are constants and satisfy the constraint that "all process parameters in the same data directory are consistent".
- "Clear Login" is not available in the first version. When you need to log out, do it in the B station page (Q6).
- Initialization step `WebViewSetup`: Developer tools are only enabled under Debug, downloading is refused, the rendering process automatically reloads when it crashes for the first time, and instructions and a "reload" button are displayed in a small window when it crashes again.

### 5.3 Status centralized in a coordination service

The display and input status of the small window are affected by shortcut keys, window bar, game frontend, tasks, mouse hover, etc. All inputs are given to `GuideWindowService`, and the final state (6.2) is calculated by pure function `GuideWindowPresentation.Compute` according to a fixed priority. The window is only responsible for presentation. This is consistent with the practice of masking the host that "the business only reports facts and is decided by the host" to prevent multiple codes from displaying and hiding small windows.

### 5.4 Source of game window status

| Plan | Description | Conclusion |
| --- | --- | --- |
| Subscribe `IMaskWindowHost.StateChanged` | The host "remains unchanged" when the game is minimized and BetterGI is in the foreground. The semantics are different from those required by the small window; it only has data when the screenshotter is running | Not used, only use it to re-top the small window after the mask is pinned |
| Add events to the scheduler Tick | Change the core loop to run every 50 ms; Tick is not reported during pauses and inference speed tests | Not used |
| The small window service monitors system events by itself (adopted) | `SetWinEventHook` monitors `EVENT_SYSTEM_FOREGROUND` (all processes) and `EVENT_SYSTEM_MINIMIZESTART/END` of the game process; location changes continue to use `IGameWindow.ViewportChanged` | Event-driven, decoupled from Tick |

The listener is attached and released with `GameRuntimeService.Started/Stopped`, and the callback is in the interface thread. When there is no running environment (the screenshot maker is not started), automatic display, hiding and following will not be performed, and the small window will work as a normal top window. The running environment of Yuanyuanshen web version is not connected.

### 5.5 Press and hold to temporarily accelerate

| Solution | Can key combinations be used | Implementation |
| --- | --- | --- |
| A. Reuse the "press and hold" shortcut key for keyboard and mouse monitoring (adopted) | No, only single button or mouse side button | Same as one-click combat macro: `isHold: true`, use `OnKeyDownAction`, `OnKeyUpAction` |
| B. Global hotkey + polling `GetAsyncKeyState` Judgment to release | Can | Need to expand `HotKeySettingModel`; When the foreground game is run as administrator `GetAsyncKeyState` May be distorted |

Use A. Keyboard and mouse monitoring does not intercept keystrokes, and the keystrokes will be sent to the game at the same time, so it is recommended to use side mouse buttons or keys not used in the game. The existing "key conflict with Genshin Impact" reminder will automatically take effect. See Q5 for key combination support.

### 5.6 Intelligent Transparency

The game interface scene trigger proposed in version 1 (`GameUiSceneTrigger`, automatically hide or fade small windows according to dialogue and large map) is not adopted: it requires the recognition of the scheduler, and the rules are difficult to cover all interfaces. Change to just looking at the mouse pointer:

- Only takes effect when the mouse penetrates. When penetrating, the small window cannot receive mouse events, so the pointer is checked every 80 ms by `CursorInsideWindowBehavior` and `GetCursorInfo`. When the pointer is visible (`CURSOR_SHOWING`) and located on the small window, the small window fades to "faded opacity" (default 25%), revealing the game button below; it recovers when the pointer leaves or is hidden by the game (combat, running map perspective).
- Genshin Impact only displays the pointer when you need to click on the interface (dialog, map, menu), so this rule naturally covers the scenarios that the first version wants to handle, and does not require image recognition.
- Both the settings page and ⚙ menu can be turned on and off, and are enabled by default.
- Not using the "subtitle battle word" approach of the reference project.

### 5.7 Storage of collections, history and progress

Playback progress is updated every 10 seconds. Putting `AllConfig` will cause the entire configuration to be fully serialized frequently and shared by multiple instances. `User/config.json`. Therefore `GuideWindowConfig` only puts preferences and window geometry; collections and history are placed in separate JSON files under `User/GuideWindow/`, read and written with Newtonsoft, and atomically written by `AtomicFile` (10.2).

### 5.8 Clipboard

| Method | Adoption | Description |
| --- | --- | --- |
| Shortcut key "Open clipboard link in small window" | No | Open via tray menu, main window recognition or window bar address box |
| Recognize when the main window is activated | Yes | Use the existing clipboard reading timing, only prompt, not open automatically |
| Paste the address box in the window bar | Yes | The habit of ordinary browsers |
| System clipboard monitoring (`AddClipboardFormatListener`) | No | Every copy made by the user will be read in the background, which poses great privacy concerns; the above entry has covered common scenarios |

## 6. Interaction design

Principle: Commonly used operations can be completed with one click. There are buttons with configurable shortcut keys and the corresponding shortcut keys are written in the prompts; status changes have visible feedback; in any state, the tray or settings page can be used to restore the small operable window.

### 6.1 Status

The status of the small window is divided into four dimensions, which are independent of each other:

| Dimension | Value | Change method |
| --- | --- | --- |
| Open | Close / Open | Closing will release the web page (stop playing, recycle memory); opening will restore the last page |
| Show | Show/Hide | Hidden by the user, or automatically hidden by the game or tasks. Hide web pages without releasing them |
| Input | Hover interaction / Mouse penetration / Interaction mode | See picture below |
| Form | Normal / Immersive | Window Bar Buttons |

```mermaid
stateDiagram-v2
    state "悬停交互（默认）" as Hover
    state "鼠标穿透" as Through
    state "交互模式" as Interact
    [*] --> Hover
    Hover --> Through: 穿透快捷键 / 窗口栏穿透按钮
    Through --> Hover: 穿透快捷键 / 紧急恢复 / 托盘
    Hover --> Interact: 窗口栏交互按钮 / 编辑地址 / 点击网页输入框
    Through --> Interact: 窗口栏交互按钮
    Interact --> Hover: 结束（进入前是悬停交互）
    Interact --> Through: 结束（进入前是鼠标穿透）
```

The interactive mode ends when any condition is met: click the interaction button on the window bar again; click "Finish" on the window bar; press Enter or Esc in the address box; the mouse leaves the small window for more than 2 seconds (can be set, 0 means not to end automatically); the game window returns to the foreground (the user clicks on the game). At the end, if the game was in the foreground before entering, return the focus to the game (`SystemControl.FocusWindow`).

Emergency recovery: display the small window, exit interactive mode and immersive mode, turn off mouse penetration, restore opacity to 100%, move the small window back to the visible workspace and put it on top again. There are two entrances: the tray menu "Suspended Window → Restore Window" and the "Restore Window" button at the top of the settings page. After turning on mouse penetration, you can still resume operations from these two places.

### 6.2 Display rules

`GuideWindowPresentation.Compute` Judge from top to bottom. If a row is hit, the result of that row will be used:

| Priority | Conditions | Display | Mouse Penetration | Focusable | Opacity | Window Bars |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | The user is hidden; the task is running and the user is not temporarily displayed (9.2); the game is minimized or switched to the background (9.1) | No | — | — | — | — |
| 2 | Interactive Mode | Yes | No | Yes | 100% | Show |
| 3 | Temporarily displayed by the user while the task is running | Yes | Yes | No | Set value | Hide |
| 4 | Mouse penetration is turned on | Yes | Yes | No | Setting value; when smart transparency is turned on and the visible pointer is on the small window, it is min(setting value, fade value) (5.6) | Hide |
| 5 | Hover the mouse over the small window | Yes | No | No | 100% | Display; hide after the mouse is stationary for 2.5 seconds, and redisplay when moving |
| 6 | Other | Yes | No | No | Set value | Hide |

- Opacity setting value range is 20%–100%, default is 85%, step size is 10%. The lower limit is 20%, to prevent the window from being almost invisible but still blocking clicks.
- When hovering, the window bar will be displayed after 120 ms to avoid flickering when the mouse moves over it; it will be hidden after 600 ms of leaving. The menu on the window bar remains displayed during expansion.
- Reasons other than "user hiding" in line 1 are collectively referred to as "automatic hiding", and the display will be automatically restored after the reason disappears; user hiding can only be restored by the user.
- While the task is running, the user can actively press the display shortcut key to temporarily display the small window, but force the mouse to penetrate it to avoid blocking the click of the task.

### 6.3 Window bar

The window bar stacks on top of the web page, with a height of 28 DIP, an icon of 15 px, a button of 26×24 DIP, and a font size of 12. The background uses the theme's applied background color (94% opaque), following BetterGI's light and dark theme.

```text
┌────────────────────────────────────────────────────────────────────────────┐
│ ⠿ 【5.2】枫丹水下全宝箱 P3 ▾ │ ◀ ⟳ │ ⏯ 1.25x 🔊 CC ⛶ │ ★ ☰ │ ⌨ ◎ ⚙ ⋯ │ — ✕ │
└────────────────────────────────────────────────────────────────────────────┘
```

| Area | Element | Description |
| --- | --- | --- |
| Dragging and title | ⠿, title, ▾ | Press and hold ⠿ or drag the small window in the blank space. The title shows the title of the web page (remove the "_bilibili_bilibili" suffix), and the sub-P video is appended with "P3". Click the title to turn it into an address box. You can enter the URL, BV number or search term (if it is not a URL, press B site to search), press Enter to open, Esc to cancel; after pressing on the title, moving more than 4 pixels is regarded as dragging. ▾ Menu: Paste and Open, Copy Current Link, Open in Browser |
| Web page | ◀, ⟳ | Back, refresh |
| Play | ⏯, double speed, 🔊, CC, ⛶ | Pause play; click double speed to pop up the 0.5x–3x list, scroll the mouse over it to adjust step by step; 🔊 click mute, scroll the mouse to adjust the volume; CC switches the subtitle floating window; ⛶ Immersion mode |
| Favorites | ★, ☰ | ★ Favorite or unfavorite the current video (solid means already collected); ☰ menu lists the last 10 collections, the last 10 viewing records (with progress) and "Manage collections..." |
| Window | ⌨, ◎, ⚙, ⋯ | ⌨ interactive mode (displayed as ✓ after entering); ◎ mouse penetration; ⚙ settings menu (including always on top); ⋯ only appears when a button is retracted, and lists the retracted buttons |
| Close | —, ✕ | — Hide (keep the web page); ✕ Close (release the web page) |

- For buttons with configurable shortcut keys, write the corresponding shortcut key in the prompt, such as "Mouse Penetration (Ctrl+Alt+P)"; do not write it when it is not bound.
- Scroll the mouse in the empty space of the window bar to adjust the opacity.
- When the width is not enough, press the priority to include the button in the ⋯ menu, and leave at least about 60 DIP for the title in each level: less than 640 will be included in the "web page" area, less than 560 will be included in ⌨ ◎, less than 500 will be included in the "favorite" area, less than 430 will be included in double speed, 🔊, CC, ⛶. ⏯, ⚙, ⋯, —, ✕ are always retained and can be dropped down to a minimum width of 320 DIP. When the default width is 480 DIP, all buttons in the playback area are displayed.
- When editing an address, hide all buttons except the title, and the address box occupies the entire window bar.
- "Always on top" is not placed on the window bar (rarely toggled), but in the ⚙ menu.

⚙ Settings menu (quick setting, no need to open the main interface):

```text
不透明度        [────●────] 85%
☐ 鼠标穿透
☑ 始终置顶
位置            ● 跟随游戏  ○ 自由
停靠            右上 / 右下 / 左上 / 左下
移到显示器      1（游戏所在）/ 2
☐ 字幕浮窗      调整字幕位置…
☑ 智能透明
网页缩放        80% / 90% / 100% / 110%
弹幕            开 / 关（仅 B 站）
────────────────
全部设置…       打开 BetterGI 主界面的“悬浮小窗”页
```

### 6.4 Drag, zoom and position

- Window settings are `WindowStyle=None`, `ResizeMode=NoResize`, `AllowsTransparency=True`. Without the system zoom box, dragging to the edge of the screen will not trigger Windows snapping and split screen.
- Drag: Press and hold on ⠿ or an empty space in the window bar to invoke `DragMove`.
- Zoom: Transparent zoom area of ​​6 DIP on the sides and 12 DIP on the corners, only available in hover or interactive mode. Default 480×270 DIP, minimum 320×180 DIP. Scale according to the video aspect ratio in immersive mode (the ratio comes from `videoWidth`, `videoHeight` reported by the playback bridge, if not, use 16:9).
- The default position mode is Free Placement, in the upper right corner of the main monitor workspace when first opened, with a margin of 16 DIP.

Location mode:

| Mode | Saved content | When the game window is moved or zoomed |
| --- | --- | --- |
| Follow the game (default) | The docking angle (take the corner of the game client area closest to the small window at the end of dragging) and the offset relative to this corner, in physical pixels | Recalculate based on the docking angle and offset; when the game window becomes too small to fit, it will be sandwiched in the game client area |
| Free | Absolute position on the screen in physical pixels | Not moving |

- Both modes save dimensions, and the unit is also physical pixels (if not saved, the default value is converted according to the DPI of the monitor). The position and size are applied according to physical pixels with `SetWindowPos(SWP_NOACTIVATE | SWP_NOZORDER)`, which is consistent with `WindowResizeBehavior` and avoids the problem of DIP conversion under mixed DPI. The new rectangle is calculated based on the physical pixel displacement of the cursor when zooming.
- The `EnsureVisiblePosition` rule is followed when restoring: at least 120×24 pixels of the window bar area fall within a certain workspace, otherwise it will be clipped to the nearest workspace. The small window will not go out of the screen after unplugging the monitor.
- Multiple monitors: You can drag to any monitor in free mode, or use ⚙ → "Move to monitor". When the small window is not on the same monitor as the game, it will not be hidden by default when the game is switched to the background (9.1).
- Save once at the end of dragging and zooming, but not during the process.

### 6.5 Don’t steal the spotlight

After the small window is activated, Genshin Impact loses the foreground: the game no longer receives keyboard input, and BetterGI's foreground triggers stop. Therefore, small windows do not receive focus by default:

- `ShowActivated=false`, add `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` for extended style; use `SW_SHOWNOACTIVATE` for display, and `SWP_NOACTIVATE` for both mobile and pinned styles.
- `WS_EX_NOACTIVATE` only prevents activation, mouse clicks will still be delivered to the small window. You can directly click on the player and drag the progress bar while hovering, and the game will remain in the foreground.
- Enter interactive mode when keyboard input is required: remove `WS_EX_NOACTIVATE` and activate the small window; restore the style when finished and return focus to the game. When you click on the input box (site B search box, comment box) on the web page, the playback bridge reports `editFocus` and automatically enters the interactive mode.
- Backup: When not in interactive mode, if the small window accidentally becomes the foreground (for example, the focus is taken away from the web page), the focus will be returned to the game after the mouse is released.
- Show, hide, stick to top, switch penetration, and shortcut key control are not called `Activate`.
- In Genshin Impact, you need to hold down Alt (the default "mouse out" key) to move the mouse to a small window. Use hotkey feedback to prompt this when opening the small window for the first time, and only prompt once (`AltHintShown`).

Sticky: The mask host will mask `BringWindowToTop` when the game returns to the foreground or moves. The small window subscribes to `IMaskWindowHost.StateChanged` and the game foreground event, and then uses `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE)` to reposition it on top to ensure that the small window is above the mask and the subtitle floating window is above the small window. After turning off "Always on top", the small window becomes an ordinary window and is suitable for placement on the secondary screen.

### 6.6 Immersion Mode

- Site B: Trigger the "web page full screen" of the player, the player fills the web page viewport, and other content of the web page and the top bar are covered; the player controls follow site B's own rules and are hidden after the mouse is stationary. The window bar for small windows is only shown on hover as usual.
- Other websites: Inject a style to fix the largest visible video to fill the viewport and hide other elements; remove the style when exiting.
- After switching videos in the same window in the immersive state (jumping within the B site page, cutting the collection), it will automatically re-enter the full-screen web page.
- The immersion state will be remembered and used the next time you open the video (can be turned off in settings).

### 6.7 Hotkey feedback and progress line

- Hotkey feedback: When shortcut keys change the playback or window status, a 1.2-second prompt is displayed in the upper left corner of the small window, such as "Fast forward 5 seconds · 12:35 / 20:10", "Double speed 1.5x", "Opacity 85%", "Mouse penetration: on (Ctrl+Alt+P off)". The small window is not displayed when it is hidden.
- Bottom progress line: When the window bar is hidden, a 3 DIP high progress line is displayed at the bottom of the small window, and the played part uses the theme accent color. Only displays, does not respond to clicks. It will not be displayed when it is live broadcast or the duration is unknown. Can be turned off in settings.

### 6.8 Open the entrance

| Entrance | Behavior |
| --- | --- |
| Shortcut key "Show/hide small window" | Open when it is not open and restore the last page; open the homepage when there is no last page (default is the homepage of station B) |
| "Open small window" button on the settings page | Same as above |
| Tray menu "floating small window" | Show/hide, restore small window, open clipboard link, settings |
| "Small window" button for map point details | Open this video in a small window (9.3) |
| Tray menu "Open Clipboard Link" and prompts when the main window is activated | Open a link in the clipboard in a small window (9.4) |
| Enter the game | Automatically open according to settings (9.1) |

## 7. Playback control adapted to station B

### 7.1 Playback Bridge

The page-side script is injected through `AddScriptToExecuteOnDocumentCreatedAsync` and is divided into two parts: the general part `guide-bridge.js` and the site adaptation `guide-site-bilibili.js`, packaged as an embedded resource (same as `ys-input-inject.js`). When station B is revised, it only needs to change the adaptation file.

The message protocol is JSON, and the host only accepts the following types:

| Direction | Type | Content |
| --- | --- | --- |
| Page → Host | `state` | `href`, `title`, `site`, `videoKey` (10.1), `hasVideo`, `paused`, `currentTime`, `duration`, `playbackRate`, `volume` , `videoWidth`, `videoHeight`, `immersive`, `episode` (`index`, `count`, `hasPrev`, `hasNext`), `subtitleAvailable` |
| Page → Host | `subtitle` | Current subtitle text (can be empty), source (`dom` or `track`) |
| Page → Host | `event` | `videoChanged`, `ended`, `playRejected`, `editFocus`, `editBlur` |
| 宿主 → 页面 | 命令 | `play`、`pause`、`toggle`、`seekBy`、`seekTo`、`setRate`、`setVolume`、`prevEpisode`、`nextEpisode`、`setImmersive`、`enableSubtitle`、`setPageSubtitleHidden`、`setDanmaku`、`suppressAutoplayOnce`；返回 `{ ok, reason }` |

- Reporting timing: Media events (`play`, `pause`, `ratechange`, `seeked`, `volumechange`, `loadedmetadata`, `ended`) are reported immediately, and are supplemented once every second during playback; after merging, the maximum number is 4 per second. The host interpolates at double speed between two reports for progress lines and hotkey feedback.
- The command is called `window.__bgiGuide.exec(...)` by the host. The parameters are JSON serialized first, and no strings are directly spelled into the script.
- The first version only processes top-level documents (site B player is at the top level). Videos in cross-domain iframes are not controlled, and "the current page does not support this operation" is returned when executing the command.
- Use `CoreWebView2.IsMuted` to mute, which takes effect on the entire web page and does not depend on the site.
- The intra-page jump (`pushState`) is discovered by both the page script and `CoreWebView2.SourceChanged`. Afterwards, the subtitles are cleared, the temporary acceleration is ended, and 10.3 is pressed to determine whether to continue broadcasting.

```mermaid
sequenceDiagram
    participant K as 快捷键（HotKeySettingModel）
    participant S as GuideWindowService
    participant P as GuidePlayerBridge
    participant J as 页面脚本
    K->>S: SeekBy(+5)
    S->>P: ExecuteAsync(seekBy 5)
    P->>J: ExecuteScriptAsync(__bgiGuide.exec)
    J-->>P: 返回 ok=true
    J-->>P: postMessage(state)
    P-->>S: StateChanged
    S-->>S: 热键反馈“快进 5 秒 · 12:35 / 20:10”
```

### 7.2 General Control

The visible video element with the largest display area in the general part selection page (including the `bwp-video` custom element used by some videos on station B) is controlled by `play()`, `pause()`, `currentTime`, `playbackRate`, and `volume`. `play()` If it is rejected, it will return `playRejected`, and the host will prompt "The webpage refuses to play, please click the video once."

| Commands | Rules |
| --- | --- |
| Fast forward, rewind | Default is 5 seconds (1-60 seconds can be set), sandwiched between 0 and duration |
| Double speed | Step size 0.25, range 0.25–4.0; "Reset double speed" returns to 1.0 |
| Volume | Step size 10%, range 0%–100% |
| Previous episode, next episode | Implemented by site adaptation; other websites use the `rel=prev/next` link in the page. If there is no link, it will prompt "No previous episode/next episode" |

### 7.3 Station B adaptation

| Ability | Practice | When Failure |
| --- | --- | --- |
| Recognize video | Read `bvid`, sub-P and title from `__INITIAL_STATE__` of the page; read `ep` of the drama | Fall back to the parsed URL |
| Playback control | When the page exposes the player object, its interface will be called first, otherwise the video element will be operated | Universal control |
| Immersive Mode | Click the "Web Page Full Screen" button of the player, and use the screen mode attribute of the player container to determine whether it has been entered. Repeated calls will result in the same result | Universal CSS Focus |
| Cut set | Point P: Navigate after setting adjacent `p` parameters in the current URL, retain the source parameters, and remove `t`. Collections and Episodes: Click the item adjacent to the current item in the collection list, or the player's "Next" button. No looping between beginning and end | Prompt "No previous/next episode" |
| Subtitles | Chinese subtitles are automatically turned on after a new video or episode is loaded (normal Chinese first, followed by AI Chinese); if the user manually turns off or changes the language in this episode, there will be no further intervention. Read and report the text of the subtitle layer of the player | Do not report subtitles |
| Barrage | Operate the player's barrage switch | Menu item is unavailable |
| Progress coordination | After `currentTime` has exceeded 3 seconds after the page is loaded, Station B is deemed to have continued broadcasting according to its own history, and the small window will no longer jump | — |
| Link identification | `bilibili.com/video/BV…`, `/video/av…`, `b23.tv/…`, `/bangumi/play/ep…`, `/bangumi/play/ss…`, plain text BV number; `m.bilibili.com` Change to desktop site address | Treat as a normal URL |
| External protocol | The webpage tried to open `bilibili://` and was canceled when waiting for the client protocol | — |
| Log in | Scan the QR code to log in in the small window, and the login status is saved in the `Guide` environment | — |

The specific selector and player interfaces are subject to the B site page at the time of implementation. All are written in `guide-site-bilibili.js` and the verification date is indicated. Adaptation failure only affects the corresponding capabilities and falls back to general control, without affecting the page itself.

### 7.4 Web Security Policy

The small window opens a third-party web page and is treated as untrustworthy content:

- Do not register HostObject, do not map virtual hosts, and do not open any local files.
- The host only accepts message types in 7.1, performs range verification on values, and does not execute scripts or instructions from web pages.
- New window requests only allow http and https to be opened in a small window (search results and recommended videos of station B are opened in a new tab by default). `WebViewOptions` Adds `NewWindowPolicy` (`OpenInBrowser` is the default value, there are also `Reject`, `NavigateInPlace`), replacing the existing `OpenNewWindowInBrowser` Boolean value. `HtmlMaskWindow` is changed to `Reject`, and other callers remain unchanged.
- Navigation only allows http, https; `file:` and other protocols will be cancelled.
- Permission requests (notifications, camera, microphone, read clipboard, geolocation) are always denied.
- Downloads are always rejected (no download directory is set).

## 8. Shortcut keys

### 8.1 List and default scheme

A new first-level grouping "suspended window" has been added to the shortcut page. Show/hide, play/pause, rewind, and fast forward use the keyboard and mouse monitoring of the four direction keys by default, and the other items are not bound by default. The settings page provides "one-click to fill in the default shortcut keys" and only restores the empty values ​​in these four items.

| Features | Configuration Properties | Default Values ​​| Default Type |
| --- | --- | --- | --- |
| Show/hide small window | `GuideToggleHotkey` | Down | Keyboard and mouse monitoring |
| Play/Pause | `GuidePlayPauseHotkey` | Up | Keyboard and mouse monitoring |
| Rewind | `GuideSeekBackwardHotkey` | Left | Keyboard and mouse monitoring |
| Fast forward | `GuideSeekForwardHotkey` | Right | Keyboard and mouse monitoring |
| Double speed increase | `GuideSpeedUpHotkey` | Empty | Global hotkey |
| Double speed reduction | `GuideSpeedDownHotkey` | Empty | Global hotkey |
| Reset multiplier to 1x | `GuideSpeedResetHotkey` | Empty | Global hotkey |
| Press and hold to temporarily accelerate | `GuideBoostHotkey` | Empty | Keyboard and mouse monitoring (press and hold) |
| opacity increase | `GuideOpacityUpHotkey` | empty | global hotkeys |
| Opacity lowered | `GuideOpacityDownHotkey` | Empty | Global hotkeys |
| Mouse penetration switch | `GuideClickThroughHotkey` | Empty | Global hotkey |
| Subtitle floating window switch | `GuideSubtitleHotkey` | Empty | Global hotkey |

- Each item still saves the two attributes "shortcut key + type" according to the convention of `HotKeyConfig`; except for the four items in the table, the other shortcut key values ​​are `""`.
- All four direction keys use keyboard and mouse monitoring, and the key presses will be transmitted to the game at the same time.
- One-click filling only restores the currently empty items among the four default shortcut keys, and skips the keys already occupied by other functions (use `HotKeySettingModel.AreConflicting` to compare with all registered items). The remaining eight items will not be filled in, nor will the user's existing bindings be cleared.

### 8.2 Behavior

- The shortcut key callback directly calls `IGuideWindowService`, and the service internally switches to the interface thread.
- When the small window is not open, only the "Show/Hide Small Window" shortcut key will open the small window, and other shortcut keys will not do anything.
- When the small window is open but hidden, the playback shortcut keys still take effect, and you can only listen to the sound.
- When the game chat box is open, global hotkeys are blocked by `ChatUiHotkeyGuard`, consistent with other functions.
- Cloud Yuanshen web version instances do not register any hotkeys (existing rules). The first version of the small window is only available in the main instance, and the callback of this set of shortcut keys in the sub-instance returns directly (Q3).

### 8.3 Press and hold to temporarily accelerate

- Press: Remember the current multiplier and change it to the temporary multiplier (default 2.0x, range 1.25–4.0), and the hotkey feedback displays "Temporary 2.0x".
- Release: Restore the memorized double speed.
- End early and resume double speed in the following situations: switching video or page navigation, hiding or closing small windows, starting a task, and emergency recovery. When the user manually changes the multiplier while pressing and holding it, the user's new multiplier will no longer be overwritten after releasing the key.
- Temporary double speed does not write video records and collections.
- Only the first time of multiple presses caused by automatic repetition of system keys will be processed.

### 8.4 Shortcut keys in the settings page

`HotKeyPageViewModel` is a singleton, and the "suspended window" group is exposed as `GuideHotKeyDirectory`. Inject it into the settings page ViewModel and directly bind the `HotKeySettingModel` instance in it. The shortcut page and the settings page edit the same group of objects, and registration only occurs once. The list template of the settings page is placed in the settings page's own resources and does not depend on the resources of the shortcut page.

## 9. Linkage

### 9.1 Automatically show and hide

| Settings | Default | Description |
| --- | --- | --- |
| When entering the game | Restore the last state | Do not open automatically / Restore the last state (the small window is opened when the last time you exit BetterGI) / Always open. The timing is `GameRuntimeService.Started` |
| Hide when the game is minimized or switched to the background | On | Automatically hide when the foreground changes to a program other than the game or BetterGI, and restore when returning to the game |
| The small window will not be automatically hidden when using other monitors | On | When the small window is not on the same monitor as the game window, it will only be hidden when the game is minimized |
| Pause video when hiding | Off | Effective for both user hiding and automatic hiding; there are other settings for hiding caused by tasks (9.2) |

- The frontend remains unchanged when it belongs to BetterGI itself (main window, small window in interactive mode), and users can directly see the effect when adjusting small window settings on the main interface.
- No automatic play when automatically opened: the first automatic play after the web page is loaded will be paused once (`suppressAutoplayOnce`) to avoid sudden sound when entering the game. Play as usual when opened from favorites, history, map points, and clipboard.

### 9.2 Task status linkage

`TaskTriggerDispatcher` New event:

```csharp
/// <summary>
/// 进入或退出任务模式时触发，参数为是否在任务中。
/// 在调用 BeginTask / EndTask 的线程上触发，订阅方自行切换线程
/// </summary>
public event EventHandler<bool>? TaskModeChanged;
```

`BeginTask`, `EndTask` are only triggered outside the lock when the state actually changes. Both `TaskRunner` and Pulonia coordinator go through these two methods, so independent tasks, schedulers, one-stop services, and task plans can all be covered.

```mermaid
sequenceDiagram
    participant R as TaskRunner / Pulonia
    participant D as TaskTriggerDispatcher
    participant S as GuideWindowService
    participant W as 小窗
    R->>D: BeginTask()
    D-->>S: TaskModeChanged(true)，任务线程
    S->>W: BeginInvoke(Send)：暂停视频、自动隐藏
    R->>R: 激活游戏窗口，执行任务
    R->>D: EndTask()
    D-->>S: TaskModeChanged(false)
    S->>W: 按设置恢复显示，不自动继续播放
```

| Settings | Default |
| --- | --- |
| Hide small window when executing tasks | Open |
| Pause video when task starts | On |
| Restore the small window after the task is over | Open |

- The original text of the requirement is "automatic shutdown". This design is implemented as "hide and pause", retaining the page and progress, and you can continue to watch it after the task is completed (Q9).
- Hidden requests are delivered with `DispatcherPriority.Send`, completing before the first click of the task.
- Automatic pathfinding tasks that directly hold task locks and do not pass through `BeginTask` are not covered. [Independent Task Contract](task-contract.md) The unified session lease in Section 6.3 will be naturally overwritten after implementation.

### 9.3 Mask map points

In the map point details, each link is a capsule button, with a small "Open in another way" icon attached to the right (only displayed in the main instance):

```text
┌ 宝箱 · 枫丹廷 ──────────────────── [隐藏] ✕ ┐
│ 位于水下洞穴入口……                            │
│ ( 视频攻略 │ ⧉ )  ( 图文攻略 │ ⧉ )           │
└─────────────────────────────────────────────┘
```

- Set "Map point videos to be opened in small windows by default" to be on by default: when clicking on the link itself, links that can be identified as video pages (`GuideLinkResolver.IsVideoUrl`) are opened in small windows, and other links are opened in browsers; the icon on the right is "Open in browser". When this setting is turned off, click the link to open it in a browser, and the icon on the right is "Open in a floating window".
- `MaskMapPointInfoPopupViewModel` Added `IsGuideWindowAvailable`, `IsGuideWindowPreferred` (read settings every time you open details) and `OpenUrlAlternateCommand`; `OpenUrl` Select the opening method according to the above rules and call `IGuideWindowService.Open(new GuideOpenRequest(url, GuideOpenSource.MapPoint))`.

### 9.4 Open clipboard link

Identification rule (`GuideLinkResolver`): The text length does not exceed 1000, and the first match is taken. Bilibili videos, dramas, short links and plain text BV numbers are identified according to 7.3; the tray menu and address box paste also accept any http and https URLs.

- Tray menu: Read the clipboard in the interface thread (ignore if it fails), and open it in a small window if the recognition is successful. When the recognition fails, a prompt "There is no openable link in the clipboard" is displayed in the small window; a Toast prompt is used when the small window is not opened.
- Main window activation: Add a third processor after the script import and redemption code of `MainWindowViewModel.OnActivated`. Only identify B station links; do not ask if they are the same as the last asked link or the current video in the small window. Ask to use `ThemedMessageBox.QuestionAsync` ("Yes" is opened in the small window, "No" is not processed), which is consistent with the interaction of redemption code recognition; the prompt states that it can be turned off on the settings page. Set "Identify Bilibili Links in Clipboard" to on by default.

### 9.5 Intelligent Transparency

Fade by pressing the mouse pointer, see 5.6 and 6.2 line 4. 1st edition scenario rules (dialogue, large map) are not used.

## 10. Collection, history and progress memory

### 10.1 Video identification

| Website | Logo | Example |
| --- | --- | --- |
| B station video | `bilibili:{bvid}:p{分P}` | `bilibili:BV1xx411c7mD:p3` |
| Station B drama | `bilibili:ep{id}` | `bilibili:ep123456` |
| Others | Normalized URL: remove the `#` fragment, remove the `spm_id_from`, `vd_source`, `from`, `share_*`, `utm_*`, `t` and other parameters, and sort the remaining parameters | — |

After the page is loaded, the `videoKey` reported by the playback bridge shall prevail, so you can also get the BV number after opening it with the av number or short link. When navigation could only be parsed from the URL before, the parsed results were used to find records.

### 10.2 Data and files

```text
User/GuideWindow/
  favorites.json    收藏，只在增删改时写入
  history.json      观看记录与上次的页面，节流写入
```

```csharp
/// <summary>
/// 一条收藏
/// </summary>
public sealed class GuideFavorite
{
    /// <summary>收藏 Id（GUID）</summary>
    public string Id { get; set; } = "";

    /// <summary>视频标识，见 10.1</summary>
    public string VideoKey { get; set; } = "";

    /// <summary>标题，用户可以重命名</summary>
    public string Title { get; set; } = "";

    /// <summary>打开用的网址</summary>
    public string Url { get; set; } = "";

    /// <summary>收藏时间</summary>
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>最近一次从收藏打开的时间</summary>
    public DateTimeOffset? LastOpenedAt { get; set; }
}

/// <summary>
/// 一条观看记录
/// </summary>
public sealed class GuideWatchRecord
{
    /// <summary>视频标识，见 10.1</summary>
    public string VideoKey { get; set; } = "";

    /// <summary>标题</summary>
    public string Title { get; set; } = "";

    /// <summary>打开用的网址</summary>
    public string Url { get; set; } = "";

    /// <summary>观看位置（秒）</summary>
    public double Position { get; set; }

    /// <summary>时长（秒），未知为 0</summary>
    public double Duration { get; set; }

    /// <summary>倍速，不含临时加速</summary>
    public double PlaybackRate { get; set; } = 1;

    /// <summary>是否已看完</summary>
    public bool Finished { get; set; }

    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
```

- The maximum history is 200, press `UpdatedAt` to eliminate. `history.json` Also save the last page URL for re-opening.
- Use Newtonsoft for reading and writing (UTF-8 without BOM), and `AtomicFile.WriteAllText` for writing. When the read fails, rename the original file to `.invalid-{时间}` and keep it, and then use empty data to avoid overwriting the user's collection.
- `GuideLibraryStore` is a singleton, holds data in memory, locks it when modified, and saves it in the thread pool for execution.
- The first version of the small window is only available on the main instance, and no multiple processes can write at the same time.

### 10.3 Save and restore

save:

- Save every 10 seconds during playback; also save when pausing, ending playback, switching videos, page navigation, hiding or closing small windows, and exiting BetterGI.
- Positions less than 10 seconds are not recorded. It is counted as finished when it is less than 15 seconds from the end or when `ended` is received (`Finished=true`, the position is reset to zero).
- During temporary acceleration, the speed recorded is the double speed before acceleration.

Resume is determined by the setting "Resume", the default is "When opened from favorites or history":

| Setting value | When to jump to the last position |
| --- | --- |
| When opening from favorites or history (default) | Only when opening from ☰ menu, settings page favorites list |
| All videos | When opening recorded videos in any way |
| Close | Never |

- Jump conditions: There is a record, not finished, and `currentTime` does not exceed 3 seconds after the web page is loaded (the website does not continue broadcasting by itself). After the jump, it says "Continued from 12:34".
- Set "Restore Double Speed" to be on by default, and restore the recorded double speed at the same time.

## 11. Subtitle floating window

```text
              ┌────────────────────────────────────────┐
              │  从这里潜入水下，沿着右侧岩壁一直向前     │
              └────────────────────────────────────────┘
```

- Independent window `GuideSubtitleWindow`: transparent, on top, extended style `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, mouse penetration by default, does not appear in Alt+Tab.
- Appearance: white text with dark strokes, translucent rounded background; up to two lines. If it cannot fit, reduce the font size to the lower limit first, and then truncate it. The default font size is 22 (12–48), the background opacity is 40% (0%–80%), and the width does not exceed 60% of the game screen.
- Position: Follow the game by default, horizontally centered in the game screen, 22% from the bottom (above the Genshin Impact dialogue subtitles). Like the small window, there are two modes: "Follow Game" and "Free".
- Adjustment: Small window ⚙ → "Adjust subtitle position...", or the button on the settings page, enter the adjustment mode: cancel penetration, display dotted border and "Finish" button; drag to move the position, drag the lower right corner to adjust the width, Ctrl+wheel to adjust the font size; click "Finish" or press Esc to end and save.
- Subtitle source: text reported by the playback bridge. Station B reads the player subtitle layer, and other websites read the current subtitles of the HTML5 subtitle track in the displayed state. The floating window is hidden when there are no subtitles.
- Subtitles in the web page are hidden by default when the floating window is opened (set "Hide subtitles in the web page when the floating window is opened"). Hidden only changes the visibility, the playback bridge can still read the text.
- Display conditions: The switch is on, the small window is open and is being displayed, and there is currently subtitle text. Regardless of whether the small window is hidden due to user operations, tasks, or the game is switched to the background, the subtitle floating window will be hidden simultaneously; when the small window is restored to display, if there is still subtitle text, it will be restored simultaneously.

## 12. Settings

### 12.1 Settings page

A new "floating small window" (`GuideWindowSettingsPage`) is added to the main interface navigation between "Automatic Play" and "Shortcut Keys". The widget ⚙ → “All Settings…” will display the BetterGI main window and navigate to this page.

```text
悬浮小窗
边玩边看攻略视频的置顶小窗。                    [打开小窗] [隐藏] [恢复小窗]

主页                                        [https://www.bilibili.com/      ]

▸ 外观与窗口        不透明度 85% · 始终置顶 · 跟随游戏
    不透明度                                      [──────●──] 85%
    始终置顶                                                     [开]
    位置                                          [跟随游戏 ▾]
    沉浸模式下按视频比例缩放                                     [开]
    显示底部进度线                                               [开]
▸ 鼠标穿透与交互
    鼠标穿透                                                     [关]
    智能透明（穿透时指针经过自动淡化）                           [开]
    淡化后的不透明度（开启智能透明时显示）        [──●──────] 25%
    交互模式自动结束                             [离开小窗 2 秒后 ▾]
▸ 自动显示隐藏      进入游戏时恢复上次状态 · 任务时隐藏
    （9.1、9.2 中的各项）
▸ 播放习惯          快进 5 秒 · 临时加速 2.0x · 从收藏或历史打开时续播
    快进/快退步长、倍速步长、临时加速倍率、音量步长、续播、恢复倍速、
    自动开启中文字幕、记住沉浸模式
▸ 字幕浮窗          关
    开关、字号、背景不透明度、隐藏网页内字幕、[调整字幕位置…]
▸ 快捷键            已绑定 4 / 12                     [一键填入默认快捷键]
    （“悬浮小窗”分组的快捷键列表；冲突和注册失败直接显示在对应行）
    ⓘ 默认使用键鼠监听：Down 显示或隐藏、Up 播放或暂停、Left 快退、Right 快进。
      其余快捷键默认留空；方向键会同时传给游戏。
▸ 收藏与历史        收藏 18 · 历史 76
    收藏列表：标题、网站、上次进度  [打开] [重命名] [删除]
    [清空观看记录]
▸ 网页数据与链接
    小窗使用独立的网页环境，B 站登录只保存在小窗中。缓存可以在
    “设置 → 存储空间”中清理，清理不会退出登录。         [打开存储空间]
    地图点位视频默认用小窗打开                                   [开]
    主界面激活时识别剪贴板中的 B 站链接                          [开]
```

- Using `ui:CardExpander`, below the title is a description of the group; the "small window" card displays the current status (showing, hidden and reason), and the shortcut keys and collection groups display real-time summaries, which can also be seen when folded. "Appearance and Windows" is expanded by default, and the rest are collapsed.
- Read-only summary text bound to write `Mode=OneWay`.
- "The floating window can only be used in the main instance" is displayed at the top of the page in the sub-instance, and the remaining controls are disabled (Q3).

### 12.2 Configuration model

`AllConfig` Added `public GuideWindowConfig GuideWindowConfig { get; set; } = new();`. `GuideWindowConfig` is `[Serializable] public partial class GuideWindowConfig : ObservableObject`, and the field is `[ObservableProperty]`.

| Field | Type | Default | Description |
| --- | --- | --- | --- |
| `HomeUrl` | string | `https://www.bilibili.com/` | Home |
| `WasOpen` | bool | false | Whether the small window is opened for "restore last state". Write when opening or closing the small window, not when exiting (the configuration is saved before the host service when exiting) |
| `AutoOpenOnGameStart` | `GuideAutoOpenMode` | `RestoreLast` | `Never` / `RestoreLast` / `Always` |
| `HideWhenGameInactive` | bool | true | 9.1 |
| `KeepVisibleOnOtherMonitor` | bool | true | 9.1 |
| `PauseWhenHidden` | bool | false | 9.1 |
| `HideDuringTask`、`PauseDuringTask`、`RestoreAfterTask` | bool | true | 9.2 |
| `Opacity` | double | 0.85 | 0.2–1.0 |
| `IsClickThrough` | bool | false | mouse penetration |
| `InteractionAutoExitSeconds` | int | 2 | 0 means not to end automatically |
| `Topmost` | bool | true | always on top |
| `PositionMode` | `GuidePositionMode` | `Free` | `FollowGame` / `Free` |
| `FollowAnchor` | `GuideAnchor` | `TopRight` | Stop angle of follow mode |
| `FollowOffsetX`, `FollowOffsetY` | int? | null | The distance relative to the docking angle, physical pixels; if it is empty, 16 DIP will be converted according to the DPI of the monitor where the game is located and used |
| `FreeLeft`, `FreeTop` | int? | null | Free mode position, physical pixel |
| `WindowWidth`, `WindowHeight` | int? | null | Physical pixels; when empty, convert 480×270 DIP according to the DPI of the display and use it, the minimum is 320×180 DIP |
| `Immersive`, `RememberImmersive` | bool | false, true | Immersion state and whether to remember |
| `LockAspectInImmersive` | bool | true | 6.4 |
| `ShowProgressLine` | bool | true | 6.7 |
| `ZoomFactor` | double | 1.0 | Web page zoom |
| `SeekSeconds` | int | 5 | 1–60 |
| `RateStep` | double | 0.25 | |
| `BoostRate` | double | 2.0 | 1.25–4.0 |
| `VolumeStep` | double | 0.1 | |
| `ResumeMode` | `GuideResumeMode` | `FromLibrary` | `FromLibrary` / `Always` / `Never` |
| `RestorePlaybackRate` | bool | true | 10.3 |
| `AutoEnableChineseSubtitle` | bool | true | 7.3 |
| `SubtitleWindowEnabled` | bool | false | Section 11 |
| `SubtitleFontSize` | double | 22 | 12–48 |
| `SubtitleBackgroundOpacity` | double | 0.4 | 0–0.8 |
| `HidePageSubtitle` | bool | true | Section 11 |
| `SubtitleCenterXRatio`, `SubtitleBottomRatio`, `SubtitleWidthRatio` | double | 0.5, 0.22, 0.6 | The horizontal center, distance from the bottom, and maximum width of the subtitle floating window in the game screen are all proportional, and will remain at the same position after changing the resolution |
| `SmartFadeEnabled` | bool | true | 5.6 |
| `SmartFadeOpacity` | double | 0.25 | 0.1–0.8 |
| `OpenMapVideoInWindow` | bool | true | 9.3 |
| `ClipboardPromptEnabled` | bool | true | 9.4 |
| `AltHintShown` | bool | false | When opening the small window for the first time, it will prompt "Hold down Alt and move the mouse to the small window to operate", and it will only prompt once |

- Window geometry is only written at the end of dragging and zooming; the configuration save link has 500 ms of anti-shake and will not be frequently written to disk.
- The value is clamped into the legal range when reading, and illegal enumeration values ​​fall back to the default value.
- The enumeration has a single purpose. It is placed in the same file as `GuideWindowConfig` and serialized into a string (`JsonStringEnumConverter<T>`).

## 13. Layering and class design

```text
View           GuideWindow：透明置顶窗口、WebView2CompositionControl、窗口栏、缩放区、热键反馈、进度线
               GuidePlayerBridge：注入脚本、收发消息、执行命令，实现 IGuidePlayer
               GuideSubtitleWindow：字幕浮窗
               GuideWindowSettingsPage：设置页
               WindowInputStyleBehavior：切换 WS_EX_TRANSPARENT、WS_EX_NOACTIVATE、WS_EX_TOOLWINDOW
               CursorInsideWindowBehavior：穿透时轮询可见指针是否在窗口上（智能透明）
               ButtonContextMenuBehavior、MenuOptionsBehavior：按钮左键打开菜单；按选项列表生成菜单项
               MaskWindow.xaml：点位链接增加“换一种方式打开”按钮
ViewModel      GuideWindowViewModel、GuideSubtitleWindowViewModel、GuideWindowSettingsPageViewModel
               接入点：MaskMapPointInfoPopupViewModel、MainWindowViewModel、HotKeyPageViewModel、NotifyIconViewModel
Service        GuideWindowService（IGuideWindowService）：唯一的状态协调者；打开关闭、显示规则、命令、联动
               GuideWindowState：供窗口绑定的状态
               GuideWindowPresentation：显示规则纯函数
               GuideGameWatcher：游戏前台、最小化、位置事件
               GuideLibraryStore：收藏、历史、进度
               GuideLinkResolver：链接识别、规范化、视频标识
               IGuidePlayer、GuidePlayerState、GuidePlayerCommand：播放器抽象
               IGuideWindowView、IGuideSubtitleView：窗口抽象，服务通过 Func 工厂创建，不引用 View 类型
GameTask       TaskTriggerDispatcher.TaskModeChanged、IsInTask
Core/Config    GuideWindowConfig；HotKeyConfig 新增 21 组属性；AllConfig 新增配置节
Infrastructure WebViewEnvironments.Guide、WebViewProfiles.Guide；WebViewSetup 支持 IWebView2；WebViewOptions.NewWindowPolicy
Resources      JavaScript/guide-bridge.js、JavaScript/guide-site-bilibili.js（嵌入资源）
```

Dependency direction: View → ViewModel → Service → GameTask/Core/Infrastructure. `IGuidePlayer`, `IGuideWindowView`, `IGuideSubtitleView` are defined in the Service layer, and `GuidePlayerBridge`, `GuideWindow`, and `GuideSubtitleWindow` of the View layer implement them; the service creates windows through `Func<IGuideWindowView>` and does not reference the WebView2 control and window type. GameTask only publishes events and does not reference the widget service. The namespaces are `BetterGenshinImpact.Service.Guide` and `BetterGenshinImpact.View.Controls.Guide` (do not use `GuideWindow` to avoid conflict with class names).

```mermaid
classDiagram
    class IGuideWindowService {
        <<interface>>
        +GuideWindowState State
        +Open(request)
        +ToggleVisible()
        +Close()
        +RestoreEmergency()
        +TogglePlay()
        +SeekBy(seconds)
        +ChangeRate(step)
        +ResetRate()
        +BeginBoost()
        +EndBoost()
        +ChangeVolume(step)
        +ToggleMute()
        +SwitchEpisode(offset)
        +ToggleClickThrough()
        +ToggleInteraction()
        +ToggleImmersive()
        +ToggleSubtitle()
        +ChangeOpacity(step)
        +OpenFromClipboard()
    }
    class GuideWindowService {
        <<planned>>
    }
    class GuideWindowPresentation {
        <<planned>>
        +Compute(inputs)$ GuidePresentation
    }
    class GuideGameWatcher {
        <<planned>>
        +Attach(runtime)
        +Detach()
        +event Changed
    }
    class IGuidePlayer {
        <<interface>>
        +GuidePlayerState State
        +event StateChanged
        +event SubtitleChanged
        +ExecuteAsync(command) GuideCommandResult
        +Navigate(url)
        +SetMuted(muted)
    }
    class GuidePlayerBridge {
        <<planned>>
    }
    class GuideLibraryStore {
        <<planned>>
        +Favorites
        +FindRecord(videoKey) GuideWatchRecord
        +UpdateProgress(record)
        +ToggleFavorite(state)
        +Flush()
    }
    class GuideLinkResolver {
        <<planned>>
        +TryResolve(text, allowAnyUrl, link)$ bool
        +GetVideoKey(url)$ string
    }
    class TaskTriggerDispatcher {
        <<existing_extension>>
        +bool IsInTask
        +event TaskModeChanged
    }
    class IGuideWindowView {
        <<interface>>
        +IGuidePlayer Player
        +ShowWithoutActivation()
        +HideWindow()
        +SetBounds(rect)
        +ActivateForInput()
    }
    class GuideWindow {
        <<planned>>
    }
    class GuideWindowViewModel {
        <<planned>>
    }
    class GuideSubtitleWindow {
        <<planned>>
    }

    GuideWindowService ..|> IGuideWindowService
    GuideWindowService --> GuideWindowPresentation
    GuideWindowService --> GuideGameWatcher
    GuideWindowService --> IGuidePlayer
    GuideWindowService --> GuideLibraryStore
    GuideWindowService ..> GuideLinkResolver
    GuideWindowService ..> TaskTriggerDispatcher : 订阅 TaskModeChanged
    GuideWindowService --> IGuideWindowView
    GuideWindow ..|> IGuideWindowView
    GuidePlayerBridge ..|> IGuidePlayer
    GuideWindow --> GuideWindowViewModel
    GuideWindow --> GuidePlayerBridge
    GuideWindowViewModel --> IGuideWindowService
    GuideSubtitleWindow ..> IGuideWindowService
```

`GuideWindowService` Responsibilities:

- Hold the small window: created through `Func<IGuideWindowView>` and released when closed. There is only one small window at the same time; the subtitle floating window is also created and closed through `Func<IGuideSubtitleView>`.
- Summary input: user preferences in configuration, hover, pointer and interaction status reported by window ViewModel, `GuideGameWatcher`, `TaskModeChanged`. When any input changes, `GuideWindowPresentation.Compute` is called, the result is written to `GuideWindowState` (`ObservableObject`), and the window is bound to it.
- Command: Shortcut keys, window bar, map, clipboard, and tray all call the same set of methods. Pass `IGuidePlayer` when a player is needed; return directly when the small window is not opened.
- Life cycle: implement `IHostedService`, subscribe to `GameRuntimeService.Started/Stopped`, `TaskModeChanged` and mask host's `StateChanged` when starting; save video records, write collections and history files when stopping. No subscription in child instances (`IsAvailable` is false).
- Thread: The public method can be called in any thread. Internally, `BeginInvoke` is used to switch to the interface thread. `Dispatcher.Invoke` is not used.

New and modified files:

| File | Layer | Content |
| --- | --- | --- |
| `Infrastructure/WebView/WebViewEnvironmentDefinition.cs` | Infrastructure | `Guide` Environment, join `All` |
| `Infrastructure/WebView/WebViewProfile.cs` | Infrastructure | `Guide` Profile, join `All` |
| `Infrastructure/WebView/WebViewOptions.cs` | Infrastructure | `NewWindowPolicy` Enumerations and properties, replacing `OpenNewWindowInBrowser` |
| `Infrastructure/WebView/WebViewSetup.cs` | Infrastructure | Parameter changed to `IWebView2`; Implementation `NavigateInPlace` |
| `BetterGenshinImpact.csproj` | — | Upgrade `Microsoft.Web.WebView2`; two scripts as embedded resources |
| `Core/Config/GuideWindowConfig.cs` | Core | Configuration and Enumeration |
| `Core/Config/AllConfig.cs` | Core | New `GuideWindowConfig` |
| `Core/Config/HotKeyConfig.cs` | Core | 12 sets of shortcut key attributes |
| `GameTask/TaskTriggerDispatcher.cs` | GameTask | `TaskModeChanged`、`IsInTask` |
| `Service/Guide/IGuideWindowService.cs` | Service | Interface, `GuideOpenRequest`, `GuideOpenSource` |
| `Service/Guide/IGuideWindowView.cs` | Service | Window interface for small windows and subtitle floating windows |
| `Service/Guide/GuideWindowService.cs` | Service | Coordination Service |
| `Service/Guide/GuideWindowState.cs` | Service | Status for window binding |
| `Service/Guide/GuideWindowPresentation.cs` | Service | Display Rules |
| `Service/Guide/GuideGameWatcher.cs` | Service | System event monitoring |
| `Service/Guide/GuideLibraryStore.cs` | Service | Storage of collections and history |
| `Service/Guide/GuideLibraryModels.cs` | Service | `GuideFavorite`、`GuideWatchRecord` |
| `Service/Guide/GuideLinkResolver.cs` | Service | Link Identification |
| `Service/Guide/IGuidePlayer.cs` | Service | Player interface, `GuidePlayerState`, `GuidePlayerCommand`, `GuideCommandResult` |
| `Resources/JavaScript/guide-bridge.js` | Resources | Universal Playback Bridge |
| `Resources/JavaScript/guide-site-bilibili.js` | Resources | Bilibili Adaptation |
| `View/Windows/GuideWindow.xaml(.cs)` | View | Small window |
| `View/Windows/GuideSubtitleWindow.xaml(.cs)` | View | Subtitle floating window |
| `View/Controls/Guide/GuidePlayerBridge.cs` | View | The host side of the playback bridge |
| `View/Behavior/WindowInputStyleBehavior.cs` | View | Penetrate, inactive, not appear in Alt+Tab |
| `View/Behavior/CursorInsideWindowBehavior.cs` | View | Intelligent and transparent pointer detection |
| `View/Behavior/ButtonContextMenuBehavior.cs` | View | Left-click the button to open the menu, execute commands before opening and after closing |
| `View/Behavior/MenuOptionsBehavior.cs` | View | Press `GuideMenuOption` list to generate menu items |
| `View/Pages/GuideWindowSettingsPage.xaml(.cs)` | View | Settings Page |
| `ViewModel/Windows/GuideWindowViewModel.cs` | ViewModel | Small window; `GuideMenuOption` |
| `ViewModel/Windows/GuideSubtitleWindowViewModel.cs` | ViewModel | Subtitle floating window |
| `ViewModel/Pages/GuideWindowSettingsPageViewModel.cs` | ViewModel | Settings Page |
| `ViewModel/Pages/GuideLibraryItemViewModels.cs` | ViewModel | Favorites, viewing history list items and drop-down options on the settings page |
| Existing files | Each layer | `HotKeyPageViewModel` (grouped with `GuideHotKeyDirectory`), `MaskMapPointInfoPopupViewModel`, `MaskWindow.xaml`, `MainWindowViewModel`, `MainWindow.xaml` (navigation and tray menu), `NotifyIconViewModel`, `HtmlMaskWindow.xaml.cs` (changed to `NewWindowPolicy.Reject`), `App.xaml.cs` |

Dependency registration (`App.xaml.cs`):

```csharp
// 悬浮小窗：服务只依赖窗口接口，窗口按需创建
services.AddSingleton<GuideLibraryStore>();
services.AddTransient<GuideWindowViewModel>();
services.AddTransient<GuideWindow>();
services.AddSingleton<Func<IGuideWindowView>>(sp => () => sp.GetRequiredService<GuideWindow>());
services.AddTransient<GuideSubtitleWindowViewModel>();
services.AddTransient<GuideSubtitleWindow>();
services.AddSingleton<Func<IGuideSubtitleView>>(sp => () => sp.GetRequiredService<GuideSubtitleWindow>());
services.AddSingleton<GuideWindowService>();
services.AddSingleton<IGuideWindowService>(sp => sp.GetRequiredService<GuideWindowService>());
services.AddHostedService(sp => sp.GetRequiredService<GuideWindowService>());
services.AddView<GuideWindowSettingsPage, GuideWindowSettingsPageViewModel>();
```

## 14. Implement constraints

| Agreement (AGENTS.md) | How to do this function |
| --- | --- |
| Add a new window to enable the theme background | Small windows and subtitle floating windows are transparent overlay windows, the same as MaskWindow, HtmlMaskWindow, and Picture-in-Picture. Mica/Acrylic cannot be used (conflicts with `AllowsTransparency`). Window bars, menus, and prompts use WPF-UI theme resources to follow the light and dark theme. This is an exception to the convention, see D8 |
| Dialog box | Use `ThemedMessageBox`; for light prompts, use Toast or hotkey feedback in the small window |
| MVVM | ViewModel inherits `ObservableObject`, use `[ObservableProperty]`, `[RelayCommand]`; use Behaviors for hovering, dragging, penetration, and inactivation; WebView2 initialization and message processing belong to control interaction, and are placed after `GuidePlayerBridge` and window code |
| Binding direction | Read only, compute, display text binding write `Mode=OneWay`; check all `Run.Text` |
| Resource analysis | The shortcut key template of the setting page is placed in the resources of this page; the local style uses `BasedOn` to inherit the WPF-UI default style; the `ContentControl` that hosts the subview clearly stretches the content |
| JSON | Newtonsoft for collections and history; `AllConfig` Followed by System.Text.Json |
| Resources | Use `ui:SymbolIcon` for icons, do not add `Assets` Directory |
| Keyboard and mouse timing | The shortcut keys only operate the web page and do not send input to the game; after the interactive mode ends, return the focus to the game. If there is picture recognition later, wait at least 60 ms |
| Code specifications | Write comments for new classes, attributes, and methods; one main class per file; nullable type mark `?`; private field `_camelCase` |
| Compilation verification | Only use the AGENTS.md compilation command to verify, without starting the main program; interface and in-game acceptance are completed manually |

## 15. Step-by-step delivery and acceptance

| Steps | Delivery | Key points for acceptance |
| --- | --- | --- |
| 0 technical verification | Minimal prototype: transparent top window + `WebView2CompositionControl` + B station video | Each item of 17.3; decide 5.1 whether to adopt A or fall back to B |
| 1 Infrastructure and small window skeleton | SDK upgrade, `Guide` environment and Profile, `WebViewSetup` and `NewWindowPolicy`; small window (window bar, drag, zoom, transparency, top, penetration, hover, interactive mode, inactivation, emergency recovery), location saving, setting page skeleton, tray entry | "Suspended small window · Web page cache" appears in the storage space window; 6.2 Each line; when the game is in the foreground, click on the small window and the game is still in the foreground |
| 2 Playback Bridge and Shortcut Keys | Two scripts, `IGuidePlayer`, reserved shortcut keys, default scheme, hotkey feedback, temporary acceleration, immersion mode | 8.1 each item; the default scheme does not clear existing bindings; B site is divided into P, collections, and episodes of dramas |
| 3 linkage | `GuideGameWatcher`, automatic show and hide, follow game, multiple monitors, `TaskModeChanged`, map point, clipboard | 9.1–9.4 |
| 4 Collections and Progress | `GuideLibraryStore`, ☰ Menu, settings page collection management | 10.3 resumption rules; damaged files are retained |
| 5 subtitle floating window | `GuideSubtitleWindow`, subtitle reading, automatically opening Chinese subtitles | Section 11 |
| 6 Intelligent Transparency | `CursorInsideWindowBehavior`, Display Rules Line 4 | During penetration, the visible pointer will fade when passing through the small window, and will be restored when the pointer leaves or is hidden by the game |
| 7 Documents | Section 18 | — |

Acceptance scenario:

1. When the screenshot maker is not started, open the small window and play the Bilibili video: The small window is an ordinary top window and will not be automatically hidden.
2. Run Genshin Impact in a window, hold down Alt and move the mouse to the small window: the window bar appears with 100% opacity; after 600 ms of moving away, the window bar is hidden and the opacity returns to the set value.
3. Click the player to pause when hovering: Genshin Impact is still in the foreground, and you can move the character immediately after releasing Alt.
4. After turning on mouse penetration, click the location of the small window: the game receives the click and the window bar does not appear.
5. Click the interaction button on the window bar during penetration: you can enter it in the search box of station B; penetration will resume after 2 seconds after the mouse is left, and the game will return to the foreground.
6. Enable penetration when no shortcut keys are bound: You can restore it through the "Restore Small Window" in the tray menu.
7. When the game is in the foreground, press the playback shortcut keys one by one: there will be hotkey feedback every time, and the game will not lose focus.
8. Press and hold to temporarily accelerate: the double speed becomes 2x, and it will resume after releasing it; while pressing and holding, it will switch to the next episode, and the double speed will be restored without overwriting.
9. Immersive mode: Station B enters the web page in full screen; after switching to the next P, the web page remains in full screen; the video ratio is maintained when zooming.
10. Alt+Tab to the browser: the small window is hidden; when returning to the game: the small window is restored. The small window is not hidden when placed on the secondary screen; it is hidden when the game is minimized.
11. Drag the game window: the small window moves synchronously in follow mode; it does not move in free mode.
12. Unplug the secondary screen and then restart: the small window appears in the visible area.
13. Start one-stop: the small window is paused and hidden, and the click of the task is not affected; after the task is completed, the small window is restored, and the video remains paused.
14. Click the video link in the map point details (default setting): the video will open in a small window; click the icon on the right side of the link: open it with a browser.
15. After copying the B site link, select "Open Clipboard Link" from the tray menu: a small window will open the video. Copy another link and then switch to the main window: a confirmation box will pop up, select "Yes" to open it in the small window; the same link will not be asked again.
16. Save a video and close the small window after seeing 12:34; open it from ☰: continue from 12:34 and resume at double speed. Open the same video directly in the address box: follow station B’s own progress.
17. Start after manually modifying `history.json`: collections are not affected and bad files are retained.
18. Subtitles floating window: Chinese subtitles are automatically turned on for Bilibili videos, subtitles are displayed in the floating window, and subtitles are hidden on the web page. When the small window is hidden, the subtitles are hidden simultaneously, and when the small window is redisplayed, the subtitles are restored simultaneously. After adjusting the position and restarting, the floating window remains in place.
19. Turn on mouse penetration and smart transparency, and move the pointer to the small window in the dialogue interface: the small window will fade to 25%, and you can click on the dialogue options below; move the pointer or return to the drawing (the pointer is hidden) and restore it.
20. Fill in the default shortcut keys with one click: only the empty values ​​of the four direction keys are restored, the keys that have been used by other functions are skipped, the remaining eight items remain empty, and the original bindings remain unchanged.
21. In the storage space window, clear the "floating window and web cache" and then restart: Station B is still logged in.
22. After the SDK is upgraded, the web pages, script HTML masks, and Yuanyuanshin web version in the software all work normally.
23. In the sub-instance: the settings page prompt can only be used in the main instance, and this set of shortcut keys does not respond.

## 16. Risks

| Risk | Impact | Response |
| --- | --- | --- |
| The frame rate or occupancy of `WebView2CompositionControl` is not up to standard | Video freezes and game frame rate drops | Step 0 verification; fallback to HwndHost solution (5.1) if not up to standard |
| Site B page or player revision | Immersion, cut collection, and subtitles are invalid | Adaptation is concentrated in one file, and if it fails, it will fall back to common control and prompt |
| The pressed keys monitored by the keyboard and mouse will be transmitted to the game at the same time | The game also performs the action of the key | Recommended mouse side buttons; reminder of existing conflicts |
| Ctrl+Alt+directional keys are occupied by the graphics card driver | Screen rotation | Settings page prompt; keys can be changed |
| The small window blocks BetterGI's click when it is not penetrated | The real-time trigger is clicked in the wrong position | Hidden during the task; it is recommended to place the small window in the corner of the screen and enable mouse penetration when needed |
| The web page process occupies 200–400 MB of memory | Low-memory machines freeze | Hide reserved web pages and close release; settings page description |
| Web content is not trustworthy | Security | 7.4 |
| Login pop-up window and resolution limit when station B is not logged in | Experience | Prompt to scan the code in the small window to log in |
| Game exclusive full screen | Small window is invisible | Same as mask, prompts to use windowed or borderless |

Image recognition is not affected by small windows: BetterGI presses the game window to take a screenshot, and the existing mask window will also cover the game without entering the screenshot. Step 0: Confirm each screenshot method once.

## 17. Decision recording and confirmation

### 17.1 Decision-making

| Number | Decision | Reason | Cost |
| --- | --- | --- | --- |
| D1 | For web controls `WebView2CompositionControl` | Window bar overlay, full window transparency, and hover detection are all common WPF capabilities; the reference project has been verified in the same scenario | Upgrade SDK; frame rate may drop; DRM video cannot be played |
| D2 | Added independent WebView2 environment `Guide` | Independent browser process and data directory, you can set automatic playback parameters and automatically include them in storage management | One more set of browser processes |
| D3 | The status is concentrated at `GuideWindowService`, and the display rules are calculated using pure functions | There are many input sources, the behavior is predictable after concentration, and the rules can be checked individually | The service volume is large |
| D4 | The game frontend and minimization have the small window service monitor system events by itself | Decoupled from the scheduler Tick; the semantics of the mask host are different | One more system event hook |
| D5 | The four commonly used shortcut keys use the keyboard and mouse monitoring of the direction keys by default, and the rest are not bound | Small windows and playback can be controlled out of the box, and other operations can be set by the user as needed | The direction keys will be passed to the game at the same time |
| D6 | Press and hold to accelerate multiplexing of key presses for keyboard and mouse monitoring, key combinations are not supported | There are already press and release events, with minimal changes | Key presses will be passed to the game |
| D7 | Hide and pause when the task starts, instead of closing | Keep the page and progress, and continue reading after the task is over | The web page process still occupies memory during the task |
| D8 | Mica/Acrylic is not enabled for small windows and subtitle floating windows, and the window bar uses theme resources | The transparent overlay window conflicts with the system background, which is consistent with the existing mask type window | Departs from the convention of "enable theme background for new windows" (confirmed) |
| D9 | Collections and history are placed in `User/GuideWindow/`, not `AllConfig` | Progress changes frequently to avoid repeated serialization of the entire configuration | Two more files |
| D10 | No system clipboard monitoring | Privacy; tray menu and main window activation prompts have covered common scenarios | Users are required to operate the tray or switch to the main interface |
| D11 | Smart transparency only looks at the mouse pointer (version 2, replacing the scene trigger in version 1) | Does not occupy the scheduler and image recognition; Genshin Impact only displays the pointer when the interface needs to be clicked | Only takes effect when the mouse penetrates |
| D12 | Only resume when opening from favorites or history | Does not conflict with station B's own progress | Rely on the progress of the website when opening a web page directly |

### 17.2 Confirmed issues

The following issues were confirmed on 2026-10-29, and are all implemented according to the "Methods for this Design" column.

| Number | Question | How to do this design |
| --- | --- | --- |
| Q1 | Whether mouse penetration is enabled by default | Off, use hover interaction |
| Q2 | Default opacity | 85% |
| Q3 | Is it only provided on the main instance? The sub-instance and the main instance share the same configuration. If both are provided, both may be automatically opened at the same time when entering the game | The first version is only provided in the main instance |
| Q4 | Position and name in the navigation menu | After "Automatic Play", the name is "Suspended Window" |
| Q5 | Does pressing and holding acceleration require key combinations | Not supported in the first version, 5.5 plan B will be a follow-up |
| Q6 | Is "clearing small window login data" provided | Not available in the first version |
| Q7 | Is smart transparency turned on by default? | Turned on; version 2 changed to fade by pressing the mouse pointer (5.6), which only takes effect when the mouse penetrates |
| Q8 | Whether to pause when the small window is hidden | No pause (except for hiding caused by tasks) |
| Q9 | Is it acceptable to change the requirement of "automatically closing the small window when executing a task" to "hide and pause" | Hide and pause (D7) |
| Q10 | Is the default shortcut key scheme appropriate? Are shortcut keys such as "Favorite current video" and "Always on top" needed? | Press 8.1, no increase |

### 17.3 Technical points that require actual measurement

The content of step 0 technical verification, the conclusion determines the choice of 5.1:

- `WebView2CompositionControl` is drawn normally in the `AllowsTransparency` window, and `Window.Opacity` takes effect on the web page; there is no white screen when changing the size and entering immersive mode (I encountered it in the reference project. The method is to temporarily hide the control before switching and then display it after the layout is completed).
- Frame rate and occupancy: Play the 1080P 60-frame video of Station B in two sizes of small window 480×270 and 960×540, and record the changes in small window frame rate, CPU, GPU and Genshin Impact frame rate. Recommended passing conditions: The small window is stable at more than 30 frames, and the frame rate of Genshin Impact does not drop by more than 5%.
- Small windows are not used `DpiAwarenessController`: 150% scaling, when moving across monitors with different DPIs, whether the physical pixel conversion of web page clarity, mouse coordinates, and drag scaling are correct.
- `WS_EX_TRANSPARENT` can penetrate the entire window (including the web page area).
- Genshin Impact remains in the foreground when clicking on the web page and dragging the progress bar of station B under `WS_EX_NOACTIVATE`; the menus (Popup, ContextMenu) in the window bar can be opened and clicked normally.
- In interactive mode, the keyboard can input to the web page; after the end, `GuideGameWatcher.FocusGame` can return the focus to Genshin Impact running as administrator (do not use `SystemControl.FocusWindow`, which contains a busy wait loop).
- Smart Transparency: `GetCursorInfo` Returns to invisible when Genshin Impact hides the pointer (running map, battle), and returns to visible in dialogue, map, and menu.
- Set top level: the small window is above MaskWindow; the performance of Genshin Impact in windowed, borderless, and full-screen modes.
- Under `--autoplay-policy=no-user-gesture-required`, `play()` triggered by shortcut keys will not be rejected.
- After the SDK upgrade, the Yunyuanshen host window, in-software web page, and script HTML mask return.
- The small window does not appear in BetterGI's image recognition screenshots (confirm once for each screenshot method).
- When the window is `ResizeMode=NoResize`, dragging to the edge of the screen will not trigger snapping.

During implementation, an independent verification program has been used on the development machine (without starting the main program) to load the small window, subtitle floating window, settings page and map point link template to confirm that the resources can be parsed, there are no errors in binding, the button layout of the window bar under each width is correct, and the icon name is valid. The above items still need to be tested in the game.

### 17.4 Version 2 Changes

- Instead of using `GameUiSceneTrigger` and scene rules, smart transparency is changed to fade by mouse pointer (5.6, 6.2, 9.5, D11).
- All issues in 17.2 are confirmed by default.
- The default scheme of shortcut keys for floating small windows is concentrated in Section 8.1 for maintenance.
- Window bar: always move to the top and move to the ⚙ menu; collapse the button in four steps according to the width; the address box occupies the window bar when editing the address (6.3).
- The window geometry is changed to physical pixels, and `InitializeDpiAwareness()` is not called for small windows and subtitle floating windows (Section 4, 12.2).
- Services use windows through `IGuideWindowView`, `IGuideSubtitleView`; namespaces are `Service.Guide`, `View.Controls.Guide` (section 13).
- The clipboard recognition is changed to a confirmation box (9.4); the map point link is changed to a "link + open in another way" capsule button (9.3).

## 18. Document maintenance

- Update after implementation [infrastructure-foundation.md](infrastructure-foundation.md): `Guide` is added to the common environment list in 8.1 and 8.2; `WebViewSetup` in 8.3 supports `IWebView2` and `NewWindowPolicy` instead of `OpenNewWindowInBrowser`; `Data/WebView2/Guide/` is added to the 3.3 directory table.
- Update [mask-window.md](mask-window.md): Add a small window entrance for point details.
- The implementation status is written on the entry of [Design Document Index](README.md), this article only describes the design.
