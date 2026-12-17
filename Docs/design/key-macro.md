# Key macro: Keyboard and mouse macro that does not understand images

Status: Version 2 (2026-10-31), all review issues have been confirmed (Section 12), and the first phase is being implemented.

Version record:

- Version 1: Macro content reuses the analysis and instructions of combat strategies, and the configuration is stored in `config.json`.
- The 2nd version (this version) is modified according to the review comments:
  - Each macro is saved as a txt file under `User/BgiMacro`, and settings such as shortcut keys are written in comments at the beginning of the file (Section 6).
  - Parsing and execution are completely rewritten without reusing any code of the combat strategy (`Method`, `CombatCommand`, `CombatScriptParser`, `Avatar` are not quoted).
  - Only basic keyboard and mouse commands and `wait` are retained, and packaging and control commands such as attack, walk, charge, skill, round, etc. are deleted (Section 5).
  - Press and hold cycle, switch cycle will be terminated immediately when released or pressed again, even if one round is not completed.
  - If there is an error during editing, an error will be reported as usual; during execution, unrecognized instructions will be skipped and a warning log will be written, and other instructions will be executed as usual.
  - The "Stop current script/independent task" hotkey also stops the key macro.
- 2nd edition supplement (2026-11-01):
  - Added absolute movement `moveto(x, y)`; `click` can carry coordinates `click(b, x, y)`. The coordinates are the game screen coordinates, based on 1920×1080, and the conversion rules are the same as `GameRegion1080PPosMove` (Section 5.2, 9.1).
  - Added right-click menu to macro list: New, Copy, Delete.
  - The card on the "Auxiliary Control" page only retains the "Go to Settings" button, and the main switch is only on the key macro page.

## 1. Conclusion

- Added "Key Macro". Each macro has its own shortcut key and triggering method. When pressed, the keyboard and mouse sequence is directly executed without taking a screenshot or identifying the character. It is parallel to the existing "One-click macro (by role)" and does not affect each other.
- **The content follows the writing form of combat strategy** (function call writing like `keypress(e)`, `wait(0.5)`), but the parser, instruction model, and executor are all implemented independently.
- **Only 10 instructions**: `keydown`, `keyup`, `keypress`, `mousedown`, `mouseup`, `click`, `moveby`, `moveto`, `scroll`, `wait`. The keys are sent as they are, without game key mapping; `moveby` sends relative displacements as they are, without DPI scaling; `moveto` and `click` with coordinates use 1920×1080 game screen coordinates.
- **One macro, one file**: `User/BgiMacro/<名称>.txt`, the file name is the macro name. Files can be edited directly using Notepad and copied to others; the program monitors the directory and external modifications will be automatically loaded.
- **Two editing views, edit the same script**: "Steps" view clicks and drags to sort items one by one; "Script" view has syntax highlighting, completion and real-time error reporting.
- Three triggering methods: single, hold cycle, switch cycle.

## 2. Current situation and problems

Links to one-click macros: hotkey `OneKeyFightHotkey` → `OneKeyFightTask.KeyDown(runtime)` → screenshot, `CombatScenes.InitializeTeam` identify team, `CurrentAvatar` identify combat character → take the character’s script from `User/avatar_macro.json` → `CombatCommand.Execute(avatar)`.

This link cannot be used to do purely executable macros:

| # | Question | Location |
| --- | --- | --- |
| 1 | Take a screenshot and identify the team and characters every time it is triggered. The screenshot is not executed when it is not started or recognition fails | `OneKeyFightTask.FightTask` |
| 2 | `CombatCommand.Execute` only accepts `Avatar` or `CombatScenes`; the construction of `Avatar` requires the running environment, combat scene and real character name | `CombatCommand.Execute`, `Avatar` Constructor |
| 3 | `keyup(e)` and `keypress(e)` will trigger the OCR detection of E skill cooldown | `CombatCommand.TryTriggerESkillCdCheck` |
| 4 | `wait` Does not respond to cancellation. After releasing the hotkey, you must wait for the current wait to end | `Avatar.Wait` |
| 5 | The editing entrance is a JSON text dialog box, the script is written in a JSON string, and there is no checksum prompt | `MacroSettingsPageViewModel.OnEditAvatarMacro` |
| 6 | There is only one hotkey, and different keys cannot be assigned to different actions | `HotKeyConfig.OneKeyFightHotkey` |

