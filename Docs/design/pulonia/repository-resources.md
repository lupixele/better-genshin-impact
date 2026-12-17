# Pulonia: Script repository and task resources

[Return to Overview](README.md) · [Model and Configuration](model.md) · [Identification and Disk Path](identifiers-and-paths.md)

Status: Implemented. This article is a contract for map tracking, JS and keyboard and mouse recording to read resources from the local warehouse, synchronize the warehouse and update task resources. Checked according to the current code on 2026-10-24. An earlier multi-repository discussion draft has been archived ([script-repositories.md](archive/script-repositories.md)), with the still valid ownership and identity principles incorporated into section 1 below; selector pixel details and test records are in [Archive](archive/repository-resources-details.md). The subscription files, installation directory and automatic update entry of the old configuration group remain unchanged.

The multi-warehouse does not have a corresponding user story and is retained according to the user's decision (see [Complex Rule Source](requirements.md#复杂规则--用户故事)).

## Ownership and Identity

- **Two categories cannot be combined into one enumeration**: "Official/Third Party" describes the identity of the publisher; "Remote/Local" determines who maintains the content and whether the program can be updated. Official status is determined by the retained registration recognized by the application, and third parties cannot declare themselves official.
- **Remote warehouse** is maintained by the program on the local copy and is only updated through "synchronization warehouse"; **local warehouse** is maintained by the user. Even if there is `.git` in the directory or the remote is configured, the program does not pull, reset or clean, and only provides "refresh directory".
- **The warehouse registration ID is separated from the name and disk location**: the official one is fixed to `official`, and the others are `rep_` plus 16 digits; renaming, switching remote addresses or branches does not change the identity and directory, and existing task references are not affected.
- **Task resource reference = warehouse ID + relative path within the warehouse + confirmed revision**. The task type is already on the node and will not be saved repeatedly; resources with the same name are not replaced in different warehouses, nor are they selected according to priority.
- **Resource-specific capability description and index** both use the key `<repository_id>/<relative_path>` with the warehouse identity, and third-party scripts with the same name will not reuse wrong parameters. Shared settings are only propagated by setting item ID and are not distinguished by resources; script-private `settings` is a task parameter and only belongs to this node.
- **Remove warehouse** only unregisters, does not delete local files, and does not automatically rebind resources with the same name; the reserved content continues to be used for existing tasks to run.
- **Script internal dependency**: Relative reads within the project take the project as the root; cross-resource reads (such as `pathingScript.RunFileFromUser`) are mapped to `repo/pathing` of the same confirmed version. If missing, it will fail explicitly and other repositories will not be searched.

## Warehouse Management

There is a warehouse drop-down box and a "Manage Warehouse" button at the top of the pop-up resource area for adding JS, map tracking, and recording tasks. The addition, synchronization, reset, removal and configuration editing of warehouses are only performed in independent `PuloniaRepositoryManagerWindow` and are not stacked in the task form. When opened, the last selected warehouse of this task type is restored, and only the local copy index of the current warehouse is parsed, and multiple sources are not merged; after closed, the selected warehouse is refreshed and positioned, and it returns to the official website when the selected warehouse is removed.

- **Official repository** is always visible and cannot be removed, disabled or relocated; the clone directory is fixed to `Repos/bettergi-scripts-list`, branch `release`, and channels (CNB, GitHub, custom) use `ScriptConfig` as the only source of selection, and is synchronized in both directions with the old official update pop-up window.
- **Add remote warehouse**: Fill in and verify the name, Git address and branch (default `release`) in an independent modal window, and then create the registration after confirmation; adding is not implicitly synchronized. The directory is fixed at `Repos/Pulonia/<仓库 ID>`. The registered model retains the remote set and the current remote end. The third-party interface only edits the current address, leaving the other remote ends as they are (the model is changed to a single address plus a branch that has not yet been scheduled).
- **Add local warehouse**: Drag or select a directory or ZIP, automatically identify the type, and register the directory or import the ZIP immediately after passing `repo.json` verification. Before writing, the ZIP must contain the unique warehouse root, the sibling `repo/` directory and a valid `repo.json` with the `indexes` array. Path traversal and symbolic links are rejected; after verification, reuse the local importer of the old configuration group and decompress it to the shared `Repos` area and then register it.
- **Remove** persists `enabled: false` in the registry; revertable by explicitly adding the same directory again.
- Git credentials continue to use Windows Credential Manager's `BetterGenshinImpact.GitCredentials` and registration JSON is not written.

## Synchronize and update task resources

"Synchronize warehouse" only updates the remote content to the local copy; "Update task resources" only allows the plan to use the current local content, that is, changes the version used by the task. The two can be executed independently, and the task schedule page also has "one-click synchronization and update".

