# Automatic dubbing optimization design

> Status: Version 4, implemented, pending in-game acceptance · 2026-10-30
> Associations: [Real-time trigger life cycle](realtime-trigger.md) · [TaskTriggerDispatcher dependency injection](task-trigger-dispatcher-di.md) · [Configuration persistence](config-persistence.md) · [Plug-in system and OCR model plug-in](plugin-system.md) · User Documentation [questvoice.md](../technical/questvoice.md)

Version 4 changes:

- OCR changed from "Build a self-built PP-OCRv6 recognition component" to "Directly call the global OCR service `OcrFactory.PaddleOcr`". The model follows "Settings → OCR Configuration → PaddleOCR Model" and game language, and the device follows "Hardware Acceleration", which is completely consistent with other BetterGI functions (Section 6).
- `IOcrService` Added two new methods without detection: `OcrResultWithoutDetector(Mat)` Recognize a cropped single-line image, `OcrResultLinesWithoutDetector(Mat[])` Recognize multiple lines in batches; both return text and confidence. The naming corresponds to the existing `Ocr` / `OcrResult` / `OcrWithoutDetector`. Dubbing uses a batch approach.

Version 3 changes:

- Section 8 is updated according to the confirmation results: streaming synthesis is retained and recorded as a possible subsequent optimization point; scene recognition remains unchanged, OCR directly uses BetterGI’s built-in OCR; old and new sentences are replaced without change; currently 4 engines are retained.
- The solution in Section 6 is changed from "the built-in session is created by `BgiOnnxFactory`" to "directly calling the built-in recognition component `Rec`". The built-in ONNX session, CTC decoding, and "OCR model path" and "DirectML device serial number" settings are also deleted.
- Sections 3 to 5 are updated according to actual implementation. Section 5.3 records the implementation results item by item; item 9 (configuring the merger of two storage methods) was not done this time and was moved to Section 9.
- Added section 7.4: Implementation results and verification.

Version 2 withdraws the plan to delete functions in version 1, changes the start and stop cycles to be consistent with real-time triggers, and deletes UI tests and tests that only test dead code (Section 7.1).

## 0. Conclusion

| Problem | Conclusion | Implementation Results | Chapters |
| --- | --- | --- | --- |
| 1. Too many menus, is the interface friendly? | Not friendly enough: one configuration spans three pages, "default engine" and "engine being edited" are divided into two pages, and the same concept has multiple names | Navigation "automatic dubbing" and 4 sub-pages are merged into a card and a settings window on the real-time trigger page (engine and voice, role, recognition, advanced). The settings and running information are retained, only the organization and text are adjusted | Section 3 |
| 2. Can it be put into a real-time task | Yes, the start-stop cycle is consistent with the real-time trigger | The switch is on the card; it starts when the screenshot is started, stops during independent tasks and scripts, and resumes after the end, stops when the screenshot is stopped, and pauses when the setting window is open. Implementation of subscribing to existing task mode events of the scheduler is not registered as `ITaskTrigger` | Section 4 |
| 3. Whether the logic can be streamlined and whether it meets the layering standards | Not fully compliant: dead code, unbound VM members, repeated expiration determinations, cross-layer calls | Clean up dead code and unbound members, merge duplicate logic, correct cross-layer calls, and do not delete functions. Production code dropped from 11,821 lines to 10,873 lines (a reduction of 948 lines, ~8%) | Section 5 |
| 4. Why OCR forces DML | ONNX Runtime is used, which is the same runtime library as the main program; it’s just that the session does not go through the factory of the main program, and DirectML is written by itself | Instead, the BetterGI global OCR service is directly called. Models follow the global "OCR Configuration" and game language, and devices follow "Hardware Acceleration"; users no longer need to prepare models, and dubbing no longer has its own OCR settings | Section 6 |

## 1. Status before optimization

This section records the state before optimization and keeps it as a comparison.

### 1.1 Scale