The combat strategy parser is also not suitable for direct use: `ParseContext` treats the first space outside the brackets as the character name separator. `keypress(e), wait(0.1)` without a character name will lose the first command; unknown commands will write an error log, and the screen will refresh when input and verified. So the parser for key macros is implemented independently.

## 3. Goals and non-goals

Target:

1. Users who do not understand grammar can click to complete a macro in the step view; users who can write grammar can directly write scripts and see the error location and correction suggestions in real time.
2. Stop in a timely and reliable manner: After releasing or pressing the hot key again, the current wait ends immediately and all keys pressed by the macro are released.
3. Macro execution does not take screenshots or recognize images.
4. Macro files can be edited and shared outside the program.

Non-target (not included in the first phase):

- Conditions, branches, variables, rounds (`round`), and image recognition judgments.
- Game action commands (attack, skill, etc.) and game key mapping.
- Logitech G HUB's "Sequential" mode (press, hold, release to execute different clips respectively).
- Recorded, placed in the second period (verse 11).
- Drag-and-drop sorting of macro list (list sorted by name).
- Show hotkeys for key macros on the shortcuts page.

## 4. Interface and interaction

### 4.1 Entrance

- A new "Key Macro" page is added under "Auxiliary Control" in the main navigation (`KeyMacroPage`).
- A new card is added at the top of the "Auxiliary Control" page. There is only a "Go to Settings" button to jump to the key macro page; the main switch is on the key macro page. The text of the original "One-click Macro (by role)" card will not be changed to avoid invalidation of existing translations.

### 4.2 Page layout

![Key macro page diagram: macro list on the left, trigger settings and step view on the right; script view of the same macro on the right](images/key-macro-editor.svg)

**Left column: Macro list**

- Each item displays its name, shortcut keys and trigger method. While a macro is running, a green dot appears next to its name. When the shortcut key is not set or registration fails, it will be prompted with yellow or red text.
- Top: Main switch, "New" (pop-up template menu: blank, left-click, hold down a key, hit again to jump), "Import" (select one or more txt to copy to the macro directory), "Open Directory".
- Right-click menu: New (template submenu), copy, delete. Right-click to select the macro, copy and delete it.

**Right column: editing area**

1. Title row: Name text box (rename the file when losing focus), enable switch, "Copy" and "Delete" buttons. Confirm with `ThemedMessageBox` before deleting.
2. Trigger settings:
   - Shortcut keys: Add `HotKeyTextBox` to the hotkey type switching button, and the writing method is the same as the floating small window setting page. When "Hold Cycle" is selected, the hotkey type is fixed to "Keyboard and Mouse Monitoring".
   - When a key combination is set under the keyboard and mouse monitoring type, the message "Keyboard and mouse monitoring does not support key combinations" is prompted and cleared.
   - A yellow prompt will be displayed when shortcut keys conflict with Genshin Impact keys, and the game key conflict check in `HotKeyPageViewModel` will be used for judgment.
   - The reason is displayed in red when registration fails.
   - Trigger method: three radio buttons, the description below changes with the selection.
3. Content: "Steps" and "Script" two tabs, the page remembers the last used tab.

### 4.3 Step view

| Steps | Parameter Control | Generated Script |
| --- | --- | --- |
| Key press, key pressed, key released | Key capture frame | `keypress(e)`, `keydown(e)`, `keyup(e)` |
| Mouse click, mouse press, mouse release | Left button / right button / middle button / side button 1 / side button 2 | `click(left)`, `mousedown(right)`, `mouseup(x1)` |
| Mouse click (check "Specify coordinates") | Mouse button, add X, Y coordinate box | `click(right, 960, 540)` |
| Relative movement | X, Y two integer boxes | `moveby(100, 0)` |
| Absolute movement | X (0–1920), Y (0–1080) coordinate frame | `moveto(960, 540)` |
| Scroll wheel | Integer box, positive numbers upward | `scroll(1)` |
| Wait | Millisecond number box | `wait(0.35)` |
| Comment | Text box | `// 文本` |

Interaction:

- Toolbar: Key, press, release, wait, mouse (drop-down: click, press, release, relative movement, absolute movement, wheel), comment, undo, redo. New steps are inserted after the selected step; if not selected, they are appended to the end.
- The type drop-down box of each row can be changed, and similar parameters are retained.
- Key capture box: Click and press any keyboard key to complete the capture, display an easy-to-read name (left Shift), use the key name (`lshift`) when writing a script. Mouse keys use mouse class steps and are not captured in the capture box.
- Wait for display and input in milliseconds, converted to seconds when writing scripts (350 → `0.35`).
- There are move up, move down, copy, and delete buttons on the right side of each row; the entire row can be dragged and sorted. Ctrl+Z / Ctrl+Y Undo/Redo, implemented as script text snapshot, up to 50 steps.
- You can add comments to each step, which will become end-of-line comments when writing the script.
- The right side of the label bar displays "6 commands · Each round is about 0.75 seconds", press and hold `wait` to accumulate.
- When there is an error in the script, the step view becomes read-only and prompts "There is an error in line N of the script, please correct it in the script view." This way the content written by the user will not be discarded due to parsing failure.
- Write back rules: one instruction per line; comments are written as `// 备注` at the end of the line. The layout of multiple instructions written by the user in one line in the script view will be organized into one line per line after editing in the step view.

### 4.4 Script View

- `KeyMacroCodeBox` inherits the existing `CodeBox` (AvalonEdit), providing line numbers, highlighting, completion, and error marking.
- Highlighting rules are defined in the code, and no new xshd files are added (AGENTS.md prohibits adding `Assets` directories).
- Completion: When inputting letters, a command list pops up with a description; the key names pop up in the brackets of `keydown(`, `keyup(`, and `keypress(`; the mouse button names pop up in the brackets of `click(`, `mousedown(`, and `mouseup(`.
- Real-time verification: Stop input for 300 ms before parsing. Error lines have a light red background, and erroneous instructions have a red wavy line. Click on the question list below to jump to the corresponding row.
- "Insert key" capture box: After pressing a key, insert `keypress(键名)` at the cursor.
- The "Grammar Quick Check" panel lists all instructions, click to insert.
- Edit and save (500 ms anti-shake writing to file), no save button. The macro uses the latest content each time it fires.

### 4.5 Trigger method

| Trigger mode | Press | Release | Press again during execution | Available hotkey types |
| --- | --- | --- | --- | --- |
| Single time | Execute once | No effect | Ignore | Global hotkeys, keyboard and mouse monitoring |
| Press and hold to cycle | Start looping | Terminate immediately, even if the current cycle is not completed | Will not trigger again while holding down | Only keyboard and mouse monitoring |
| Switch loop | Start loop | No effect | Terminate immediately, even if the current cycle has not been completed | Global hotkeys, keyboard and mouse monitoring |

When terminated, all keys and mouse buttons that were pressed but not released by the macro are released.

The difference between hotkey types is written in the shortcut key description:

- Global hotkeys: You can use key combinations (such as Ctrl+1), but the keys will not be passed to the game. Received when any window is in the foreground, the executor additionally checks if the game is in the foreground.
- Keyboard and mouse monitoring: Only single buttons or side mouse buttons can be used, and the buttons will be transmitted to the game at the same time. Only takes effect when the game is in the foreground and the screenshotter is launched on the startup page. This is consistent with existing long-press functions such as Navilight’s circle rotation.

### 4.6 Preventing misuse

- If your own shortcut key appears in the macro content, an error will be reported (the command will be skipped during execution): the keystrokes issued by the macro will be monitored and received by the keyboard and mouse, causing self-triggering or early stopping.
- Warn if there is no wait in the next round of loop mode; execute at least 10 ms between each round.
- `keydown` / `mousedown` When there is no corresponding release, it will prompt "it will automatically release when stopping".
- The game will not start execution when it is not in the foreground; it will stop immediately when the game loses the foreground during execution.

## 5. Grammar

### 5.1 Writing rules

| Rules | Examples |
| --- | --- |
| Write one or more instructions in one line, separate multiple instructions with `,` or `;` | `keydown(e), wait(0.5), keyup(e)` |
| Multiple lines are executed in sequence | |
| Comment: whole line `//` or `#`; end of line `//` | `keypress(space)  // 跳跃` |
| Full-width brackets, commas, and semicolons are automatically processed as half-width | `wait（0.5）` |
| Command names, button names, and mouse keys are not case sensitive | `KeyPress(E)` |
| The time unit is seconds, decimals can be written | `wait(0.05)` |