- The synchronizer first pulls the specified branch in the temporary copy and verifies the index. After success, it replaces the fixed directory under the protection of the source lock of the warehouse directory, and then publishes the warehouse change event; if it fails, the original copy is retained. Resetting only cleans the managed clone and does not delete registered and confirmed content. The old portal only publishes the same event after updating the official directory.
- **Add tasks always read local content**: The remote warehouse reads the current clone, and the local warehouse reads the user directory directly; list, preview, and confirmation addition do not access the remote end. Confirmation fixes the current local revision and preserves the selected resources. Existing tasks continue to use the original `path` without guessing the source or migrating local modifications.
- **One-click synchronization and update**: Collect the warehouses actually referenced by ordinary plans and one-stop configurations and remove duplicates, synchronize remote warehouses or refresh local directories in sequence, and then check and update resources; warehouses without task references will not be processed. The progress shows "Synchronizing warehouse", "Checking resources" and "Updating task resources" in order. When a single warehouse synchronization fails, if the local copy is still readable, it will continue to be used to check and prompt that it may not be the latest; if there is no available copy, its resources will be skipped. Finally, the number of successes, failures and reasons are summarized.
- **Resource Check** Batch by warehouse: Each warehouse is checked in one round only to open the current snapshot once, and the archive of the same confirmed revision is opened at most once; fingerprints are cached by (warehouse, revision, path, type), and the declared version is cached first. Single-item read failures are only recorded on that item; corrupted manifest or route JSON will not interrupt the entire round of checks (content fingerprint changes show "updated", and retention verification will be rejected during confirmation).
- **Confirm updates** Check the reviewed resource fingerprints and source revisions at the same time: During the confirmation period, even if only dependencies change and the resource fingerprints remain unchanged, unreviewed revisions will be rejected. Items that fail to prepare remain in the old version; updates that fail to be scheduled remain in the draft and display `LastSaveError`, and can be undone or retried later without automatic rollback.

| Content changes | Planned update tips | Execution content |
| --- | --- | --- |
| Route JSON | Tips | Use old route before confirming |
| JS root directory `main.js` or `manifest.json` | Tips | Still use old projects and dependencies before confirming |
| JS modules, images, public packages or other files | No prompt (D11 to be determined) | Still use the original confirmed version |
| Resource removed from source | "Removed from source" | Preserved content can still run |
| Source check failed | "Check failed" | Preserved content can still run |

## Three version concepts

| Concept | Field | Purpose |
| --- | --- | --- |
| Task uses version | `resource.approved_revision` (40-bit Git commit, or file-based source 64-bit revision) | The run actually reads the source version; syncing the repository won't change it, only "Update Task Resources" will |
| Resource fingerprint | `resource_version`, directory reference `source.version` | Only used to determine whether the resource has been updated and check the content before continuing; the only implementation `PuloniaTaskResourceFingerprint` |
| Declaration version number | JS `manifest.json`’s `version`, route `info.version` | Only used to display `1.1 → 1.2`; when missing, identical or unreadable, use fingerprint to display "Update" |

`PuloniaTaskResourceFingerprint` provides `ComputeRepositoryVersion` (calculated on a fixed snapshot), `ComputeFileVersionAsync`, `ComputeJavaScriptVersionAsync`, `ComputeDirectoryVersionAsync`, `ComputeManifestVersion` and other methods. It is called when creating tasks, running preparations, resource checks and continuations. The merged output on 2026-10-24 is consistent with the old implementation byte by byte. rule:

- The file resource is the SHA-256 lowercase hexadecimal representation of the content.
- JS only calculates the project root directories `manifest.json` and `main.js`, without recursive enumeration; resources are unavailable when two files are missing or unreadable, and partial or empty versions cannot be confirmed; reparse point protection is retained. The scope reviewed by the user (two files) is smaller than the actual scope adopted (the entire project and public packages), so the project subtree identity is to be determined D11 instead.
- The directory reference is the fingerprint of the list of "relative path\0subresource fingerprint\n", with a maximum of 10,000 items.
- The `hasUpdate` of the Web page does not participate in the judgment. `ScriptRepositoryStore` Internal `Hash` Used only for source revision and archive block identities, not task resource fingerprints.

## Reference format and directory layout

The new leaf node is saved at `resource`, and the directory reference is saved at `source.resource` with the same value object:

```json
{
  "repository_id": "official 或 rep_ 加 16 位短 ID",
  "relative_path": "js/自动采集",
  "approved_revision": "40 位 Git 提交或 64 位文件式来源修订"
}
```

The resource location is relative to the `repo/` content directory of the warehouse. The plan JSON does not save the route or JS body, and the running snapshot only records `resource`, not the local path.

```text
Repos/bettergi-scripts-list/                       官方 clone（与旧入口共享）
Repos/Pulonia/<rep_…>/                             第三方 clone
User/Pulonia/ScriptResources/
├─ repositories.json                               仓库注册：身份、名称、类型、目录、远端集合、当前远端、分支
├─ selection.json                                  JS、地图追踪各自上次选择的仓库
├─ Snapshots/<仓库 ID>/retained.json               修订 → 范围 → 归档块；归档块 → 内容身份
├─ Snapshots/<仓库 ID>/<blk_…>.zip                 归档块
├─ Workspaces/<仓库 ID>/<JS 项目相对路径>/         JS 工作目录；同级 <项目目录名>.lock 为工作目录锁
├─ Previews/<pv_…>/                                一次性预览，用完即删
└─ Locks/                                          sources.<目录键>.lock、registry.lock、retain.<仓库 ID>.lock
```

