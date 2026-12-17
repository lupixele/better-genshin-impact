#StateMachineBase state machine framework

`StateMachineBase<TState, TContext>` is a finite state machine base class used for game automation tasks. It puts UI scene recognition, scene processing, state transfer, retry and timeout into a unified framework, avoiding a long list of `switch`, `while` and scattered timeout judgments in the task.

The recommended writing method is:

1. Use enumerations to define all UI states.
2. Mark the status detection method with `[StateDetector]`.
3. Mark the status handling method with `[StateHandler]` and declare the retry strategy on the node.
4. Centrally register the state transition diagram in one place.
5. Call `RunStateMachineUntil` to run to the target state.

## Core concepts

| Concept | Description |
| --- | --- |
| `State` | A clear UI scene, such as `MainWorld`, `EventMenu`, `DomainEntrance` |
| `Detector` | Status detector, signature is `bool Method(ImageRegion ra)`, only determines whether the current screenshot matches this status |
| `Handler` | State handler, signed as `Task<StateHandlerResult> Method(TContext context)`, responsible for executing actions in the current state |
| `Transition` | The directed edge of the state diagram, which declares which states are allowed to be reached after a certain state is executed successfully |
| `RetryPolicy` | Node-level bailout strategy, which can limit retries of the current state by number of times or by time |

`TState` must be an enumeration. It is recommended that the first enumeration value is `Unknown`, because `default(TState)` will be used by the framework as "unrecognized status".

## Basic template

```csharp
public enum MyState
{
    Unknown,
    MainWorld,
    EventMenu,
    TargetPage,
}

public class MyTask : StateMachineBase<MyState, BvPage>, ISoloTask
{
    protected override ILogger Logger => TaskControl.Logger;

    private readonly GameRuntime _runtime;

    // 状态机基类需要运行环境：状态检测截图与循环等待都只使用它
    public MyTask(GameRuntime runtime) : base(runtime)
    {
        _runtime = runtime;
        RegisterAllStateHandlers();
    }

    private void RegisterAllStateHandlers()
    {
        RegisterStateMethodsByAttribute();

        RegisterStateTransitions(
            (MyState.MainWorld, [MyState.EventMenu]),
            (MyState.EventMenu, [MyState.TargetPage])
        );
    }

    public async Task Start(CancellationToken ct)
    {
        Initialize(ct, MyState.Unknown);
        var page = new BvPage(_runtime, ct);

        await RunStateMachineUntil(page, MyState.TargetPage);
    }
}
```

## Detector

The Detector is only responsible for "whether the current screenshot is in this state". Do not click, wait or modify the state in it.

```csharp
[StateDetector(MyState.MainWorld, Order = 10)]
private bool DetectMainWorld(ImageRegion ra)
{
    return ra.Find(ElementAssets.Instance.PaimonMenuRo).IsExist();
}

[StateDetector(MyState.EventMenu, Order = 20)]
private bool DetectEventMenu(ImageRegion ra)
{
    return ra.FindMulti(RecognitionObject.Ocr(125, 142, 113, 28))
             .Any(o => o.Text.Contains("活动一览"));
}
```

`Order` represents the detection order when detecting the entire quantity. The smaller the value, the earlier the detection. It is recommended to put fast and stable template matching first and large-scale OCR later.

The state machine only takes a screenshot once per round and reuses it for multiple detectors. If the adjacency state is registered in the current state, only the adjacency state is detected; if the transfer relationship is not registered in the current state, it falls back to full detection.

## Handler

Handler is only responsible for "taking one step in the current state", and the action result is expressed as `StateHandlerResult`. In addition to `Success`, you can also use `SuccessTo(...)` to narrow the waiting target of this action to one or more legal adjacency states in the current state diagram.

