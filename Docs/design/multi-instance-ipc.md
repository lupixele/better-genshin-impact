# BetterGI multi-instance named pipe protocol

Status: The cross-instance running part of Pulonia was updated by [Instance, Account and Route CD Coordination Design](instance-account-model.md) on 2026-10-31, and the code was implemented on 2026-11-01, pending user acceptance; the rest of the content is the current protocol.

For the division of labor among the three instances in terms of execution, configuration, interface, timing and shortcut keys, as well as the difference between current capabilities and subsequent planning, see [Capability Boundaries and IPC Planning of Three Instances](instance-capability-boundaries.md). This article focuses on the details of the agreement.

## Design goals

The protocol no longer uses InstanceIds, nor does it require the root instance to maintain a "who started whom" process tree. Instance relations are only represented by
Determined by the current Windows user, Windows Session, process purpose, and process ID.

The current protocol version is `v2`, and the rules are as follows:

- Each Windows user can have at most one root BetterGI;
- Root BetterGI is the holder of the user's fixed root pipe, usually running in the main desktop Session;
- BetterGI that is not in the same Session as the root is a desktop clone BetterGI;
- WebView is a direct client of the root BetterGI no matter which Session it is started in;
- Desktop clone BetterGI can only query and access WebView in the same Session;
- Only one BetterGI is allowed for the same Session, while WebView allows multiple and precise addressing through process ID.

Independent tasks can be delivered from the root instance to online sub-instances and return the running status:

- Start request `SoloTaskStartRequest` carries the string task identifier `TaskId` (such as `auto_wood`) and complete parameters serialized according to the `SoloTaskJson` convention;
- The sub-instance obtains the task from `SoloTaskRegistry` according to `TaskId`, deserializes the parameters and runs;
- Status snapshot `SoloTaskStatusSnapshot` also uses `TaskId` to identify tasks. The main instance and the sub-instance must be of the same version and are not compatible with older versions.

See [task-contract.md](task-contract.md) for contract details.

## Pipeline and Windows user isolation

There is only one fixed root pipe per Windows user:

```text
BetterGI.v2.user-<Windows用户SID>.root
```

Named pipe names are visible across the entire computer, rather than isolated by Windows Session. Therefore the root BetterGI,
Desktop clones BetterGI and WebView can connect to the same fixed endpoint even if they run in different Sessions.
The pipe ACL only allows full control for the current Windows user SID and explicitly denies the `Network` SID, so
Different Windows users each have their own root BetterGI and will not be registered in each other's instance group.

The protocol is content-insensitive and does not use keys, tokens, InstanceIds, or parent instance IDs. The root end of the connected named pipe
The handle calls the Windows API to obtain the real process ID of the client, and then obtains the real Windows Session from the process ID;
The purpose of client submission is only to distinguish BetterGI from WebView, and cannot forge process or session identities.

## Startup parameters

Client usage only uses:

```text
--instance <childSession|webview>
```

- `--instance childSession` means that the process can only be used as a desktop clone client, even if the root does not exist temporarily.
  Become a root on its own;
- `--instance webview` means that the process can only be used as a WebView client and must be used simultaneously
  `--instance-name <实例名>` Specify the instance name (Yun Yuanshen web version, see [GameRuntime Design](game-runtime.md) 7.1).
  The instance name is submitted with `connection.open` and written to the endpoint of the WebView (`InstanceEndpoint.InstanceName`).
  Only used for identification and display; mutual exclusion with the same name is guaranteed by the instance name mutex, and the root will not be judged;
- BetterGI without `--instance` will compete for the fixed root pipe first. If the competition succeeds, it becomes the root; if the competition fails, it becomes the root.
  The connection already has a root, and the root decides whether to forward and repeat the startup or register as a desktop clone based on the real Session.

Additional passes when the application restarts itself:

```text
--restart-from-pid <旧进程ID>
```

The new process will wait for the old process to exit before competing for the root pipe or replacing the old client connection in the same Session. This parameter is only used for
Eliminate race conditions during restart handover, not as long-term identity.

## Connection topology and access rules