### 5.2 Instructions

| Command | Parameter | Description |
| --- | --- | --- |
| `keypress(k)` | Button name | Click |
| `keydown(k)` / `keyup(k)` | Key name | Press and hold / release |
| `click(b)` / `click(b, x, y)` | Mouse button, omitted as `left`; game screen coordinates can be added | Click; when adding coordinates, move to the position first, click after about 30 ms |
| `mousedown(b)` / `mouseup(b)` | Mouse button, omitted as `left` | Press and hold / release |
| `moveby(x, y)` | Integer | Relative mouse movement, sent as is |
| `moveto(x, y)` | Game screen coordinates, x is 0–1920, y is 0–1080 | Absolute mouse movement |

Game screen coordinates: The upper left corner of the game screen is (0, 0), based on 1920×1080, which is consistent with the default coordinate system of `GameRegion1080PPosMove` and JS script `moveMouseTo`. Other resolutions are converted to the smaller of the aspect ratios.
| `scroll(n)` | non-0 integer | scroll wheel, positive number upward |
| `wait(s)` | Seconds, 0 to 3600 | Wait, can be interrupted immediately |

Button name:

- Letters `a`–`z`, numbers `0`–`9`, function keys `f1`–`f24`;
- `space`、`enter`、`tab`、`esc`、`backspace`、`delete`、`insert`、`home`、`end`、`pageup`、`pagedown`、`up`、`down`、`left`、`right`；
- `shift`、`lshift`、`rshift`、`ctrl`、`lctrl`、`rctrl`、`alt`、`lalt`、`ralt`、`capslock`；
- `numpad0`–`numpad9`；
- Other keys can write Windows virtual key names, with or without the `vk_` prefix, such as `oem_3`, `vk_oem_3`.

Mouse key names: `left`, `right`, `middle`, `x1` (side button 1, can also be written as `xbutton1`), `x2` (side button 2, can also be written as `xbutton2`). `keypress` The keyboard commands such as `keypress` do not accept mouse keys, and when an error is reported, it prompts to use mouse commands instead.

The packaging commands (attack, skill, burst, walk, charge, dash, jump, round, etc.) in the combat strategy reported an error, prompting "Key macros only support basic keyboard and mouse commands."

### 5.3 Example

```text
// 重击后接跳跃取消后摇
mousedown(left)
wait(0.35)
mouseup(left)
keypress(space)    // 跳跃取消
wait(0.4)
```

```text
// 连点左键
click(left), wait(0.05)
```

## 6. File format and storage

Macro directory: `User/BgiMacro`, automatically created if it does not exist. Each `*.txt` is a macro, and the filename (without extension) is the macro name.

The consecutive `// @键 值` lines at the beginning of the file are macro settings, and the rest are scripts:

```text
// @hotkey XButton1
// @hotkeyType KeyboardMonitor
// @mode hold
// @enabled true
// 重击后接跳跃取消后摇
mousedown(left)
wait(0.35)
...
```

| key | value | default |
| --- | --- | --- |
| `hotkey` | Hotkey string, the format is the same as `HotKeyConfig` (such as `F6`, `Ctrl + D1`, `XButton1`) | Empty, not registered |
| `hotkeyType` | `KeyboardMonitor`、`GlobalRegister` | `KeyboardMonitor` |
| `mode` | `once`、`hold`、`toggle` | `once` |
| `enabled` | `true`、`false` | `true` |

- The settings line itself is also a comment, and the entire file is still a legal script.
- Only keys in the table above are recognized; when the first row is encountered that is not a known setting, the script starts from this row.
- Write using UTF-8 without BOM, CRLF line breaks. 500 ms anti-shake writing after interface modification.
- `KeyMacroStore` Use `FileSystemWatcher` to monitor the directory. External modifications, additions, and deletions will be loaded after 500 ms of anti-shake. Record the content you write and ignore it if you hear the same content.
- Name rules: cannot be empty, cannot contain illegal characters in file names, cannot have the same name as an existing macro (not case-sensitive), and can be up to 64 characters.
- The main switch and the last used edit view are saved in the `keyMacroConfig` node of `config.json`.