```csharp
[StateHandler(MyState.MainWorld)]
private async Task<StateHandlerResult> HandleMainWorld(BvPage page)
{
    Simulation.SendInput.SimulateAction(GIActions.OpenTheEventsMenu);
    await _runtime.Delay(500, _ct);
    return StateHandlerResult.Success;
}

[StateHandler(MyState.EventMenu, RetryTimeout = 30000)]
private async Task<StateHandlerResult> HandleEventMenu(BvPage page)
{
    var target = page.GetByText("目标活动").FindAll().FirstOrDefault();
    if (target == null)
    {
        return StateHandlerResult.Retry;
    }

    target.Click();
    await _runtime.Delay(300, _ct);
    return StateHandlerResult.Success;
}

[StateHandler(MyState.TargetPage)]
private async Task<StateHandlerResult> HandleTargetPage(BvPage page)
{
    if (/* 当前页面业务条件成立 */)
    {
        Simulation.SendInput.SimulateAction(GIActions.OpenPaimonMenu);
        return StateHandlerResult.SuccessTo(MyState.MainWorld);
    }

    page.GetByText("前往").FindAll().First().Click();
    return StateHandlerResult.SuccessTo(MyState.TeleportMap, MyState.DomainEntrance);
}
```

The target of `SuccessTo(...)` only represents the real screen state. The business conditions in the current screen cannot be faked into a new state; the action should be executed first and then wait for the real target state after the action.

| Return value | Framework behavior | Typical scenarios |
| --- | --- | --- |
| `Success` | The action is completed, and the framework waits for all legal adjacency states of the current state to appear; if the source state continues to be visible within the action effective window, the current state retry will be triggered | Click the button, send the interaction key, and wait for the page to switch |
| `SuccessTo(targetStates...)` | The action is completed, the framework only waits for one or more legal adjacency states specified by the Handler; the target still needs to be confirmed by the Detector | The same action may enter multiple known pages, but other outgoing edges from the current state should not be accepted |
| `Wait` | Ignore retry and go directly to the next round of detection | Loading, animation, no action required in the current state |
| `Retry` | The number of retry times in the current state is increased by one, and an exception is thrown after exceeding the limit | The button is not found, OCR fails temporarily, and the action cannot be confirmed |
| `Fail` | Throw exception immediately | Configuration error, key conditions are not met, and cannot be recovered |

The target state usually does not execute the Handler. `RunStateMachineUntil` Each round will first detect the current state, and return directly if it finds that the target state has been reached.

## Unknown Handler

The unknown state processor is used for complete recovery, such as re-identification after returning to the main interface.

```csharp
[UnknownStateHandler]
private async Task<StateHandlerResult> HandleUnknownState(BvPage page)
{
    await new ReturnMainUiTask(_runtime).Start(_ct);
    return StateHandlerResult.Wait;
}
```

Only one unknown state handler can be registered. It is suitable for "recovering to a known entry" action, but not suitable for swallowing real business errors.

## State transition diagram

State transfer relationships must be registered centrally to keep the process readable.

```csharp
RegisterStateTransitions(
    (MyState.MainWorld, [MyState.EventMenu]),
    (MyState.EventMenu, [MyState.TargetPage])
);
```

State diagrams are strict:

- When the current state has an adjacency relationship, the framework only detects the adjacency state.
- Each registered state transfer must have at least one adjacency state; the end node does not register a state transfer.
- The adjacency state cannot include itself, and an exception will be thrown directly when registering.
- If you need to retry on the same page, do not write a self-loop. Instead, let the Handler return `Retry`, or let the source status after `Success` maintain a timeout to trigger retry.
- The `Success` state must have a reasonable next hop, otherwise waiting for the adjacency state will fail and consume retry.

The order of candidate states affects detection priority. More specific states that are less likely to be misjudged should be placed first.

## End node

The end node is represented by the target state of `RunStateMachineUntil` and does not need to and should not register empty adjacencies.

```csharp
RegisterStateTransitions(
    (MyState.MainWorld, [MyState.EventMenu]),
    (MyState.EventMenu, [MyState.TargetPage])
);

await RunStateMachineUntil(page, MyState.TargetPage);
```

In the above example, `TargetPage` has no outgoing edge, so `(MyState.TargetPage, [])` is not registered. In each round, the state machine will first detect whether it reaches the target state, and exit directly after hitting it, without executing the Handler of the target state.

If a state is the end node in a certain stage and continues to flow in another stage, its outgoing edges can also be registered. Whether it ends is determined by the target state of this `RunStateMachineUntil`, and is not permanently determined by the state itself.

## Retry strategy

Nodes can declare a retry policy on `[StateHandler]`:

```csharp
[StateHandler(MyState.EventMenu, RetryTimeout = 30000, RetryInterval = 500)]
private async Task<StateHandlerResult> HandleEventMenu(BvPage page)
{
    ...
}

[StateHandler(MyState.TargetPage, RetryTimes = 10)]
private async Task<StateHandlerResult> HandleTargetPage(BvPage page)
{
    ...
}
```