```text
某个 Windows 用户的根 BetterGI
├─ Session 2 的桌面分身 BetterGI（最多一个）
├─ Session 3 的桌面分身 BetterGI（最多一个）
├─ Session 1 的 WebView（可多个，以进程 ID 区分）
├─ Session 2 的 WebView（可多个，以进程 ID 区分）
└─ Session 3 的 WebView（可多个，以进程 ID 区分）
```

All clients connect directly to the root pipe and do not create secondary pipes under the desktop clone. This way you only need to restore one after root reboot
Fixed endpoint, the client only needs to reconnect with a fixed name.

WebView access rules:

- Root BetterGI can query and access all WebViews;
- Desktop clone BetterGI can only query the WebView that is the same as its own Windows Session;
- Unicast is accurately positioned through the WebView process ID;
- In multicast, the caller first queries the visible WebViews and then sends them one by one, without maintaining a volatile instance group in the protocol.

## Connection establishment and repeated startup

After the client connects to the fixed root pipe, it first sends `connection.open`. Root is based on the real process ID of the pipe connection and
Session processing:

1. `webview`: Registered by process ID, old connection can be replaced after disconnection.
2. BetterGI is located in the same Session as the root: regarded as a repeated startup, forward the business startup parameters to the root window, and then
   The new process exits.
3. BetterGI is located in a different Session than the root: Register as a desktop clone.
4. The same Session already has a desktop clone: ​​forward the service startup parameters to the existing process, and then the new process exits.
5. The old connection has expired, or `--restart-from-pid` points to the replaced process in this Session: accept new connections.

## Disconnection, crash and exit semantics

Desktop clones BetterGI and WebView try to reconnect to the fixed root pipe every second after the root pipe is disconnected, and there is no
timeout period. Therefore, if BetterGI crashes, is terminated, or restarted after a long time, it will not change the client's
The address is discovered; after the new root obtains the fixed pipe, the surviving clients will automatically re-register.

When the current main window is closed and the tray exits, the online WebView and active desktop clones will be checked, prompting to close the child instance first.
When actually entering the root BetterGI exit release process, `ChildSessionService.Dispose` will still actively disconnect RDP and
Try to log out of the desktop clone session. In a crash scenario where the release process is not executed, the surviving client will wait for the root to be restored.
According to the overall design, the Pulonia operation accepted by the sub-instance will not be canceled due to root disconnection; after reconnection, the sub-instance will be reissued once
The running status issued by the root and has not yet ended (`pulonia.run.changed`). Implemented: When the root connection registration is successful (including the first connection),
The sub-instance's `PuloniaRunDispatchHost` reissue delivery operation has not yet ended, as well as the latest undelivered end status in this process.

When the connection is disconnected, the corresponding runtime record is removed and the client list is not persisted. Relationships after root restart are maintained by surviving clients
Reconnect and rebuild to avoid treating the exited PID as an online instance.

## Frame format

The same connection carries both JSON control messages and binary relative mouse batches. Integers use little endian order.

```text
uint32 payloadLength
byte   payloadType
byte[] payload
```

`payloadLength` Maximum size is 1 MiB.

| payloadType | content |
| --- | --- |
| `1` | UTF-8 JSON control message |
| `2` | Relative mouse binary batch |

Main fields of JSON envelope:

```json
{
  "version": 2,
  "requestId": "00000000-0000-0000-0000-000000000000",
  "operation": "ping",
  "success": true,
  "errorCode": null,
  "errorMessage": null,
  "data": {}
}
```

The response uses the same `requestId` and sets `operation` to `response`. No more transmission in envelope
`sourceInstanceId`。

Control operations (see the description after the table for the implementation position of `pulonia.run.*`):