## 7. Architecture

### 7.1 Layering

```mermaid
flowchart TB
    subgraph UI["UI 层"]
        Page["KeyMacroPage"]
        VM["KeyMacroPageViewModel<br/>KeyMacroItemViewModel<br/>KeyMacroStepViewModel"]
        Ctl["KeyMacroCodeBox<br/>KeyCaptureBox"]
    end
    subgraph Svc["服务层"]
        Store["KeyMacroStore<br/>读写 User/BgiMacro，监听外部修改"]
        Host["KeyMacroHotkeyHost<br/>注册热键，持有各宏的 Runner"]
    end
    subgraph Macro["GameTask/KeyMacro（纯逻辑，不依赖战斗代码）"]
        Parser["KeyMacroParser<br/>KeyMacroScriptWriter<br/>KeyMacroKeys"]
        Runner["KeyMacroRunner<br/>触发状态机、执行线程"]
        Exec["KeyMacroExecutor<br/>指令 → 输入，记录按下的键"]
        Delay["PreciseDelay"]
    end
    subgraph Reuse["复用"]
        HK["HotKeySettingModel"]
        IH["InputHub.Foreground"]
        TS["TaskStopService"]
    end

    Page --> VM
    Page --> Ctl
    VM --> Parser
    VM --> Store
    VM -. 运行状态 .-> Host
    Host --> Store
    Host --> HK
    Host --> TS
    Host --> Runner
    Runner --> Parser
    Runner --> Exec
    Exec --> Delay
    Exec --> IH
```

### 7.2 Add new files

| Documentation | Responsibilities |
| --- | --- |
| `Core/Config/KeyMacroConfig.cs` | Main switch, last used edit view |
| `GameTask/KeyMacro/KeyMacroDefinition.cs` | A macro (name, enable, shortcut key, hotkey type, trigger method, script); `KeyMacroTriggerMode` enumeration |
| `GameTask/KeyMacro/KeyMacroFileFormat.cs` | Parsing and generation of file content (`KeyMacroFileContent`) |
| `GameTask/KeyMacro/Script/KeyMacroCommandKind.cs` | Command type, mouse button enumeration |
| `GameTask/KeyMacro/Script/KeyMacroCommandCatalog.cs` | The names, writing methods, examples, descriptions, parsing, completion, and grammar quick checks of all commands are shared |
| `GameTask/KeyMacro/Script/KeyMacroStep.cs` | One step: instruction or comment, with location and notes |
| `GameTask/KeyMacro/Script/KeyMacroDiagnostic.cs` | Diagnostics: Level, Row, Column Range, Message |
| `GameTask/KeyMacro/Script/KeyMacroDocument.cs` | Analysis results |
| `GameTask/KeyMacro/Script/KeyMacroParseOptions.cs` | Analysis options: trigger method, keys corresponding to shortcut keys |
| `GameTask/KeyMacro/Script/KeyMacroParser.cs` | Script → `KeyMacroDocument` |
| `GameTask/KeyMacro/Script/KeyMacroScriptWriter.cs` | Step → Script Text |
| `GameTask/KeyMacro/Script/KeyMacroKeys.cs` | Comparison of button names, mouse button names and virtual keys, easy-to-read names |
| `GameTask/KeyMacro/KeyMacroExecutor.cs` | Execute the command, record and release the pressed keys |
| `GameTask/KeyMacro/KeyMacroRunner.cs` | A macro’s trigger state machine and execution thread |
| `GameTask/KeyMacro/PreciseDelay.cs` | High-precision, interruptible waiting |
| `Service/KeyMacro/KeyMacroStore.cs` | Reading, writing and monitoring of macro directories |
| `Service/KeyMacro/KeyMacroHotkeyHost.cs` | Hotkey registration, Runner management, running status |
| `View/Pages/KeyMacroPage.xaml(.cs)` | Page |
| `ViewModel/Pages/KeyMacroPageViewModel.cs` | Macro list, new, import, copy, delete |
| `ViewModel/Pages/KeyMacro/KeyMacroItemViewModel.cs` | Single macro editing |
| `ViewModel/Pages/KeyMacro/KeyMacroStepViewModel.cs` | A row in the step view |
| `ViewModel/Pages/KeyMacro/KeyMacroOption.cs` | Drop-down box options |
| `ViewModel/Pages/KeyMacro/KeyMacroTemplates.cs` | New Template |
| `ViewModel/Pages/KeyMacro/KeyMacroEditorRequest.cs` | Request to the script editor (insert, jump); after the editor is executed, it is cleared by two-way binding and will not be executed repeatedly when switching macros |
| `View/Controls/CodeEditor/KeyMacroCodeBox.cs` | Highlighting, completion, error marking, insertion and jump |
| `View/Controls/CodeEditor/KeyMacroDiagnosticRenderer.cs` | Error line background and wavy lines |
| `View/Controls/CodeEditor/KeyMacroCompletionData.cs` | Completion items |
| `View/Controls/KeyMacro/KeyCaptureBox.cs` | Capture a single keyboard key |

