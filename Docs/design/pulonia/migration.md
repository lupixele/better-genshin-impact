# Pulonia: Refactoring and Migrating Old Code

[Back to Overview](README.md) · [User Stories](requirements.md) · [Roadmap](roadmap.md)

List existing code that must be decoupled and a one-time data migration strategy. Only after the new menu reaches the agreed replacement range and is accepted by the user can the old menu be switched.

## How to reconstruct the original project

| Part | Processing |
| --- | --- |
| `ScriptControlViewModel`, `OneDragonFlowViewModel`, old configuration group/one-stop model | New page and new model replacement, no new requirements will be added |
| `ScriptService.RunMulti`, `TaskRunner` | Retain the existing execution entries of the old configuration group and independent tasks; Pulonia continues to be executed by `PuloniaTaskService`, and no public execution coordination layer will be added |
| `ISoloTask` and existing built-in tasks | Initial adaptation to capabilities, strengthening type parameters, results and cancellation item by item; errors still swallowed after wrapping `TaskRunner` |
| `ScriptProject` | Separate resource description, parameter editor, and script executor; retain engine and script API compatibility |
| JS `Dispatcher.RunTask`, `Genshin`, etc. | Remove ViewModel configuration, turn to capability registry and this context; old name provides compatible mapping |
| `TaskContext`, `RunnerContext`, cancel token | Remove global `CancellationContext`; Ordinary tasks and scripts pass tokens explicitly along the call chain, Pulonia continues to have its own CTS for each run; `TaskStopService` Only forwards external stop signals and does not provide tokens |
| `GameRuntimeService`, input frame, screenshot Provider | Reuse; add lease/ownership and cancel connection, retain existing thread requirements |
| `TaskTriggerDispatcher` | Maintain real-time auxiliary responsibility for screenshot frames; clearly separated from timed/hotkey request triggers, support action scope undo |
| Completion logs, hoeing statistics, breakpoint records | Completion records and node results become the basis; old logs can be used for historical display, and cannot be directly imported as a reliable route for an account without verification CD |
| Global `AllConfig` and each function setting page | The device configuration is retained, and the business parameters become task parameters and shared settings (can be saved as a setting plan, or can be "created from global configuration" plan); cancel the implicit value between pages |
| Warehouse and route/script management | The resource acquisition and file format adaptation capabilities are retained, the new task process takes over the search and addition, and the dedicated page continues to be responsible for editing |
| Shortcut keys and startup commands | Submit requests uniformly and cancel the branch that directly calls the page execution method |
| d-v3's task tree model and tree table, selector, record details | As a new implementation reference, migrate in according to Pulonia naming; retain interactions, add stable ID, parameter verification, lazy loading and save boundaries |
| d-v3's Converter/Factory/BaseGearTask tree/Runner chain | Merge duplicate conversion and scheduling responsibilities; allow a read-only execution tree to be built once, retaining valuable strongly typed parameters and behavior bindings; old file migration is handled separately |
| EventBus/HistoryRecorder of d-v3 | Use lightweight notifications for UI progress; key results directly wait for file saving, and history writing is completed by Store |
| Quartz configuration and Job for d-v3 | No migration; convert representable schedules, remaining rules explicitly list migration differences |

No need to rewrite recognition, map matching, combat and all routing algorithms first. The real front-end refactoring is: explicit parameters, real results, cancelable lifecycle, state scope, input ownership.

## Import old data

"Drop the old implementation" can keep the one-time importer at the same time: convert the old configuration group to `group` plus concrete type nodes, convert the train to the new plan, extract the old feature settings into presets. `GearTaskDefinitionData / GearTaskData` of d-v3 is directly migrated according to the original `root_task / children`, supplementing the ID, converting parameter strings and directory types; no manual re-entry is required. The importer should identify duplicate names, old cycle semantics, reflection methods, and unmappable parameters and generate a diff report.

The original files and comments are preserved, and the migration only writes to the new storage. The old version cannot confirm the successful record of account ownership by displaying it read-only or allowing users to explicitly attribute it, and does not affect the route CD of new accounts by default. After the new portal reaches functional equivalence, the old menu will be removed, and only one engine will be implemented in the end.

### Implemented Importer (Step 9)

"New one-stop → More → Import old configuration" provides old JSON multi-selection, preview, confirmation writing and copyable difference report (write `User/Pulonia/imports/<时间>.txt`). The corresponding implementation is `PuloniaTaskLegacyImporter`, which only generates a preview and does not call the old execution engine; for acceptance, the user selects the old configuration actually used by himself and compares the original files, import results and real running behavior item by item. See [Acceptance Rules for Roadmap](roadmap.md#验收规则) for the standard. The original Task Scheduler UI and old menus remain. The plan `purpose` generated by importing from this entrance is marked as OneDragon; the existing ordinary plan it refers to remains General and will not be changed due to the import.

| Source | Converted | Differences to be reconciled |
| --- | --- | --- |
| Old configuration group | Index sequence, switch, repeated grouping, JS settings original type, route/recording resources, Shell command; configuration group settings are converted to grouped shared settings, only items different from the default value are written | When the configuration group setting (`Enabled=false`) is not enabled, it is changed to conditional team selection, and the global automatic battle and map tracking condition configuration during import is fixed, written into the difference report; JS differentiated by resources Group settings and independent task group overrides are no longer imported; non-empty old cycles temporarily disable corresponding nodes and report; old completion skips, priorities and breakpoints are not migrated |
| Old one-stop | Explicit sequence, repeated steps with the same name, switches, eight types of built-in steps and local configuration group references; implicit combat configurations are frozen as mission parameters (presets are no longer created); secret realm/ley line configurations | Disabled when the cumulative upper limit of bosses cannot be reliably assigned; old execution marks, number of successes, shutdown after completion, etc. are only reported |
| d-v3 tree | Grouping, parent-child switch and expansion state, mappable JS/route/recording/shell, parameter string and directory source | Any reflection or unknown parameters are left disabled `legacy.unsupported`; Quartz schedule needs to be rebuilt |

The resource fingerprint uses `PuloniaTaskResourceVersionService` consistent with the new run, and the task is retained and disabled when the resource is missing. Importing does not perform any steps, does not overwrite the source file, and does not write the old success log to the completion record. The built-in steps of the old dragon are written as `solo.*` nodes after constructing strong type parameters according to independent task parameter contracts (see [task-contract.md](../task-contract.md) 7.3); the global configurations borrowed from secret realms, bosses, secluded realms and leyline flowers are copied and frozen as defaults when imported, and combat strategies are saved by name and analyzed at runtime. The running results are mapped according to the structured results of independent tasks (successful, unverified, partially successful, skipped, failed), and the difference report indicates that the results of the old collection process still need to be verified. The global `AllConfig` required to freeze the preset is passed into the importer after being read from `ConfigService.Config` by `PuloniaOneDragonViewModel.ImportLegacyAsync` (see [Known deviations of overview](README.md#已知偏差)).

## Coordinated migration of instances and accounts

[Instances, Accounts and Routes CD Co-ordinated Design](../instance-account-model.md) has been on 2026-11-01. Old data will not be migrated during this transformation. Pulonia has not yet been released, and the old data during the development period will be directly deleted and rebuilt by the developers. When the program reads a file in the old format, an error occurs (the format version is not supported), prompting the user to delete the corresponding file. See [Co-ordinated Design No. Section 11](../instance-account-model.md#11-迁移) for details.