| Operation | Purpose |
| --- | --- |
| `ping` | Check connection and read endpoint description |
| `connection.open` | The client declares the purpose, and the root is registered or forwarded to activate according to the real PID/Session |
| `activation.dispatch` | Root forwards the secondary startup parameters to the existing BetterGI |
| `input.relativeMouse.subscribe` | Desktop clone requests root to start forwarding relative mouse |
| `input.relativeMouse.unsubscribe` | Desktop avatar stops forwarding relative mouse |
| `input.relativeMouse.state` | Reserved relative mouse status notification name |
| `webview.list` | Query the WebView visible to the current caller, sorted by instance name |
| `webview.send` | Root unicasts to WebView by target process ID |
| `webview.message` | The root sends a message to the target WebView |
| `application.shutdown` | The root request child instance exits normally after the response is written back |
| `task.start` / `task.stop` | Root starts or stops independent tasks on child instances, by run ID idempotent |
| `task.status.get` / `task.status.changed` | Root query sub-instance independent task status / sub-instance proactively report status |
| `pulonia.run.submit` | The root request child instance runs a Pulonia plan. The load is the plan ID, plan revision number, and execution scope (`target_task_id`); the sub-instance verifies the revision number and puts it into the queue of this instance, and immediately replies with the running ID |
| `pulonia.run.cancel` | The root requests the child instance to stop a run issued by the root, specified by the run ID |
| `pulonia.run.changed` | The child instance reports the run ID, status and current node message of the run issued by the root, which is only used for root display; after reconnecting, it will reissue the unfinished run |

Pulonia runs across instances using one-step delivery, see [Design 6.3](instance-account-model.md#63-一步下发):

- The root only requests the child instance "Run Plan P" and does not dispatch nodes one by one. The load only has fields such as plan ID and revision number, and does not carry snapshots. The upper limit of about 900 KB of distributed load is no longer required.
- The child instance reads the shared plan file after receiving `pulonia.run.submit`. If the revision numbers are inconsistent, it will be rejected and the prompt "The plan has changed, please rerun" will be prompted; if they are consistent, a snapshot will be generated, placed in the queue of this instance, and the running ID will be restored immediately.
- Afterwards, the child instance coordinates and places the disk: determine the running account according to your current account, execute the node, write the running status to `User/Pulonia/instances/<目录名>/state.json` of this instance, write the completion record to `User/Pulonia/accounts/<账户 ID>/` of the running account, and write the history to shared `User/Pulonia/history/`. The root does not save separate records for the runs delivered.
- Each instance has its own queue. The same instance is serial and different instances are parallel; the same account cannot run on two instances at the same time. This is guaranteed by the account occupation file and does not go through IPC.
- When the root crashes or the pipeline is disconnected, the runs accepted by the child instance are executed as usual; during the disconnection, the root page displays these runs as "Connection disconnected, status unknown" and cannot be stopped remotely. After the sub-instance is reconnected to the root, the running status issued by the root but not yet completed will be reissued. Normal exit of the root is still subject to exit protection (General Design A2).
- `pulonia.run.changed` Only reports root-issued runs. Runs submitted by child instances themselves from the interface, timed triggers, or `--pulonia-run` do not go through IPC and are not reported.
- One-step delivery is only used for manual running on the root interface ("Run on" selects sub-instance). The timing is checked by the execution instance itself. The scheduled hotkey is only executed on the root (main instance) and does not go through IPC. See [Design 6.4](instance-account-model.md#64-触发器).
- The direction remains unchanged: sub-instances cannot deliver operations to the root or other sub-instances.

Implementation status (implemented on 2026-11-01): The root is issued by `PuloniaRunDispatcher`, stopped, and the execution of this process is tracked in memory; the sub-instance is accepted by `PuloniaRunDispatchHost` (the request source is recorded as `dispatch`, and the run record `instance` is a sub-instance). Stop only issues cancellation and does not wait for the end of the operation; both sides are processed by `IPuloniaRunTransport` (by `IPuloniaRunTransport` `InstanceService` Implementation) communication, direction verification is in `PuloniaRunMessageHandler`. Root waits up to 30 seconds for a submit response. The "Run on" multi-select and execution record pages showing all instances running have also been implemented.

Relative mouse batch structure:

```text
uint16 sampleCount            // 1..64
uint64 firstSequence
int64  baseUtcTicks
repeat sampleCount:
    int32 deltaX
    int32 deltaY
    int32 timestampOffsetUs
```

The sending end waits for up to 5 ms or 64 accumulated samples before sending. When the queue is congested, subsequent displacements are combined to avoid blocking.
Raw Input collection thread. Root BetterGI only works when gaming mouse mode is enabled, the desktop clone window is visible, RDP is connected, and
`Input Capture Window` Forwarded when having keyboard focus.
