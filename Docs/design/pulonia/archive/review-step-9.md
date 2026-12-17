# Step 9 Clean and review records

> Filed on 2026-10-24: Process log of step 9 cleanup and review. The following is the original text and does not represent the current implementation; only the relative link path has been corrected.

Date: 2026-10-04. This round is self-reviewed at the user's request and no zcode is used.

## Scope and Conclusion

Review the current workspace's one-stop page, usage isolation, document editing, parameter draft, run submission, import, and secondary windows against the confirmed design from `development-plan.md` Steps 9, `user-interface.md`. The old one-stop entrance and ordinary task plan layout are retained; step 8 is suspended, step 9 is still pending interface acceptance, and step 10 has not been advanced.

The code structure conforms to "one configuration is one plan, and the old one-stop UI wraps the same Pulonia core": menus are bound to ordinary and one-stop collections, storage retains the complete directory, and running builds and task services do not include use branches. The existing difference in the common task plan XAML is only the node switch style required by the user, and has not been changed to a one-stop layout. The behavioral deviations discovered during this review have been fixed, and the reasons, impacts and specific treatments are recorded below.

## Implement residual cleanup of old errors

- Delete `PuloniaTaskPlanDocumentViewModel.Cards.cs`: Remove duplicate `ParameterFields`, `HasParameterFields`, `ApplyParameterFieldsCommand` and the entire set of common form refresh links. Valid parameter parsing is still the responsibility of the original document, capability definition refresh remains in the shared document, and manifest summary and recovery inheritance are moved into a dedicated partial.
- Removed the duplicate "Run Configuration" form in the advanced window, and the independent card draft in the main panel became the only visual parameter editing entrance; retain advanced JSON and source viewing.
- Removed unbound `ConfigurationDetails` and its notifications, selected refresh path for repeated enumeration of all nodes, unused import status properties and create window static `Show` wrapper.
- `DragonListItem`, resource selection tree styles and common field templates that are still used by the creation window, history and trigger windows are retained, they are not the abandoned main interface card tree.

## Issue fixed

| Severity | Problem location | Problem cause | Possible impact | Fix and status |
| --- | --- | --- | --- | --- |
| P2 | `PuloniaOneDragonViewModel.GetSettingsDraft` / `RemoveSettingsDrafts` | The draft only uses the node ID as the key, and all configured caches are cleared when revoked or deleted | Two plans use the same node ID string value; undo A loses B's uncommitted input | Co-indexed by document instance and node ID, only the corresponding document is cleaned; fixed and returned |
| P2 | `PuloniaOneDragonViewModel.UndoConfiguration` | Call `TryApplySettings` before undoing, append uncommitted input to the latest edit | Only undo the parameters just submitted without restoring the original edit; invalid JSON prevents undo | Directly call document undo; only re-read this configuration after reconstruction, other configuration drafts are retained; Fixed and returned |
| P2 | `PuloniaOneDragonParameterFieldViewModel.BuildValue` | When modifying an object's subfields, the display default values ​​of other subfields are also written | After weekly schedule modification switches or times, unchanged fields such as teams and secret realms are solidified, and subsequent basic configurations no longer take effect | After cloning the original object, only the truly changed subfields are merged; the array still retains the complete order; has been repaired and returned |
| P2 | `PuloniaTaskPlanViewModel.InitializeAsync` | During the first loading, the second entrance returns immediately due to `IsBusy` | One-stop access to the editor that has not been initialized, and the page is still uneditable after the navigation is completed | The two menus and Loaded share the initialization door, and later entrants wait for the first loading; fixed and returned |
| P2 | `PuloniaOneDragonViewModel.RunAsync` | Indiscriminately verify all cached drafts before running, including closed tasks | After closing the task where the invalid draft is located, other enabled tasks still cannot be executed, deviating from the node switch semantics | Only the draft of the actual enabled task is applied, the closing line remains input and does not participate in pre-submit verification; Fixed, pure C# execution regression coverage |
| P2 | `PuloniaOneDragonViewModel.AddPlanReferenceAsync` / `DeleteConfigurationAsync` | The current selection is unconditionally updated after asynchronous save or deletion is completed, and the current configuration is not reviewed | After switching configurations during IO, the source node is selected to another document, or the selection just made by the user | The source configuration is still displayed when the verification is completed, and then the selection is updated; fixed and statically checked |

After the node is rebuilt, the running status of this configuration will be queried again to avoid the temporary loss of existing running results of the list rows after the revocation. Normal plans no longer send whole-tree notifications for unused dragon summaries.

## Validate boundaries

Before the fix, all six newly added and enhanced targeted use cases failed, reproducing cross-configuration string value, undo, and nested inheritance issues; after the fix, the full solution Debug isolation compilation passed (0 errors, 610 warnings), and all Pulonia regressions passed 172 items and 0 failed, including a closed draft regression that only ran pure C#. These results are for development self-examination only, and do not prove that the real data is compatible, the actual interface is available, or the business is correct, and cannot replace user acceptance; the results are recorded simultaneously in `development-plan.md` Step 9. Use a temporary isolation output directory and do not end the program that the user is running; the application or game is not started. The actual data, interface and game results are accepted by the user and a clear conclusion is given. Materials for acceptance `examples` have been deleted as requested by the user.
