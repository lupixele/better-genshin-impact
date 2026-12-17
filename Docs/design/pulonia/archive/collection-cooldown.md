# Pulonia: Map Tracking File Level Collection CD

> Archived on 2026-10-24: Formerly `collection-cooldown.md`, current rules have been merged into [RESULTS, CD & STORAGE](../results-and-storage.md#文件级采集-cd). The following is the original text and does not represent the current implementation; only the relative link path has been corrected.

2026-10-10 Implemented according to the confirmed plan. The minimum unit is a single map tracking JSON, and files in the same material directory are timed separately; the material directory is only used for selection rules. Applicable to Pulonia map tracking node and directory expansion, plan reference, scheduled, manual and continued entry. The old entrance is not connected to JS internal calls.

## Success and Failure

全部路径段完整执行后，以文件结束时间估算采集完成；不验证实际拾取数量，也不保存文件内部分成功。提前放弃、结束条件中断、重试耗尽、准备失败、取消和超时均不生成新的采集成功记录。2026-10-12 按用户确认将成功语义统一为“整份路线文件被成功执行”，删除执行器上的结束状态，`Pathing()` 返回 `Task<PathingResult>`；所有成功判断读取本次结果对象的 `IsSuccess`。

The new result serializes object fields directly and no longer generates two independent sets of end tags. Fields such as `success_end` and `fully_executed` in the old history are only retained for display. They are not migrated, do not backfill collection facts, and do not participate in the current running qualification or success determination.

## Route execution results

`PathingResult` is an immutable object returned independently for each call, and all fields have clear semantics:

| Field | Current Content |
| --- | --- |
| `IsSuccess` | True if the entire file is executed successfully, false if any path segment exits early or exhausts retries |
| `SuccessFightCount` | The number of confirmed successful battles in this execution is not the actual number of kills; statistics will be recalculated each time |
| `ErrorMessage` | Known reasons such as empty route, preparation failure, early end, or exhausted retries; empty on success |
| `ReviveCount` | Reserved for subsequent complete statistics, currently null; 0 only if statistics have been collected and there is no resurrection |
| `CollectedItems` | The item name and quantity mapping reserved for subsequent pickup statistics, currently null; it is an empty set when statistics have been collected but no pickups have been made |

Picking details are copied and read-only when constructing the results. Subsequent runs or statistical source modifications cannot pollute the returned results. Failure, resurrection, and pickup information is serialized with the object to the Pulonia run record, and the host still only commits file-level CD based on an unambiguously successful completion status. Unhandled exceptions and cancellations are still propagated according to the original exception and token channels, and the input cleanup process is not changed.

## Route Return Value Transformation Impact Assessment (2026-10-12)

The warehouse kernel checked 8 actual `Pathing()` call entries and found no method group, reflection or other complete execution attribute call dependencies:

| Call entry | Return value processing | Behavior boundaries |
| --- | --- | --- |
| Pulonia map tracking executor | Receive object, convert `PuloniaTaskOutcome` to `IsSuccess` | Record CD only after success, statistics and error reports are retained as they are |
| JS route host | `IsSuccess` of the external return object | JS return type is still bool, failure will no longer falsely report success, and cancellation check will be retained |
| Old configuration group | Use `IsSuccess` to output route failure prompt | The old execution record and hoeing plan have been removed, and the hoeing count or number of verification battles will no longer be saved |
| Map Editor | Explicitly ignore the returned object | Still just waiting for the test run to end |
| Automatic leader | Explicitly ignore the returned object | Retain the original identification and combat process after pathfinding |
| Automatic leyline flower | Explicitly ignore the returned object | Keep the original flower recognition and operation process |
| Go to the synthesis platform | Explicitly ignore the returned object | Allow the end condition to exit early after finding the interaction target, and then verify the synthesis interface |
| Go to the Adventurers Association | Explicitly ignore the returned object | Allow the end condition to exit early after finding Catherine, and then verify the dialogue interface |

The bottom layer returns independent objects for each time: empty routes and failed preparations return failed objects; the completion status of each segment in the file is still a local variable of this call. After any segment exits early or exhausts the retry, the entire file is not considered successful, and the first known failure reason is retained; successful segments after retry do not report expired retry errors. There are uncatches, exception propagation, path segment retries, and keypress finally release retention. The return type is `Task<PathingResult>`, and each host is compiled with the solution.

CD rules, material matching, parameter inheritance, snapshots, account scope, ledger identity, atomic submission and resource file format will not be changed this time. Directed validation covers failed objects not writing to CD, success and statistics transfer, object serialization round-trips, pick detail isolation, unknown and zero statistics display, cancellation and timeout, cross-plan sharing and disk write failure.

Before execution, query the last success time of the file from the ledger and recalculate it according to this rule; mark the node in the CD as skipped and continue with subsequent tasks. The complete and successful node results, file success facts and in-run confirmation records are saved in the same `state.json` atomic replacement, and will be pushed forward after successful disk placement. The event key is `pathing.file:<运行 ID>:<节点地址>:<尝试次数>` and the resource key is `pathing.file:<文件身份原文>`. They are not summarized, and repeated settlements will not be repeated.

This capability does not write pending acquisition occupancy in advance. If the crash occurs before successful submission, the entire file can be rerun if it is not successfully processed; after submission, the CD will be retained. If disk writing fails, the operation will be stopped and new automatic execution will be prevented. Successful collection will not be treated as a normal failure and automatically retried.

## Identity and Rules

- Warehouse file: Warehouse ID and normalized relative file path; material is identified from the original path, not from the extraction cache location.
- Legacy files: Normalized absolute file paths. Identities do not contain plans, nodes, versions, or content hashes.
- The same file is shared across plans, and content updates are retained on CD; move, rename, and copy to a new location as a new file. Overlapping points in different files will not be deduplicated.
- Inherit the requested server and world scope; world owner, verified UID, account, and default scope are selected based on existing account module priority. This capability does not add automatic identification of accounts.

Table of contents matches the nearest material name or explicit alias exactly from the file upward. The runtime uses a centralized rule table, source is [Collection Refresh Document](../../../technical/genshin-collectable-respawn.md), and does not parse Markdown. The default time for special products is 46 hours, the 12/24/46 hours corresponding to the document are used for specific plants, food ingredients and creatures, and the fishing category is 72 hours; the next server 04:00 for crystal cores and specific monster categories is used. Uncertain data are marked as reference rules in the description.

The ore is calculated at 00:00 based on the successful server date plus 1/2/3 days, showing a "conservative estimate at midnight"; lacking the ore point cycle anchor, it cannot be claimed to be an accurate refresh date. Stone amber, Yepo stone, and Qingshui jade are still considered special products for 46 hours. It is clear that the one-time category will no longer be automatically executed after success. Mixed categories and unknown materials such as holy relics, wood, Mora boxes, etc. are not automatically restricted and are allowed to be manually set; wood cycle refresh and global quotas for investigation, kills, and prizes are not implemented.

## Settings and logging

`pathing` Parameter `collection_cd` Overall participation in default values, presets, groupings, nodes and call overrides, no deep merging of fields. The default is `{ "mode": "auto" }`. Patterns include `auto`, `disabled`, `rolling` (`hours`), `daily` (`reset_hour`, default 4), `calendar_days` (`days`), `weekly` (`reset_hour`, `reset_weekday`, 1 for Monday, 7 for Sunday, default Monday 4 points) and `once`. Numerical and date representation ranges are verified during saving and run preparation.

New tasks provide an independent form; node and group settings are inherited through independent draft confirmation or restoration. Changes support undo and automatic saving, and cancellation does not change the model. The form shows the materials, valid rules and sources. Prepare snapshot fixed rules. Modifying settings during queuing will not change this run.

When restrictions and unmatched rules are turned off, the complete success still saves the time. The next submission will be recalculated from this time using new rules; historical rules and the historical next executable time will not be rewritten, nor will the collection success be backfilled from the old "executed, unverified" record. The running results display materials, rules, final success time, next execution time and the basis for "estimate collection completion based on successful execution of the entire file".

## Development verification

Directed tests cover directories and aliases, version-independent source identities, different file independence, cross-plan sharing, world isolation, restart recovery, calendar boundaries, modified rule recalculation, shutdown rules still record time, failure and cancellation are not recorded, timeout rejects late success, directory inheritance and recovery revocation, and successful disk write failure. Testing uses temporary route and state directories and controlled executors, without launching apps, games, or taking screenshots.
