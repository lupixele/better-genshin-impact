using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.Model;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.StateMachine;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;

namespace BetterGenshinImpact.GameTask.AutoStygianOnslaught;

/// <summary>
/// State machine state definition
/// Each state represents a clear UI scene
/// </summary>
public enum StygianState
{
    Unknown,               // unknown status
    MainWorld,             // Overworld (with Paimon icon)
    EventMenu,             // Event Menu (Activity List)
    StygianOnslaughtPage,  // Rift Endangerment Page (Go to Challenge)
    TeleportMap,           // Teleport map (teleport button)
    DomainEntrance,        // Secret Realm Entrance (Interactive Prompt)
    DifficultySelect,      // Difficulty selection (single challenge, difficult, critical challenge)
    DomainLoading,         // The secret realm is loading
    DomainLobby,           // Secret Realm Foyer (Ley Vein Abnormal Icon + There is a backpack icon, you can walk to the key)
    BossSelect,            // Boss selection interface (start challenge, character preview)
    BattleArena,           // Battle site (Leyline anomaly icon + No backpack icon, ready for battle)
    BattleLoading,         // battle loading
    InBattle,              // In battle (no obvious UI)
    BattleResultWin,       // Battle result - victory (with return button)
    BattleResultLose,      // Battle result-failure
    LeylineFlowerPrompt,   // Earth Vein Flower Receiving Interface
    ResinSelect,           // Resin selection
    ContinueOrExit,        // Continue or exit options
    Exiting,               // Exiting
}

/// <summary>
/// Automated Rift Missions - using state machine mode (registered state handler)
/// 
/// Design pattern:
/// 1. Inherit StateMachineBase to obtain state machine infrastructure
/// 2. Subclasses only need to implement DetectCurrentState() and register each state handler
/// 3. Call RunStateMachineUntil() at runtime to automatically drive the state machine
/// </summary>
[SoloTaskInfo(TaskId, "Auto Stygian Onslaught", Group = "Resin and Fighting", Order = 230, WaitForMainUi = false)]
[SoloTaskSettingsView(typeof(AutoStygianOnslaughtSettingsView), typeof(AutoStygianOnslaughtSettingsViewModel))]
public class AutoStygianOnslaughtTask : StateMachineBase<StygianState, BvPage>, ISoloTask<AutoStygianOnslaughtParam, ResinClaimData>
{
    /// <summary>The resin usage methods, types, gears and default settings supported by this task. </summary>
    public static ResinUsageCapability ResinCapability => ResinCapabilities.StygianOnslaught;

    /// <summary>
    /// Independent task stability flag.
    /// </summary>
    public const string TaskId = "auto_stygian_onslaught";

    /// <summary>
    /// The special reason code for this task: The disorder outbreak period of the Netherworld War has ended, and the challenge has not been executed.
    /// </summary>
    public const string EventEndedReason = "event_ended";

    /// <summary>
    /// The task name used in logs and notifications.
    /// </summary>
    private const string TaskName = "Auto Stygian Onslaught";

    /// <summary>
    /// Implement base class Logger abstract properties - reuse TaskControl.Logger
    /// </summary>
    protected override ILogger Logger => TaskControl.Logger;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The business parameters of this run are assigned at the beginning of RunAsync.
    /// </summary>
    private AutoStygianOnslaughtParam _taskParam = null!;

    /// <summary>
    /// TXT combat strategy parsing result; empty when using JSON/keyboard and mouse strategy.
    /// </summary>
    private CombatScriptBag? _combatScriptBag;

    /// <summary>
    /// JSON/keyboard and mouse policy path; empty when using TXT policy.
    /// </summary>
    private string? _entryCombatStrategyPath;

    /// <summary>This time, resin selection and accounting are unified. </summary>
    private ResinClaimSelector _selector = null!;
    /// <summary>The last round of judgment after receiving the prize in this round is shared by the two status processing entrances. </summary>
    private bool _isLastRound;
    /// <summary>No candidate was found for this prize or the click failed, so subsequent challenges will be stopped. </summary>
    private bool _rewardStopped;
    /// <summary>The reason for the end of this resin. </summary>
    private ResinStopReason _stopReason;
    /// <summary>Have you started the challenge? </summary>
    private bool _hasBattled;

    private LowerHeadThenWalkToTask? _lowerHeadThenWalkToTask;

    /// <summary>
    /// Create automatic Riftland missions. Business parameters are passed in via <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoStygianOnslaughtTask(GameRuntime runtime, AllConfig config) : base(runtime)
    {
        _runtime = runtime;
        _config = config;

        // Register all state handlers (not dependent on business parameters)
        RegisterAllStateHandlers();
    }

    /// <summary>
    /// Parse the combat strategy path used in this run.
    /// <see cref="AutoStygianOnslaughtParam.CombatScriptBagPath"/> in the parameter is used directly when it is not empty (consistent with the original constructor);
    /// When empty, press <see cref="AutoStygianOnslaughtParam.StrategyName"/> to parse.
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <param name="path">The policy file or directory path parsed; in case of failure, the tried path </param>
    /// <returns> Returns true</returns> when the strategy exists
    private static bool TryResolveStrategyPath(AutoStygianOnslaughtParam param, out string path)
    {
        var strategy = CombatStrategyResolver.Parse(string.IsNullOrWhiteSpace(param.CombatScriptBagPath)
            ? param.StrategyName : param.CombatScriptBagPath);
        path = strategy.Path;
        return strategy.Exists;

    }

    /// <summary>
    /// Initialize the combat strategy and resin usage record based on this parameter (the parameter-dependent part of the original constructor).
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <param name="strategyPath">Resolved combat strategy path</param>
    private void InitializeFromParam(AutoStygianOnslaughtParam param, string strategyPath)
    {
        _taskParam = param;
        _entryCombatStrategyPath = null;
        _combatScriptBag = null;
        if (CombatStrategyResolver.Parse(strategyPath).Kind is not (CombatStrategyKind.Txt or CombatStrategyKind.AutoSelect))
        {
            _entryCombatStrategyPath = strategyPath;
            Logger.LogInformation("Automated Rift: Execute your chosen strategy using a unified combat portal");
        }
        else
        {
            _combatScriptBag = CombatScriptParser.ReadAndParse(strategyPath);
        }

    }

