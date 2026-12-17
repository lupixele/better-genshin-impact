# MaskWindow (MaskWindow) unified design

> Status: Implemented (branch `refactor/20260930-mask-window`, see Section 11 for differences between implementation and design) · 2026-09-30

## 1. Background

A mask window is a transparent window that covers the game window. Its external use is divided into four categories:

| Use | Current Entry | Writer |
| --- | --- | --- |
| Draw graphics (recognize boxes, lines, text, skill CD) | `VisionContext.Instance().DrawContent` → `MaskWindow.OnRender` | Triggers, independent tasks, `Region` system |
| Window visible and hidden, pinned, following game window | Methods on `MaskWindow.Instance()` | `TaskTriggerDispatcher`, `HomePageViewModel`, `TaskRunner`, individual tasks |
| Map point status (whether on the big map, viewport) | Convert `DataContext` to VM and directly call the named control | `MapMaskTrigger`, `TaskRunner` |
| Permanent UI for status, logs, indicators, etc. | XAML binding `MaskWindowViewModel` | Configuration, each service |

The first three categories bypass MVVM and DI and directly operate View. This design converges them into three interfaces. The fourth category only does DI and MVVM normalization.

Call size: `VisionContext.Instance()` 78, distributed in 35 files; `MaskWindow.Instance*()` 20, distributed in 8 files.

## 2. Current situation problem

### 2.1 Draw links

1. Each drawing is switched to the UI thread synchronously. Each `Put*`, `Remove*`, `ClearAll` of `DrawContent` will call `MaskWindow.Instance().Refresh()`, which is `Dispatcher.Invoke(InvalidateVisual)`. There are two types of callers:
   - Trigger in `TaskTriggerDispatcher.Tick`. When calling, `_locker` and `_triggerListLocker` are being held. Once the UI thread is busy, the screenshot loop will be slowed down; if there is code on the UI thread waiting for these two locks, a deadlock will occur.
   - Independent task thread. Every time you draw a frame, you have to wait synchronously for the UI thread to finish processing.
2. Excessive redrawing:
   - The duplicate removal conditions are written backwards. `prevRect.Count == 0 && newRect.Equals(prevRect[0])` is never true, and `Count` is still out of bounds when it is 0. `PutOrRemove*List` As long as the parameter is not empty, it will be judged as a change. The result is that `SkillCdTrigger` triggers a redraw every frame when in the main interface.
   - `Equals` Incomplete. `TextDrawable` only compares coordinates, `RectDrawable` does not compare brushes, so changes will be missed even if the deduplication is corrected.
   - The redraw range is the entire window. `OnRender` Redraw the crosshair and all graphics every time, and create new Pen, Brush, and FormattedText. And each redrawing of the `AllowsTransparency` window itself is expensive.
   - There are other sources of repaints. `MaskWindowConfig` Any attribute changes, as well as VM’s `IsInBigMapUi` and `IsMapPointPickerOpen` changes, will execute `Dispatcher.Invoke(InvalidateVisual)`. `AutoLeyLineOutcropTask` will be called again after Put `Refresh()`.
3. There is data competition. What is stored in the dictionary is the `List<T>` passed in by the caller. `AutoArtifactSalvageTask` After putting the list in, continue to `Add`, and use `TextList.GetOrAdd` to bypass the refresh; at the same time, the UI thread enumerates these lists in `OnRender`. The resulting exception is swallowed by `catch` and manifests as sporadic frame drops.
4. Mixed coordinate systems. Rectangles and lines are divided by `TaskContext.DpiScale` (main screen DPI) on the production side, and text is divided by `OnRender` on the window side by `PixelsPerDip`. `AutoArtifactSalvageTask` Use the converted rectangular coordinates to generate text, and the coordinates are divided twice under high DPI.
5. Renderers need to understand the business:
   - `OnRender` Pass the string `"SkillCdText"` The style of the special skill CD.
   - `DisplayRecognitionResultsOnMask` One switch controls both the debug box and the skill CD.
   - `AutoLeyLineOutcropTask` In order to display your own prompts, this user configuration will be temporarily rewritten.
6. Static coupling:
   - `VisionContext` is a static singleton, with only one replaceable `DrawContent`, and the other attribute `Drawable` is not used anywhere.
   - `DrawContent` This is a business model, but it directly relies on View. `FakeDrawContent` in the single test does not override `PutOrRemoveTextList`, and once called, "MaskWindow is not initialized" will be thrown.

### 2.2 Window access