## 8. Analysis

`KeyMacroParser.Parse(string script, KeyMacroParseOptions options)` returns `KeyMacroDocument`.

1. Split by physical line and record the line number. Full-width `（）`, `，`, `；` are replaced by half-width by position, and the column position remains unchanged.
2. The first `//` outside the brackets is followed by an end-of-line comment; the line starting with `//` or `#` is a comment line.
3. `,` and `;` outside the brackets separate instructions, and record the starting and ending columns of each instruction.
4. Each instruction is parsed according to `名称(参数)` or `名称`:
   - Convert the name to lowercase and then check the command list. When not found: It is the packaging command name of the combat strategy, and it prompts "only basic keyboard and mouse commands are supported"; otherwise, suggestions are given based on the editing distance (keypres → keypress).
   - Corresponding prompts will be given respectively if the brackets are not matched and if there is a missing comma (`keypress(e) wait(1)`) between the two instructions.
   - Check the number of parameters and their value range.
5. Overall check (requires `options`): Your own shortcut keys appear in the script (error); there is no release after pressing (warning); there is no waiting in loop mode (warning); there are no instructions (warning).
6. Output:
   - `Steps`: Each instruction or comment has one `KeyMacroStep`, and the instruction has `IsValid`;
   - `Diagnostics`: level, row number, column range, message;
   - `HasError`；
   - `Commands`: Valid command, for use by the executor.

## 9. Execution and Stop

### 9.1 Instruction to input mapping

`KeyMacroExecutor` Re-fetch `InputHub.Foreground` for each instruction (convention of `InputHub`).

| command | execution | record |
| --- | --- | --- |
| `keydown` / `keyup` / `keypress` | `Keyboard.KeyDown/KeyUp/KeyPress(vk)` | Record when pressed, remove when released |
| `mousedown` / `mouseup` / `click` | `Mouse.Left/Right/MiddleButtonDown/Up/Click`, for side keys `XButtonDown/Up/Click(1 或 2)` | Same as above |
| `moveby` | `Mouse.MoveMouseBy(x, y)` | |
| `moveto`, `click` with coordinates | Game screen area + coordinates × min (width / 1920, height / 1080), moved by `DesktopRegion.DesktopRegionMove`; `click` Wait another 30 ms before clicking | |

Game screen area: When the screenshot is started, take the `SystemInfo.CaptureAreaRect` of the running environment; when it is not started (only global hotkeys can trigger it), take the `SystemControl.GetCaptureRect` of the foreground game window. If it cannot be obtained, the execution will stop with an error.
| `scroll` | `Mouse.VerticalScroll(n)` | |
| `wait` | `PreciseDelay` | |

### 9.2 Wait for accuracy

There is no call to `timeBeginPeriod` in the project. The accuracy of `Thread.Sleep` is affected by the system timer, and the default is about 15.6 ms. `PreciseDelay`：

- Create a high-precision timer with `CreateWaitableTimerExW` plus `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION` (since Windows 10 1803), together with `WaitHandle` for cancellation tokens, and `WaitAny`, which returns immediately upon cancellation.
- Divide into segments of 50 ms, and check the stop condition between segments; use `Stopwatch` to calculate the cut-off time, and segmentation does not accumulate errors.
- Timers are reused by thread; return `WaitHandle.WaitOne` when creation fails.

