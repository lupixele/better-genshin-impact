# Configure persistent link (AllConfig save) optimization

> Status: Implemented (items 1~3) · 2026-09-30

## 1. Background

`AllConfig` is a globally unique configuration object and is stored in `User/config.json`. There are two reading entrances, and the same instance is obtained:

- Static entry `TaskContext.Instance().Config`, forwarded to `ConfigService.Config`. There are 296 calls, spread over 120 files.
- DI entry `IConfigService.Get()`, used by about 27 files.

"Globally unique" here refers to within a single process. Multiple instances share configuration files, each holding memory objects, allowing read lag and post-write overwrite of normal configuration, without requiring real-time synchronization across instances; see [Capability Boundaries and IPC Planning of Three Instances](instance-capability-boundaries.md) for the different boundaries between configuration and Pulonia running status.

The usage of "global static, can be read and written anywhere" remains unchanged. This time only the links after writing will be modified: change awareness, trigger refresh and disk placement.

## 2. Current situation problem

### 2.1 The cost of each attribute change is too high

`AllConfig.OnAnyPropertyChanged` will execute the following two steps synchronously on the "caller thread":

1. `GameTaskManager.RefreshTriggerConfigs()`：
   - Re `Init()` 7 triggers. Among them, AutoPick will reread 3~4 list files, and AutoSkip will reread 3 JSON.
   - SkillCd's `Init()` will clear all CD timings, so changing any irrelevant configuration will reset the CD prompts to zero.
   - Finally call `DrawContent.ClearAll()`, synchronize `Dispatcher.Invoke` to the UI thread.
2. `ConfigService.Save()`: Execute `File.WriteAllText` after full serialization.

There are about 44 configuration bindings in XAML that use `UpdateSourceTrigger=PropertyChanged`. Each time a character is entered, the above two steps will be completed.

`File.WriteAllText` Use truncation and then overwrite writing. If the process exits mid-write, the file will be corrupted. The current `BackupConfigFile` is designed to cover this situation.

### 2.2 The automatically saved subscription is incomplete

`InitEvent()` Handwritten 32 lines of `PropertyChanged +=`, with the following omissions:

- Unsubscribed first-level configurations: `OtherConfig`, `RecordConfig`, `AutoComboBuildConfig`, `AutoGeniusInvokationConfig`, `GetGridIconsConfig`.
- All nested objects, such as rules in `AutoFightConfig.FinishDetectConfig`, `PathingConditionConfig` in `Condition`, `SkillCdConfig.CustomCdList`.
- All additions and deletions of `ObservableCollection`.

These changes are only saved incidentally by `NotifyIconViewModel.Exit()` when the tray is exited. Changes will be lost when the process is killed, crashes, or takes the `Environment.Exit` restart path.

### 2.3 Threading model is inconsistent with comments

The comment of `ConfigService.Config` says "Writing will only be called by the UI thread", but the following places will write configurations in non-UI threads:

- Task threads: `AutoFishingTask`, `AutoWoodTask`, `AutoLeyLineOutcropTask`, `TurnAroundMacro`.
- Screenshot thread: `SkillCdTrigger` will close itself inside `OnCapture` when it detects online.
- Miscellaneous: WebView bridge and hotkey callbacks.

as a result of:

- The entire configuration will be serialized on these threads. If the UI thread is modifying `List` at the same time, it may throw "Collection was modified" and the exception will eventually become an error pop-up window.
- `SkillCdTrigger` This path will write to the disk synchronously while holding `_triggerListLocker`.

## 3. Goals and non-goals

Target:

1. Save for anti-shake and atomic writing, and the trigger will only be refreshed according to the change source.
2. Automatically cover the entire configuration object graph, and there is no need to register when adding a new configuration class.
3. Any thread can write the configuration, and there will be no competition on the save side.

Non-target (left for follow-up):

- No changes to 296 call points, nor introduction of new access points.
- Does not handle the problem of runtime status mixed in the configuration: `NextScriptGroupName`, `AutoLeyLineOutcropTask` temporary replacement `AutoFightConfig`, temporary open `DisplayRecognitionResultsOnMask`.
- Does not handle the problem of "late writer overwriting" when multiple instances (main instance and desktop clone) write the same `config.json` at the same time.

## 4. Design

### 4.1 Change Tracking: `ConfigChangeTracker`

Added `Core/Config/ConfigChangeTracker.cs`. It starts from the `AllConfig` root node and subscribes recursively:

| Node type | Processing method |
| --- | --- |
| `INotifyPropertyChanged` | Subscribe to `PropertyChanged` and continue traversing its public instance properties |
| `INotifyCollectionChanged` | Subscribe `CollectionChanged` |
| `IEnumerable` / `IDictionary` (excluding `string`) | Traverse elements (dictionary traversal Value) |
| Other POCOs, value types, delegates | Skip |

When iterating over properties, skip the following categories: properties with index parameters, properties without public getters, properties marked `[JsonIgnore]` (`Condition = Always`), value types, `string`, and delegates. Each getter is wrapped in `try/catch`.

Subscriptions are incremental and idempotent:

- The visited object is recorded in `ConditionalWeakTable`. The same object is only subscribed once, and the loop will not cause infinite recursion. Weak references will not prevent the object from being GCed.
- When an attribute changes, if the new value is a trackable object (for example, a subconfiguration is replaced as a whole), the new value is subscribed. When `PropertyName` is empty, re-traverse all child nodes of the object.
- When `Add`/`Replace` occurs in the collection, new elements are subscribed; when `Reset` occurs, the entire collection is traversed again.
- Old objects that have been replaced will not unsubscribe actively. If they trigger the event again in the future, they will only generate one more save request and have no side effects.

No full resweep is done because `AutoLeyLineOutcropTask` will temporarily replace `AllConfig.AutoFightConfig` with another instance during combat. If the entire volume is rescanned at this time, the tracking will be hung on this temporary object, and the original object will lose the subscription. Incremental subscriptions will not read automatic properties on the root node that do not have notification capabilities, so they are not affected by this temporary replacement.

Each change will call back `onChanged(sender)`, and the callback is executed synchronously on the thread that triggered the event.

### 4.2 Trigger directed refresh

> Has been replaced by [Real-time trigger life cycle and start-stop design](realtime-trigger.md): `RefreshTriggerConfigs` has been deleted, the tracker callback is only responsible for saving (the canvas is additionally cleared when `sender` is `MaskWindowConfig`), and the trigger is changed to read the configuration every frame. The following remains for historical record.

`AllConfig.InitEvent()` Create a tracker instead, and do two things in the callback:

1. `GameTaskManager.RefreshTriggerConfigs(sender)` (new overload).
2. `OnAnyChangedAction?.Invoke()`, which is `ConfigService.RequestSave`.

`NotificationConfig` is still subscribed separately and is used to call `NotificationService.RefreshNotifiers()`.

The `Init()` of each trigger only depends on its corresponding configuration (checked one by one), and the mapping is as follows:

| Type `sender` | Re-trigger for `Init()` |
| --- | --- |
| `AutoPickConfig` | AutoPick |
| `AutoSkipConfig` | AutoSkip |
| `AutoFishingConfig` | AutoFish |
| `QuickTeleportConfig` | QuickTeleport |
| `AutoEatConfig` | AutoEat |
| `MapMaskConfig` | MapMask |
| `SkillCdConfig` | SkillCd |

When a trigger is refreshed, or `sender` is `MaskWindowConfig`, `DrawContent.ClearAll()` is executed one more time. This preserves two original behaviors: erasing the residual drawing of the trigger when it is turned off, and clearing out expired graphics when the recognition result display switch is toggled. Other configuration changes no longer refresh the trigger, nor clear the canvas.

The refresh is still executed synchronously without anti-shake, so the semantics of "the trigger takes effect immediately after changing the switch" remain unchanged.

Explicit calls without parameters `RefreshTriggerConfigs()` maintain full refresh, such as the AutoPick list editing window: it only changes the file, and the bool value in the configuration may not change.

### 4.3 Save schedule

`ConfigService` maintains two version numbers internally:

- `_changeSeq`: Add 1 each time the request is saved.
- `_persistedSeq`: `_changeSeq` corresponding to the snapshot that has been placed.

When the two are not equal, it means there are unsaved changes.

Anti-shake (`RequestSave`, can be called by any thread):

1. `_changeSeq++`. If there are no saves pending, a 500ms timer is started. Multiple requests within the window are merged into one, and the maximum delay is capped.
2. After the timer is triggered, generate a snapshot with `DispatcherPriority.Background` on the UI thread: read `_changeSeq` first, and then serialize it to obtain JSON.
3. Return to the thread pool to perform atomic writes. Check before writing: If the version number of the snapshot is not greater than `_persistedSeq`, it means that updated content has been downloaded and will be skipped this time.