7. View is a static singleton. If `_maskWindow` is assigned in the constructor, it will not be cleared after the window is closed; calling `Instance()` before the window is created will directly throw an exception.
8. The explicit and implicit strategies are scattered in 5 places:
   - `TaskTriggerDispatcher.Tick`: `BeginInvoke(Show)` per frame.
   - `HomePageViewModel`：new、Show、Hide、Close。
   - `TaskRunner`。
   - `AutoLeyLineOutcropTask`: Set Topmost, Show, BringToTop.
   - `HideSelf`: Edit mode guard.

   `HtmlMaskWindow` is called in parallel at the same location. `CustomHtmlMaskService` reads `IsVisible` on the timer thread.
9. The mask window is used as a universal Dispatcher. `maskWindow.Invoke/BeginInvoke` has the same effect as `UIDispatcherHelper` and will swallow cancellation exceptions.
10. Cross-layer access. `MapMaskTrigger` and `TaskRunner` forcefully convert `DataContext` into `MaskWindowViewModel` to modify `IsInBigMapUi`, and also directly call the method `PointsCanvasControl.UpdateViewport` of the named control.

### 2.3 MVVM / DI

11. The VM comes out of `new` in XAML. Without DI, dependencies can only be obtained through `App.GetService`. The configuration is read from both `Config` and `TaskContext.Instance().Config`.
12. `HomePageViewModel` Create and hold View (`new MaskWindow()`) by yourself.
13. VM and View cross each other’s boundaries:
    - VM receives `SizeChangedEventArgs` and calls `Application.Current.Dispatcher` directly.
    - code-behind reads `TaskContext`, modifies VM status, calculates click penetration, and is also responsible for printing system information and checking game settings.

## 3. Goals and non-goals

Target:

- The business code only relies on the interface and does not reference `MaskWindow`, `MaskWindowViewModel`, `Dispatcher`.
- Drawing requests only write data, do not block, and do not cut threads. The UI side combines multiple requests, redraws them according to the upper limit of the frame rate, and only redraws the layer that has changed.
- There is only one entrance for creating, showing, hiding, and following the mask window.
- MaskWindow returns to standard MVVM: the window is constructed by DI, the state is placed in VM, and the interaction is implemented through binding and Behavior.
- Delete all static members of `VisionContext`, `DrawContent`, `*Drawable`, and `MaskWindow`.

Non-target:

- `HtmlMaskWindow` The internals are not changed, but the display and position are uniformly driven by the host.
- The business logic of the log box (decoupled through `IRichTextBox`), picture-in-picture, and point selector does not change.
- Split `MaskWindowViewModel`, which can be left as follow-up work.

## 4. Overall structure

### 4.1 Mask the area within the window

There are multiple independent areas in the window, each area has its own name and data source:

| Region | View element | Data source | This change |
| --- | --- | --- | --- |
| Draw (recognize boxes, lines, text, skill CD) | `MaskWindowDrawingLayer` | `IMaskWindowDrawingBoard` | Add, replace `OnRender` |
| Crosshair | `MaskWindowCrosshairLayer` | `MaskWindowConfig` | Added, replaced `OnRender` |
| Map points (big map, small map) | `PointsCanvas`, `MiniMapPointsCanvas` | `IMaskWindowMapState` + `IMaskMapPointService` | Viewport changed to binding |
| Status, logs, indicators | Existing `AdjustableOverlayItem` | Configuration, `IRichTextBox`, `OverlayMetricsService` | No changes |

The life cycle of the window itself is taken care of by `IMaskWindowHost`.

### 4.2 Layering

```text
业务层   Trigger / Task / Region / BgiYoloPredictor / SkillCd …
           │ 只依赖 Core/Mask 里的接口；可在任意线程调用，立即返回
接口层   IMaskWindowDrawingBoard       IMaskWindowHost            IMaskWindowMapState
         画什么                   窗口怎么显示                地图点位状态
           │                        │                          │
实现层   MaskWindowDrawingBoard        MaskWindowHost             MaskWindowMapState
         不可变快照 + Changed     唯一持有 MaskWindow         不可变快照 + Changed
           │                        │ 内部使用 UiCoalescer      │
VM 层    MaskWindowViewModel（DI 单例）：用 UiCoalescer 拉取快照 → Drawing / IsInBigMapUi / 视口
           │ 绑定
View 层  MaskWindow（DI 构造）
           ├─ MaskWindowCrosshairLayer   只在准星配置变化时重绘
           ├─ MaskWindowDrawingLayer     只在绘制快照变化时重绘
           └─ 现有 XAML（状态、日志、指标、点位…）
```

Dependency rules:

- `Core/Mask` does not reference `View` or `ViewModel`.
- Only the View layer references the `MaskWindow` type. `MaskWindowHost` is placed under `View/Mask/`, and code outside the View layer can only access the mask window through it.
- New code related to masking can only pass through `UiCoalescer` when crossing threads, and no longer calls `Dispatcher.Invoke`.

### 4.3 Drawing timing