    /// <summary>
    /// Register state diagrams and scan Attribute-tagged detectors and handlers.
    /// </summary>
    private void RegisterAllStateHandlers()
    {
        RegisterStateMethodsByAttribute();

        // Registering state transition relationships - the core of finite state machines
        // Each state can only transition to a limited next state for optimized detection
        // Note: The order of candidate states affects detection priority. More specific states should be placed first.
        RegisterStateTransitions(
            // navigation phase
            (StygianState.MainWorld, [StygianState.EventMenu, StygianState.StygianOnslaughtPage]),
            (StygianState.EventMenu, [StygianState.StygianOnslaughtPage]),
            (StygianState.StygianOnslaughtPage, [StygianState.MainWorld, StygianState.TeleportMap, StygianState.DomainEntrance]),
            (StygianState.TeleportMap, [StygianState.DomainEntrance]),
            (StygianState.DomainEntrance, [StygianState.DifficultySelect]),
            (StygianState.DifficultySelect, [StygianState.DomainLobby]),
            (StygianState.DomainLobby, [StygianState.BossSelect, StygianState.LeylineFlowerPrompt]),

            // combat phase
            (StygianState.BossSelect, [StygianState.BattleArena]),
            (StygianState.BattleArena, [StygianState.BattleResultWin, StygianState.BattleResultLose]),
            (StygianState.BattleResultWin, [StygianState.DomainLobby]),
            (StygianState.BattleResultLose, [StygianState.BossSelect]),
            (StygianState.LeylineFlowerPrompt, [StygianState.ResinSelect]),
            (StygianState.ResinSelect, [StygianState.ContinueOrExit, StygianState.DomainLobby]),
            (StygianState.ContinueOrExit, [StygianState.BattleArena, StygianState.MainWorld])
        );
    }