### 9.3 Runner and stop conditions

One `KeyMacroRunner` per macro.

- Keyboard and mouse monitoring type hangs `OnKeyDownAction` / `OnKeyUpAction`. The keyboard hook will trigger KeyDown repeatedly when long-pressed, and the Runner is filtered with the "hotkey is held down" flag.
- Global hotkey type only hangs `OnKeyPressAction` and sets `SuppressRepeat = true`.
- Whether it is running depends on whether the execution thread is alive.
- The execution thread is an independent background thread with priority AboveNormal. Different macros can run simultaneously, each releasing the key it pressed.
- Parse latest script at each start (cache by script text). Invalid instructions are skipped and a warning log is written listing the first few errors.

| Stop condition | Check position |
| --- | --- |
| Hold down the loop: Release the shortcut key | KeyUp callback; Bottom line: 150 ms after the start, use `GetAsyncKeyState` before each command and between each waiting segment to check the physical status of the shortcut key (KeyUp will not be delivered when the chat box is protected or the game is cut out) |
| Switch loop: press again | KeyDown / key callback |
| Single: executed in one pass | Execution thread |
| The game is not in the foreground | Before starting, before each instruction, and between each segment of the wait (`SystemControl.IsGameForeground`) |
| The main switch is turned off; macros are disabled, deleted, or renamed; shortcut keys or triggering methods are changed | `KeyMacroHotkeyHost` |
| "Stop current script/independent task" hotkey, stop screenshotter, program exit | `TaskStopService` Registered callback |
| Execution exception | Execution thread captures and records error log |

Releasing the key is only performed in `finally` of the execution thread. Waiting can be interrupted immediately, and the execution thread will enter `finally` soon after cancellation.

Log: record one entry each for start and stop, indicating the name of the macro and the reason for stopping; do not record instructions one by one.

## 10. Hotkey registration

`KeyMacroHotkeyHost` Register as a singleton and managed service:

- Load the macro directory in the UI thread at startup, subscribe to changes in the macro list, each macro and the master switch. After 200 ms of anti-shake, only macros with changed signatures (name, shortcut key, type, trigger method, enable) will be rebuilt.
- Each macro creates a `HotKeySettingModel`, `ConfigPropertyName` as `"KeyMacro/{名称}"`.
- No registration will occur in the following situations: the main switch is turned off, macros are disabled, the shortcut keys are empty, and Yuanyuanshin web version instance (same as the application hotkey rules).
- Conflict: Press `HotKeyConfig` to precheck (shared with `PuloniaTaskTriggerHost` `HotKeySettingModel.ConflictsWithHotKeyConfig`) before calling `RegisterHotKey`. The reason for the failure is saved in the host and the interface is displayed below the shortcut keys. The conflict prompt is changed to "...used by other functions, task schedules or key macros".
- Unregister all hotkeys at `Dispatcher.ShutdownStarted`.

## 11. Installment

The first issue: file storage, parsing, writeback, execution, Runner, hotkey host; pages (list, template, import, trigger settings, step view, script view).

Second issue:

- Recording: Record keyboard keys and mouse keys and their intervals in the editor to generate `keydown` / `keyup` / `wait`.
- Added a read-only "key macro" group to the shortcut page.
- "In order" mode.

## 12. Confirmed issues

| # | Question | Conclusion |
| --- | --- | --- |
| 1 | Function name | "Key macro" |
| 2 | Entrance | Added navigation items and added cards to the auxiliary control page |
| 3 | Storage | One txt per macro, directory `User/BgiMacro` |
| 4 | Game action instructions | Not supported; an error will be reported when editing, skipped and a warning will be written when executing |
| 5 | To monitor the keyboard and mouse hotkeys, you need to start the screenshot maker first | Maintain the status quo |
| 6 | Whether the "Stop current script/independent task" hotkey stops the key macro | Yes |
| 7 | Whether to disable key macros when running independent tasks | No limit |
| 8 | Recording | Second Issue |
| 9 | Whether to modify the combat strategy `Method` | No change; the key macro does not reference the combat strategy code |
| 10 | Press and hold the cycle to switch the cycle termination timing | Terminate immediately when released or pressed again, even if the current round has not been completed |