```mermaid
sequenceDiagram
    participant T as 触发器/任务线程
    participant D as MaskWindowDrawingBoard
    participant C as UiCoalescer
    participant VM as MaskWindowViewModel
    participant L as MaskWindowDrawingLayer
    T->>D: Set(group, shapes)
    D->>D: 与旧内容相同则直接返回
    D-->>C: Changed → Request()（已有待执行则忽略）
    Note over T: 立即返回，不等 UI
    C->>VM: BeginInvoke(Render)，距上次 ≥ 33ms
    VM->>VM: Drawing = source.Current
    VM-->>L: 绑定 → AffectsRender
    L->>L: OnRender（只画这一层）
```

## 5. Interface definition

The namespace is `BetterGenshinImpact.Core.Mask` and the directory is `Core/Mask/`. The reason why `Core.MaskWindow` is not used is shown in 10.1.

Terminology convention:

- Layer: only refers to the elements responsible for rendering in the View.
- Group: A group of graphics that are replaced as a whole by name, which is the key of the original `DrawContent`.

### 5.1 Drawing: IMaskWindowDrawingBoard

```csharp
/// 遮罩窗口绘制入口（业务侧）。线程安全，所有方法立即返回，不等待 UI。
public interface IMaskWindowDrawingBoard
{
    /// 整组替换。shapes 为空等价于 Clear；内容与当前相同则不做任何事。
    void Set(MaskWindowDrawingGroup group, IReadOnlyList<MaskWindowDrawingShape>? shapes);
    void Clear(MaskWindowDrawingGroup group);
    void ClearAll();
}

public static class MaskWindowDrawingBoardExtensions
{
    public static void Set(this IMaskWindowDrawingBoard board, MaskWindowDrawingGroup group, MaskWindowDrawingShape shape)
        => board.Set(group, new[] { shape });

    /// Dispose 时清除该组，用于"任务期间显示、结束即清"
    public static IDisposable Scope(this IMaskWindowDrawingBoard board, MaskWindowDrawingGroup group);
}
```

Key points of implementation of `MaskWindowDrawingBoard`:

- Storage: Press `group.Name` to save into `ImmutableDictionary<string, MaskWindowDrawingEntry>`. Locking is performed during writing, and only comparison and replacement are performed within the lock.
- `Set`：
  - Copy `shapes` into an array first. Modifying the original list later by the caller will not affect the existing content.
  - Use `SequenceEqual` again to compare with the old content (the graph is a record, equal by value). If the same, return directly.
  - If different, replace the content, add 1 to the version number, and trigger `Changed`.
- `Changed` is triggered synchronously on the writing thread, and the subscriber can only perform O(1) operations in the callback, such as `UiCoalescer.Request()`.
- `NullMaskWindowDrawingBoard.Instance` is an empty implementation, used for single testing and environments without DI.

### 5.2 Grouping and graphics

```csharp
public enum MaskWindowDrawingKind
{
    Recognition, // 识别结果（调试可视化）：受「在遮罩上显示识别结果」开关和统一样式控制
    Feature,     // 功能提示（技能 CD、地脉 OCR 区域）：遮罩可见就显示，使用图形自带样式
}

/// 绘制分组。按 Name 存储，Kind 决定显示规则
public readonly record struct MaskWindowDrawingGroup(
    string Name, MaskWindowDrawingKind Kind = MaskWindowDrawingKind.Recognition)
{
    public static implicit operator MaskWindowDrawingGroup(string name) => new(name);
}

public abstract record MaskWindowDrawingShape;
public sealed record MaskWindowDrawingRect(Rect Bounds, MaskWindowDrawingStroke? Stroke = null) : MaskWindowDrawingShape;
public sealed record MaskWindowDrawingLine(Point From, Point To, MaskWindowDrawingStroke? Stroke = null) : MaskWindowDrawingShape;
public sealed record MaskWindowDrawingText(string Text, Point Origin, MaskWindowDrawingTextStyle? Style = null) : MaskWindowDrawingShape;

public readonly record struct MaskWindowDrawingStroke(Color Color, double Thickness = 2);

/// 为 null 的字段使用 MaskWindowConfig 的识别结果样式。
/// FontSize 单位为捕获像素；Background 不为空时绘制圆角底色；Numeric 表示使用数字字体（Fgi）
public sealed record MaskWindowDrawingTextStyle(
    Color? Foreground = null, double? FontSize = null, Color? Background = null, bool Numeric = false);
```

Agreement:

- Coordinates: Unify the physical pixels of the game capture area, which is the same coordinate system as the screenshot `Mat`. Conversion to DIP is done only once in `MaskWindowDrawingLayer`, using the DPI of the mask window itself. The producer no longer reads `TaskContext.DpiScale`.
- Style: When the graphic does not have a style, the recognition result style in `MaskWindowConfig` is used. After turning on "Unified Style", the `Recognition` group ignores the graphics' own styles, which is consistent with the status quo.
- Type: `Point`, `Rect` from `System.Windows`, `Color` is `System.Windows.Media.Color`. They are value types and do not hold GDI resources.

### 5.3 Reading end: IMaskWindowSnapshotSource

```csharp
/// 渲染侧读取，仅 MaskWindowViewModel 使用
public interface IMaskWindowSnapshotSource<out T>
{
    T Current { get; }       // 不可变快照，UI 线程直接读取，无需加锁
    event Action? Changed;   // 可在任意线程触发，只表示"有新版本"，由订阅方自行合并
}

public sealed record MaskWindowDrawingSnapshot(long Version, IReadOnlyList<MaskWindowDrawingEntry> Entries);
public sealed record MaskWindowDrawingEntry(MaskWindowDrawingGroup Group, IReadOnlyList<MaskWindowDrawingShape> Shapes);
```

`MaskWindowDrawingBoard` implements `IMaskWindowDrawingBoard` and `IMaskWindowSnapshotSource<MaskWindowDrawingSnapshot>` at the same time, and uses the same singleton to register these two interfaces in DI.

### 5.4 Window: IMaskWindowHost

```csharp
public interface IMaskWindowHost
{
    void Attach(nint gameHandle);                  // UI 线程。首次调用时创建窗口，绑定游戏窗口并显示
    void Detach();                                 // UI 线程。隐藏窗口并解除绑定，窗口实例保留复用
    void Close();                                  // UI 线程。关闭并释放窗口（程序退出时）
    void ReportGameWindow(GameWindowState state);  // 任意线程，每帧可调；宿主去重后决定显隐、置顶、跟随
    MaskWindowState State { get; }                 // 缓存值，任意线程可读
    event EventHandler<MaskWindowState>? StateChanged; // 在 UI 线程触发，附属遮罩订阅
}

/// 描述游戏窗口，不是遮罩窗口，所以不加 MaskWindow 前缀
public readonly record struct GameWindowState(
    bool IsCapturing, bool IsActive, bool IsMinimized, bool IsForegroundOwnedByBetterGiOrGame, RECT Bounds);

public readonly record struct MaskWindowState(bool IsVisible, Rect Bounds);
```

The explicit and implicit strategies are concentrated in `MaskWindowHost`, and are judged according to priority from high to low. If one is hit, it will stop:

| Condition | Mask |
| --- | --- |
| Not Attach | Hide |
| Layout editing mode | Display |
| `IsCapturing = false` | Hide |
| `IsMinimized` | Remain unchanged |
| `IsActive` | Shown; pinned once when switching from inactive to active |
| The foreground window belongs to BetterGI itself or the game process, or there is no foreground window (judged by process ID) | Remains unchanged |
| Others | Hide |

`Bounds` Reposition the mask on change. The position is converted according to the DPI of the monitor where the game window is located. Use `DpiHelper.GetScale(gameHandle)` the same as `HtmlMaskWindow`.

Implementation points:

- Evaluate the desired state on the thread calling `ReportGameWindow`. If it is the same as the last expected state, it will be returned directly. If it is different, `UiCoalescer.Request()` will be called.
- Applied on the UI thread: The window is created by the `Func<MaskWindow>` factory injected by the constructor, and then executes Show/Hide, BringToTop, sets the position, and finally triggers `StateChanged`.
- `CustomHtmlMaskService` and `HtmlMaskWindow.ShowAll/HideAll/UpdateAllPositions` are subscribed to `StateChanged` instead, and `TaskTriggerDispatcher` no longer calls them in parallel.

### 5.5 Map point: IMaskWindowMapState

```csharp
public interface IMaskWindowMapState
{
    /// 任意线程调用。字段为 null 表示不修改；多次调用合并为一个快照
    void Update(bool? isInBigMap = null, Rect? bigMapViewport = null, Rect? miniMapViewport = null);

    /// 退出大地图并清空两个视口。在任务开始、地图遮罩关闭时调用
    void Reset();
}

public sealed record MaskWindowMapSnapshot(bool IsInBigMap, Rect BigMapViewport, Rect MiniMapViewport);
```

- `MaskWindowMapState` achieves `IMaskWindowSnapshotSource<MaskWindowMapSnapshot>` at the same time.
- `MapMaskTrigger` The existing merge logic (`PendingUiUpdate`, `TryScheduleUiApply`) is split into two parts: field merging is moved to `MaskWindowMapState.Update`, and UI scheduling is handed over to VM’s `UiCoalescer`.
- `PointsCanvas` and `MiniMapPointsCanvas` add `Viewport` dependency properties, bound to VM. `UpdateViewport` Change it to a private method and call it in the callback of dependent properties.