| Properties | Description |
| --- | --- |
| `RetryTimes` | The maximum number of retry times allowed in the current state |
| `RetryTimeout` | The maximum length of time the current state is allowed to last within the retry window, in milliseconds |
| `RetryInterval` | The waiting time for the next state machine cycle after retry occurs, in milliseconds |
| `TransitionTimeout` | The timeout period for the Handler to wait for the adjacency state to appear after returning `Success`, in milliseconds |

`RetryTimes` and `RetryTimeout` are mutually exclusive and cannot be set at the same time.

The retry budget will be consumed by two types of events:

- Handler returns `Retry`.
- After the Handler returns `Success`, the source status continues to be visible and reaches the upper limit of the action effective window.

The retry count and retry timing will be reset after the status changes.

## When to use times and when to use time

Use `RetryTimes`:

- Handler can clearly determine the failure of this action.
- The cost of each retry is similar.
- The number of failures is a better indicator of the problem than the time taken.

Use `RetryTimeout`:

- Handler actions are idempotent.
- There is no way to confirm whether this action has triggered a transition.
- It may be stuck in the middle state of loading, animation, pop-up window, etc., and it is easy to accidentally kill by pressing the number.

For example, "cannot find the activity entrance" and "cannot confirm whether it has been selected after interacting with the secret realm entrance" belong to the same type of problem: the action can be repeated, but in the end it can only be confirmed by subsequent status detection. This type of node is more suitable for setting `RetryTimeout`.

## Waiting for transition

`DefaultTransitionTimeout` means: After the Handler returns `Success`, how long does the source state remain visible before it is considered that this action has not taken effect. The default is 3000ms. After reaching the upper limit of this window, the state machine triggers the current state retry.

`DefaultIntermediateTransitionTimeout` means: if the interface has left the source state but has not yet reached any adjacent target, the maximum amount of time the intermediate state is allowed to last. The default is 120000ms. This design is to prevent intermediate states such as game loading, transfer, and black screen from being misjudged by the short action window as the current state retry.

When waiting for a transition, press `DefaultDetectionInterval` to continuously poll "adjacent target status + source status", and will not perform full status detection. This can prevent `MainWorld` from being mistakenly hit by such broad states in scenes such as secret realm entrances and maps, causing the action that should be retryed by the current node to be misjudged as an intermediate state.

The waiting period is timed according to the following rules:

- Adjacent target status detected: immediate conversion successful.
- Source state detected: It means that the action has not triggered the transition, the action effective window continues to time, and the long timeout of the intermediate state is reset.
- Neither the source state nor the adjacent target is detected: it means it may be in an intermediate state such as loading, black screen, animation, etc., the action effective window is reset, and the long timeout continues in the intermediate state.
- Intermediate state long timeout: The intermediate state conversion timeout exception is thrown directly and is not included in the retry budget of the current source state.

`SuccessTo(targetStates...)` Use the same transition waiting mechanism, but narrow the "adjacent target status" to the target set specified by the Handler. The state machine verifies at runtime that each target is indeed a legal adjacency state of the current state and has registered a Detector; failure to verify is a state chart or Handler contract error and will not silently fall back to all adjacency states.

For example, the same activity page can move to different real screen nodes according to business conditions:

```csharp
return StateHandlerResult.SuccessTo(StygianState.MainWorld);

// 或
return StateHandlerResult.SuccessTo(
    StygianState.TeleportMap,
    StygianState.DomainEntrance);
```

The former is suitable for returning to the main interface after executing Esc, and the latter is suitable for entering the teleport map or secret realm entrance after clicking "Go to Challenge". The business condition itself does not need to be registered as a state, it is only responsible for determining this action and its target set.

The action effective window can be overridden on the node:

```csharp
[StateHandler(MyState.TeleportMap, TransitionTimeout = 10000)]
private async Task<StateHandlerResult> HandleTeleportMap(BvPage page)
{
    ...
}
```
## Readable status in Handler

The current retry information can be read in the Handler and used to adjust the action intensity or print logs:

```csharp
if (CurrentStateRetryCount > 3)
{
    Logger.LogWarning("当前状态已重试 {Count} 次", CurrentStateRetryCount);
}
```

