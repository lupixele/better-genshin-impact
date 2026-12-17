using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Core.Mask;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using static Vanara.PInvoke.Kernel32;
using static Vanara.PInvoke.User32;
using BetterGenshinImpact.GameTask.I18n;
using System.Globalization;
using System.Text.RegularExpressions;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.GameTask.AutoDomain.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Reward;
using Compunet.YoloSharp;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.GameTask.AutoCombo;
using BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;
using BetterGenshinImpact.GameTask.AutoCombo.ComboRun;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.AutoDomain;

/// <summary>
/// Automatic secret realm independent mission: teleport and enter the secret realm, perform battles in a cycle, find petrified ancient trees, receive rewards, and optionally decompose holy relics after the end.
/// The business settings are all from <see cref="AutoDomainParam"/>, and the results are accompanied by a summary of the rewards identified this time.
/// </summary>
[SoloTaskInfo(TaskId, "Auto Domain", Group = "Resin and Fighting", Order = 210)]
[SoloTaskSettingsView(typeof(AutoDomainSettingsView), typeof(AutoDomainSettingsViewModel))]
public partial class AutoDomainTask : ISoloTask<AutoDomainParam, ResinClaimData>
{
    /// <summary>The resin usage methods, types, gears and default settings supported by this task. </summary>
    public static ResinUsageCapability ResinCapability => ResinCapabilities.Domain;

    /// <summary>
    /// Task stability indicator.
    /// </summary>
    public const string TaskId = "auto_domain";

    /// <summary>
    /// Reason code: The end of the secret realm was not detected for a long time after receiving the reward (usually the backpack is full).
    /// </summary>
    public const string DomainEndNotDetectedReason = "domain_end_not_detected";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator. It is only used to read global settings other than this task (buttons, pickup keys, combo construction, etc.). The secret realm business settings come from <see cref="_taskParam"/>
    /// </summary>
    private readonly AllConfig _allConfig;

    /// <summary>
    /// Configure root. Static methods that have no creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// The task parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private AutoDomainParam _taskParam = null!;

    private BgiYoloPredictor _predictor = null!;

    /// <summary>
    /// TXT Combat strategy parsing result; null when using JSON, keyboard and mouse, or automatic combo strategy
    /// </summary>
    private CombatScriptBag? _combatScriptBag;

    /// <summary>
    /// JSON/keyboard and mouse policy path executed by the unified portal; null for text policy
    /// </summary>
    private string? _entryCombatStrategyPath;

    /// <summary> This is true when the strategy is automatic combo (LLM behavior tree): call LLM to build the tree before entering the base, and tick the tree during the cycle battle </summary>
    private bool _useComboStrategy;

    /// <summary>Creation task: When PartyName is not configured, it will be started before entering, and it will be started in parallel with the transmission. When PartyName is configured, it will be null, and it will be started after entering the queue. </summary>
    private Task<ComboTreeSession>? _comboBuildTask;

    /// <summary>Cancellation source of background establishment: link main token, canceled at the end of the secret realm process to avoid wasting the establishment after the host exits abnormally</summary>
    private CancellationTokenSource? _comboBuildCts;
    private readonly Dictionary<string, int> _rewardSummary = new();

    /// <summary>Whether all material targets have been achieved. </summary>
    private bool _itemStopReached;

    private CancellationToken _ct;

    private ObservableCollection<OneDragonFlowConfig> ConfigList = [];

    private readonly string challengeCompletedLocalizedString;
    private readonly string autoLeavingLocalizedString;
    private readonly string skipLocalizedString;
    private readonly string leyLineDisorderLocalizedString;
    private readonly string clickanywheretocloseLocalizedString;
    private readonly string matchingChallengeString;
    private readonly string rapidformationString;
    private readonly string limitedFullyString;
    private readonly string limitedFullyAllString;
    private readonly string singlePlayerChallengeString;
    private readonly string startChallengeString;
    private readonly string retryDomainPromptPattern;
    private readonly string petrifiedTreeString;
    private readonly string insufficientCountString;
    private readonly string replenishResinString;
    private readonly string cancelButtonString;

    /// <summary>The resin candidates, number of awards received and consumption records of this run. </summary>
    private ResinClaimSelector _selector = null!;
    /// <summary>The end reason of the latest resin judgment. </summary>
    private ResinStopReason _stopReason;
    /// <summary>Whether the challenge has started or not is used to distinguish between deficiencies before the start and early ending after the battle. </summary>
    private bool _hasBattled;