The feature was merged once from commit `ac117193a` (#3871) and has not yet entered the release version: there is no tag containing this commit and no record in ReleaseNotes. There is no need to be compatible with older versions when adjusting the configuration structure.

| Region | Before optimization | After optimization | Content |
| --- | ---: | ---: | --- |
| `GameTask/QuestVoice/Features/Continuous` | 1,765 | 1,745 | Two state machines of frame session and dubbing session |
| `GameTask/QuestVoice/Features/Tts` | 1,607 | 1,607 | 4 engines, streaming protocol, route dispatch |
| `GameTask/QuestVoice/Features/Ocr` | 1,418 | 945 | Pixel scene recognition and preprocessing for 6 layouts; built-in OCR session and CTC decoding before optimization |
| `GameTask/QuestVoice` Rest (Core, Routing, Diagnostics, Audio, Root) | 2,685 | 2,657 | Contracts, Routing Directory, Metrics, Hover Summary, Session Wrapper |
| `Service/QuestVoiceService*.cs` | 983 | 1,080 | Start and stop, sampling, status projection, audition; after optimization, automatic start and stop according to trigger cycle |
| `ViewModel/Pages` (19 files) | 2,016 | 1,680 | VMs for setup windows and cards, route draft editor, 4 engine VMs |
| `View/Pages`, `View/Windows` (30 files before optimization, 28 after optimization) | 1,251 | 1,051 | 4 pages before optimization; cards, settings window and engine subview after optimization |
| `Core/Config` | 96 | 108 | |
| **Total** | **11,821** | **10,873** | The original unit test has 49 files and 7,723 lines; after the deletion in version 2, it has 44 files and 6,256 lines; after this implementation, it has 43 files and 6,079 lines |

Line count statistics: `.cs` and `.xaml` All lines of the file, including comments and blank lines.

### 1.2 Interface issues

1. **One configuration needs to span 3 pages. ** The description on the configuration and mapping page is "First prepare the sounds on the engine page, and then bind travelers, unknown NPCs and narrators" (`QuestVoiceSettingsPage.xaml:9`). The actual sequence is: fill in the engine page connection, select the sound, add the universal sound library → configure and bind the mapping page → start the run page.
2. **"Default engine" and "Engine being edited" are divided into two pages. ** The other engine page says "Pull down to select only the editing object. Please select the default dubbing engine on the configuration and mapping page" (`QuestVoiceOtherEnginesPage.xaml:20`). There is no "Set as Default" entry on the GPT-SoVITS page.
3. **The same thing has multiple names. ** Sound, timbre, voice, universal voice, universal voice library, universal voice for this engine, Profile, VoiceId, Style ID, composite voice ID.
4. **Technical terms are directly exposed. ** Routing, Fallback / Fail, Names / Aliases / Corrections, Instances `""` / `local` / `remote`, "PP-OCRv6 Rec ONNX model with 18708-word character dictionary", "cut5... Ready/EOF with safe draining".
5. **Too many buttons and status lines. ** The advanced card tiles 6 file operation buttons; the GPT page displays 3 to 4 lines of save status at the same time; the engine page overlays 4 lines of status.
6. **Many operating steps. ** You must first go to the startup page to start the screenshot maker, then click "Start" on the running page; all editing during running is locked; dubbing must be stopped before auditioning.
7. **There are functions but no entrance. ** `ConfirmBackendRestartedCommand` is not bound to any button, and the user can only restart BetterGI after the backend status is unknown.
8. **Details. ** The three timeout input boxes do not have their own labels; the role list displays internal IDs; the title and card styles of each page are not uniform; the navigation text does not move `i18n:T`.

### 1.3 Implementation issues

| Question | Evidence |
| --- | --- |
| Dead code | Explicit template OCR paths: `ImageOcrService.RecognizeAsync(ImageOcrRequest)`, `ImageOcrService.Processing.cs`, `SceneProfileLoader`, `dialogue-one-line.xml` have no callers in production code; `ContinuousSettingsLoader.Parse`, `VoiceErrors.Owner`, `ConfigurationLoadResult` have no callers; `OcrConfigurationError` and other 3 fields are never assigned a value |
| Unbound VM members | `QuestVoicePageViewModel`’s `TestSpeechCommand`, `ProbeBackendCommand`, `OpenConfigurationCommand`, `OpenRoutingCommand`, `BrowseGptWeightsCommand` and other 3 browse commands, `Active*` resource agent, `Supports*` capability projection; `QuestVoiceManagementViewModel`’s `SaveCommand`, `AddProfileCommand`, `TravelerChoices`, `VoiceIds`, `DraftNotice`, `PresetVoices` Entire chain |
| Logical duplication between VMs | 3 sound list enumerations, 3 audition entrances, 3 ways to add sound lines, 2 paths to delete sound lines, 2 URL verifications, 2 file selections, 2 sets of save status texts, `EnsureLoadedAsync` 3 trigger points |
| The expiration determination has been written three times | The core uses epoch, revision, and semanticGeneration to determine expiration; `QuestVoiceService` (`IsStale`, `AdvanceVersion`, about 400 lines of event projection) and `QuestVoiceOverlayPresenter` (`Advance`) have been implemented again |
| Duplicate start and stop protection | Service's `_operations` and Controller's `_lifecycle`, `_stopVersion` are all preventing startup from over-stopping; Service's `_encoding`, Controller's `_observing` and FrameSession's `_observing` are all limiting "one frame at the same time" |
| Frame redundant copy | `Mat.Clone` → BMP encoding → Controller `ToArray` → Snapshot and then `ToArray` → Scene check and OCR Full clone for each read `Bytes`. BMP of 2560×1440 ~11 MB, every 150 ms |
| Route to read disk for each sentence | `VoiceRoutingService` Read each sentence `routing.json`, calculate SHA256, complete verification; `MatchesCurrentDialogueAsync` Each OCR needs to be parsed 1 to 2 times. The semantics of the user documentation are "modifications will take effect the next time dubbing is started". Reading it once is enough |
| Cross-layer | Service performs image recognition "out of conversation" (`HasConfirmedExitEvidence`); VM directly reads and writes files, calculates SHA256, sends HTTP (`GetVoicesAsync`, `ProbeAsync`), and directly `new RoutingCatalogStore()`; `QuestVoiceSessionFactory.ExtraConfig` This reading method will rewrite the configuration |
| Configure two storage methods | The parameters of GPT-SoVITS are at the top level of `QuestVoiceConfig`, and the remaining three engines are in the `ExtraProviders` dictionary; the factory still needs to parse the service instance according to the configured location, and the two entries of `CreateTtsSettings` and `CreateProviderSettings` are semantically close |
| Single implementation interface | Among the 18 interfaces with only one implementation, `ISceneSelector`, `ISceneProfileLoader`, `ISpeakerRouter`, `IReferenceAudioSelector`, `IImageOcrService`, `IImageProcessingService` do not have test doubles; the remaining 12 are used as stand-ins in testing |

## 2. Principles and Scope

in principle:

- **Retain currently supported functionality. **Section 5.1 Itemized. The setting items delete "OCR model path" and "DirectML device serial number": OCR directly uses global OCR, and both the model and device follow the global settings (Section 6).
- The 4 items in Section 8 are processed according to the confirmation results: streaming synthesis, existing scene recognition and old sentence replacement methods remain unchanged; currently 4 engines are retained.
- Only three types of code are deleted: dead code without callers in production, VM members without bindings, and the same logic implemented repeatedly.
- The dependency direction is View → ViewModel → Service → GameTask.

Behavioral changes perceived by users:

| Changes | Original | Now | Chapters |
| --- | --- | --- | --- |
| Start and stop mode | Manual start/stop | Trigger page switch in real time, start and stop automatically with the screenshot maker | 4 |
| During independent missions and scripts | Dubbing as usual | Stop, resume after completion | 4 |
| Pause during hotkey, combat, teleport, F option | Recognize as usual | No frames processed, session retained, continue after end | 4 |
| Modify settings while running | Editing is locked | Pause dubbing when opening the settings window, and continue with new settings after closing | 3.5 |
| OCR model | Must prepare your own `PP-OCRv6_rec_small.onnx` | Follow the global "PaddleOCR Model" setting (default `V4Auto`, PP-OCRv4 in Simplified Chinese; alpha version defaults to V6), delete the "OCR Model Path" setting | 6 |
| OCR Devices | Fixed DirectML, separate device serial number | Follow "Hardware Acceleration"; "OCR Use CPU" is on by default, so recognition on CPU by default | 6 |
| Modify the global OCR model or game language during operation | — | Use the new model for the next recognition, no need to re-switch dubbing | 6 |
| Select CUDA or OpenVINO for hardware acceleration | Dubbing refuses to start | Can be used | 6 |
| The backend status is unknown | BetterGI can only be restarted | A "Confirm backend has been restarted" button appears on the card | 3.2 |

Non-target: Do not change the scheduling rules of `TaskTriggerDispatcher`; do not add new engines; do not connect the narration route (Section 9).

## 3. Interaction Design (Question 1)

### 3.1 Terminology

Only the interface text is changed, the data meaning is not changed.

| Unified terminology for interface | Meaning | Alternative old term |
| --- | --- | --- |
| Engine | Program or service for synthesizing sound | TTS engine, Provider |
| Default engine | Engine used for official dubbing | Default TTS engine |
| Default sound | The sound used by an engine when "character voices are not enabled" | Engine default sound, VoiceId |
| Voice | A voice configuration that can be assigned to a character | Universal Voice, Universal Voice Library Entry, Profile, GPT Voice |
| Default NPC voice | The voice used when the character voice is enabled but no character is matched | Fallback |
| Character voice line | Which voice line is used when a name is recognized | Character voice line routing, routing, mapping |
| Service instance | Local or remote service address | Instance `local` / `remote` |

### 3.2 Entrance: real-time trigger page card

Place it after "Automatic Plot" and before "Automatic Invitation". The card is independent of UserControl `QuestVoiceCard`, `DataContext` bound to `TriggerSettingsPageViewModel.QuestVoice` (injected `QuestVoiceCardViewModel`). The structure of title, description, and switches is the same as other real-time task cards, and the text goes `i18n:T`. Card styles are defined in the card's own resources and do not depend on parent page resources.

```text
┌──────────────────────────────────────────────────────────────────┐
│ 🔊 自动配音（实验性）                                       [ ● ] │
│    识别剧情对白的人物和台词，用语音朗读；截图器启动后自动开始，         │
│    独立任务运行时暂停                                                │
├──────────────────────────────────────────────────────────────────┤
│ 状态     ● 等待对白                              [确认后端已重启]   │
│          运行中 · 已绑定 · PID 12345              （仅后端状态未知时）│
│          （错误说明、校验结果）                                       │
├──────────────────────────────────────────────────────────────────┤
│ 进度     对话界面 ✓ ─ OCR ✓ ─ 角色 ✓ ─ 声线 ✓ ─ 合成 ● ─ 播放 ○       │
│          当前阶段：正在请求 GPT-SoVITS 合成语音                        │
├──────────────────────────────────────────────────────────────────┤
│ 当前     派蒙 · 声线「派蒙」                                          │
│          “前面好像有人，我们过去看看吧！”                               │
│          对白已稳定 · 合成：合成中 · 播放：等待播放音频                  │
├──────────────────────────────────────────────────────────────────┤
│ 最近事件  12:01:03 识别角色：派蒙                                      │
│          12:01:02 OCR 识别成功                    （最多 8 条）        │
├──────────────────────────────────────────────────────────────────┤
│ [设置…]  [校验配置]  [打开日志]  [打开日志目录]                         │
└──────────────────────────────────────────────────────────────────┘
```

- Only switches are placed in the title row; after expansion, the status, 6-node progress, current processing content, recent events and operation buttons are displayed. The content is consistent with the original running page.
- The status line indicates the reasons when it is not running: "Close", "Waiting to start screenshot capturer", "Independent task running, paused", "Settings window open, paused".
- Display the "Confirm backend has restarted" button when the backend status is unknown, bind `ConfirmBackendRestartedCommand`. The button is unavailable when the session is running. You need to turn off the switch first; press the switch to restore automatically after confirmation.

### 3.3 Setting window

`QuestVoiceSettingsWindow`: `ui:FluentWindow`, Mica background, `WindowHelper.TryApplySystemBackdrop` called in `SourceInitialized`, `Owner` as main window, `ShowDialog` open (same as `MusicSettingsWindow`). The window is divided into 4 pages, with a fixed line of status at the bottom.

**Engine and Sound**: 4 engines are listed on the left, ★ marks the default engine; on the right are all the settings of the selected engine, with a "Set as Default Engine" button above. The default engine and the engine being edited are visible on the same page, resolving 1.2 item 2.

```text
┌ [引擎与声线]  角色  识别  高级 ─────────────────────────────────────────┐
│ ┌────────────────────┐ │ ★ 为正式配音使用的默认引擎……       [设为默认引擎]  │
│ │★ GPT-SoVITS         │ │ GPT-SoVITS                                     │
│ │  VOICEVOX           │ │ 服务地址 [http://127.0.0.1:9880/          ]     │
│ │  vits-simple-api    │ │ [测试连接] 尚未检测连接                          │
│ │  OpenAI 兼容语音     │ │ [ ] 按句流式合成与增量播放（实验性）               │
│ └────────────────────┘ │ [派蒙                ▼] [+ 新增] [删除]         │
│                        │ 名称 [派蒙]   服务实例 [跟随当前实例 ▼]            │
│                        │ GPT 权重     [D:\gsv\paimon.ckpt ] [浏览]       │
│                        │ SoVITS 权重  [D:\gsv\paimon.pth  ] [浏览]       │
│                        │ 参考音频     [D:\gsv\ref.wav     ] [浏览]       │
│                        │ 参考台词     [前面好像有人……              ]       │
│                        │ ── 试听 ───────────────────────────────────── │
│                        │ [你好，旅行者。     ] [试听选中声线] [停止试听]     │
└──────────────────────────────────────────────────────────────────────┘
```

- The setting of GPT-SoVITS is changed to a new subview `GptSovitsSettingsView`; in the address input box, press "Use Remote Instance" to switch the local or remote address, and save both separately.
- The other 6 engines inherit the existing subviews (`EngineConnectionView`, `EngineVoiceListView`, `EnginePreviewView` and each engine parameter view).
- "Add to universal voice library" is renamed to "Add as voice"; "Universal voice of this engine" is renamed to "Voice of this engine".

**Role**:

```text
[✓] 启用角色声线      关闭时所有台词使用默认引擎的默认声音
默认 NPC 声线  [系统语音 ▼]   有姓名但没有匹配到角色时使用
旁白声线      [未设置   ▼]   旁白识别尚未接通：设置会保存，但暂不生效
旅行者        游戏内昵称 [我的昵称          ]  声线 [派蒙 ▼]  一行一个
角色          [搜索名称、别名或识别纠错…   ]          [+ 添加角色] [删除]
┌──────────────┬────────────────────────────────────────────────────┐
│ 派蒙          │ 正式名称  [派蒙                    ]                  │
│ 钟离          │ 别名      [应急食品                ]                  │
│ 旅行者（空）   │ 识别纠错  [派萌                    ]  OCR 常见误识别   │
│              │ 声线      [派蒙                  ▼]                  │
│              │ 角色 ID   [paimon] （旅行者等规则引用它，一般不用改）     │
└──────────────┴────────────────────────────────────────────────────┘
```

- The list shows the official name (`QuestVoiceManagementSpeaker.DisplayName`) and no longer shows the internal ID; the role ID remains in the details.
- Characters, travelers, default NPCs, and narrators all use the same voice selection control `QuestVoiceVoiceSelector`.

**Recognition**: Description text "Use BetterGI global OCR directly: the model follows 'Settings → OCR Configuration → PaddleOCR Model' (the automatic option is selected according to the game language), and the inference device follows 'Settings → Hardware Acceleration'"; sampling interval (milliseconds, 50~500). The original "OCR Model Path" and "DirectML Device Serial Number" are deleted, and dubbing does not have its own OCR options (Section 6).

**advanced**:

- Network timeout: three items: connection (1~120 seconds), request (1~600 seconds), synthesis (1~600 seconds), each with a label indicating that it is effective for all engines.
- When the character's voice is not found: Use the default NPC voice instead/report an error (original Fallback/Fail).
- Role directory file: path and "Browse"; 5 operations in the lower row: reload, verify, import..., export..., create new empty directory. "Load configuration" and "Discard draft and reload" are merged into "Reload". If there are unsaved modifications, confirm the abandonment first.

### 3.4 Where the original content goes

|Original location | Content | New location |
| --- | --- | --- |
| Run and Log | Start, Stop | Card Switch |
| Operation and log | Verify configuration, current status, 6-node progress, current processing content, recent events, open log, open log directory | Card expansion content |
| Configuration and Mapping | Default TTS Engine | Settings Window · Engine and Voice (★ Set as Default Engine) |
| Configuration and mapping | Enable character voice routing, travelers, unknown NPCs and narration, character management | Settings window · Character |
| Configuration and mapping | Missing voice strategy, 6 file operation buttons, routing file paths | Settings window · Advanced (file operations consolidated into 5) |
| Configuration and Mapping | Sampling Interval | Settings Window · Identification |
| Configuration and Mapping | OCR Model Path | Removed, follow global "PaddleOCR Model" (Section 6) |
| Configuration and Mapping | DirectML Device Serial Number | Removed, following global "Hardware Acceleration" (Section 6) |
| GPT-SoVITS configuration | Service connection, test connection, streaming switch, voice library and audition | Settings window · Engine and voice · GPT-SoVITS |
| GPT-SoVITS configuration | Three timeouts | Settings window · Advanced (these three items are inherently effective for all engines) |
| Other engine settings | 6 engine connections, sounds, parameters, added voices, native engine voices, audition | Settings window · Engine and voices |
| Unbound | Confirm that the backend has been restarted | Card status line (when the backend status is unknown) |

The deleted interface only has the navigation "Auto Dub" and 4 sub-pages: `QuestVoicePage`, `QuestVoiceSettingsPage`, `QuestVoiceGptSettingsPage`, `QuestVoiceOtherEnginesPage`. Move `QuestVoiceManagementView`, `QuestVoiceVoiceSelector` and `View/Pages/QuestVoiceSettings/*` into the window to continue using them.

### 3.5 Save and take effect

- The saving method remains unchanged: normal settings are automatically saved by `AllConfig`; the character directory is still `routing.json`, and "save only after verification", file conflict detection, `.bak` backup and save before exiting (`QuestVoiceSettingsExitGuard`) are retained.
- Pause dubbing when settings window is open (`QuestVoiceService.BeginSettingsEdit()`, stops session, switch stays on). After closing the window, save the role catalog draft (`FlushSettingsAsync`) first, and then restart according to the new settings; when the draft fails to be saved, the card displays the reason. Auditions no longer require you to stop dubbing first.
- `IsConfigEditable` Reserved: Protected edits remain temporarily frozen during listening or stop draining.
- `QuestVoiceSettingsViewModel` Keep singleton: closing the window does not discard unsaved drafts, and the exit guard also empties drafts through it.
- The bottom of the window permanently displays the save status of the character directory (`SaveStatus` · `EditStatus`), command errors, and the description "Modify automatic save, dubbing is paused while the window is open". Audition results and connection test results are still displayed next to their respective buttons.

## 4. Put in real-time tasks (question 2)

### 4.1 Life cycle and trigger alignment

| Timing | Real-time triggers | Automatic dubbing |
| --- | --- | --- |
| Screenshotter startup | Create a new instance and press the switch to enable | Start the session when the switch is turned on |
| Switch on/off | Next frame enable/disable | Start/stop session immediately |
| Start an independent task or script | Deactivate all triggers started by the user | Stop the session |
| End of standalone task or script | Resume by pressing switch | Restart session when switch is on |
| Pause (pause hotkey, combat, teleport, select F option) | Do not call `OnCapture`, state is preserved | Drop frame, session is preserved |
| Snatcher stopped | Drop instance | Stop session |
| The game is not in the foreground | Only triggers that can be run in the background are run | Follow the scheduler: Scheduler screenshots are processed as usual, consistent with before optimization |
| Settings window opens | — | Stop session and resume after closing |
| Application exit | — | Abort sampling and backend requests without starting new sessions |

### 4.2 Implementation method

| | A. Register as `ITaskTrigger` | B. Subscribe to scheduler status (adopted) |
| --- | --- | --- |
| Lifecycle | Determined by the scheduler | Same as A, see 4.1 |
| Frame acquisition | `OnCapture` | `TaskTriggerDispatcher.FrameCaptured` Bypass, the same as before optimization |
| Asynchronous start and stop | `OnEnabled` / `OnDisabled` are executed synchronously in Tick and cannot wait; verification, loading model, and emptying GPT requests all require new tasks | A serial method in Service is processed uniformly |
| Frames in long conversations | Subject to the rule of "Execute all within 30 seconds after UI changes": when declaring `Talk`, it completely relies on `DisabledUiButton` template hits, whether all 6 layouts have this button has not been verified | Not affected |
| Dependency injection | `GameTaskManager.CreateTriggers(runtime, config)` cannot get `QuestVoiceService`, you need to change the signature or use service positioning | Not required |
| Snatcher stopped | `Dispatcher.Stop` No callback `OnDisabled` (realtime-trigger.md 4.4 rule 6), still need to subscribe `GameRuntimeService.Stopped` | Subscribe `Stopped` |
| Change scheduler | Required | Not required, `TaskModeChanged` and `IsInTask` are public, `GuideWindowService` is already used in this way |

Adopt B: The life cycle is consistent with the trigger, while avoiding the 30-second rule and asynchronous issues of A, which is simpler than the original manual start and stop.

### 4.3 Start and stop rules

```text
应运行 = 应用未退出
      && Config.Enabled
      && GameRuntimeService.Current 存在且未停止
      && !TaskTriggerDispatcher.IsInTask
      && 没有打开的设置窗口
```

Events that trigger the check: `QuestVoiceConfig.Enabled` change, `GameRuntimeService.Started` / `Stopped`, `TaskTriggerDispatcher.TaskModeChanged`, settings window opening or closing, confirmation that the backend has been restarted. `StopAsync(applicationExit: true)` is called when the application exits. When the pause count reaches `RunnerContext.Instance.AutoPickTriggerStopCount > 0`, the frame fetch callback returns directly.

```csharp
/// <summary>按期望状态串行启停会话；等待期间状态再次变化则继续处理。</summary>
private async Task ApplyDesiredStateAsync()
{
    try
    {
        await _operations.WaitAsync().ConfigureAwait(false);
        try
        {
            while (ShouldRun != _controller.IsRunning)
            {
                if (_controller.IsRunning)
                {
                    await FinishStopAsync(BeginStop(applicationExit: false)).ConfigureAwait(false);
                }
                else if (!await TryStartCoreAsync().ConfigureAwait(false))
                {
                    // 启动失败只显示错误，等下一次事件再试，避免反复重试。
                    break;
                }
            }
            UpdateIdleStatus();
        }
        finally { _operations.Release(); }
    }
    catch (Exception exception) { _logger.LogError(exception, "QuestVoice 启停处理失败"); }
}
```

- The main body of the original `StartAsync` / `StopAsync` (freezing configuration, creating session, subscribing to frame fetching, draining GPT, updating status) is retained and split into private `TryStartCoreAsync`, `BeginStop`, and `FinishStopAsync`. `BeginStop` Reject new frames and cancel launch and audition before getting `_operations`.
- `RequestApply()` cancels an ongoing startup before enqueuing to `ApplyDesiredStateAsync()` when it should not be running.
- Removed: start and stop buttons and commands, "Please start taking screenshots first" pre-check.
- Added: `QuestVoiceConfig.Enabled`; above methods and event subscriptions; `BeginSettingsEdit()` Pause lease; `UpdateIdleStatus()` Not running reason; card XAML.
- `QuestVoiceService` is created in `App.xaml.cs` and then `ServerTimeHelper.Initialize` through `GetRequiredService`, ensuring that the screenshot can start as soon as the switch is turned on.

## 5. Structural optimization (question 3)

### 5.1 Reserved functions

- Scene recognition: pixel recognition of 6 dialogue layouts, stable determination of ink signatures, and golden ink isolation of names.
- Recognition preprocessing (cropping, ink isolation, segmentation by lines); recognition itself uses global OCR instead (Section 6).
- Dialogue tracking: directional review, clearing the judgment turn in the text, not repeating the same sentence, stopping playback after leaving the dialogue, and replacing the old sentence when the audio of the new sentence is ready.
- 4 engines, two sets of local/remote addresses; different engines can be used for different roles (`RoutedTtsProvider`).
- GPT-SoVITS: serial switching weights, issued request draining, backend status unknown protection, streaming composition and incremental playback.
- Character catalog: v1 / v2 format, traveler, default NPC, narration field, missing strategy, alias, identification error correction, automatic saving after draft verification, SHA conflict detection, file lock, `.bak` backup, import and export, save before exit.
- Running information: 6-node progress, current processing content, recent events, floating summary, log diversion, and Debug indicators.
- Audition: engine default sound, voice draft.

### 5.2 Layering

```mermaid
flowchart LR
    subgraph View
        Card["QuestVoiceCard<br/>实时触发页卡片"]
        Win["QuestVoiceSettingsWindow<br/>GptSovitsSettingsView + 沿用的子视图"]
    end
    subgraph ViewModel
        CardVm["QuestVoiceCardViewModel"]
        WinVm["QuestVoiceSettingsViewModel<br/>QuestVoiceManagementViewModel<br/>GptSovitsSettingsViewModel + EngineSettingsViewModel × 6"]
    end
    subgraph Service
        Svc["QuestVoiceService<br/>启停 · 取帧 · 试听 · 声音列表 · 连接测试"]
        Status["QuestVoiceService.Status.cs<br/>事件 → 状态快照"]
    end
    subgraph GameTask_QuestVoice["GameTask/QuestVoice"]
        Ctrl["QuestVoiceSessionController<br/>会话所有权 · 同时一帧"]
        Factory["QuestVoiceSessionFactory<br/>校验 · 组装"]
        Core["FrameSession / VoiceSession<br/>场景 · OCR · 路由 · TTS · 播放"]
        Ocr["QuestVoiceOcrEngine → 全局 OcrFactory.PaddleOcr"]
        Exit["DialogueExitDetector"]
        Tracker["DialogueVersionTracker<br/>唯一一份过期判定"]
        Overlay["QuestVoiceOverlayPresenter"]
        Store["RoutingCatalogStore"]
    end
    Card --> CardVm --> Svc
    Win --> WinVm --> Svc
    WinVm --> Store
    Svc --> Status --> Tracker
    Overlay --> Tracker
    Svc --> Overlay
    Svc --> Ctrl --> Factory --> Core --> Ocr
    Svc --> Exit
```

constraint:

- GameTask does not depend on Service and ViewModel.
- Service does not do image recognition: `HasConfirmedExitEvidence` moved to `GameTask/QuestVoice/DialogueExitDetector`.
- ViewModel does not send HTTP directly: sound list, connection test, and audition all pass `QuestVoiceService` (`GetVoicesAsync`, `ProbeAsync`, `TestVoiceAsync`).
- ViewModel does not directly read and write role directory files: `RoutingCatalogStore` injected by DI, file existence check and SHA calculation moved into Store (`Exists`, `ReadSha256Async`).

### 5.3 Optimization list and implementation results

| # | Project | Optimization | Results |
| --- | --- | --- | --- |
| 1 | Dead code | Remove explicit template OCR paths (`ImageOcrService.Processing.cs`, `SceneProfileLoader`, `Core/Ocr/ImageProcessingContracts.cs`, `dialogue-one-line.xml` and their deployment), `ContinuousSettingsLoader.Parse`, `VoiceErrors.cs` (including `Owner` and `VoiceErrorOwner`), `ConfigurationLoadResult`, `WindowSettings`, 3 never assigned values `*ConfigurationError` Fields and their reading branches | Completed |
| 2 | Unbound VM members | Removed members listed in line 2 of 1.3; `ConfirmBackendRestartedCommand` bound to card | Completed, restored a missing entry |
| 3 | VM duplication logic | URL verification only retains `EngineSettingsViewModel.IsValidUrl`; file selection only retains `QuestVoiceSettingsViewModel.PickFile`; sound list and audition are both passed through Service; deletes `PresetVoices` the entire chain and `OtherEnginesSettingsViewModel`; `EnsureLoadedAsync` is called once when opening the window (the call when entering GPT-SoVITS is idempotent) | Completed. Saved status merged to bottom of window; audition and connected status remain next to their respective buttons |
| 4 | The expiration judgment has been written 3 times | Extract `DialogueVersionTracker`, shared by state projection and floating summary; the state projection is moved to partial file `QuestVoiceService.Status.cs` | Completed. There is no new `QuestVoiceStatusProjector` class: projection is closely related to the status and lock of Service. If it is split into an independent class, an additional set of status needs to be passed. Partial files can already separate responsibilities |
| 5 | Duplication of start and stop protection | Start and stop are only partially completed by `_operations` serial (4.3) of Service and deletion of `_stopVersion` | of Controller. Service's `_encoding` is reserved: it restricts the cloning, BMP encoding and leaving conversation detection in the Service background task. Controller's `_observing` only covers `TryObserve`. Moving this section into the Controller has little benefit, so I won’t do it this time |
| 6 | Frame redundant copy | The encoding result is directly handed over to the Controller, `TryObserve(byte[] owned, …)` will no longer be copied; `ContinuousFrameSnapshot.Bytes` will no longer be cloned | Completed, 3 to 4 less full frame copies per frame (about 11 MB each time) |
| 7 | Route disk reading for each sentence | `VoiceRoutingService.LoadOnceAsync` Only read and verify the directory once in the same session; read failure or cancellation will not be cached. `MatchesCurrentDialogueAsync` Walking the same cache | Completed. External modification during operation `routing.json` is changed to take effect next time it is started, consistent with the user documentation |
| 8 | Cross-layer | Moved according to the constraints of 5.2; `ExtraConfig` is changed to read-only, and the default value of the engine dictionary is completed from `QuestVoiceConfig.OnExtraProvidersChanged` after loading | Completed |
| 9 | Configure two storage methods | The parameters of GPT-SoVITS are merged into the engine dictionary; merged `CreateTtsSettings` / `CreateProviderSettings` | **Not implemented**, moved to Section 9. It changes the persistence field and involves compatible migration, which will not be done this time |
| 10 | Single implementation interface | Delete `ISceneSelector`, `ISceneProfileLoader`, `ISpeakerRouter`, `IReferenceAudioSelector`, `IImageOcrService`, `IImageProcessingService`; the remaining 12 are reserved for test avatars | Completed |
| 11 | OCR | Use global OCR service instead (section 6); removed `DirectMlOcrEngine`, `DirectMlOcrSession`, `IDirectMlOcrSession`, `OcrExecutionProfile`, `CtcDecoder`, `ImageSnapshot`, `ImageOcrService.Frames.cs` (continuous frame recognition merged into `ImageOcrService` and `ContinuousFrameRecognizer`), runtime DML checks in factory; removed Two configurations of `OcrModelPath` and `DeviceId` | Completed |
| 12 | Interface | Card + settings window, subview reuse; delete 4 pages and navigation items | Completed |

The main algorithm, concurrency model (two-session pump, version number, observation lease) and the existing 4 providers are unchanged.

Two things that were retained and noted in the design:

- `CompleteAsync` for both sessions has no caller in production, but 11 test files use it to drain the session, retained as a drain entry for testing.
- `ContinuousVoiceSession.Snapshot` Only read by testing, reserved.

## 6. OCR (Question 4)

### 6.1 What is used before optimization?

The OCR of dubbing uses ONNX Runtime (ORT), which is the same runtime library as other BetterGI models. The only difference is how the session is created and where the model comes from.

| | Automatic dubbing OCR (before optimization) | BetterGI global OCR (`OcrFactory.PaddleOcr`) |
| --- | --- | --- |
| Runtime | ONNX Runtime 1.21.0 (NuGet `Microsoft.ML.OnnxRuntime.DirectML`, comes with two execution methods: CPU and DirectML), there is only this one in the process `onnxruntime.dll` | Same as left |
| Session creation | `DirectMlOcrSession` itself `new SessionOptions()`, only call `AppendExecutionProvider_DML(DeviceId)` | `BgiOnnxFactory` Press the "Hardware Acceleration" setting to select CPU / DirectML / CUDA / OpenVINO; when "OCR uses CPU" is turned on, OCR will always use the CPU |
| Model | PP-OCRv6 small recognition model (ONNX), default path `User/QuestVoice/ocr/PP-OCRv6_rec_small.onnx`. Neither the warehouse nor the distribution package comes with it, users have to put it themselves | Built-in PP-OCR V4 / V5 / V6 and multi-language variants, selected by "Settings → OCR Configuration → PaddleOCR Model" (default `V4Auto`, automatic option is selected according to the game language). The V6 recognition model is `Assets/Model/PaddleOCR/Rec/V6/PP-OCRv6_small_rec_infer/slim.onnx` (~21 MB) |
| Dictionary | 18,708 words, written in the model file metadata `character` | The same set of 18,708 words, placed in the same directory of the model `inference.yml` |
| Text detection | No detection model is required. The scene recognition of 6 layouts has calculated the name and the position of each line of text, and sent them to the recognition model line by line | detection model plus recognition model |
| Decoding | Built-in CTC decoding; confidence is the average of the maximum probability of each output character | `Rec` Built-in CTC decoding, the confidence algorithm is the same |

### 6.2 Why is it said "mandatory DML"

- `DirectMlOcrSession` Only the DirectML execution mode is added. If the initialization fails, an error will be reported directly. The error text states "No CPU fallback".
- Read the profiling record of ORT after the first inference. If no operator runs on DirectML, an error will be reported (`OcrExecutionProfile`: "Reject to report full CPU execution as DirectML").
- `QuestVoiceSessionFactory` Check whether the runtime library in the process contains `DmlExecutionProvider`, if not, refuse to start.

The code, tests, and user documentation give no reason why DirectML is necessary. The file header indicates that it is transplanted from an external QuestVoice project. The original project is most likely an independent program. You can decide which device to use.

A process can only load one `onnxruntime.dll` is the real limit: `OnnxRuntimeLoader` is loaded once according to the "Hardware Acceleration" setting and cannot be replaced afterwards. When the user selects CUDA or OpenVINO, the runtime loaded does not contain DirectML, so dubbing can only report an error. This restriction states that “you cannot change another runtime library for dubbing” and does not require that “DirectML must be used for dubbing”.

Two questions before optimization:

- For users who choose CPU, the built-in runtime library still has DirectML and the check can pass. The dubbing will bypass the user's choice of using GPU.
- Users who choose CUDA or OpenVINO cannot use dubbing at all.

### 6.3 Implementation Plan

Scene recognition and preprocessing are retained, the recognition itself directly calls the BetterGI global OCR service, and dubbing no longer has its own OCR model, device or session:

1. `IOcrService` Add two new methods that return text and confidence without detection. The original `OcrWithoutDetector` only returns text, which cannot meet the need for dubbing to accept results based on confidence.
   - `OcrRecognizerResult OcrResultWithoutDetector(Mat mat)`: Recognize a single line image. The combination of naming completion of the original interface: with detection `Ocr` → text, `OcrResult` → results with confidence; without detection `OcrWithoutDetector` → text, `OcrResultWithoutDetector` → results with confidence. `OcrWithoutDetector` is changed to `Text`, which is the same as `Ocr` is written as `OcrResult(mat).Text`.
   - `OcrRecognizerResult[] OcrResultLinesWithoutDetector(Mat[] lines)`: Identify multiple lines in batches in the order of input, and call `Rec.Run(Mat[])` in the same lock for the entire batch.
   The batch method is used for 2 to 4 lines of each dubbing frame, and the inference is completed in one go; `Rec.Run` is internally divided into batches by width and filled to the width of the longest line in the same batch, and then the results are returned in the order of input.
2. `QuestVoiceOcrEngine` injects `OcrFactory` and `InferenceRuntimeService`. Each recognition takes the current instance via `OcrFactory.PaddleOcr`, so the model follows the "PaddleOCR Model" settings and game language, and the device follows "Hardware Acceleration" and "OCR Use CPU". The `OcrModelInfo` records `ActiveModelType.RecognitionModel.Name` and `Runtime.OcrDescription` attached to the recognition results are currently not displayed on the interface.
3. When switching models or game languages, the settings page calls `OcrFactory.Unload()` to uninstall the old instance. When identifying, the old instance has been released (`ObjectDisposedException`), try again with a new instance. The new model will be used for the next recognition, and there is no need to switch the dubbing on again.
4. `QuestVoiceOcrEngine` does not own a global instance and only waits for the end of this round of in-transit identification when releasing. The global instance is loaded and warmed up by `OcrFactory` when used for the first time; loading failure is converted to `OcrException(ModelInitialization)`, and inference failure is converted to `OcrException(Inference)`.
5. `ImagePreprocessor` Output BGR `Mat` line graph, uniformly scaled by `Rec` to the model input height. The input parameter of `IOcrEngine.RecognizeAsync` is `IReadOnlyList<Mat>`.
6. Delete the two settings "OCR Model Path" and "DirectML Device Serial Number", the runtime check in the factory, profiling verification, built-in CTC decoding and tensor path. The "Identification component initialization" item in the metric has been removed; `NativeRun` now includes the time spent waiting for the global inference lock.
7. `OcrSettings` Only keep two confidence thresholds of 0.9 for name and 0.8 for text. Thresholds belong to Dubbing's own acceptance rules, not OCR configuration.

Compared with "building a self-recognition component in each round", the trade-offs of using global services directly:

| | Self-built recognition components for each round (version 3) | Use global OCR service directly (adopted) |
| --- | --- | --- |
| Model selection | Fixed PP-OCRv6, independent of global settings | Consistent with global settings; subsequent adjustments such as the plug-in system will also take effect automatically |
| Memory | One more recognition model and inference session | No additional loading |
| Inference lock | Exclusive, not queued with other functions | Shares a lock with functions such as automatic picking, may be queued |
| Switch models during operation | It will not take effect until dubbing is enabled next time | It will take effect next time the recognition is enabled |

### 6.4 Risks

- **Default model changed to PP-OCRv4**: Global default `V4Auto`, parsed to PP-OCRv4 in Simplified Chinese (will be changed to V6 when the alpha version is upgraded). The V4 Chinese dictionary has about 6,600 words, which is less than the 18,708 words of V6. Unknown names may not be recognized. Users who need better results can select V6 in the global settings, which will also affect other functions.
- **Confidence Threshold**: Name 0.9, text 0.8 are calibrated according to PP-OCRv6. The confidence distribution of V4, V5 and multi-language models is different, and there may be more "low confidence" rejections, which need to be confirmed in the game. It has not been verified whether the global built-in `slim.onnx` and the originally used `PP-OCRv6_rec_small.onnx` have the same weight.
- **Inference lock queuing**: Global OCR is shared by multiple functions on one lock. If other functions are recognized in the conversation at the same time, the dubbing will be queued; the `NativeRun` indicator includes the queuing time and can be judged accordingly.
- **Batch inference lock time**: Lines 2 to 4 of the entire frame are completed within the same lock. During this period, OCR of other functions needs to wait for the end of the entire batch. The graph is very small and the impact is not expected to be significant. It needs to be measured on the CPU.
- **CPU time consuming**: "OCR uses CPU" is enabled by default, and dubbing OCR is changed from GPU to CPU by default. Each stable image recognizes 2 to 4 lines, and rechecks every 2 seconds. It is necessary to measure the single time consumption; if it is too slow, the user is prompted to turn off "OCR uses CPU".
- **OpenVINO**: Whether variable-width input triggers recompilation and its performance has not been verified. CPU, DirectML, CUDA no problem.

## 7. Implementation and acceptance

### 7.1 Removed tests (version 2 execution)

UI (View/ViewModel) tests are not persistent; use cases that only test dead code with no callers in production have no value. A total of 5 files and 4 additional cases were deleted, 1,467 lines.

| Document or use case | Reason |
| --- | --- |
| `VoiceManagementViewModelTests.cs` (11 use cases) | ViewModel Test |
| `Phase8SettingsTests.cs` (14 cases) | ViewModel test; where the only factory case is a duplicate of the relative path case from `QuestVoiceConfigurationTests` |
| `ExtraTtsViewModelTests.cs` (7 use cases) | ViewModel Test |
| `TtsDiagnosticLifecycleTests.cs` (1 use case) | Driven by `QuestVoicePageViewModel`. The "abort audition request when exiting, normal stop and wait for emptying" covered by it was changed to 7.3 Acceptance |
| `AutoSceneProcessingTests.cs` (8 use cases) | All test only `ProcessAsync` and explicit template path, production without caller |
| `SpeakerInkPreprocessingTests.AutomaticAndContinuousShareSelectedPolicyWhileExplicitTemplatesKeepOriginalPixels` | Mainly tests `ProcessAsync` and explicit template paths; ink isolation itself is covered by two other use cases in the same file |
| `ContinuousFrameGateTests.StrictSettingsRejectMalformed`, `StrictSettingsAcceptCompleteInputAndRejectExtraOrDuplicateFields` | Only test `ContinuousSettingsLoader.Parse`, no caller for production; use cases of `Validate` are reserved |
| `WavAndReferenceTests.Every_error_code_requires_an_explicit_owner` | Only test `VoiceErrors.Owner`, no caller for production |

rule:

- Interface changes use compilation, window and card instantiation checks, and manual acceptance verification, and do not write persistent UI tests.
- When deleting dead code, delete only the use cases that test it; refactoring with unchanged behavior only adjusts the construction method in the test.

### 7.2 Implementation steps

| Steps | Content | Status |
| --- | --- | --- |
| 1 | 5.3 Items 1, 2, and 10: Dead code, unbound members, single implementation interface without substitutes | Completed |
| 2 | Section 6: OCR changes to use the global OCR service (version 3 is self-built `Rec`, version 4 is changed to global service) | Completed |
| 3 | Section 4 and 5.3 Items 4, 5, and 6: Start and stop cycles, status projection, start and stop, and frame path deduplication | Completed (Item 5 is partially completed) |
| 4 | 5.3 Items 3, 7, and 8: VM deduplication, route loading once, cross-layer correction | Completed; Item 9 not implemented |
| 5 | Section 3: Cards, settings window, delete 4 pages and navigation items | Completed |
| 6 | Update `Docs/technical/questvoice.md` | Completed |
| 7 | 7.3 In-game acceptance | To be implemented by the maintainer |

### 7.3 In-game acceptance

| Scenario | Expectation |
| --- | --- |
| The screenshot maker starts and the switch is turned on | Automatically starts, the card shows that it is running |
| Run a one-stop or JS script | Stop when the task starts and automatically resume after the end |
| Pause hotkey, battle, teleportation | Not recognized, continue after the end |
| The screenshot maker stops and the game exits | The card shows "Waiting to start the screenshot maker" and there is no remaining playback |
| Open the settings window | Pause, you can listen; close and continue with new settings |
| The settings window is closed after leaving an invalid draft of the role directory | The card prompts that there are unsaved modifications to the role directory |
| GPT-SoVITS was being listened to when exiting BetterGI | The audition request was aborted and the program exited normally |
| GPT-SoVITS is being synthesized during normal stop | Wait for the sent request to end before stopping |
| After the backend status is unknown, turn off the switch, restart the backend, click "Confirm that the backend has been restarted", and turn on the switch | Normally resume dubbing without restarting BetterGI |
| Hardware acceleration is CPU, DirectML, CUDA, and OpenVINO | all recognized; it does not occupy the GPU when selecting CPU or turning on "OCR uses CPU" |
| Do not place any OCR model | Use global OCR for normal recognition |
| The global "PaddleOCR model" is `V4Auto` (default) and `V6` | Both names and lines can be recognized |
| Switch the global "PaddleOCR model" or game language while dubbing is running | Use the new model for the next recognition, and dubbing will not be interrupted |
| Recognition confidence of name and text | Under V4 and V6, there is no obvious omission or misrecognition at the threshold of 0.9 / 0.8 |
| Turn on OCR functions such as automatic pickup and automatic plot at the same time during the conversation | The dubbing recognition delay is acceptable, and other functions will not be significantly affected |
| Existing dialogue scenes (single line, multi-line, title, phonetic notation, quick connection, options) | Consistent with the behavior before optimization |
| Set each page of the window, dark and light color themes, and reduce the window to the minimum size | The content is not squeezed, and the control status color is normal |

### 7.4 Implementation results and verification

- Compile: `dotnet msbuild BetterGenshinImpact.sln -restore -p:Configuration=Debug -nologo -tl:off -clp:ErrorsOnly` Exit code 0.
- Unit testing: `QuestVoiceTests` A total of 442 use cases passed. After version 2, there are 452; this time, 2 built-in CTC decoding use cases in `DirectMlOcrEngineTests.cs` (only the deleted built-in sessions are tested) and `OcrAlgorithmTests` are deleted, and the use cases with incorrect routing configuration are reduced to `No_routing_uses_configured_voice` (the corresponding `*ConfigurationError` field has been deleted).
- Code size see Section 1.1: 948 lines of production code reduced, less than the ~1,600 lines estimated in version 2. The reason is that item 9 is not implemented, the newly added cards, settings window and GPT-SoVITS subview (including VM) total 765 lines, and the state projection is retained in the partial file of the Service.
- The main program is not running, and the interface and in-game behavior are pending acceptance in 7.3.
- Version 4 (OCR switches to global service, adds `OcrResultWithoutDetector` and `OcrResultLinesWithoutDetector`, dubbing uses the latter): Solution compilation exit code 0, `QuestVoiceTests` 442 use cases all passed. The test only passed `IOcrEngine` avatar access to OCR, and the actual recognition of global OCR is pending acceptance in 7.3.

## 8. Confirmed matters

1. **Streaming synthesis**: retained, not removed. noted as possible subsequent optimization points (Section 9).
2. **Recognition method**: Do not change, retain the scene recognition and recognition preprocessing of the existing 6 layouts; OCR directly uses BetterGI global OCR, and the configuration also completely follows the global OCR configuration (Section 6).
3. **Replacement of old and new sentences**: No change, the original method is reasonable: the old sentence will continue to play until the audio of the new sentence is ready and then replaced.
4. **Engines**: Currently 4 engines are reserved.

## 9. Not included in this scope and subsequent optimization points

Not within this scope:

- Connect the narration route: The narration voice line can be set, but the live link never passes in the narration context. This time, the settings are retained and noted on the interface. The connection needs to be designed separately.
- Determine whether the lines have been officially dubbed and automatically turn off the original soundtrack of the game.
- Yunyuanshen web version and other sub-instances.

Possible subsequent optimization points:

- **Streaming Synthesis**: The state machine for sentence streaming and incremental playback (Ready/EOF, lack of materials, safe emptying) is the most complex code in the TTS part. It is only effective for GPT-SoVITS and is turned off by default. After accumulating usage feedback, evaluate whether to simplify or remove it.
- **Configure two storage methods to merge** (original 5.3 item 9): GPT-SoVITS parameters are merged into the engine dictionary, `CreateTtsSettings`/`CreateProviderSettings` are merged. It is necessary to adjust the persistence fields and compatible migration tests simultaneously.
- **`_encoding` Deduplication** (remaining part of the original 5.3 item 5): Move cloning, encoding and leaving conversation detection into the Controller, and limit it to one frame at a time by `_observing`.