Resource data belongs to Pulonia and is backed up together with plans, parameters and running records; old `User/ScriptResources` is not migrated or rolled back. Directory and file names only use short IDs and human-readable names, source revisions, content identities and fingerprints are only saved in JSON, see [identification and disk path](identifiers-and-paths.md).

## Revision of file-based sources

Local directories and imported ZIPs are file sources. Browse only scans file metadata and reads `repo.json`, without doing full text hashing; revisions are calculated according to `file-v3` rules: `repo_updated.json`’s write time (import tags, ZIP imports and Git updates will be rewritten every time, and 0 if they do not exist), `repo.json`’s SHA-256, and the “path, length, modification time” list of each file. `.git` and `repo_updated.json` themselves are not included in the list.

The text fingerprint is delayed until the corresponding file is used and cached according to (size, modification time, import tag); after other instances import the ZIP, changes in the import tag will invalidate the old cache of this instance.

## Locks and concurrency

When writing configuration files (`repositories.json`, `selection.json`), first write temporary files in the same directory, and then replace them with `File.Replace` (moved when first created); when reading, open them with `FileShare.Read | FileShare.Delete`. Read registration and read selection do not take the lock, and the writer's replacement of the file during reading does not affect the opened handle. The one who writes more than one person wins.

The empty file under `Locks` is only used as a cross-process exclusive handle and does not save business data:

| Lock | Granularity and Usage |
| --- | --- |
| `sources.<目录键>` | One per source directory (keys derived from the normalized full directory), synchronize, reset and read the short-term critical section of the directory; synchronize one warehouse without blocking the read of the other |
| `registry` | Only protect the registration list from reading and modifying |
| `retain.<仓库 ID>` | Preserve archive with writes of `retained.json` |
| JS working directory lock | `.lock` at the same level as the working directory, held throughout the preparation and execution of JS; if it is still occupied after waiting for 10 seconds, an error "Another run (possibly from other BetterGI instances) is using the working directory of the script..." |

The lock sequence is fixed as: working directory lock → retain → sources → registry. When the latter is held, the former will no longer be taken. There is no lock on the selected record. The one who writes after pressing wins. After the host startup is completed, only the master instance tries its best to clean up the lock files that are not currently held by any instance. Failure to clean up does not affect startup.

## Keep and read

- **Browse without making snapshots**: The list only parses `repo.json` in the fixed revision; the Git source directly reads the commit object, and you can browse even if you only check out the index.
- **Preview** only extracts `manifest.json`, the declared settings file and optional `README.md` to the one-time directory `Previews/pv_…`, and deletes it when switching selections or closing the pop-up window; the preview uses the exact revision corresponding to the index, and requires a refresh when the source is unavailable.
- **确认添加或更新时才保留内容**：路线保存所选 JSON 或目录；JS 保存完整项目、同修订的公共 `packages` 和 `repo/pathing`（动态路线读取无法静态推断，引用同修订的 JS 共享该路线块）。内容块存为短 ID 命名的 ZIP，`retained.json` 记录各修订的范围与块，Git 子树 ID 或文件内容身份未变时跨修订复用。完整内容块发布后才原子替换索引；块已写入、索引尚未更新时崩溃会留下孤儿块，暂不清理。
- Verify JSON syntax, JS manifest, entry and declared settings files when retaining for the first time. If it fails, archives and task references will not be generated; when the resource has been covered by other scopes of the same revision, the route body will be verified when parsed by the executor. After all candidate resources are successfully reserved, confirm the command before modifying the plan.
- **Do not generate extraction cache at runtime**: routes and keyboard and mouse read the text directly from the retained archive, routes identify materials with corresponding logical paths under `User/AutoPathing`; directory references list JSON lists on fixed snapshots. JS prepares the working directory (the complete project and the public package with the same revision) from the archive, and retains the old and new `manifest.saved_files` declared data when switching versions; code modifications in the working directory will not be written back to the archive. The relative path of the working directory mirror warehouse. Nested JS projects or two project paths that differ only in upper and lower case will fall into the same directory, which is not supported yet.
- The retained version is an execution strategy: content is replaced only after user confirmation, so the selected resources must be retained to support source deletion, warehouse reset, and continuation of old runs. Currently, retained versions are not automatically cleaned; future cleanups must first check the plan, run snapshots, and retain records. Starting from 2026-10-24, the old `objects.git`, the whole position `<版本>.zip` and `scopes.json` will no longer be read.

`ScriptProject` Keep the original construction entry, Pulonia passes in the verified working directory and fixed source context; non-Pulonia calls continue to use `User/AutoPathing`.