    /// <summary>Create a secret mission. Business parameters are passed in <see cref="RunAsync"/>, and only localized initialization independent of parameters is done here. </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoDomainTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _allConfig = config;

        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.challengeCompletedLocalizedString = GameTextService.Instance.Get(GameTextKeys.Domain.ChallengeCompleted, gameLanguage);
        this.autoLeavingLocalizedString = GameTextService.Instance.Get(GameTextKeys.Domain.AutoLeaving, gameLanguage);
        this.skipLocalizedString = GameTextService.Instance.Get(GameTextKeys.Common.Skip, gameLanguage);
        this.leyLineDisorderLocalizedString = GameTextService.Instance.Get(GameTextKeys.Domain.LeyLineDisorder, gameLanguage);
        this.clickanywheretocloseLocalizedString = GameTextService.Instance.Get(GameTextKeys.Common.ClickAnywhereToClose, gameLanguage);
        this.matchingChallengeString = GameTextService.Instance.Get(GameTextKeys.Domain.MatchingChallenge, gameLanguage);
        this.rapidformationString = GameTextService.Instance.Get(GameTextKeys.Domain.QuickSetup, gameLanguage);
        this.limitedFullyString = GameTextService.Instance.Get(GameTextKeys.Domain.LimitedTimeFullyOpen, gameLanguage);
        this.limitedFullyAllString = GameTextService.Instance.Get(GameTextKeys.Domain.LimitedTimeOpen, gameLanguage);
        this.singlePlayerChallengeString = GameTextService.Instance.Get(GameTextKeys.Domain.SinglePlayerChallenge, gameLanguage);
        this.startChallengeString = GameTextService.Instance.Get(GameTextKeys.Domain.StartChallenge, gameLanguage);
        this.retryDomainPromptPattern = GameTextService.Instance.Get(GameTextKeys.Domain.RetryPrompt, gameLanguage);
        this.petrifiedTreeString = GameTextService.Instance.Get(GameTextKeys.Domain.PetrifiedTree, gameLanguage);
        this.insufficientCountString = GameTextService.Instance.Get(GameTextKeys.Resin.Insufficient, gameLanguage);
        this.replenishResinString = GameTextService.Instance.Get(GameTextKeys.Resin.ReplenishOriginal, gameLanguage);
        this.cancelButtonString = GameTextService.Instance.Get(GameTextKeys.Common.Cancel, gameLanguage);
    }

    private RecognitionObject GetConfirmRa(params string[] targetText)
    {
        using var screenArea = _runtime.CaptureToRectArea();
        var x = (int)(screenArea.Width * 0.5);
        var y = (int)(screenArea.Height * 0.5);
        var width = (int)(screenArea.Width * 0.5);
        var height = (int)(screenArea.Height * 0.5);
        return RecognitionObject.OcrMatch(x, y, width, height, targetText);
    }

    /// <summary>
    /// Move the mouse in 1080P coordinates and left-click. Consistent with the behavior of the original GlobalMethod.Click at the default 1920x1080 script size,
    /// But directly use this running environment to convert coordinates, without relying on the static resolution setting of the script host GlobalMethod.
    /// </summary>
    /// The abscissa </param> at <param name="x">1080P
    /// Vertical coordinate </param> under <param name="y">1080P
    private void Click1080P(double x, double y)
    {
        _runtime.GameRegion1080PPosMove(x, y);
        InputHub.Foreground.Mouse.LeftButtonDown().Sleep(60).LeftButtonUp();
    }

    /// <summary>
    /// Complete the initialization of dependent parameters according to this parameter: analyze combat strategies and verify secret realms; resin settings and progress are uniformly initialized at the mission entrance.
    /// </summary>
    /// <param name="param">Task parameters for this run</param>
    /// <returns>Returns a failure result when the parameters do not meet the business requirements; returns null</returns> if the initialization is successful.
    private SoloTaskResult? Initialize(AutoDomainParam param)
    {
        _useComboStrategy = false;
        _entryCombatStrategyPath = null;
        _combatScriptBag = null;
        _comboBuildTask = null;
        _guideDomainName = null;

        // 1. Parse the combat strategy path: JS and the old entrance pass in the existing path; the mission plan may save the strategy name, which needs to be parsed first
        var strategy = CombatStrategyResolver.Parse(param.CombatStrategyPath);
        if (!strategy.Exists)
            return SoloTaskResult.Failed(SoloTaskReasons.StrategyNotFound, $"Battle strategy does not exist: {param.CombatStrategyPath}");
        var strategyPath = strategy.Path;

        // 2. When selecting a specific secret realm, you must be able to find the teleportation point. The original process of not selecting a secret realm (standing at the door of the secret realm and starting directly) and "selecting a secret realm according to the improvement guide"
        if (!string.IsNullOrEmpty(param.DomainName)
            && param.DomainName != TrainingGuideOption
            && !MapLazyAssets.Get().DomainPositionMap.ContainsKey(param.DomainName))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"The corresponding transfer point of secret realm {param.DomainName} was not found.");
        }

        // 2.5 Parse the custom training target for this run; if it is not passed in, it will be null and the in-game training plan will be used.
        try
        {
            _guideCustomTargets = TrainingGuideCustomTargets.Parse(param.TrainingTargetsJson);
        }
        catch (Exception e) when (e is ArgumentException or JsonException)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"Invalid custom training goal: {e.Message}");
        }

        // 3. The resin settings have been uniformly verified at the entrance, and only the combat engine is selected here.
        // 4. Select the combat engine according to the strategy type: automatic combo / unified entrance (JSON, keyboard and mouse) / TXT
        if (strategy.Kind == CombatStrategyKind.Combo)
        {
            _useComboStrategy = true;
            Logger.LogInformation("Automatic Secret Realm: Automatic combo strategy is detected and LLM behavior tree will be used");
        }
        else if (strategy.Kind is not (CombatStrategyKind.Txt or CombatStrategyKind.AutoSelect))
        {
            _entryCombatStrategyPath = strategyPath;
            Logger.LogInformation("Automated Rifts: Execute your chosen strategy using a unified combat portal");
        }
        else
        {
            _combatScriptBag = CombatScriptParser.ReadAndParse(strategyPath);
        }

        return null;
    }

    /// <summary>
    /// Run the automatic secret realm. When the parameters are invalid or the strategy does not exist, a failure result is returned; when the secret process ends normally, an unconfirmed result is returned with a reward summary; OperationCanceledException is thrown when cancelled.
    /// </summary>
    /// <param name="param">Task parameters for this run</param>
    /// <param name="ct">Cancellation token for this run</param>
    /// <returns>Task results, the data is a summary of the rewards identified this time</returns>
    public async Task<SoloTaskResult<ResinClaimData>> RunAsync(AutoDomainParam param, CancellationToken ct)
    {
        param.ResolveResinUsage();
        if (param.ResinUsage.Validate(ResinCapability) is { } problem)
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, problem);
        _selector = new ResinClaimSelector(param.ResinUsage, ResinCapability);
        _stopReason = ResinStopReason.NoUsableOption;
        _hasBattled = false;
        _taskParam = param;
        _ct = ct;
        _rewardSummary.Clear();
        _itemStopReached = false;

        // Initialization of dependent parameters (strategy analysis in the original constructor, resin recording, etc.)
        var initFailure = Initialize(param);
        if (initFailure != null)
        {
            Logger.LogError("Automatic secret realm:{Msg}", initFailure.Message);
            return initFailure;
        }

        using var predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiTree);
        _predictor = predictor;

        _guidePlanning = _guideCustomTargets != null ||
            (_taskParam.DomainName == TrainingGuideOption && _taskParam.TrainingGuideCalculateRunsEnabled);
        using var diagnostics = TrainingGuideDiagnostics.Begin(_guidePlanning && _taskParam.TrainingGuideDiagnosticsEnabled, Logger);
        if (TrainingGuideDiagnostics.Enabled)
        {
            Logger.LogInformation("The detailed judgment of the training plan is saved to {Path} and recorded uniformly by date.", TrainingGuideDiagnostics.DirectoryPath);
            TrainingGuideDiagnostics.Detail("Training task starts: {StartedAt:O}", DateTime.Now);
        }
        ResetTrainingGuideState();

        Init();
        var targetFailure = ValidateTargetItemSettings();
        if (targetFailure != null)
        {
            Logger.LogError("Automatic secret realm:{Msg}", targetFailure.Message);
            return targetFailure;
        }

        // Training plan reward identification requires 1920×1080; if it is not supported and the budget is not enabled, the parameter will be invalid and ended.
        try
        {
            CheckGuideRewardResolution();
        }
        catch (InvalidOperationException e)
        {
            Logger.LogError("Automatic secret realm:{Msg}", e.Message);
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, e.Message);
        }

        if (_taskParam.TargetItems.Count > 0)
        {
            Logger.LogInformation("Automatic secret realm: material target {Targets}, ends early after reaching it",
                string.Join("，", _taskParam.TargetItems.Select(x => $"{x.ItemName}×{x.TargetCount}")));
        }

        // Automatically taking medicine is only enabled during this secret realm and will be canceled when returning (including exceptions)
        using var autoEatLease = _taskParam.AutoEat ? TaskTriggerDispatcher.Instance().AddTrigger("AutoEat") : null;

        Notify.Event(NotificationEvent.DomainStart).Success("Automatic secret realm activation");

        // Automatic combo: After identifying the team outside the secret realm, start the LLM background construction.
        // Building trees and teleporting are done in parallel, and wait for its completion in StartComboFight before starting the battle;
        // The establishment token is linked to the main token, and is canceled in finally when the secret process ends (including abnormal exit)
        if (_useComboStrategy)
        {
            if (string.IsNullOrEmpty(_taskParam.PartyName))
            {
                var avatars = await AutoComboBuildTask.EnsureMainUiAndRecognizeTeamAsync(_runtime, _allConfig, Logger, ct);
                Logger.LogInformation("Automatic secret realm: identify team: {Avatars}, start LLM establishment in the background", string.Join("、", avatars.Select(a => a.Name)));

                var config = _allConfig.AutoComboBuildConfig;
                _comboBuildCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _comboBuildTask = AutoComboBuildTask.BuildComboTreeAsync(avatars, config, Logger, _comboBuildCts.Token);
            }
        }

        try
        {
            // Resurrection and try again
            for (var i = 0; i < _taskParam.ReviveRetryCount; i++)
            {
                try
                {
                    if (_guidePlanning) await RunTrainingGuidePlan();
                    else await DoDomain();
                    // No retry in other scenarios
                    break;
                }
                catch (RetryException e)
                {
                    // It will only be retried when a secret realm is selected.
                    if (!string.IsNullOrEmpty(_taskParam.DomainName))
                    {
                        var msg = e.Message;
                        if (msg.Contains("resurrection"))
                        {
                            msg = "There is a character who dies and tries the secret realm again after resurrection...";
                        }

                        Logger.LogWarning("Automatic secret realm:{Text}", msg);
                        await _runtime.Delay(2000, ct);
                        Notify.Event(NotificationEvent.DomainRetry).Error(msg);
                        continue;
                    }

                    throw;
                }
            }
            await _runtime.Delay(2000, ct);
            await Bv.WaitForMainUi(_runtime, _ct, 30);
            await _runtime.Delay(2000, ct);

            await ArtifactSalvage();
            DomainNotificationData.CreateSuccess(NotificationEvent.DomainEnd, "Automatic secret realm ends", _rewardSummary).Send();
            // If the brushing is completed according to the resin setting or the material target is reached, the return will be successful; if it is ended early, it will be returned as unconfirmed, with a summary of the rewards recognized this time.
            return ResinClaimResults.Complete(_selector, _stopReason, "The secret process has ended", _hasBattled,
                RewardSummary.From(_rewardSummary), _itemStopReached);
        }
        catch (SoloTaskAbortException e) when (e.Result.ReasonCode == SoloTaskReasons.ResinExhausted)
        {
            return ResinClaimResults.Complete(_selector, ResinStopReason.ResinExhausted,
                "The secret process has ended", _hasBattled, RewardSummary.From(_rewardSummary));
        }
        finally
        {
            // When it ends normally, the tree creation task has already been completed (awaited before pressing F), and cancellation is a no-op; when it exits abnormally, the background LLM request is immediately cut off.
            if (_comboBuildCts != null)
            {
                await _comboBuildCts.CancelAsync();
                _comboBuildCts.Dispose();
                _comboBuildCts = null;
            }
        }
    }

    private async Task DoDomain()
    {
        // Teleport to secret realm
        await TpDomain();
        // Switch Party
        // await SwitchParty(_taskParam.PartyName);

        // Enter the secret realm beforehand
        await EnterDomain();

        var combatScenes = new CombatScenes(_runtime, _allConfig);
        for (var i = 0; i < _taskParam.DomainRoundNum && !_selector.IsTargetReached; i++)
        {
            _hasBattled = true;
            // 0. Close secret realm prompts
            Logger.LogDebug("0. Close secret realm prompts");
            await CloseDomainTip();

            if (_useComboStrategy)
            {
                ESkillCdTracker.Clear();
                // Automatic combo strategy: Initialize the team inside the combat engine, no TXTSpecific step required

                // PartyName is not empty: team switching occurs on the secret realm challenge page of EnterDomain.
                // At this time, the construction will be carried out based on the actual combat team after the switch.
                if (_comboBuildTask == null)
                {
                    var avatars = await AutoComboBuildTask.EnsureMainUiAndRecognizeTeamAsync(_runtime, _allConfig, Logger, _ct);
                    Logger.LogInformation("Automatic secret realm: identify team: {Avatars}, start LLM establishment", string.Join("、", avatars.Select(a => a.Name)));

                    var config = _allConfig.AutoComboBuildConfig;
                    _comboBuildCts = CancellationTokenSource.CreateLinkedTokenSource(_ct);
                    _comboBuildTask = AutoComboBuildTask.BuildComboTreeAsync(avatars, config, Logger, _comboBuildCts!.Token);
                }

                if (!_comboBuildTask.IsCompleted)
                {
                    Logger.LogInformation("Automatic secret realm:{Text}", "0. Wait for the LLM tree to be completed");
                }
                await _comboBuildTask; // If the tree establishment fails, a quick end task will be thrown here, and the result will be obtained by await again in StartComboFight.

                // 1. Go to the key and start it
                Logger.LogInformation("Automatic secret realm:{Text}", "1. Go to the key and start it");
                await WalkToPressF();

                // 2. Execute combat (LLM behavior tree)
                Logger.LogInformation("Automatic secret realm:{Text}", "2. Implement combat strategies (automatic combos)");
                await StartComboFight();
            }
            else if (_entryCombatStrategyPath != null)
            {
                ESkillCdTracker.Clear();
                // JSON/keyboard and mouse strategy: initialized by a unified entrance, no team preparation steps required for text battles
                // 1. Go to the key and start it
                Logger.LogInformation("Automatic secret realm:{Text}", "1. Go to the key and start it");
                await WalkToPressF();

                // 2. Execute combat (unified entrance: JSON/keyboard and mouse)
                Logger.LogInformation("Automatic secret realm:{Text}", "2. 执行战斗策略(JSON/键鼠)");
                await StartEntryFight();
            }
            else
            {
                //0.5. Initialize the team and only execute it once
                if (i == 0)
                {
                    combatScenes = new CombatScenes(_runtime, _allConfig).InitializeTeam(_runtime.CaptureToRectArea());
                }

                RetryTeamInit(combatScenes);

                // 0. Switch to the first character
                var combatCommands = FindCombatScriptAndSwitchAvatar(combatScenes);

                // 1. Go to the key and start it
                Logger.LogInformation("Automatic secret realm:{Text}", "1. Go to the key and start it");
                await WalkToPressF();

                // 2. Execute combat (combat thread, perspective thread, combat completion detection thread)
                Logger.LogInformation("Automatic secret realm:{Text}", "2. Execute combat strategy");
                await StartFight(combatScenes, combatCommands);
                combatScenes.AfterTask();
            }
            EndFightWait();

            // 3. Find the petrified ancient tree and move left and right until the petrified ancient tree is located in the center of the screen
            Logger.LogInformation("Automatic secret realm:{Text}", "3. Search for petrified ancient trees");
            await FindPetrifiedTree();

            // 4. Walk to the petrified ancient tree
            Logger.LogInformation("Automatic secret realm:{Text}", "4. Walk to the petrified ancient tree");
            await WalkToPressF();

            // 5. Quickly claim rewards and determine whether there is a next round
            Logger.LogInformation("Automatic secret realm:{Text}", "5. Receive rewards");
            if (!await GettingTreasure())
            {
                if (_guidePlanning && _guideNextAction == GuideNextAction.AdvancePlan)
                    Logger.LogInformation("Training plan: The execution of the current entry is completed. After exiting, select the next step according to the cache plan.");
                else
                    Logger.LogInformation("When the physical strength is exhausted or the set round has been reached, the automatic secret realm ends.");
                // The ending reason has been recorded when receiving the prize. Return directly to avoid being overwritten by the upper limit of rounds below.
                return;
            }
        }
        // JS Extra rounds cap can still end the mission independently.
        _stopReason = ResinStopReason.TargetReached;
    }

    private void Init()
    {
        LogScreenResolution();

        // The material target is output separately in RunAsync; the resin setting and the material target take effect at the same time, and it ends when either one is achieved.
        Logger.LogInformation("Automatic secret realm:{ResinUsage}", ResinUsageText.Summary(_taskParam.ResinUsage, ResinCapability));
    }

    /// <summary>
    /// Verify the target configuration and reward recognition capabilities before starting the material target mode.
    /// </summary>
    /// <returns>The failure result when the target configuration or reward recognition ability is invalid; returns null when valid. </returns>
    private SoloTaskResult? ValidateTargetItemSettings()
    {
        if (_taskParam.TargetItems.Count == 0)
        {
            return null;
        }

        try
        {
            TargetItemCatalog.Instance.ValidateDomainTargets(_taskParam.DomainName, _taskParam.TargetItems);
            RewardResultRecognizer.Instance.EnsureSupported(_runtime);
            return null;
        }
        catch (Exception e) when (e is TargetItemConfigurationException or InvalidOperationException)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, e.Message);
        }
    }

    private void LogScreenResolution()
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(_runtime.Window.Handle);
        if (gameScreenSize.Width * 9 != gameScreenSize.Height * 16)
        {
            Logger.LogError("The game window resolution is not 16:9! The current resolution is {Width}x{Height}, and games with non-16:9 resolution cannot use the automatic secret function normally!",
                gameScreenSize.Width, gameScreenSize.Height);
            throw new Exception("Game window resolution is not 16:9");
        }

        if (gameScreenSize.Width < 1920 || gameScreenSize.Height < 1080)
        {
            Logger.LogWarning("The game window resolution is smaller than 1920x1080! The current resolution is {Width}x{Height}. Games with a resolution smaller than 1920x1080 may not be able to use the automatic secret function properly!",
                gameScreenSize.Width, gameScreenSize.Height);
        }
    }

    private void RetryTeamInit(CombatScenes combatScenes)
    {
        if (!combatScenes.CheckTeamInitialized())
        {
            combatScenes.InitializeTeam(_runtime.CaptureToRectArea());
            if (!combatScenes.CheckTeamInitialized())
            {
                throw new Exception("Failed to identify team characters, please try again on a darker background, such as adjusting the game time to night. Or directly use the function that forces the current team role to be assigned.");
            }
        }
    }

    private async Task TpDomain()
    {
        // The first entry and target switching share the same transmission path, and the coordinates of the previous round of screens are not reused.
        _guideEntryPositions.Clear();
        if (_taskParam.DomainName == TrainingGuideOption && !_guidePlanning)
        {
            _guideDomainName = null;
            _guideDomainName = (await ScanGuideDomains(firstOnly: true)).FirstOrDefault()
                ?? throw new InvalidOperationException("Ascension Guide: No material Rift available, mission stopped");
        }
        // Teleport to secret realm
        if (!string.IsNullOrEmpty(_guideDomainName ?? _taskParam.DomainName))
        {
            if (MapLazyAssets.Get().DomainPositionMap.TryGetValue(_guideDomainName ?? _taskParam.DomainName, out var domainPosition))
            {
                Logger.LogInformation("Automatic Secret Realm: Teleport to Secret Realm{Text}", _guideDomainName ?? _taskParam.DomainName);
                await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _allConfig, _ct).Tp(domainPosition.X, domainPosition.Y);
                await _runtime.Delay(1000, _ct);
                if (!await Bv.WaitForMainUi(_runtime, _ct) && _guidePlanning)
                    throw new InvalidOperationException("After transmission, return to the main interface without confirmation and stop approaching the entrance to the secret realm.");

                await ApproachDomainEntrance(_guideDomainName ?? _taskParam.DomainName);
                await _runtime.Delay(300, _ct);

            }
            else
            {
                Logger.LogError("Automatic Secret Realm: The corresponding transmission point of Secret Realm {Text} was not found", _taskParam.DomainName);
                throw new Exception($"The corresponding transfer point of secret realm {_taskParam.DomainName} was not found.");
            }
        }
    }

    /// <summary>
    /// Approaching the entrance to the secret realm; there is no need to move when there is an interaction prompt. This logic is shared by ordinary tasks and training plans.
    /// </summary>
    /// <param name="domainName">The name of the secret realm for this transmission, used to select the approach direction. </param>
    private async Task ApproachDomainEntrance(string domainName)
    {
        var menuFound = false;
        AutoPickAssets pickAssets;
        using (var gameCaptureRegion = _runtime.CaptureToRectArea())
        {
            pickAssets = AutoPickAssets.Get(gameCaptureRegion, _allConfig.AutoPickConfig.PickKey);
            using var interaction = gameCaptureRegion.Find(pickAssets.PickRo);
            if (interaction.IsExist()) return;
        }
        try
        {
            if ("Fendenir's Peak".Equals(domainName))
            {
                menuFound = await NewRetry.WaitForElementAppear(_runtime,
                    pickAssets.PickRo,
                    () => InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown),
                    _ct,
                    20,
                    500
                );
                InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
            }
            else if ("There is no need to blame the secret palace".Equals(domainName))
            {
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                await _runtime.Delay(500, _ct);
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

                menuFound = await NewRetry.WaitForElementAppear(_runtime,
                    pickAssets.PickRo,
                    () => InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown),
                    _ct,
                    20,
                    500
                );
                InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
            }
            else if ("Taishan Mansion".Equals(domainName))
            {
                menuFound = await NewRetry.WaitForElementAppear(_runtime,
                    pickAssets.PickRo,
                    () => { },
                    _ct,
                    20,
                    500
                );
            }
            else
            {
                menuFound = await NewRetry.WaitForElementAppear(_runtime,
                    pickAssets.PickRo,
                    () => InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown),
                    _ct,
                    20,
                    500
                );
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            }

        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
        }

        if (!menuFound)
        {
            throw new Exception("Please check if you are in front of the secret realm");
        }
    }

    /// <summary>
    /// Switch Party
    /// </summary>
    /// <param name="partyName"></param>
    /// <returns></returns>
    private async Task<bool> SwitchParty(string? partyName)
    {
        if (!string.IsNullOrEmpty(partyName))
        {
            var b = await new SwitchPartyTask(_runtime).Start(partyName, _ct);
            await _runtime.Delay(500, _ct);
            return b;
        }

        return true;
    }

    private async Task EnterDomain()
    {
        AutoFightAssets fightAssets;
        AutoPickAssets pickAssets;
        using (var gameCaptureRegion = _runtime.CaptureToRectArea())
        {
            fightAssets = AutoFightAssets.Get(gameCaptureRegion);
            pickAssets = AutoPickAssets.Get(gameCaptureRegion, _allConfig.AutoPickConfig.PickKey);
        }

        var domainName = _guideDomainName ?? _taskParam.DomainName;
        if (!string.IsNullOrEmpty(domainName)
            && MapLazyAssets.Get().DomainPositionMap.TryGetValue(domainName, out var domainPosition)
            && "winter".Equals(domainPosition.Country, StringComparison.Ordinal))
        {
            var domainOptionName = domainPosition.Name ?? domainName;
            Logger.LogInformation("Automatic Secret Realm: Solstice Secret Realm uses text OCR to select interactive items {Text}", domainOptionName);
            if (!await new ChooseFOptionTask(_runtime, _allConfig).SingleSelectText(domainOptionName, _ct))
            {
                Logger.LogWarning("Failed to select secret realm through text OCR, direct F");
                await NewRetry.WaitForElementDisappear(_runtime,
                    pickAssets.PickRo,
                    () => InputHub.Foreground.Keyboard.KeyPress(pickAssets.PickVk),
                    _ct,
                    20,
                    500
                );
            }

            // There is a delay in the interactive input taking effect and the screenshot source refreshing. Wait for the interactive key to disappear before recognizing the secret menu.
            await NewRetry.WaitForElementDisappear(_runtime,
                pickAssets.PickRo,
                (Action?)null,
                _ct,
                20,
                500
            );
        }
        else
        {
            await NewRetry.WaitForElementDisappear(_runtime,
                pickAssets.PickRo,
                () => InputHub.Foreground.Keyboard.KeyPress(pickAssets.PickVk),
                _ct,
                20,
                500
            );
        }
        // The training guide only waits for the entry menu and does not check challenge buttons or unlock status before selecting.
        using var menuScreen = _runtime.CaptureToRectArea();
        var menuFound = await NewRetry.WaitForElementAppear(_runtime,
            (_guidePlanning || _taskParam.DomainName == TrainingGuideOption)
                ? RecognitionObject.OcrMatch(0, 0, menuScreen.Width * .47, menuScreen.Height * .12, "Secret entrance")
                : GetConfirmRa(singlePlayerChallengeString),
            null,//Just wait, don't perform any operation
            _ct,
            20,
            500
        );
        if (!menuFound)
        {
            if (_guidePlanning || _taskParam.DomainName == TrainingGuideOption)
                throw new InvalidOperationException("The secret realm entrance menu has not been confirmed, and the training task has been stopped.");
            Logger.LogWarning("Single player challenge button does not appear, please check whether you have entered the secret realm page");
        }

        using var limitedFullyStringRa = _runtime.CaptureToRectArea();
        var limitedFullyStringRaocrList =
            limitedFullyStringRa.FindMulti(RecognitionObject.Ocr(0, 0, limitedFullyStringRa.Width * 0.5,
                limitedFullyStringRa.Height * 0.5));
        var limitedFullyStringRaocrListdone = limitedFullyStringRaocrList.LastOrDefault(t =>
            Regex.IsMatch(t.Text, this.limitedFullyString) || Regex.IsMatch(t.Text, this.limitedFullyAllString));
        // Check whether it is a time-limited all-open secret realm
        if (limitedFullyStringRaocrListdone != null)
        {
            Logger.LogInformation("Automatic secret realm:{Text}", "It is detected that the secret realm is fully open for a limited time");
        }
        foreach (var region in limitedFullyStringRaocrList) region.Dispose();

        var serverTime = ServerTimeHelper.GetServerTimeNow();
        if (_guidePlanning || _taskParam.DomainName == TrainingGuideOption)
        {
            var allOpen = serverTime is { DayOfWeek: DayOfWeek.Sunday, Hour: >= 4 }
                || serverTime is { DayOfWeek: DayOfWeek.Monday, Hour: < 4 }
                || limitedFullyStringRaocrListdone != null;
            await SelectTrainingGuideLevel(allOpen);
        }
        else if (serverTime is { DayOfWeek: DayOfWeek.Sunday, Hour: >= 4 } || serverTime is { DayOfWeek: DayOfWeek.Monday, Hour: < 4 } || limitedFullyStringRaocrListdone != null)
        {
            using var ra0 = _runtime.CaptureToRectArea();
            using var artifactArea = ra0.Find(RecognitionAssets.Get("AutoFight", "ArtifactArea", ra0)); //Check if it is a copy of the holy relic
            if (artifactArea.IsEmpty())
            {
                if (int.TryParse(_taskParam.SundaySelectedValue, out int sundaySelectedValue))
                {
                    if (sundaySelectedValue > 0)
                    {
                        Logger.LogInformation(limitedFullyStringRaocrListdone != null ? "Automatic Secret Realm: Limited time fully opened Secret Realm reward serial number {sundaySelectedValue}" : "Automatic secret realm: The secret realm reward serial number {sundaySelectedValue} is set on Sunday", sundaySelectedValue);
                        using var abnormalscreenRa = _runtime.CaptureToRectArea();
                        _runtime.GameRegion1080PPosMove(abnormalscreenRa.Width / 4, abnormalscreenRa.Height / 2); //move to left
                        for (var i = 0; i < 100; i++)
                        {
                            InputHub.Foreground.Mouse.VerticalScroll(-1);
                            await _runtime.Delay(10, _ct);
                        }

                        await _runtime.Delay(400, _ct);

                        using var abnormalRa = _runtime.CaptureToRectArea();
                        var ocrList =
                            abnormalRa.FindMulti(RecognitionObject.Ocr(0, 0, abnormalRa.Width * 0.5,
                                abnormalRa.Height));
                        var done = ocrList.LastOrDefault(t =>
                            Regex.IsMatch(t.Text, this.leyLineDisorderLocalizedString));
                        if (done != null)
                        {
                            await _runtime.Delay(300, _ct);

                            switch (sundaySelectedValue)
                            {
                                case 1:
                                    Click1080P(done.X, done.Y - abnormalRa.Height / 5);
                                    break;
                                case 2:
                                    Click1080P(done.X, done.Y - abnormalRa.Height / 10);
                                    break;
                                case 3:
                                    Click1080P(done.X, done.Y);
                                    break;
                                default:
                                    Logger.LogWarning("Invalid sundaySelectedValue value: {sundaySelectedValue}",
                                        sundaySelectedValue);
                                    break;
                            }
                        }
                    }
                    else
                    {
                        Logger.LogInformation(limitedFullyStringRaocrListdone != null ? "Automatic secret realm: the limited-time fully opened secret realm does not set specific secret realm rewards" : "Automatic Secret Realm: There is no specific Secret Realm reward set for Sunday Secret Realm");
                    }
                }
                else
                {
                    Logger.LogWarning(_taskParam.SundaySelectedValue == "" ? "Secret realm reward serial number not set" : "The secret realm reward serial number is set incorrectly, please check the configuration page.");
                }
            }

            await _runtime.Delay(300, _ct);
        }

        // Click Single Challenge Confirmation and wait for the team interface - use the image template matching method, or use the text OCR method to identify the "Single Challenge" until it disappears
        await NewRetry.WaitForElementAppear(_runtime,
            ElementRecognition.Get("PartyBtnChooseView", _runtime.SystemInfo),
            () =>
            {
                using var ra = _runtime.CaptureToRectArea();
                var ra2 = ra.Find(RecognitionAssets.Get("AutoFight", "Confirm", ra));
                if (!ra2.IsEmpty())
                {
                    ra2.Click();
                    ra2.Dispose();
                    Logger.LogInformation("Automatic Secret Realm: Click {Text}", singlePlayerChallengeString);
                }

                using var confirmRectArea2 = ra.Find(RecognitionObject.Ocr(ra.Width * 0.263, ra.Height * 0.32,
                    ra.Width - ra.Width * 0.263 * 2, ra.Height - ra.Height * 0.32 - ra.Height * 0.353));
                if (confirmRectArea2.IsExist() && Regex.IsMatch(confirmRectArea2.Text, retryDomainPromptPattern))
                {
                    Logger.LogWarning("Automatic Secret Realm: Insufficient resin detected prompt: {Text}", confirmRectArea2.Text);
                    throw new SoloTaskAbortException(SoloTaskResult.Skipped(SoloTaskReasons.ResinExhausted, ResinUsageText.Skipped));
                }
            },
            _ct,
            10,
            1000
        );

        // Wait for the team selection interface to appear
        var teamUiFound = await NewRetry.WaitForElementAppear(_runtime,
            ElementRecognition.Get("PartyBtnChooseView", _runtime.SystemInfo),
            () => { Logger.LogInformation("Automatic secret realm: enter {Text}", "Team selection interface"); },
            _ct,
            10,
            1000
        );
        if (!teamUiFound)
        {
            Logger.LogWarning("The team selection interface does not appear, skip team switching.");
        }
        else
        {
            await SwitchParty(_taskParam.PartyName);
        }

        // Click Start Challenge to confirm and wait for the "Start Challenge" text to disappear
        var startFightFound = await NewRetry.WaitForElementDisappear(_runtime,
            GetConfirmRa(startChallengeString),
            screen =>
            {
                screen.Find(RecognitionAssets.Get("AutoFight", "Confirm", screen), ra =>
                {
                    ra.Click();
                    ra.Dispose();
                    Logger.LogInformation("Automatic Secret Realm: Click {Text}", startChallengeString);
                });
            },
            _ct,
            10,
            1000
        );
        if (!startFightFound)
        {
            Logger.LogWarning("The Start Challenge button does not appear or cannot be clicked.");
        }

        // Load
        await _runtime.Delay(1000, _ct);
    }

    private async Task CloseDomainTip()
    {
        //Wait for the secret realm prompt to appear first. If Enter appears directly, it is also a completion condition.
        var domainTipFound = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra = _runtime.CaptureToRectArea();

            var ocrList = ra.FindMulti(RecognitionObject.Ocr(0, ra.Height * 0.2, ra.Width, ra.Height * 0.6));
            var ocrListLeft = ra.Find(RecognitionAssets.Get("AutoFight", "AbnormalIcon", ra));
            return (ocrList.Any(t => t.Text.Contains(leyLineDisorderLocalizedString) ||
                                     t.Text.Contains(clickanywheretocloseLocalizedString))) || ocrListLeft.IsExist();
        }, _ct, 40, 500);
        if (!domainTipFound)
        {
            Logger.LogWarning("The secret realm prompt did not appear or could not be clicked.");
        }

        //Keep clicking until the target text appears in the lower left corner
        var leftBottomFound = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra = _runtime.CaptureToRectArea();
            var ocrList = ra.FindMulti(RecognitionObject.Ocr(0, ra.Height * 0.2, ra.Width, ra.Height * 0.6));
            // Find target text
            var done = ocrList.FirstOrDefault(t =>
                Regex.IsMatch(t.Text, this.leyLineDisorderLocalizedString) ||
                Regex.IsMatch(t.Text, this.clickanywheretocloseLocalizedString));
            if (done != null)
            {
                done.Click();
                done.Dispose();
                Logger.LogInformation("Automatic Secret Realm: Click {Text}", done.Text);
            }

            // Check whether the target text still exists in the lower left corner area. If it disappears, it will continue. If it exists, it will end.
            using var leftBottom = _runtime.CaptureToRectArea();
            var leftBottomOcr = leftBottom.Find(RecognitionAssets.Get("AutoFight", "AbnormalIcon", leftBottom));
            return leftBottomOcr.IsExist();
        }, _ct, 20, 500);
        if (!leftBottomFound)
        {
            //Try randomly clicking the lower right corner
            _runtime.GameRegion1080PPosClick(1515, 892);
            Logger.LogWarning("The secret realm prompt did not appear or could not be clicked.");
        }

        await _runtime.Delay(500, _ct);
    }

    private List<CombatCommand> FindCombatScriptAndSwitchAvatar(CombatScenes combatScenes)
    {
        var combatCommands = _combatScriptBag.FindCombatScript(combatScenes.GetAvatars());
        var avatar = combatScenes.SelectAvatar(combatCommands[0].Name);
        avatar?.SwitchWithoutCts();
        _runtime.Sleep(200);
        return combatCommands;
    }

    /// <summary>
    /// Go to the key and start it
    /// </summary>
    private async Task WalkToPressF()
    {
        if (_ct.IsCancellationRequested)
        {
            return;
        }

        await Task.Run((Action)(() =>
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
            _runtime.Sleep(30, _ct);
            // It seems that the key combination cannot be used directly with postmessage
            if (!_taskParam.WalkToF)
            {
                InputHub.Foreground.SimulateAction(GIActions.SprintKeyboard, KeyType.KeyDown);
            }

            try
            {
                var startTime = DateTime.Now;
                while (!_ct.IsCancellationRequested)
                {
                    using var gameCaptureRegion = _runtime.CaptureToRectArea();
                    var pickAssets = AutoPickAssets.Get(gameCaptureRegion, _allConfig.AutoPickConfig.PickKey);
                    using var fRectArea = gameCaptureRegion.Find(pickAssets.PickRo);
                    if (fRectArea.IsEmpty())
                    {
                        _runtime.Sleep(100, _ct);
                    }
                    else
                    {
                        Logger.LogInformation("Interaction key detected");
                        InputHub.Foreground.Keyboard.KeyPress(pickAssets.PickVk);
                        break;
                    }

                    // If the timeout expires, the entire secret realm will be abandoned directly.
                    if (DateTime.Now - startTime > TimeSpan.FromSeconds(60))
                    {
                        Logger.LogWarning("Automatic secret realm:{Text}", "Timeout when traveling to the target location. If the secret realm name is selected, the secret realm will be retried after teleportation!");
                        Avatar.TpForRecover(_runtime, _allConfig, _ct, new RetryException("Timeout when traveling to the target location. Teleport to the Seven Heavens Statue first, and then try again in the secret realm."));
                    }
                }
            }
            finally
            {
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                _runtime.Sleep(50);
                if (!_taskParam.WalkToF)
                {
                    InputHub.Foreground.SimulateAction(GIActions.SprintKeyboard, KeyType.KeyUp);
                }
            }
        }), _ct);
    }

    private Task StartFight(CombatScenes combatScenes, List<CombatCommand> combatCommands)
    {
        CancellationTokenSource cts = new();
        _ct.Register(cts.Cancel);
        combatScenes.BeforeTask(cts.Token);
        // combat operations
        var combatTask = new Task(() =>
        {
            try
            {
                AutoFightTask.FightStatusFlag = true;
                while (!cts.Token.IsCancellationRequested)
                {
                    // Universal combat strategy
                    foreach (var command in combatCommands)
                    {
                        command.Execute(combatScenes);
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
                AutoFightTask.FightStatusFlag = false;
            }
        }, cts.Token);

        // Game end detection
        var domainEndTask = DomainEndDetectionTask(cts);
        // Auto Consume
        // var autoEatRecoveryHpTask = AutoEatRecoveryHpTask(cts.Token);
        combatTask.Start();
        domainEndTask.Start();
        // autoEatRecoveryHpTask.Start();
        return Task.WhenAll(combatTask, domainEndTask);
    }

    /// <summary>
    /// Automatic combo battle entrance: Combo behavior tree built by Tick background (injected into the creation session, static temporary storage is not read),
    /// The Secret Realm's DomainEndDetectionTask controls the end of the battle through CancellationToken.
    /// </summary>
    private async Task StartComboFight()
    {
        CancellationTokenSource cts = new();
        _ct.Register(cts.Cancel);

        // The tree construction has been completed before WalkToPressF. Here, await the completed tasks and return the results synchronously.
        var comboTreeSession = await _comboBuildTask!;

        // Suppress its own end detection (FightFinishDetectEnabled=false), and the DomainEndDetectionTask of the secret realm controls the end of the battle
        var comboTask = new AutoComboRunTask(_runtime, _allConfig, comboTreeSession);
        var comboParam = new AutoFightParam { FightFinishDetectEnabled = false };

        var domainEndTask = DomainEndDetectionTask(cts);

        var combatTask = Task.Run(async () =>
        {
            try
            {
                // Combined calls use RunAsync, retaining the semantics of subtask exception propagation outwards
                var result = await comboTask.RunAsync(comboParam, cts.Token);
                if (result.Kind == SoloTaskResultKind.Failed)
                {
                    Logger.LogWarning("Automatic combo combat mission failed: {Msg}", result.Message);
                }
            }
            catch (RetryException)
            {
                // The resurrection/recovery signal must be passed back to the retry loop of RunAsync, and the secret realm will be retried after resurrection.
                await cts.CancelAsync();
                throw;
            }
            catch (OperationCanceledException)
            {
                // The battle is canceled after the game is over and the normal process is
            }
            catch (Exception e)
            {
                Logger.LogWarning("Automatic combo combat mission exception: {Msg}", e.Message);
            }
        }, cts.Token);

        domainEndTask.Start();
        await Task.WhenAll(combatTask, domainEndTask);
    }

    /// <summary>
    /// JSON/keyboard and mouse strategy combat entrance: delegate it to AutoFightEntryTask to suppress its own end detection and pickup logic.
    /// The Secret Realm's DomainEndDetectionTask controls the end of the battle through CancellationToken.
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

        var jsonTask = new AutoFightEntryTask(_runtime, _allConfig);

        var domainEndTask = DomainEndDetectionTask(cts);

        var combatTask = Task.Run(async () =>
        {
            try
            {
                // Combined calls use RunAsync, retaining the semantics of subtask exception propagation outwards
                var result = await jsonTask.RunAsync(jsonParam, cts.Token);
                if (result.Kind == SoloTaskResultKind.Failed)
                {
                    Logger.LogWarning("JSON/键鼠战斗任务失败：{Msg}", result.Message);
                }
            }
            catch (RetryException)
            {
                // The resurrection/recovery signal must be passed back to the retry loop of RunAsync, and the secret realm will be retried after resurrection.
                await cts.CancelAsync();
                throw;
            }
            catch (OperationCanceledException)
            {
                // The battle is canceled after the game is over and the normal process is
            }
            catch (Exception e)
            {
                Logger.LogWarning("JSON/键鼠战斗任务异常：{Msg}", e.Message);
            }
        }, cts.Token);

        domainEndTask.Start();
        await Task.WhenAll(combatTask, domainEndTask);
    }

    private void EndFightWait()
    {
        if (_ct.IsCancellationRequested)
        {
            return;
        }

        // The post-war wait in this run parameter will be used, and the values ​​of other pages cannot be re-read.
        var s = _taskParam.FightEndDelay;
        if (s > 0)
        {
            Logger.LogInformation("Wait {Second} seconds after the battle ends", s);
            _runtime.Sleep((int)(s * 1000), _ct);
        }
    }

    /// <summary>
    /// Game end detection
    /// </summary>
    private Task DomainEndDetectionTask(CancellationTokenSource cts)
    {
        return new Task(async () =>
        {
            try
            {
                while (!_ct.IsCancellationRequested)
                {
                    if (IsDomainEnd())
                    {
                        await cts.CancelAsync();
                        break;
                    }

                    await _runtime.Delay(1000, cts.Token);
                }
            }
            catch
            {
            }
        }, cts.Token);
    }

    private bool IsDomainEnd()
    {
        using var ra = _runtime.CaptureToRectArea();

        var fightAssets = AutoFightAssets.Get(ra);
        var endTipsRect = ra.DeriveCrop(fightAssets.EndTipsUpperRect);
        var text = OcrFactory.Paddle.Ocr(endTipsRect.SrcMat);
        if (Regex.IsMatch(text, this.challengeCompletedLocalizedString))
        {
            Logger.LogInformation("The secret realm end prompt is detected (challenge completed), and the secret realm is ended.");
            return true;
        }

        endTipsRect = ra.DeriveCrop(fightAssets.EndTipsRect);
        text = OcrFactory.Paddle.Ocr(endTipsRect.SrcMat);
        if (Regex.IsMatch(text, this.autoLeavingLocalizedString))
        {
            Logger.LogInformation("The secret realm end prompt is detected (automatically exits after xxx seconds), ending the secret realm");
            return true;
        }

        return false;
    }

    private Task AutoEatRecoveryHpTask(CancellationToken ct)
    {
        return new Task(async () =>
        {
            if (!_taskParam.AutoEat)
            {
                return;
            }

            if (!IsTakeFood())
            {
                Logger.LogInformation("Not equipped with “{Tool}”, the red blood automatic medication function is not enabled", "Portable nutrition bag");
                return;
            }

            try
            {
                while (!_ct.IsCancellationRequested)
                {
                    using var capture = _runtime.CaptureToRectArea();
                    if (Bv.CurrentAvatarIsLowHp(capture))
                    {
                        // Simulate key "Z"
                        InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                        Logger.LogInformation("Red blood is detected, press Z to take medicine");
                        // TODO I will keep eating when I am full
                    }

                    await _runtime.Delay(500, ct);
                }
            }
            catch (Exception e)
            {
                Logger.LogDebug(e, "Abnormality occurred during red blood automatic medication detection");
            }
        }, ct);
    }

    private bool IsTakeFood()
    {
        // Get image
        using var ra = _runtime.CaptureToRectArea();
        // Identify whether there are numbers under the prop icon
        var s = _runtime.SystemInfo.AssetScale;
        var countArea = ra.DeriveCrop(1800 * s, 845 * s, 40 * s, 20 * s);
        var count = OcrFactory.Paddle.OcrWithoutDetector(countArea.CacheGreyMat);
        return int.TryParse(count, out _);
    }

    /// <summary>
    /// Rotate the camera to look for petrified ancient trees
    /// </summary>
    private Task FindPetrifiedTree()
    {
        CancellationTokenSource treeCts = new();
        _ct.Register(treeCts.Cancel);
        // Middle click to return to normal view
        InputHub.Foreground.Mouse.MiddleButtonClick();
        _runtime.Sleep(900, _ct);

        // Move left and right until the petrified ancient tree is in the center of the screen.
        var moveAvatarTask = MoveAvatarHorizontallyTask(treeCts);

        // Lock the east direction perspective thread
        var lockCameraToEastTask = LockCameraToEastTask(treeCts, moveAvatarTask);
        lockCameraToEastTask.Start();
        return Task.WhenAll(moveAvatarTask, lockCameraToEastTask);
    }

    private Task MoveAvatarHorizontallyTask(CancellationTokenSource treeCts)
    {
        return new Task(() =>
        {
            var keyConfig = _allConfig.KeyBindingsConfig;
            var moveLeftKey = keyConfig.MoveLeft.ToVK();
            var moveRightKey = keyConfig.MoveRight.ToVK();
            var moveForwardKey = keyConfig.MoveForward.ToVK();
            var captureArea = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
            var middleX = captureArea.Width / 2;
            var leftKeyDown = false;
            var rightKeyDown = false;
            var noDetectCount = 0;
            var prevKey = moveLeftKey;
            var backwardsAndForwardsCount = 0;
            while (!_ct.IsCancellationRequested)
            {
                using var capture = _runtime.CaptureToRectArea();
                var treeRect = DetectTree(capture);
                if (treeRect != default)
                {
                    var treeMiddleX = treeRect.X + treeRect.Width / 2;
                    if (treeRect.X + treeRect.Width < middleX && !_taskParam.ShortMovement)
                    {
                        backwardsAndForwardsCount = 0;
                        // The tree is on the left. Go left
                        Debug.WriteLine($"The tree is on the left. Go left {treeMiddleX} {middleX}");
                        if (rightKeyDown)
                        {
                            // Release the D key first
                            InputHub.Foreground.Keyboard.KeyUp(moveRightKey);
                            rightKeyDown = false;
                        }

                        if (!leftKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyDown(moveLeftKey);
                            leftKeyDown = true;
                        }
                    }
                    else if (treeRect.X > middleX && !_taskParam.ShortMovement)
                    {
                        backwardsAndForwardsCount = 0;
                        // The tree is on the right. Go right
                        Debug.WriteLine($"The tree is on the right. Go right {treeMiddleX} {middleX}");
                        if (leftKeyDown)
                        {
                            // Release the A key first
                            InputHub.Foreground.Keyboard.KeyUp(moveLeftKey);
                            leftKeyDown = false;
                        }

                        if (!rightKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyDown(moveRightKey);
                            rightKeyDown = true;
                        }
                    }
                    else
                    {
                        // The tree is in the middle. Release all keys.
                        if (rightKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyUp(moveRightKey);
                            prevKey = moveRightKey;
                            rightKeyDown = false;
                        }

                        if (leftKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyUp(moveLeftKey);
                            prevKey = moveLeftKey;
                            leftKeyDown = false;
                        }

                        // Use small steps to move after releasing the button
                        if (treeMiddleX < middleX)
                        {
                            if (prevKey == moveRightKey)
                            {
                                backwardsAndForwardsCount++;
                            }

                            InputHub.Foreground.Keyboard.KeyDown(moveLeftKey);
                            _runtime.Sleep(60);
                            InputHub.Foreground.Keyboard.KeyUp(moveLeftKey);
                            prevKey = moveLeftKey;
                        }
                        else if (treeMiddleX > middleX)
                        {
                            if (prevKey == moveLeftKey)
                            {
                                backwardsAndForwardsCount++;
                            }

                            InputHub.Foreground.Keyboard.KeyDown(moveRightKey);
                            _runtime.Sleep(60);
                            InputHub.Foreground.Keyboard.KeyUp(moveRightKey);
                            prevKey = moveRightKey;
                        }
                        else
                        {
                            InputHub.Foreground.Keyboard.KeyDown(moveForwardKey);
                            _runtime.Sleep(60);
                            InputHub.Foreground.Keyboard.KeyUp(moveForwardKey);
                            _runtime.Sleep(500, _ct);
                            treeCts.Cancel();
                            break;
                        }
                    }
                }
                else
                {
                    backwardsAndForwardsCount = 0;
                    // Patrol left and right
                    noDetectCount++;
                    if (noDetectCount > 40)
                    {
                        if (leftKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyUp(moveLeftKey);
                            leftKeyDown = false;
                        }

                        if (!rightKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyDown(moveRightKey);
                            rightKeyDown = true;
                        }
                    }
                    else
                    {
                        if (rightKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyUp(moveRightKey);
                            rightKeyDown = false;
                        }

                        if (!leftKeyDown)
                        {
                            InputHub.Foreground.Keyboard.KeyDown(moveLeftKey);
                            leftKeyDown = true;
                        }
                    }
                }

                if (backwardsAndForwardsCount >= _taskParam.LeftRightMoveTimes)
                {
                    // Moving left and right 5 times means you are already at the center of the tree.
                    InputHub.Foreground.Keyboard.KeyDown(moveForwardKey);
                    _runtime.Sleep(60);
                    InputHub.Foreground.Keyboard.KeyUp(moveForwardKey);
                    _runtime.Sleep(500, _ct);
                    treeCts.Cancel();
                    break;
                }

                _runtime.Sleep(60, _ct);
            }

            _runtime.MaskWindowDrawingBoard.ClearAll();
        });
    }

    private Rect DetectTree(ImageRegion region)
    {
        var result = _predictor.Predictor.Detect(region.CacheImage);
        var list = new List<MaskWindowDrawingShape>();
        foreach (var box in result)
        {
            var rect = new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height);
            list.Add(region.ToMaskWindowDrawingRect(rect));
        }

        region.DrawingBoard.Set("TreeBox", list);

        if (list.Count > 0)
        {
            var box = result[0];
            return new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height);
        }

        return default;
    }

    private Task LockCameraToEastTask(CancellationTokenSource cts, Task moveAvatarTask)
    {
        return new Task(() =>
        {
            var continuousCount = 0; // Number of consecutive eastward directions
            var started = false;
            while (!cts.Token.IsCancellationRequested)
            {
                using var captureRegion = _runtime.CaptureToRectArea();
                var angle = CameraOrientation.Compute(captureRegion.SrcMat);
                CameraOrientation.DrawDirection(captureRegion, angle);
                if (angle is >= 356 or <= 4)
                {
                    // Counted as aligned
                    continuousCount++;
                    // 360 degree eastward perspective
                    if (continuousCount > 5)
                    {
                        if (!started && moveAvatarTask.Status != TaskStatus.Running)
                        {
                            started = true;
                            moveAvatarTask.Start();
                        }
                    }
                }
                else
                {
                    continuousCount = 0;
                }

                if (angle <= 180)
                {
                    // Shift perspective left
                    var moveAngle = (int)Math.Round(angle);
                    if (moveAngle > 2)
                    {
                        moveAngle *= 2;
                    }

                    InputHub.Foreground.Mouse.MoveMouseBy(-moveAngle, 0);
                }
                else if (angle is > 180 and < 360)
                {
                    // Shift perspective right
                    var moveAngle = 360 - (int)Math.Round(angle);
                    if (moveAngle > 2)
                    {
                        moveAngle *= 2;
                    }

                    InputHub.Foreground.Mouse.MoveMouseBy(moveAngle, 0);
                }

                _runtime.Sleep(100, _ct);
            }

            Logger.LogInformation("Lock east direction perspective thread ends");
            _runtime.MaskWindowDrawingBoard.ClearAll();
        });
    }

    /// <summary>
    /// Claim Rewards
    /// </summary>
    private async Task<bool> GettingTreasure()
    {
        _guideRoundResin = 0;
        _guideRoundRewards = null;
        bool isLastTurn = false;
        // Wait for the window to pop up
        await _runtime.Delay(300, _ct);

        // 1. OCR until the confirmation pop-up box pops up
        bool chooseResinPrompt = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra = _runtime.CaptureToRectArea();
            var regionList = ra.FindMulti(RecognitionObject.Ocr(ra.Width * 0.25, ra.Height * 0.2, ra.Width * 0.5, ra.Height * 0.6));
            var res = regionList.FirstOrDefault(t => Regex.IsMatch(t.Text, petrifiedTreeString));
            if (res != null)
            {
                // Solve the problem that the Water Dragon King does not release the left button after pressing it, and then there is no response after subsequent clicks and presses. Click on the interface
                res.Click();
                return true;
            }

            return false;
        }, _ct, 10, 500);
        Debug.WriteLine("Recognize the select resin page");
        await _runtime.Delay(800, _ct);

        // OCR again and a pop-up box will pop up to confirm whether there is original resin.
        using var ra2 = _runtime.CaptureToRectArea();
        var textListInPrompt = ra2.FindMulti(RecognitionObject.Ocr(ra2.Width * 0.25, ra2.Height * 0.2, ra2.Width * 0.5, ra2.Height * 0.6));
        var shortage = textListInPrompt.Any(t => Regex.IsMatch(t.Text, insufficientCountString, RegexOptions.IgnoreCase)
            || Regex.IsMatch(t.Text, replenishResinString, RegexOptions.IgnoreCase));
        if (chooseResinPrompt)
        {
            using var capture = _runtime.CaptureToRectArea();
            var regions = capture.FindMulti(RecognitionObject.Ocr(capture.Width * 0.25, capture.Height * 0.2, capture.Width * 0.5, capture.Height * 0.6));
            var offered = ResinRewardPrompt.DetectOffered(regions, capture.Width / 2d, _taskParam.GameCultureInfo);
            var candidates = _selector.Candidates(offered);
            if (candidates.Count == 0)
            {
                // "Replenish original resin" only means that the original resin is insufficient; other rows will continue to be filtered by the selector while there are still use buttons.
                _stopReason = ResinExecutionRules.NoCandidateReason(offered, shortage);
                await ExitDomain();
                return false;
            }

            ResinStatus? status = null;
            try
            {
                status = ResinStatus.RecogniseFromRegion(capture, _runtime.SystemInfo, OcrFactory.Paddle);
                status.Print(Logger);
            }
            catch (Exception e) when (e is not OperationCanceledException and not NormalEndException)
            {
                Logger.LogWarning("Automatic Secret Realm: Failed to identify the top bar resin, unable to predict the last round, will continue: {Reason}", e.Message);
            }

            var claimed = false;
            if (_guidePlanning && _guideActivePlan != null && _taskParam.ResinUsage.Mode != ResinUsageMode.PerType)
            {
                // Cultivation plan: When the cultivation is exhausted or a specified number of times, select the resin and original grades from the candidates according to the remaining needs; when the inventory in the top column is not recognized, it cannot be planned and collection will be stopped.
                var used = status == null ? null : await UseTrainingGuideResin(candidates, status);
                if (used is { } claim)
                {
                    _selector.RecordClaim(claim.Kind, claim.OriginalSpent);
                    isLastTurn = ResinExecutionRules.IsLastRound(_taskParam.ResinUsage, _selector,
                        status!.OriginalResinCount, status.CondensedResinCount, claim.Kind, claim.OriginalSpent);
                    claimed = true;
                }
            }
            else
            {
                foreach (var kind in candidates)
                {
                    if (kind == ResinKind.Original && _taskParam.ResinUsage.OriginalTier != OriginalResinTier.Default)
                    {
                        var tier = _taskParam.ResinUsage.OriginalTier;
                        var switched = ResinRewardPrompt.SwitchOriginalTier(_runtime,
                            tier == OriginalResinTier.Only20 ? 20 : 40, Logger, "Auto Domain", _ct);
                        if (!switched && (tier == OriginalResinTier.Only20
                            || !ResinRewardPrompt.SwitchOriginalTier(_runtime, 20, Logger, "Auto Domain", _ct))) continue;
                        using var fresh = _runtime.CaptureToRectArea();
                        regions = fresh.FindMulti(RecognitionObject.Ocr(fresh.Width * 0.25, fresh.Height * 0.2, fresh.Width * 0.5, fresh.Height * 0.6));
                    }

                    // The training plan will be deducted from the budget based on actual consumption. The original gear must be uniquely confirmed and cannot be booked according to the default 20.
                    if (_guidePlanning && kind == ResinKind.Original && ReadGuideOriginalCost(regions) == null)
                        throw new InvalidOperationException("The original resin consumption level has not been confirmed and collection has been stopped.");
                    var (success, originalSpent) = ResinRewardPrompt.PressUseResin(_runtime, regions, kind,
                        Logger, "Auto Domain", _ct, _taskParam.GameCultureInfo);
                    if (!success) continue;
                    _selector.RecordClaim(kind, originalSpent);
                    // Condensed, Momentary, and Fragile Resin are calculated into the culture budget at a rate of 60 units each time
                    if (_guidePlanning) _guideRoundResin = kind == ResinKind.Original ? originalSpent : 60;
                    isLastTurn = ResinExecutionRules.IsLastRound(_taskParam.ResinUsage, _selector,
                        status?.OriginalResinCount, status?.CondensedResinCount, kind, originalSpent);
                    claimed = true;
                    break;
                }
            }
            if (!claimed)
            {
                _stopReason = ResinStopReason.NoUsableOption;
                await ExitDomain();
                return false;
            }
        }
        else
        {
            // If there is no prompt to select resin, it means there is only original resin; keep the old process and press 20 when the actual consumption cannot be identified.
            if (shortage)
            {
                _stopReason = ResinStopReason.ResinExhausted;
                await ExitDomain();
                return false;
            }
            var originalSpent = ResinRewardPrompt.GetResinNum(new Region { Text = string.Concat(textListInPrompt.Select(r => r.Text)) },
                ResinKind.Original, Logger, "Auto Domain");
            _selector.RecordClaim(ResinKind.Original, originalSpent);
            isLastTurn = _selector.IsTargetReached;
        }
        if (isLastTurn)
            _stopReason = _selector.IsTargetReached ? ResinStopReason.TargetReached : ResinStopReason.ResinExhausted;

        _runtime.Sleep(1000, _ct);
        var rewards = await TryRecognizeRewardResult();
        DomainNotificationData.CreateSuccess(NotificationEvent.DomainReward, "Automatic secret realm reward collection", rewards).Send();
        // When the cultivation plan switches the entrance or reaches the upper limit of the number of rounds, exit after this round; when the resin reason is not over, the end reason is recorded according to the target completion.
        if (_guidePlanning && UpdateGuideAfterReward(isLastTurn))
        {
            if (!isLastTurn) _stopReason = ResinStopReason.TargetReached;
            isLastTurn = true;
        }

        if (_taskParam.TargetItems.Count > 0 && _itemStopReached)
        {
            Logger.LogInformation("Automatic Secret Realm: All material goals have been achieved, and this round will end after receiving the prize.");
            isLastTurn = true;
            // When the material target is achieved, settlement will be based on target completion and will not be regarded as insufficient resin.
            _stopReason = ResinStopReason.TargetReached;
            // After the material goal is achieved, the cultivation entrance or alternative secret realm will no longer be switched.
            if (_guidePlanning) _guideNextAction = GuideNextAction.Stop;
        }

        for (var i = 0; i < 30; i++)
        {
            using var ra = _runtime.CaptureToRectArea();
            if (_guidePlanning && isLastTurn)
            {
                using var plannedExit = ra.Find(RecognitionAssets.Get("AutoFight", "Exit", ra));
                if (plannedExit.IsExist())
                {
                    plannedExit.Click();
                    return false;
                }
            }
            // Prioritize click to continue
            using var confirmRectArea = ra.Find(RecognitionAssets.Get("AutoFight", "Confirm", ra));
            if (!confirmRectArea.IsEmpty())
            {
                if (isLastTurn)
                {
                    // Last round exit
                    using var exitRectArea = ra.Find(RecognitionAssets.Get("AutoFight", "Exit", ra));
                    if (!exitRectArea.IsEmpty())
                    {
                        exitRectArea.Click();
                        return false;
                    }
                }
                else
                {
                    if (!chooseResinPrompt)
                    {
                        // If there is no pop-up box in front of TODO, it means that there is only original resin. You need to identify the upper right corner again to confirm the remaining resin. If there is no remaining, exit directly.
                    }

                    // Have the energy to continue
                    confirmRectArea.Click();
                    await _runtime.Delay(60, _ct); // double click
                    confirmRectArea.Click();

                    if (!chooseResinPrompt)
                    {
                        // I'm really out of resin. Any tips?
                        await _runtime.Delay(900, _ct);
                        using var noResinPromptCapture = _runtime.CaptureToRectArea();
                        var textListInNoResinPrompt = noResinPromptCapture.FindMulti(RecognitionObject.Ocr(ra2.Width * 0.25, ra2.Height * 0.2, ra2.Width * 0.5, ra2.Height * 0.6));
                        if (textListInNoResinPrompt.Any(t => Regex.IsMatch(t.Text, retryDomainPromptPattern)))
                        {
                            var cancelBtn = textListInNoResinPrompt.FirstOrDefault(t => Regex.IsMatch(t.Text, cancelButtonString));
                            if (cancelBtn != null)
                            {
                                _stopReason = ResinStopReason.ResinExhausted;
                                cancelBtn.Click();
                                return false;
                            }
                        }
                    }

                    return true;
                }
            }

            _runtime.Sleep(300, _ct);
        }

        // Early termination due to business reasons: carries failure result, inherits NormalEndException, and the "normal end" semantics of the old entry remain unchanged
        throw new SoloTaskAbortException(SoloTaskResult.Failed(DomainEndNotDetectedReason, "The end of the secret realm is not detected. It may be that the backpack is full."));
    }

    /// <summary>
    /// Rewards for this round are identified and included in the cumulative total. Returns null when recognition is not enabled, the result page is not ready, or recognition fails, and cancellation and normal end exceptions continue to be thrown upward.
    /// </summary>
    /// <returns>Reward for this round; the recognition result may be an empty dictionary, or null when the recognition is not completed. </returns>
    private async Task<Dictionary<string, int>?> TryRecognizeRewardResult()
    {
        // Only the training plan needs to be identified but is skipped if the current resolution does not support it; regular reward identification and material targets are still identified according to the original logic.
        if (!_taskParam.ShouldRecognizeRewards() || (_guideRewardResolutionUnsupported
                && !_taskParam.RewardRecognitionEnabled && _taskParam.TargetItems.Count == 0))
        {
            return null;
        }

        try
        {
            if (!await WaitForRewardResultReady())
            {
                Logger.LogWarning("Automatic Secret Realm: No exit button is detected on the reward results page, and this round of reward recognition has been skipped");
                return null;
            }

            // Use multi-page recognition (automatically detect whether pages need to be turned)
            Logger.LogInformation("Automatic Secret Realm: Start Reward Identification");
            // The training plan updates the inventory based on the rewards, and the quantity is required to be reliable; it can be ignored when the general reward quantity fails.
            var useRewardsForPlanning = _guidePlanning && GuideRewardRecognitionEnabled;
            var rewards = RewardResultRecognizer.Instance.RecognizeMultiPage(_runtime,
                requireReliableCounts: useRewardsForPlanning,
                allowUnreliableCount: useRewardsForPlanning ? TrainingGuideRewardPolicy.IsCommonReward : null);
            if (useRewardsForPlanning)
                _guideRoundRewards = new Dictionary<string, int>(rewards);

            if (rewards.Count == 0)
            {
                Logger.LogWarning("Automatic Secret Realm: The reward identification result of this round is empty");
                return rewards;
            }

            RewardResultRecognizer.MergeIntoSummary(_rewardSummary, rewards);
            Logger.LogInformation("Automatic Secret Realm: Reward identification result of this round {Rewards}",
                string.Join(", ", rewards.Select(r => $"{r.Key} x{r.Value}")));

            if (_taskParam.TargetItems.Count > 0)
            {
                var progress = TargetItemCatalog.Instance.CalculateDomain(_taskParam.TargetItems, _rewardSummary);
                _itemStopReached = progress.AllSatisfied;
                Logger.LogInformation("Automatic Secret Realm: Material Target Progress {Progress}",
                    string.Join("，", progress.Targets.Select(x => $"{x.ItemName} {x.CountedCount}/{x.TargetCount}")));
            }

            return rewards;
        }
        catch (Exception e) when (e is not OperationCanceledException and not NormalEndException)
        {
            Logger.LogWarning(e, "Automatic Secret Realm: Reward identification failed, this round of reward summary has been skipped");
        }

        return null;
    }

    private async Task<bool> WaitForRewardResultReady()
    {
        for (var i = 0; i < 20; i++)
        {
            using var capture = _runtime.CaptureToRectArea();
            using var exitRegion = capture.Find(RecognitionAssets.Get("AutoFight", "Exit", capture));
            if (exitRegion.IsExist())
            {
                return true;
            }
            await _runtime.Delay(300, _ct);
        }
        return false;
    }

    private async Task ExitDomain()
    {
        InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
        await _runtime.Delay(500, _ct);
        InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
        await _runtime.Delay(800, _ct);
        using var capture = _runtime.CaptureToRectArea();
        Bv.ClickBlackConfirmButton(capture);
    }

    private async Task ArtifactSalvage()
    {
        if (!_taskParam.AutoArtifactSalvage)
        {
            return;
        }

        if (!int.TryParse(_taskParam.MaxArtifactStar, out var star))
        {
            star = 4;
        }

        await new AutoArtifactSalvageTask(_runtime).RunAsync(new AutoArtifactSalvageTaskParam(star, javaScript: null, artifactSetFilter: null, maxNumToCheck: null, recognitionFailurePolicy: null), _ct);
    }
}