### 5.6 UiCoalescer

```csharp
/// 把任意线程、任意频率的 Request 合并成 UI 线程上的一次 apply
public sealed class UiCoalescer(Action apply, TimeSpan minInterval = default,
                                DispatcherPriority priority = DispatcherPriority.Render)
{
    public void Request();
}
```

- Solo flight: Use `Interlocked` to ensure that there is at most one callback to be executed at the same time.
- Frequency limit: The interval between two apply is not less than `minInterval`. If it is insufficient, execution will be postponed until the interval is met.
- No blocking: only use `BeginInvoke`. The flag bit is reset before calling apply, and new requests will not be lost during the execution of apply.
- When there is no `Application.Current` (such as single test), it will be executed synchronously directly.
- Location: `Helpers/Ui/UiCoalescer.cs`. 33 ms (~30 fps) for drawing, 0 for map state and host.

## 6. View / ViewModel rules

1. Construction method:
   - DI registers `services.AddSingleton<MaskWindowViewModel>()`, `services.AddTransient<MaskWindow>()`, and also registers a `Func<MaskWindow>` factory for `MaskWindowHost` to use.
   - `MaskWindow(MaskWindowViewModel vm)` Set `DataContext` in the constructor and delete `<Window.DataContext>` in the XAML.
   - VM dependencies are all injected through constructors: `IConfigService`, `OverlayMetricsService`, `IMaskMapPointService`, and two `IMaskWindowSnapshotSource<>`, `ILogger<>`. The configuration is uniformly read from `Config`.
2. Delete these members of `MaskWindow`: `_maskWindow`, `Instance()`, `InstanceNullable()`, `IsExist()`, `Refresh()`, `Invoke()`, `BeginInvoke()`, `HideSelf()`, `RefreshPosition*()`, `LogBox`, `OnRender`.
3. Rendering layer:
   - `MaskWindowDrawingLayer` and `MaskWindowCrosshairLayer` are both `FrameworkElement`, the dependency property is set to `AffectsRender`, and `IsHitTestVisible=False` is set. The two are placed at the bottom of the root Grid, spanning all rows and columns.
   - Pen and Brush are cached after freezing, the cache key is "Color + Weight".
   - VM combines the `MaskWindowConfig.Recognition*` configuration into a `MaskWindowDrawingStyle` record, which is updated only when these attributes change.
   - Each configuration item of the crosshair is bound to a dependent property, and changes in other configurations will not trigger redrawing of the crosshair.
4. Click to penetrate:
   - VM provides two attributes: `IsClickThrough = !(OverlayLayoutEditEnabled || IsInBigMapUi)`, `IsCrosshairVisible = CrosshairEnabled && IsClickThrough`.
   - `WindowClickThroughBehavior` binds `IsClickThrough`, setting `WS_EX_TRANSPARENT` accordingly.
5. View events are changed to commands. The three events `IsVisibleChanged`, window minimized, and `PointsCanvas.ViewportChanged` call VM’s `CloseTransientPopupsCommand` through `EventTrigger` + `InvokeCommandAction`.
6. VM does not accept WPF types. The window size is pushed to the VM by Behavior as `Size`, and the layout submission event is converted into pure data by `EventArgsConverter`.
7. code-behind only retains pure view logic: log box cropping, `MapLabelSearchWindow` positioning. `PrintSystemInfo` and `GameSettingsChecker` are moved to `HomePageViewModel.Start` and called after `Attach`.

## 7. Thread rules

- When the business thread calls `IMaskWindowDrawingBoard`, `IMaskWindowHost.ReportGameWindow`, `IMaskWindowMapState`, it only writes data, and the call returns immediately. It is also safe to call in lock-holding code.
- Access to the UI thread is only possible through `UiCoalescer` (internally used `BeginInvoke`). The use of mask-related code is prohibited `Dispatcher.Invoke`.
- The UI thread only reads immutable snapshots and does not require locking.
- There are two more places in `MaskWindowViewModel` that need to be changed to enter the UI thread via `UiCoalescer`:
  - `UIDispatcherHelper.Invoke` is called synchronously in the callback of `OverlayMetricsService.MetricsUpdated`.
  - `FpsInspector` callback directly writes `Fps`.

## 8. Attribution, acquisition method and calling comparison

### 8.1 Attribution