    /// <summary>
    /// Run the automatic battle in the underworld: navigate into the secret realm, cycle through battles to receive rewards, and decompose the holy relics according to parameters after exiting.
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>
    /// If the leader number is invalid, return Failed(invalid_parameter); if the battle strategy does not exist, return Failed(strategy_not_found);
    /// When the disorder outbreak period is over, Skipped(event_ended) is returned; otherwise, when the disorder ends normally, Unverified is returned.
    /// </returns>
    public async Task<SoloTaskResult<ResinClaimData>> RunAsync(AutoStygianOnslaughtParam param, CancellationToken ct)
    {
        if (param.ResinUsage.Validate(ResinCapability) is { } problem)
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, problem);
        _selector = new ResinClaimSelector(param.ResinUsage, ResinCapability);
        _stopReason = ResinStopReason.NoUsableOption;
        _isLastRound = false;
        _rewardStopped = false;
        _hasBattled = false;
        // 1. Parameter verification: the leader sequence number can only be 1-3
        if (param.BossNum is < 1 or > 3)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "The leader number of the Netherworld must be 1-3.");
        }

        // 2. Parse the combat strategy: use the path in the parameter first, and if it is empty, analyze it according to the strategy name.
        if (!TryResolveStrategyPath(param, out var strategyPath))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.StrategyNotFound, $"{TaskName}Battle strategy does not exist: {strategyPath}");
        }

        if (CombatStrategyResolver.Parse(strategyPath).Kind == CombatStrategyKind.Combo)
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Underworld does not support automatic combo strategies.");

        // 3. Initialization of dependent parameters (original constructor logic)
        InitializeFromParam(param, strategyPath);

        _lowerHeadThenWalkToTask = new LowerHeadThenWalkToTask(_runtime, "chest_tip.png", 20000);
        Initialize(ct, StygianState.Unknown);

        Init();
        Notify.Event(NotificationEvent.DomainStart).Success($"{TaskName}Start");

        // 4. Execute the secret process. Maintain the original semantics: ordinary exceptions in the process will only be logged, and post-processing will continue; cancel upward throwing
        var shouldContinuePostProcessing = true;
        string? domainErrorMessage = null;
        try
        {
            shouldContinuePostProcessing = await DoDomain();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            // The internal subtask is canceled (not canceled by this run) and the original behavior is maintained.
        }
        catch (Exception e)
        {
            Logger.LogInformation(e.Message);
            domainErrorMessage = e.Message;
        }

        // Early termination caused by cancellation (represented by the frame as NormalEndException) will no longer continue post-processing
        ct.ThrowIfCancellationRequested();

        if (!shouldContinuePostProcessing)
        {
            Notify.Event(NotificationEvent.DomainEnd).Success($"{TaskName}End");
            return SoloTaskResult.Skipped(EventEndedReason, "The outbreak period of the Netherworld chaos has ended and the challenge has not been executed.");
        }

        // 5. Post-processing: Decomposing holy relics
        await _runtime.Delay(3000, ct);
        await ArtifactSalvage();
        Notify.Event(NotificationEvent.DomainEnd).Success($"{TaskName}End");

        // The completion of brushing according to the resin settings returns success; if the resin is insufficient, etc., the premature end is "executed, not verified"
        return ResinClaimResults.Complete(_selector, _stopReason,
            domainErrorMessage == null ? "The battle process of Riftland has ended" : $"The process of the Underworld battle ended abnormally: {domainErrorMessage}",
            _hasBattled);
    }

    private async Task<bool> DoDomain()
    {
        var page = new BvPage(_runtime, _ct);

        // Phase 1: Navigate to the Secret Realm - State Machine Automatic Driver
        // MainWorld → EventMenu → StygianOnslaughtPage → TeleportMap → DomainEntrance → DifficultySelect → DomainLobby → BossSelect → BattleArena
        await new ReturnMainUiTask(_runtime).Start(_ct);
        await RunStateMachineUntil(page, StygianState.StygianOnslaughtPage);
        await RunStateMachineUntil(page, [StygianState.BattleArena, StygianState.MainWorld]);

        if (CurrentState == StygianState.MainWorld)
        {
            Logger.LogInformation($"{TaskName}: The activity has ended and you have returned to the main interface.");
            return false;
        }

        // Phase 2: Combat Cycle
        _hasBattled = true;
        await BattleLoopStateMachine(page);

        await ExitDomain(page);
        return true;
    }

    #region 状态检测器 - 注册给基类使用（接收 ImageRegion 参数复用截图）

    // ========== First priority: fast template matching ==========

    [StateDetector(StygianState.ContinueOrExit, Order = 10)]
    private bool DetectContinueOrExit(ImageRegion ra)
    {
        return ra.Find(RecognitionAssets.Get("AutoFight", "Confirm", ra)).IsExist() &&
               ra.Find(RecognitionAssets.Get("AutoFight", "Exit", ra)).IsExist();
    }

    [StateDetector(StygianState.TeleportMap, Order = 20)]
    private bool DetectTeleportMap(ImageRegion ra)
    {
        return ra.Find(RecognitionAssets.Get("QuickTeleport", "TeleportButton", ra)).IsExist();
    }

    [StateDetector(StygianState.DomainLobby, Order = 30)]
    private bool DetectDomainLobby(ImageRegion ra)
    {
        return ra.Find(ElementRecognition.Get("LeylineDisorderIcon", ra)).IsExist() &&
               ra.Find(ElementRecognition.Get("Inventory", ra)).IsExist();
    }

    [StateDetector(StygianState.BattleArena, Order = 40)]
    private bool DetectBattleArena(ImageRegion ra)
    {
        return ra.Find(ElementRecognition.Get("LeylineDisorderIcon", ra)).IsExist() &&
               !ra.Find(ElementRecognition.Get("Inventory", ra)).IsExist();
    }

    [StateDetector(StygianState.MainWorld, Order = 50)]
    private bool DetectMainWorld(ImageRegion ra)
    {
        return ra.Find(ElementRecognition.Get("PaimonMenu", ra)).IsExist();
    }

    // ========== Second priority: template matching + local OCR ==========

    [StateDetector(StygianState.BattleResultWin, Order = 60)]
    private bool DetectBattleResultWin(ImageRegion ra)
    {
        return ra.Find(ElementRecognition.Get("BtnWhiteCancel", ra)).IsExist() &&
               ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.35, ra.Height * 0.7, ra.Width * 0.3, ra.Height * 0.2))
                 .Any(o => o.Text.Contains("return"));
    }

    [StateDetector(StygianState.BattleResultLose, Order = 70)]
    private bool DetectBattleResultLose(ImageRegion ra)
    {
        return ra.Find(ElementRecognition.Get("BtnWhiteConfirm", ra)).IsExist() &&
               ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.2, ra.Height * 0.3, ra.Width * 0.6, ra.Height * 0.3))
                 .Any(o => o.Text.Contains("Challenge failed") || o.Text.Contains("Challenge again"));
    }

    // ========== Third priority: OCR detection ==========

    [StateDetector(StygianState.ResinSelect, Order = 80)]
    private bool DetectResinSelect(ImageRegion ra)
    {
        var ocrResult = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.2, ra.Height * 0.2, ra.Width * 0.6, ra.Height * 0.6));
        return ocrResult.Any(t => t.Text.Contains("Flower of the Earth Line")) &&
               ocrResult.Any(t => t.Text.Contains("Concentrated resin") || t.Text.Contains("Original resin"));
    }

    [StateDetector(StygianState.LeylineFlowerPrompt, Order = 90)]
    private bool DetectLeylineFlowerPrompt(ImageRegion ra)
    {
        var ocrResult = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.2, ra.Height * 0.2, ra.Width * 0.6, ra.Height * 0.6));
        var found = ocrResult.Any(t => t.Text.Contains("Flower of the Earth Line"));
        return found;
    }

    [StateDetector(StygianState.BossSelect, Order = 100)]
    private bool DetectBossSelect(ImageRegion ra)
    {
        // "Character Preview" is in the upper right corner, "Start Challenge" is in the lower right corner
        // Detect the entire area on the right
        var ocrResult = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.5, 0, ra.Width * 0.5, ra.Height));
        var hasPreview = ocrResult.Any(o => o.Text.Contains("Character preview"));
        var hasStart = ocrResult.Any(o => o.Text.Contains("Start the challenge"));
        var found = hasPreview && hasStart;
        return found;
    }

    [StateDetector(StygianState.DifficultySelect, Order = 110)]
    private bool DetectDifficultySelect(ImageRegion ra)
    {
        // "Solo Challenge" is in the lower right corner
        return ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.5, ra.Height * 0.7, ra.Width * 0.5, ra.Height * 0.3))
                 .Any(o => o.Text.Contains("Single player challenge"));
    }

    [StateDetector(StygianState.DomainEntrance, Order = 120)]
    private bool DetectDomainEntrance(ImageRegion ra)
    {
        // Features of the entrance to the secret realm: There are four words "Dangerous Battle in the Secret Realm" on the right side of the screen
        // Coordinates: upper left corner (1223, 510), lower right corner (1376, 566)
        // width=153, height=56
        return ra.FindMulti(RecognitionObject.Ocr(1223, 510, 153, 56))
                 .Any(o => o.Text.Contains("Danger in the Underworld"));
    }

    [StateDetector(StygianState.EventMenu, Order = 130)]
    private bool DetectEventMenu(ImageRegion ra)
    {
        // Activity list location: upper left corner (125, 142), lower right corner (238, 170)
        // OCR parameters: (x, y, width, height)
        return ra.FindMulti(RecognitionObject.Ocr(125, 142, 238 - 125, 170 - 142))
                 .Any(o => o.Text.Contains("Activities at a glance"));
    }

    [StateDetector(StygianState.StygianOnslaughtPage, Order = 140)]
    private bool DetectStygianOnslaughtPage(ImageRegion ra)
    {
        // The main title on the right side of the event details page: upper left corner (1135, 278), lower right corner (1400, 353)
        return ra.FindMulti(RecognitionObject.Ocr(1135, 278, 1400 - 1135, 353 - 278))
                 .Any(o => o.Text.Contains("Danger in the Underworld"));
    }

    #endregion

    #region 状态处理器实现 - 每个 case 的行为

    [StateHandler(StygianState.MainWorld)]
    private async Task<StateHandlerResult> HandleMainWorldState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Open the activity menu");
        InputHub.Foreground.SimulateAction(GIActions.OpenTheEventsMenu);
        await _runtime.Delay(500, _ct);
        return StateHandlerResult.Success; // Wait for transition to EventMenu or StygianOnslaughtPage
    }

    [StateHandler(StygianState.EventMenu, RetryTimeout = 30000)]
    private async Task<StateHandlerResult> HandleEventMenuState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Find Underworld in the event menu");

        // List area: upper left corner (195, 201), lower right corner (491, 855), based on 1080P
        var listCenterX = (195 + 491) / 2;  // 343
        var listCenterY = (201 + 855) / 2;  // 528
        var listRegion = new Rect(195, 201, 491 - 195, 855 - 201);

        // Try at most two times (swipe down to search first, then swipe up to search if not found)
        for (int attempt = 0; attempt < 2; attempt++)
        {
            // 1. Drag the sliding list
            page.Click(listCenterX, listCenterY - 200);
            await _runtime.Delay(100, _ct);
            InputHub.Foreground.Mouse.LeftButtonDown();
            await _runtime.Delay(100, _ct);

            // Drag from top to bottom (content scrolls up)
            for (int y = listCenterY - 200; y < listCenterY + 200; y += 50)
            {
                _runtime.GameRegion1080PPosMove(listCenterX, y);
                await _runtime.Delay(30, _ct);
            }

            InputHub.Foreground.Mouse.LeftButtonUp();
            await _runtime.Delay(500, _ct);

            // 2. Search for "Underworld" in the list area and click
            var target = page.GetByText("Danger in the Underworld").WithRoi(listRegion).FindAll().FirstOrDefault();
            if (target != null)
            {
                target.Click();
                await _runtime.Delay(300, _ct);
                return StateHandlerResult.Success; // Waiting for conversion to StygianOnslaughtPage
            }

            Logger.LogInformation($"{TaskName}: No.{attempt + 1}Not found in Rift Danger times, try sliding in the opposite direction.");
        }

        // If it is not found twice, the details page may be on the right; let the state machine detect the next state.
        // If StygianOnslaughtPage cannot be detected, the base class will accumulate the number of transition timeouts of the current EventMenu state and exit after the limit is exceeded.
        Logger.LogWarning($"{TaskName}: StygianOnslaughtPage not found, trying to detect StygianOnslaughtPage");
        return StateHandlerResult.Success;
    }

    [StateHandler(StygianState.StygianOnslaughtPage, RetryTimes = 10)]
    private async Task<StateHandlerResult> HandleStygianOnslaughtPageState(BvPage page)
    {
        using (var ra = _runtime.CaptureToRectArea())
        {
            var ocrResult = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.32, ra.Height * 0.68, ra.Width * 0.16, ra.Height * 0.1));
            if (ocrResult.Any(o => o.Text.Contains("Outburst of disorder")) &&
                ocrResult.Any(o => o.Text.Contains("ended")))
            {
                Logger.LogInformation($"{TaskName}: It is detected that the disorder outbreak period has ended, press Esc to return to the main interface");
                InputHub.Foreground.Keyboard.KeyPress(Vanara.PInvoke.User32.VK.VK_ESCAPE);
                await _runtime.Delay(300, _ct);
                return StateHandlerResult.SuccessTo(StygianState.MainWorld);
            }
        }

        Logger.LogInformation($"{TaskName}: Click to go to the challenge");
        var challengeButton = page.GetByText("Go to challenge").WithRoi(r => r.CutRight(0.5)).FindAll().FirstOrDefault();
        if (challengeButton == null)
        {
            Logger.LogWarning($"{TaskName}: No Go to Challenge button found");
            return StateHandlerResult.Retry;
        }

        challengeButton.Click();
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.SuccessTo(
            StygianState.TeleportMap,
            StygianState.DomainEntrance);
    }

    [StateHandler(StygianState.TeleportMap)]
    private async Task<StateHandlerResult> HandleTeleportMapState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Click to send");
        var teleportButton = page.Locator(RecognitionAssets.Get("QuickTeleport", "TeleportButton", _runtime.SystemInfo)).FindAll().FirstOrDefault();
        if (teleportButton == null)
        {
            Logger.LogWarning($"{TaskName}: Transfer button not found");
            return StateHandlerResult.Retry;
        }

        teleportButton.Click();
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for conversion to DomainEntrance
    }

    [StateHandler(StygianState.DomainEntrance, RetryTimeout = 15000)]
    private async Task<StateHandlerResult> HandleDomainEntranceState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Entrance to interactive secret realm");
        InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
        await _runtime.Delay(500, _ct);
        return StateHandlerResult.Success; // Waiting for conversion to DifficultySelect
    }

    [StateHandler(StygianState.DifficultySelect)]
    private async Task<StateHandlerResult> HandleDifficultySelectState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Select hard difficulty and enter");

        // Switch to hard mode
        await SwitchToHardModeLoop(page);

        // Click to confirm to enter
        using var ra = _runtime.CaptureToRectArea();
        var btn = ra.Find(ElementRecognition.Get("BtnWhiteConfirm", ra));
        if (btn.IsEmpty())
        {
            Logger.LogWarning($"{TaskName}: Enter confirmation button not found");
            return StateHandlerResult.Retry;
        }

        btn.Click();
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for conversion to DomainLobby
    }

    [StateHandler(StygianState.DomainLobby)]
    private async Task<StateHandlerResult> HandleDomainLobbyState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Walk to the key");
        await new WalkToFTask(_runtime, _config).Start(_ct);
        return StateHandlerResult.Success; // Wait for transition to BossSelect or LeylineFlowerPrompt
    }

    [StateHandler(StygianState.BossSelect)]
    private async Task<StateHandlerResult> HandleBossSelectState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Select Boss and start the challenge");

        // Select Boss
        SelectBoss(page);

        // Switch Party
        await SwitchTeam(page);

        // Click to start the challenge
        using var ra = _runtime.CaptureToRectArea();
        Bv.ClickWhiteConfirmButton(ra);
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for transition to BattleArena
    }

    [StateHandler(StygianState.BattleArena)]
    private Task<StateHandlerResult> HandleBattleArenaState(BvPage page)
    {
        // The battle site is ready, no additional action is required
        // The state machine detects that BattleArena is the target state and exits
        Logger.LogInformation($"{TaskName}: The battle site is ready");
        return Task.FromResult(StateHandlerResult.Wait); // The state machine detects the target state and exits
    }

    [StateHandler(StygianState.BattleResultWin)]
    private async Task<StateHandlerResult> HandleBattleResultWinState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Challenge successful, waiting to return to the lobby");
        using var ra = _runtime.CaptureToRectArea();
        Bv.ClickWhiteCancelButton(ra);
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for conversion to DomainLobby
    }

    [StateHandler(StygianState.BattleResultLose)]
    private async Task<StateHandlerResult> HandleBattleResultLoseState(BvPage page)
    {
        Logger.LogWarning($"{TaskName}: Challenge failed, waiting to return to Boss selection");
        using var ra = _runtime.CaptureToRectArea();
        Bv.ClickWhiteConfirmButton(ra);
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for transition to BossSelect
    }

    [StateHandler(StygianState.LeylineFlowerPrompt)]
    private async Task<StateHandlerResult> HandleLeylineFlowerState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Interactive Leyline Flower");
        InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for conversion to ResinSelect
    }

    [StateHandler(StygianState.ResinSelect)]
    private async Task<StateHandlerResult> HandleResinSelectState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Select resin");
        using var ra = _runtime.CaptureToRectArea();
        _isLastRound = await UseResinAndCheckLast(ra);
        return StateHandlerResult.Success; // Waiting for transition to ContinueOrExit or DomainLobby
    }

    [StateHandler(StygianState.ContinueOrExit)]
    private async Task<StateHandlerResult> HandleContinueOrExitState(BvPage page)
    {
        Logger.LogInformation($"{TaskName}：处理继续/退出选择");
        using var ra = _runtime.CaptureToRectArea();

        // Check if there is still resin
        var isLastTurn = _isLastRound || _selector.IsTargetReached;

        if (isLastTurn)
        {
            var exitBtn = ra.Find(RecognitionAssets.Get("AutoFight", "Exit", ra));
            if (!exitBtn.IsEmpty())
            {
                exitBtn.Click();
            }
        }
        else
        {
            var confirmBtn = ra.Find(RecognitionAssets.Get("AutoFight", "Confirm", ra));
            if (!confirmBtn.IsEmpty())
            {
                confirmBtn.Click();
                await _runtime.Delay(60, _ct);
                confirmBtn.Click();
            }
        }
        await _runtime.Delay(300, _ct);
        return StateHandlerResult.Success; // Waiting for transition to BattleArena or MainWorld
    }

    [UnknownStateHandler]
    private async Task<StateHandlerResult> HandleUnknownState(BvPage page)
    {
        Logger.LogWarning("Unknown status, try to return to the main interface");
        await new ReturnMainUiTask(_runtime).Start(_ct);
        return StateHandlerResult.Wait; // After returning to the main interface, the state machine will re-detect the status.
    }

    #endregion

    #region 战斗循环

    /// <summary>
    /// Combat loop state machine
    /// </summary>
    private async Task BattleLoopStateMachine(BvPage page)
    {
        Logger.LogInformation("========== Start combat cycle ==========");

        for (var round = 0; round < 9999 && !_selector.IsTargetReached && !_rewardStopped; round++)
        {
            _ct.ThrowIfCancellationRequested();
            Logger.LogInformation(">>> {Round} Round of Battle <<<", round + 1);

            // Execute combat
            await ExecuteBattleRound(page);

            // Process the battle results (after the battle, wait for the adjacency status of the BattleArena)
            CurrentState = StygianState.BattleArena;
            var resultState = await EnsureNextStateTransition(60000);

            if (resultState == StygianState.BattleResultLose)
            {
                // Closed-loop detection is used internally to ensure that Boss selection is returned
                await HandleBattleResultLoseState(page);
                continue;
            }

            // Post-victory processing (closed-loop detection is used internally to ensure return to the lobby)
            await HandleBattleResultWinState(page);

            // prevent on leyline flowers
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
            await _runtime.Delay(200, _ct);
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            await _runtime.Delay(2000, _ct);

            // Looking for Leyline Flowers
            Logger.LogInformation($"{TaskName}: Looking for the Leyline Flower");
            await FindAndInteractLeylineFlowerLoop();

            // Process rewards
            var shouldContinue = await HandleRewardStateMachine();
            if (!shouldContinue)
            {
                Logger.LogInformation($"{TaskName}: The battle ends when the physical strength is exhausted or the round reaches the standard.");
                break;
            }

            Notify.Event(NotificationEvent.DomainReward).Success($"{TaskName}Reward collection");
            // After clicking Continue, you will directly enter the battle field (waiting for the adjacency state of ContinueOrExit)
            CurrentState = StygianState.ContinueOrExit;
            await EnsureNextStateTransition(60000);
        }

        Logger.LogInformation("========== The battle cycle ends ==========");
    }

    private async Task ExecuteBattleRound(BvPage page)
    {
        // Waiting to enter the battle arena (switching from BossSelect to BattleArena)
        CurrentState = StygianState.BossSelect;
        await EnsureNextStateTransition(60000);

        if (_entryCombatStrategyPath != null)
        {
            Logger.LogInformation($"{TaskName}：执行战斗策略(JSON/键鼠)");
            await StartEntryFight();
        }
        else
        {
            // Initialize battle
            var combatScenes = await InitializeCombatScenesLoop();
            var combatCommands = await PrepareForBattleLoop(combatScenes);

            Logger.LogInformation($"{TaskName}: Execute battle strategy");
            await StartFight(combatScenes, combatCommands);
        }
    }

    /// <summary>
    /// Handle reward state machine
    /// </summary>
    private async Task<bool> HandleRewardStateMachine()
    {
        await _runtime.Delay(300, _ct);

        // Waiting for reward interface (converted from LeylineFlowerPrompt to ResinSelect)
        CurrentState = StygianState.LeylineFlowerPrompt;
        var resinState = await EnsureNextStateTransition(10000);

        if (resinState == StygianState.Unknown)
        {
            Logger.LogWarning("No reward interface detected");
            return true;
        }

        using var ra = _runtime.CaptureToRectArea();
        var textList = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.25, ra.Height * 0.2, ra.Width * 0.5, ra.Height * 0.6));

        // Do not exit due to a separate "Supplement Original Resin" prompt, all rows are handed over to the selector for judgment.
        var isLastTurn = await UseResinAndCheckLast(ra);
        if (_rewardStopped) return false;

        await _runtime.Delay(1000, _ct);

        // Wait for continue/exit interface (transition from ResinSelect to ContinueOrExit or DomainLobby)
        CurrentState = StygianState.ResinSelect;
        var continueState = await EnsureNextStateTransition(10000);

        if (continueState == StygianState.ContinueOrExit)
        {
            if (isLastTurn)
            {
                using var ra2 = _runtime.CaptureToRectArea();
                var exitBtn = ra2.Find(RecognitionAssets.Get("AutoFight", "Exit", ra2));
                if (!exitBtn.IsEmpty())
                {
                    exitBtn.Click();
                    return false;
                }
            }
            else
            {
                using var ra2 = _runtime.CaptureToRectArea();
                var confirmBtn = ra2.Find(RecognitionAssets.Get("AutoFight", "Confirm", ra2));
                if (!confirmBtn.IsEmpty())
                {
                    confirmBtn.Click();
                    await _runtime.Delay(60, _ct);
                    confirmBtn.Click();
                }
            }
        }

        return !isLastTurn;
    }

    /// <summary>Use unified candidates and record accounts after successful clicks, and save the end judgment of this round for state machine sharing. </summary>
    private async Task<bool> UseResinAndCheckLast(ImageRegion ra)
    {
        // When setting a reward goal, read the progress before receiving the reward; when you read that the goal has been reached, you will no longer receive the reward. Unrecognized (null) continues as unknown and cannot be treated as 0
        if (_taskParam.DirePrestigeTarget > 0
            && await StygianDirePrestigeReader.ReadAsync(_runtime, _ct) is { } prestige
            && prestige.Current >= _taskParam.DirePrestigeTarget)
        {
            Logger.LogInformation("{TaskName}：危战勋望 {Current}/{Target} 已达到目标，停止领奖", TaskName,
                prestige.Current, _taskParam.DirePrestigeTarget);
            _stopReason = ResinStopReason.TargetReached;
            _rewardStopped = true;
            return _isLastRound = true;
        }

        var regions = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.25, ra.Height * 0.2, ra.Width * 0.5, ra.Height * 0.6));
        var offered = ResinRewardPrompt.DetectOffered(regions, ra.Width / 2d, _taskParam.GameCultureInfo);
        var candidates = _selector.Candidates(offered);
        if (candidates.Count == 0)
        {
            _stopReason = _selector.IsTargetReached ? ResinStopReason.TargetReached
                : ResinExecutionRules.NoCandidateReason(offered, ResinRewardPrompt.HasShortageHint(regions, _taskParam.GameCultureInfo));
            _rewardStopped = true;
            return _isLastRound = true;
        }
        ResinStatus? status = null;
        try
        {
            status = ResinStatus.RecogniseFromRegion(ra, _runtime.SystemInfo, OcrFactory.Paddle);
            status.Print(Logger);
        }
        catch (Exception e) when (e is not OperationCanceledException and not NormalEndException)
        {
            Logger.LogWarning("{TaskName}: Top bar recognition failed, the last round cannot be predicted, will continue: {Reason}", TaskName, e.Message);
        }
        foreach (var kind in candidates)
        {
            if (kind == ResinKind.Original && _taskParam.ResinUsage.OriginalTier != OriginalResinTier.Default)
            {
                // Secret Realm has been confirmed to be cut to 20/40, and the secret realm’s cut template will be used; actual template matching still requires in-game acceptance.
                var tier = _taskParam.ResinUsage.OriginalTier;
                var switched = ResinRewardPrompt.SwitchOriginalTier(_runtime, tier == OriginalResinTier.Only20 ? 20 : 40, Logger, TaskName, _ct);
                if (!switched && (tier == OriginalResinTier.Only20
                    || !ResinRewardPrompt.SwitchOriginalTier(_runtime, 20, Logger, TaskName, _ct))) continue;
                using var fresh = _runtime.CaptureToRectArea();
                regions = fresh.FindMulti(RecognitionObject.Ocr(fresh.Width * 0.25, fresh.Height * 0.2, fresh.Width * 0.5, fresh.Height * 0.6));
            }
            var (success, spent) = ResinRewardPrompt.PressUseResin(_runtime, regions, kind, Logger, TaskName, _ct, _taskParam.GameCultureInfo);
            if (!success) continue;
            _selector.RecordClaim(kind, spent);
            _isLastRound = ResinExecutionRules.IsLastRound(_taskParam.ResinUsage, _selector,
                status?.OriginalResinCount, status?.CondensedResinCount, kind, spent);
            if (_isLastRound) _stopReason = _selector.IsTargetReached ? ResinStopReason.TargetReached : ResinStopReason.ResinExhausted;
            return _isLastRound;
        }
        _rewardStopped = true;
        _stopReason = ResinStopReason.NoUsableOption;
        return _isLastRound = true;
    }

    #endregion

    #region 辅助方法

    private void Init()
    {
        LogScreenResolution();
        Logger.LogInformation("{TaskName}：{ResinUsage}", TaskName, ResinUsageText.Summary(_taskParam.ResinUsage, ResinCapability));
    }

    private void LogScreenResolution()
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(_runtime.Window.Handle);
        if (gameScreenSize.Width * 9 != gameScreenSize.Height * 16)
        {
            Logger.LogError("The game window resolution is not 16:9! The current resolution is {Width}x{Height}",
                gameScreenSize.Width, gameScreenSize.Height);
            throw new Exception("Game window resolution is not 16:9");
        }

        if (gameScreenSize.Width < 1920 || gameScreenSize.Height < 1080)
        {
            Logger.LogWarning("The game window resolution is smaller than 1920x1080! The current resolution is {Width}x{Height}",
                gameScreenSize.Width, gameScreenSize.Height);
        }
    }

    private async Task<CombatScenes> InitializeCombatScenesLoop()
    {
        CombatScenes? result = null;
        var found = await NewRetry.WaitForAction(_runtime, () =>
        {
            result = new CombatScenes(_runtime, _config).InitializeTeam(_runtime.CaptureToRectArea());
            return result.CheckTeamInitialized();
        }, _ct, 10, 500);

        if (!found || result == null)
        {
            throw new Exception("Failed to identify team role!");
        }
        Logger.LogInformation($"{TaskName}: Team initialization successful");
        return result;
    }

    private async Task<List<CombatCommand>> PrepareForBattleLoop(CombatScenes combatScenes)
    {
        var combatCommands = FindCombatScriptAndSwitchAvatar(combatScenes);
        await _runtime.Delay(1500, _ct);

        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        await _runtime.Delay(1200, _ct);
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

        return combatCommands;
    }

    private List<CombatCommand> FindCombatScriptAndSwitchAvatar(CombatScenes combatScenes)
    {
        var combatCommands = _combatScriptBag.FindCombatScript(combatScenes.GetAvatars());
        var avatar = combatScenes.SelectAvatar(combatCommands[0].Name);
        avatar?.SwitchWithoutCts();
        _runtime.Sleep(200, _ct);
        return combatCommands;
    }

    private async Task FindAndInteractLeylineFlowerLoop()
    {
        // First check if there is an F around you. If so, just F
        using var ra1 = _runtime.CaptureToRectArea();
        var text = Bv.FindFKeyText(ra1);
        if (string.IsNullOrEmpty(text) || !text.Contains("activation"))
        {
            await _lowerHeadThenWalkToTask!.Start(_ct);
        }

        await NewRetry.WaitForAction(_runtime, () =>
        {
            InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
            _runtime.Sleep(300, _ct);

            using var ra = _runtime.CaptureToRectArea();
            var ocrList = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.25, ra.Height * 0.2, ra.Width * 0.5, ra.Height * 0.6));
            if (ocrList.Any(t => t.Text.Contains("Flower of the Earth Line")))
            {
                Logger.LogInformation($"{TaskName}: Successfully interacted with Leyline Flower");
                return true;
            }
            return false;
        }, _ct, 10, 300);
    }

    private async Task SwitchToHardModeLoop(BvPage page)
    {
        var found = await NewRetry.WaitForAction(_runtime, () =>
        {
            // If you are already in hard mode, return directly
            if (page.GetByText("difficulty").WithRoi(r => r.CutTop(0.2)).IsExist())
            {
                return true;
            }

            // Check whether you are in critical challenge mode, click to switch to regular challenge
            var ultimateChallenge = page.GetByText("Dangerous challenge").WithRoi(r => r.CutLeftTop(0.5, 0.2)).FindAll().FirstOrDefault();
            if (ultimateChallenge != null)
            {
                Logger.LogInformation($"{TaskName}: Critical challenge detected, click to switch to regular challenge");
                ultimateChallenge.Click();
                _runtime.Sleep(500, _ct);
                return false;
            }

            // Detect the regular challenge mode and click on the right to open the difficulty selection menu
            var normalChallenge = page.GetByText("Regular challenges").WithRoi(r => r.CutLeftTop(0.5, 0.2)).FindAll().FirstOrDefault();
            if (normalChallenge != null)
            {
                Logger.LogInformation($"{TaskName}: Regular challenge detected, click to open the difficulty menu");
                // Click 400 pixels to the right of a regular challenge to open the difficulty menu
                page.Click(normalChallenge.X + normalChallenge.Width + 400, normalChallenge.Y + normalChallenge.Height / 2);
                _runtime.Sleep(500, _ct);
            }
            else
            {
                // If the interface does not display "Regular Challenges/Most Dangerous Challenges", directly click on the difficulty bar at the top
                Logger.LogInformation($"{TaskName}: Challenge mode option not detected, click on the difficulty bar at the top");
                page.Click(1300, 190);
                _runtime.Sleep(500, _ct);
            }

            // Find and click "Difficulty" in the difficulty menu
            var hardMode = page.GetByText("difficulty").FindAll().FirstOrDefault();
            if (hardMode != null)
            {
                Logger.LogInformation($"{TaskName}: Click on hard mode");
                hardMode.Click();
                _runtime.Sleep(300, _ct);
            }

            return false;
        }, _ct, 10, 500);

        if (found)
        {
            Logger.LogInformation($"{TaskName}: Confirm hard mode");
        }
        else
        {
            Logger.LogWarning("Failed to switch to hard mode, continue execution");
        }
    }

    private void SelectBoss(BvPage page)
    {
        Logger.LogInformation($"{TaskName}: Select BOSS number {{Text}}", _taskParam.BossNum);

        var bossPositions = new Dictionary<int, (int x, int y)>
        {
            { 1, (196, 346) },
            { 2, (237, 541) },
            { 3, (203, 728) }
        };

        if (!bossPositions.TryGetValue(_taskParam.BossNum, out var pos))
        {
            pos = bossPositions[1];
        }

        // Click directly to select BOSS without retrying or waiting.
        page.Click(pos.x, pos.y);
    }

    private Task StartFight(CombatScenes combatScenes, List<CombatCommand> combatCommands)
    {
        CancellationTokenSource cts = new();
        _ct.Register(cts.Cancel);
        combatScenes.BeforeTask(cts.Token);

        var combatTask = new Task(() =>
        {
            try
            {
                AutoFightTask.FightStatusFlag = true;
                while (!cts.Token.IsCancellationRequested)
                {
                    for (var i = 0; i < combatCommands.Count; i++)
                    {
                        var command = combatCommands[i];
                        var lastCommand = i == 0 ? command : combatCommands[i - 1];
                        command.Execute(combatScenes, lastCommand);
                    }
                }
            }
            catch (NormalEndException e)
            {
                Logger.LogInformation("Combat operation interrupted: {Msg}", e.Message);
            }
            catch (Exception e)
            {
                Logger.LogWarning(e.Message);
                throw;
            }
            finally
            {
                Logger.LogInformation("Automatic battle thread ends");
                InputHub.ReleaseAll();
                InputHub.Foreground.Mouse.LeftButtonUp();
                AutoFightTask.FightStatusFlag = false;
            }
        }, cts.Token);

        var domainEndTask = DomainEndDetectionTask(cts);
        combatTask.Start();
        domainEndTask.Start();
        return Task.WhenAll(combatTask, domainEndTask);
    }

    /// <summary>
    /// JSON/keyboard and mouse strategy combat entrance: delegate it to AutoFightEntryTask to suppress its own end detection and pickup logic.
    /// The DomainEndDetectionTask of the Underworld battle uses CancellationToken to control the end of the battle.
    /// </summary>
    private async Task StartEntryFight()
    {
        CancellationTokenSource cts = new();
        _ct.Register(cts.Cancel);

        var jsonParam = new AutoFightParam
        {
            CombatStrategyPath = _entryCombatStrategyPath!,
            FightFinishDetectEnabled = false,
            ExpBasedPickupEnabled = false,
            KazuhaPickupEnabled = false,
            PickDropsAfterFightEnabled = false,
            Timeout = 600,
        };

        var jsonTask = new AutoFightEntryTask(_runtime, _config);

        var domainEndTask = DomainEndDetectionTask(cts);

        var combatTask = Task.Run(async () =>
        {
            try
            {
                // The end of the battle is controlled by DomainEndDetectionTask to cancel cts, and the result does not participate in the judgment.
                await jsonTask.RunAsync(jsonParam, cts.Token);
            }
            catch (Exception e)
            {
                Logger.LogWarning("JSON/键鼠战斗任务异常：{Msg}", e.Message);
            }
        }, cts.Token);

        domainEndTask.Start();
        await Task.WhenAll(combatTask, domainEndTask);
    }

    private Task DomainEndDetectionTask(CancellationTokenSource cts)
    {
        return new Task(async void () =>
        {
            try
            {
                var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
                var assetScale = _runtime.SystemInfo.AssetScale;
                RecognitionObject whiteCancelRo = new RecognitionObject
                {
                    Name = "BtnWhiteCancel",
                    RecognitionType = RecognitionTypes.TemplateMatch,
                    TemplateImageMat = ElementRecognition.Get("BtnWhiteCancel", _runtime.SystemInfo).TemplateImageMat,
                    RegionOfInterest = new Rect(captureRect.Width / 3, captureRect.Height - (int)(captureRect.Height * 0.22), captureRect.Width / 3, (int)(captureRect.Height * 0.22)),
                    Use3Channels = true
                }.InitTemplate();

                await NewRetry.WaitForAction(_runtime, () =>
                {
                    using var ra = _runtime.CaptureToRectArea();
                    using var ret = ra.Find(whiteCancelRo);
                    if (ret.IsExist())
                    {
                        var list = ra.FindMulti(RecognitionObject.Ocr(ret.X + 40 * assetScale, ret.Y - 20 * assetScale, 270 * assetScale, ret.Height * 2));
                        if (list.Any(o => o.Text.Contains("return")))
                        {
                            return true;
                        }
                    }
                    return false;
                }, cts.Token, 300, 1000);
                Logger.LogInformation("Detect the end of the battle and end the battle operation thread");
                await cts.CancelAsync();
            }
            catch (Exception e)
            {
                Logger.LogInformation("The game end detection thread ended abnormally: {Msg}", e.Message);
                Logger.LogDebug(e, "End of game detection thread abnormal end");
            }
        }, cts.Token);
    }

    private async Task SwitchTeam(BvPage page)
    {
        var fightTeamName = _taskParam.FightTeamName;
        if (string.IsNullOrEmpty(fightTeamName))
        {
            Logger.LogInformation($"{TaskName}: Do not change combat teams");
            return;
        }

        Logger.LogInformation($"{TaskName}: Configure the combat team as: {fightTeamName}");
        await OpenTeamPanelLoop(page);
        await FindAndSelectTeamLoop(page, fightTeamName);
    }

    private async Task OpenTeamPanelLoop(BvPage page)
    {
        var found = await NewRetry.WaitForAction(_runtime, () =>
        {
            if (page.GetByText("Default team").WithRoi(r => r.CutLeftTop(0.15, 0.075)).IsExist())
            {
                return true;
            }

            var teamButton = page.GetByText("Default team").WithRoi(r => r.CutRightBottom(0.3, 0.1)).FindAll().FirstOrDefault();
            teamButton?.Click();
            _runtime.Sleep(300, _ct);
            return false;
        }, _ct);

        if (found)
        {
            Logger.LogInformation($"{TaskName}: The default team panel has been opened");
        }
        else
        {
            Logger.LogWarning("The default team button was not found and the switching operation was not performed.");
        }
    }

    private async Task FindAndSelectTeamLoop(BvPage page, string fightTeamName)
    {
        page.Click(936, 150);
        await _runtime.Delay(100, _ct);
        InputHub.Foreground.Mouse.LeftButtonDown();
        await _runtime.Delay(100, _ct);
        _runtime.GameRegion1080PPosMove(936, 140);
        await _runtime.Delay(100, _ct);

        int yOffset = 0;
        const int maxRetries = 30;
        const int scrollStep = 100;

        try
        {
            for (int retries = 0; retries < maxRetries; retries++)
            {
                var teamRegionList = page.GetByText(fightTeamName).WithRoi(r => r.CutLeft(0.18)).FindAll();
                var foundTeam = teamRegionList.FirstOrDefault();
                if (foundTeam != null)
                {
                    InputHub.Foreground.Mouse.LeftButtonUp();
                    await _runtime.Delay(200, _ct);

                    for (int j = 0; j < 5; j++)
                    {
                        // Click on the area to the right of the team name to avoid repeatedly clicking on the Boss icon on the left after closing the panel.
                        foundTeam.ClickTo(foundTeam.Width / 2 + 250, foundTeam.Height / 2);
                        await _runtime.Delay(200, _ct);
                    }
                    Logger.LogInformation($"{TaskName}: Team {fightTeamName} has been selected");
                    return;
                }

                yOffset += scrollStep;
                if (130 + yOffset > 1080)
                {
                    Logger.LogWarning("Default battle team name not found: {TeamName}, keep the original team", fightTeamName);
                    break;
                }

                _runtime.GameRegion1080PPosMove(936, 130 + yOffset);
                await _runtime.Delay(200, _ct);
            }
        }
        finally
        {
            InputHub.Foreground.Mouse.LeftButtonUp();
            await _runtime.Delay(100, _ct);
        }

        InputHub.Foreground.SimulateAction(GIActions.OpenPaimonMenu);
        await _runtime.Delay(300, _ct);
    }

    private async Task ExitDomain(BvPage page)
    {
        await OpenExitMenuAndClickLoop(page);
        await WaitExitCompleteLoop(page);
    }

    private async Task OpenExitMenuAndClickLoop(BvPage page)
    {
        var found = await NewRetry.WaitForElementAppear(_runtime,
            ElementRecognition.Get("BtnExitDoor", _runtime.SystemInfo),
            () => InputHub.Foreground.SimulateAction(GIActions.OpenPaimonMenu),
            _ct);

        if (found)
        {
            await page.Locator(ElementRecognition.Get("BtnExitDoor", _runtime.SystemInfo)).Click();
            Logger.LogInformation($"{TaskName}: Click to exit the secret realm");
        }
        else
        {
            Logger.LogWarning("Unable to find the button to exit the secret realm. You may have already exited the secret realm.");
        }
    }

    private async Task WaitExitCompleteLoop(BvPage page)
    {
        var found = await Bv.WaitUntilFound(_runtime, ElementRecognition.Get("PaimonMenu", _runtime.SystemInfo), _ct, 200, 300);
        if (found)
        {
            Logger.LogInformation($"{TaskName}: Exiting the secret realm is completed");
            await _runtime.Delay(1000, _ct);
        }
    }

    private async Task ArtifactSalvage()
    {
        if (!_taskParam.AutoArtifactSalvage)
        {
            return;
        }

        if (!int.TryParse(_taskParam.MaxArtifactStar ?? _config.AutoArtifactSalvageConfig.MaxArtifactStar, out var star))
        {
            star = 4;
        }

        await new AutoArtifactSalvageTask(_runtime).RunAsync(new AutoArtifactSalvageTaskParam(star, javaScript: null, artifactSetFilter: null, maxNumToCheck: null, recognitionFailurePolicy: null), _ct);
    }

    #endregion
}