Readable attributes:

| Properties | Description |
| --- | --- |
| `CurrentState` | Current status |
| `CurrentStateRetryCount` | The current status has accumulated retry times |
| `CurrentStateRetryLimit` | The maximum number of times in the current state, which is 0 when using the time strategy |
| `CurrentStateRetryTimeout` | The upper limit of time for the current state, null when using the count strategy |
| `CurrentStateRetryUsesTimeout` | Whether the current state uses time strategy |
| `CurrentStateRetryInterval` | Cycle interval after current state retry |
| `CurrentStateTransitionTimeout` | Only takes effect after the current state Handler returns `Success`; the timing starts after returning from `Success`. If the source state continues to be visible for longer than this time, retry will be triggered |

These attributes are read-only protected attributes, and nodes cannot directly change the internal count of the framework.

## Complete example

The Automated Rift Mission is a complete example of the current state machine:

`GameTask/AutoStygianOnslaught/AutoStygianOnslaughtTask.cs`

Simplified state diagram:

```mermaid
flowchart LR
    Unknown --> MainWorld
    MainWorld --> EventMenu
    MainWorld --> StygianOnslaughtPage
    EventMenu --> StygianOnslaughtPage
    StygianOnslaughtPage --> MainWorld
    StygianOnslaughtPage --> TeleportMap
    StygianOnslaughtPage --> DomainEntrance
    TeleportMap --> DomainEntrance
    DomainEntrance --> DifficultySelect
    DifficultySelect --> DomainLobby
    DomainLobby --> BossSelect
    DomainLobby --> LeylineFlowerPrompt
    BossSelect --> BattleArena
    BattleArena --> BattleResultWin
    BattleArena --> BattleResultLose
    BattleResultWin --> DomainLobby
    BattleResultLose --> BossSelect
    LeylineFlowerPrompt --> ResinSelect
    ResinSelect --> ContinueOrExit
    ResinSelect --> DomainLobby
    ContinueOrExit --> BattleArena
    ContinueOrExit --> MainWorld
```

Two typical tips in Netherland:

```csharp
[StateHandler(StygianState.EventMenu, RetryTimeout = 30000)]
private async Task<StateHandlerResult> HandleEventMenuState(BvPage page)
{
    ...
}

[StateHandler(StygianState.StygianOnslaughtPage, RetryTimes = 10)]
private async Task<StateHandlerResult> HandleStygianOnslaughtPageState(BvPage page)
{
    ...
}
```

`EventMenu` Use time budget, because when you cannot find the activity entrance, you cannot confirm whether you have entered the details page on the right, and you can only leave it to the subsequent status detection. `StygianOnslaughtPage` Using the count budget, as not being able to find the "Go to Challenge" button is a clear failure within the current page.

## Common pitfalls

- Don't put yourself into adjacency. When you need to repeat the current page action, use `Retry` or node retry strategy.
- Don't click or wait in Detector. Detector only does recognition.
- Don't let Handler write infinite loops by itself. Loops, retry, and timeouts are handed over to the state machine.
- Don't cram all states into adjacent states. The more accurate the adjacency list is, the fewer false positives will occur.
- `Wait` does not consume retry. Only use it when you can really expect to wait, otherwise you may rely on `maxIterations` to save money before exiting.
- `Success` means "the action has been sent", not "the next page has been reached". Next page confirmation is completed by the state machine's adjacency state detection.
- If the node action is repeatable but the effect cannot be confirmed, priority will be given to `RetryTimeout`.
- If node failure is clear, give priority to `RetryTimes`.

## Migrate old tasks

If the old code manually calls `RegisterStateHandlers` and `RegisterStateDetectors`, you can migrate it according to the following steps:

1. Keep the original state of the enumeration.
2. Add `[StateDetector(State, Order = n)]` to the detection method.
3. Add `[StateHandler(State)]` to the processing method.
4. Add `[UnknownStateHandler]` to the unknown status processing method.
5. The registration entrance is changed to call `RegisterStateMethodsByAttribute()` first.
6. Keep and organize `RegisterStateTransitions(...)`.
7. Migrate the node-level retry policy from centralized registration to the corresponding `[StateHandler]`.

After migration, the state detection logic, processing logic and node strategy are all posted at the method declaration; the state diagram is still maintained centrally.