```text
DI 容器
 ├─ MaskWindowDrawingBoard 单例 ··················· 所有者，生命周期 = 进程
 │   ├─ 读端 → MaskWindowViewModel（构造注入）→ MaskWindowDrawingLayer
 │   └─ 写端 → Win32RuntimeProvider（构造注入）
 │        └─ new GameRuntime(..., drawingBoard, mapState) ···· 借用，Dispose 不释放
 │             └─ TaskContext.Bind(runtime) → SystemInfo.DesktopRectArea → 截图区域树继承
 ├─ MaskWindowMapState 单例 ······················ 同上：读端 VM，写端经 Provider 放进 GameRuntime
 └─ IMaskWindowHost 单例 ························· 窗口显示策略，不属于运行环境，只做构造注入
```

- The drawing content and map point status are based on the captured pixels of this running environment as coordinates, placed on `GameRuntime`, juxtaposed with `Capture` and `Input`: without a running environment, there is no place to draw.
- Instance is owned by DI, `GameRuntime` is only borrowed. When `GameRuntimeService.Stop` is unbundled `ClearAll` and `Reset`, the next running environment will not carry the old content.
- `IMaskWindowHost` is in charge of the mask window itself (creation, hiding, following), and has nothing to do with the life cycle of the running environment, so it is not included in `GameRuntime`.

### 8.2 How to obtain

| Caller | Obtaining method |
| --- | --- |
| Type of DI construct | Construct injection `IMaskWindowHost`; Read-side injection `IMaskWindowSnapshotSource<>` |
| There is a screenshot area on hand (trigger `OnCapture`, recognition, frame) | `region.DrawingBoard`, or directly `region.DrawSelf/DrawRect/DrawLine` |
| There is no screenshot area on hand (task start/end, static method, behavior tree `Terminate`) | Read `TaskContext.Instance().Runtime?.MaskWindowDrawingBoard` when used; null when the screenshotter is not started, there is no content to clear |
| Map point | `TaskContext.Instance().Runtime?.MaskWindowMapState` |
| Single test | If the area does not pass the drawing entry, it will be an empty implementation and will not touch the DI container |

rule:

- Business code does not call `App.GetService<IMaskWindow…>`.
- Do not cache drawing entries into objects that survive across running environments (trigger instances, static fields). It can be taken once in a single task at `Start`; the screenshot of the behavior tree node at `Terminate` may have been released, and the latest screenshot of `DrawingBoard` can be saved.
- After GameRuntime P3 changes the task to be created by DI, `TaskContext.Instance().Runtime` is replaced by the injected `GameRuntime`, and the writing method remains unchanged.

### 8.3 Call comparison

| Scene | Before renovation | After renovation |
| --- | --- | --- |
| Area frame | `region.DrawSelf("Name")` | The writing method remains unchanged, and the internal writing is `region.DrawingBoard` |
| Recognition results | `VisionContext.Instance().DrawContent.PutOrRemoveRectList(key, list)` | `region.DrawingBoard.Set(key, list)` |
| Clear | `RemoveRect(key)`, `PutOrRemoveTextList(key, null)` | `region.DrawingBoard.Clear(key)` |
| Clear (task boundary) | `VisionContext.Instance().DrawContent.ClearAll()` | `TaskContext.Instance().Runtime?.MaskWindowDrawingBoard.ClearAll()` |
| Skill CD | `PutOrRemoveTextList("SkillCdText", list)`, special judgment style by `OnRender` | `SkillCdOverlayRenderer.Update(board, key, cds)`, grouping type is `Feature`, color and font size are written by the manufacturer `MaskWindowDrawingTextStyle` |
| Tips during the task | Temporarily rewrite the user configuration, then set `Topmost`, call `BringToTop`, `Refresh()` | `using var scope = capture.DrawingBoard.Scope(group)`, and the grouping type is `Feature`; the mask will be displayed when the game is in the foreground |
| Follow and reveal | `maskWindow.Invoke(HideSelf)`, `BeginInvoke(Show)`, `RefreshPosition()` | `_maskWindowHost.ReportGameWindow(state)` |
| Start/Stop | `new MaskWindow()`, `Show()`, `Hide()`, `Close()` | `GameRuntimeService.Started / Stopped` Medium `_maskWindowHost.Attach(handle)`, `Detach()` |
| Big map status | `vm.IsInBigMapUi = x`, `window.PointsCanvasControl.UpdateViewport(...)` | `Runtime?.MaskWindowMapState.Update(isInBigMap: x, bigMapViewport: r)` |
| Task starts | `UIDispatcherHelper.Invoke(() => vm.IsInBigMapUi = false)`, `maskWindow.Invoke(Show)` | `Runtime?.MaskWindowMapState.Reset()`, display `ReportGameWindow` handed over to the next frame |
| Refresh after style change | `MaskWindow.InstanceNullable()?.Refresh()` | Delete, automatically redraw by binding |
| Universal UI Scheduling | `maskWindow.Invoke(...)` | `UIDispatcherHelper` |

## 9. Migration steps