Snapshots are generated on the UI thread because most collections (including all WPF-bound `ObservableCollection`) are only modified on the UI thread, and serialization will not compete with them here. The task thread changes the scalar or reference, and the read itself is safe.

Digging strategy:

- When the UI thread has not been executed within 3 seconds, or the Dispatcher has started to close, the snapshot will be generated in the current thread instead.
- When the snapshot generation throws an exception (mostly because other threads are changing the collection), try again later. After 3 consecutive failures, a pop-up window will appear, and automatic retry will stop. Wait until the next change or exit to try again.

Reading and writing do not block each other:

- The read and write configuration (`Config.Xxx`) in the code operates on memory objects, which are not locked throughout the process and can be read immediately after writing. Saving the link only registers changes and does not intercept any reading or writing.
- The lock held when generating a snapshot is only mutually exclusive between snapshots and does not affect attribute reading and writing. Other threads read and write as usual during the snapshot; the changes that occurred during the period have a larger version number and will be entered into the next save.
- Reading file (`Read()`) is not locked. Atomic replacement guarantees that the reader will only see the complete old or new file. The file content is at most one anti-shake window behind the memory. Where the latest file content is required, call `Flush()` first.
- Conversely, if the reader opens the file without open deletion sharing, the replacement will briefly fail. At this time, the writer will retry, and the reader will not be affected.

Atomic writing:

1. Write temporary file `config.json.<pid>.<guid>.tmp`, content is UTF-8 without BOM, then `Flush(true)`.
2. Replace official documents with `File.Move(tmp, config.json, overwrite: true)`. This is the same volume rename, the reader will only see the old file or the new file, not the half-written file.
3. If a sharing conflict is encountered during replacement, it will be retried up to 5 times with an interval of 50ms each time. If it still fails, a pop-up window will appear, which is consistent with the existing behavior.
4. The temporary file name carries the process ID and GUID to prevent the main instance and the desktop clone from stepping on the same temporary file.
5. Clean up the temporary files left 1 minute ago during startup.

### 4.4 Immediately save and exit the placement

- `Save()`: Execute `_changeSeq++` first, then synchronize the snapshot and write to the disk. The semantics are the same as now (write immediately). When not in the UI thread, use `Dispatcher.Invoke` to generate a snapshot, and return to the current thread after timeout.
- `Flush()` (new in `IConfigService`): Only execute `Save()` if there are unsaved changes.

Call point:

| Scene | Processing |
| --- | --- |
| `App.OnExit` | `Flush()` |
| `AppDomain.ProcessExit` (covers `Environment.Exit`) | `Flush()`, no pop-ups |
| `SystemControl.RestartApplication` | `Flush()` before starting a new process to prevent the new process from reading the old configuration |
| `ChildSessionProcessLauncher.LaunchBetterGiAsync` | Before activating the clone `Flush()` |
| `RepoWebBridge.GetUserConfigJson` | Before reading the file `Flush()` |

When `Process.Kill` and crash, changes within the last 500ms or so will be lost at most.

## 5. Behavioral changes

| Scene | Before | After |
| --- | --- | --- |
| Each time a character is entered in the input box | Refresh all 7 triggers and write to disk synchronously | Only refresh relevant triggers (if any), merge and write once every 500ms |
| Modify configurations unrelated to triggers | SkillCd's CD timing is reset to zero, AutoPick rereads the list, and the canvas is cleared | Does not affect triggers |
| The script forces AutoPick to be enabled via `AddTrigger` | Any configuration change will reset it to the global switch state | Only `AutoPickConfig` will be reset |
| Modify `OtherConfig` and nested objects, add and delete collections | Save only when the tray exits | Automatically save |
| The process exits mid-disk writing | May leave damaged `config.json` | Old files remain intact |
| Non-UI thread writes configuration | Serialize and write disk on this thread | Only register changes, serialization is completed on UI thread |

## 6. Change list

- Added `Core/Config/ConfigChangeTracker.cs`.
- `Core/Config/AllConfig.cs`: `InitEvent()` Use tracker instead, delete `OnAnyPropertyChanged`.
- `GameTask/GameTaskManager.cs`: Added `RefreshTriggerConfigs(object? changedConfig)`.
- `Service/ConfigService.cs`, `Service/Interface/IConfigService.cs`: Implement save scheduling, atomic write and `Flush()`.
- `App.xaml.cs`, `GameTask/SystemControl.cs`, `Service/ChildSession/ChildSessionProcessLauncher.cs`, `Core/Script/WebView/RepoWebBridge.cs`: call `Flush()` at the corresponding position.