Complete it in the following order in a branch, and finally compile and pass it in one go. Just like InputHub, the entry is directly replaced without retaining the forwarding layer.

1. Infrastructure:
   - Added `Core/Mask/`, including all interfaces, models, and `MaskWindowDrawingBoard`, `NullMaskWindowDrawingBoard`, `MaskWindowMapState`.
   - Added `Helpers/Ui/UiCoalescer.cs` and completed DI registration.
2. View layer:
   - Added `MaskWindowDrawingLayer.cs`, `MaskWindowCrosshairLayer.cs`, `MaskWindowHost.cs`, and `View/Behavior/WindowClickThroughBehavior.cs` under `View/Mask/`.
   - Modification of `MaskWindow` and `MaskWindowViewModel` as per Section 6.
3. Window caller:
   - `HomePageViewModel`: Use `Attach` / `Detach` instead.
   - `TaskTriggerDispatcher`: `Tick` and `SyncMaskWindowPosition` are replaced with `ReportGameWindow`.
   - `TaskRunner`: Delete the operation on the mask window.
   - `AutoLeyLineOutcropTask`: The OCR area prompt is changed to `Feature` grouping, and `EnsureMaskOverlayVisible`, `RestoreMaskOverlayVisible`, and `RefreshMaskWindowForOverlay` are deleted.
   - `CustomHtmlMaskService`: Subscribe to `StateChanged` instead.
4. Draw the caller:
   - Replace `drawContent` in `Region`, `ImageRegion`, and `GameCaptureRegion` with `IMaskWindowDrawingBoard`.
   - `ToRectDrawable` was renamed to `ToMaskWindowDrawingRect`, and the conversion by dividing by `DpiScale` was removed.
   - The remaining 78 `VisionContext.Instance()` are replaced by Section 8.
   - `SkillCdOverlayRenderer` is responsible for generating styled `MaskWindowDrawingText`.
   - Text coordinates of `AutoArtifactSalvageTask` use capture pixels instead.
5. Map:
   - `MapMaskTrigger` and `TaskRunner` are changed to `MaskWindowMapState` of the current running environment.
   - Two Canvas added `Viewport` dependency properties.
6. Clean up:
   - Delete the entire `View/Drawable/` directory and `FakeDrawContent`.
   - Optional: Add a source code scan single test to ensure that `MaskWindow` only appears under `View/`.

## 10. Naming (confirmed)

### 10.1 Naming rules

- The types that can be seen by business code and used to operate mask windows always start with `MaskWindow` and have a structure of `MaskWindow` + area or responsibility + concept:
  - Areas or responsibilities: `Drawing`, `Map`, `Crosshair`, `Host`.
  - Concepts: `Group`, `Rect`, `Snapshot`, `Layer`, etc.
- This way it can be distinguished from other areas in the window and other masks. Other areas refer to status, logs, indicators (`AdjustableOverlayItem`); other masks refer to `HtmlMaskWindow`, and Overlays that may be added in the future.
- There are only three without prefix:
  - `UiCoalescer`: Universal UI scheduling tool.
  - `WindowClickThroughBehavior`: `HtmlMaskWindow` can also be used.
  - `GameWindowState`: Describes the game window, not the mask window.
- Use `Core.Mask` for namespace, do not use `Core.MaskWindow`. The reason is that when C# looks for a simple name, it looks at the members of the outer namespace first, and then looks at the using at the top of the file. If the namespace `BetterGenshinImpact.Core.MaskWindow` exists, then the code under `BetterGenshinImpact.Core.*` will be parsed to this namespace first when writing `MaskWindow` and CS0118 will be reported.

### 10.2 Naming Overview

| Concept | Recommendation | Alternative |
| --- | --- | --- |
| Draw entrance | `IMaskWindowDrawingBoard` / `MaskWindowDrawingBoard` (selected) | |
| Empty implementation | `NullMaskWindowDrawingBoard` | |
| Writing method | `Set` / `Clear` / `ClearAll` / `Scope` | Continue to use `Put` / `Remove` |
| Group (original key) | `MaskWindowDrawingGroup` | `MaskWindowDrawingKey` |
| Grouping type | `MaskWindowDrawingKind { Recognition, Feature }` | `{ Debug, Hint }` |
| Graphics | `MaskWindowDrawingShape` / `Rect` / `Line` / `Text` | |
| Style | `MaskWindowDrawingStroke` / `MaskWindowDrawingTextStyle` / `MaskWindowDrawingStyle` | |
| Snapshot | `MaskWindowDrawingSnapshot` / `MaskWindowDrawingEntry` | |
| Reading end | `IMaskWindowSnapshotSource<T>` | |
| Window Host | `IMaskWindowHost` / `MaskWindowHost` | `IMaskWindowController`, `IMaskWindowManager` |
| Host method | `Attach` / `Detach` / `Close` / `ReportGameWindow` | |
| Host status | `MaskWindowState` | |
| Map point | `IMaskWindowMapState` / `MaskWindowMapSnapshot` | `IMaskWindowMapPointState` |
| View rendering layer | `MaskWindowDrawingLayer` / `MaskWindowCrosshairLayer` | |
| Region helper method | `ToMaskWindowDrawingRect` / `SelfToMaskWindowDrawingRect` | |

A few trade-offs:

- Use `DrawingBoard` to draw the entrance, not `Canvas`. There is already a real canvas control called `PointsCanvas` in the window, and `Canvas` will be confused with it and WPF's `Canvas`.
- Use `Group` for grouping, not `Layer`. `Layer` Leave it to the rendering elements in View to avoid another "layer" parameter appearing in `MaskWindowDrawingLayer`.
- The host uses `Host`, not `Manager` or `Controller`. `Host` means owning this window and deciding how to display it; `Manager` is too general; `Controller` sounds like it is only responsible for forwarding instructions.

### 10.3 Others to be confirmed

1. After the skill CD is changed to `Feature` grouping, it is no longer controlled by the "Show recognition results on mask" switch. This is a behavior change.
2. Is it appropriate to set the upper limit of drawing and redrawing to 33 ms (about 30 fps)? Does it need to be made a configuration item?

## 11. Implement recording

### 11.1 Differences from design

| Location | Design | Implementation | Reason |
| --- | --- | --- | --- |
| `IMaskWindowDrawingBoard.Set` | shapes cannot be null | Allow to pass null, equivalent to `Clear` | There are a lot of old codes `PutOrRemove*(key, null)`, the most direct way to write when migrating |
| `MaskWindowDrawingTextStyle` | Foreground color and font size are required | All can be left blank, empty fields use the recognition result style in the configuration | The recognition result text only specifies the color and does not specify the font size |
| `IMaskWindowHost` | None `Close` | Add `Close()` | The window needs to be closed when the program exits |
| Mask hide/minimize → close pop-up window | `EventTrigger` | `WindowHiddenCommandBehavior` | The parameter of `IsVisibleChanged` is not `EventArgs`, `EventTrigger` cannot be bound |
| Layout submission event | Converted to pure data by `EventArgsConverter` | Keep `OverlayLayoutCommittedEventArgs` | It is a pure data class itself, without WPF type |
| Get the drawing entrance | Construction parameters + `App.GetService` Back to the bottom | Belong to `GameRuntime`, see Section 8; `Region.DrawingBoard`: Explicitly passed in → Inherit the parent area → Empty implementation | The drawing coordinates belong to this running environment; the child area is automatically inherited, and the business code can be drawn after taking a screenshot |
| Map point status | Structural injection | Also put in `GameRuntime.MaskWindowMapState` | The viewport is also the coordinate of this running environment, and will be reset when unbinding |
| `IMaskWindowHost.KeepVisible` | Keep mask visible during mission | Delete | Only user (Leyline Flower) uses `Feature` No longer needed after grouping |
| Rendering layer coordinate conversion | Use window DPI | `MaskWindowLayerMetrics` Take into account both the scaling of "this layer → window" and the scaling of "window → device" | `DpiAwarenessController` will add `LayoutTransform` to the window content, the rendering layer is below it, and the DPI alone will be misaligned |

### 11.2 Behavioral changes

- Skill CD (including when AutoCombo takes over) is changed to `Feature` grouping and is no longer controlled by the "Display recognition results on mask" switch.
- The Leyline Flower task is no longer temporarily rewritten to `DisplayRecognitionResultsOnMask`, and the mask is no longer forced to be displayed; the OCR area prompt is `Feature` grouping, and other identification boxes are still displayed according to user switches during the task.
- The "Recognition failed/suit name" text in `AutoArtifactSalvageTask` is changed to capture pixel coordinates, which fixes the position offset under high DPI.
- System information and MSI Afterburner checks have been moved from mask window `Loaded` to `HomePageViewModel.OnRuntimeStarted` and will be output every time the screenshotter is launched.
- Clear all drawn content and reset the map point status when the screenshot maker is stopped.
- HTML mask is changed to only synchronize when the main mask is shown or moved, no longer every frame `ShowAll`.

### 11.3 Verification situation

- `dotnet build BetterGenshinImpact.sln -c Debug` Passed, no new warnings.
- No actual running program. The following behaviors require manual verification: mask visibility and following, identification frame and crosshair position under multiple monitors/non-100% DPI, click penetration in layout editing mode, large map points and minimaps, and skill CD display.
- The resource submodule that the single test depends on is not initialized in the new worktree, and the single test is not run.
