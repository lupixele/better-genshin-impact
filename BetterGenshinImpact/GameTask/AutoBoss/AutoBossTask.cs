using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Notification;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;

namespace BetterGenshinImpact.GameTask.AutoBoss;

/// <summary>
/// Automatic boss crusade independent mission, responsible for going to the boss according to configuration, executing combat strategies, receiving the Flower of Conquest reward, and handling relocation.
/// </summary>
[SoloTaskInfo(TaskId, "Auto Boss Hunt", Group = "Resin and Fighting", Order = 220)]
[SoloTaskSettingsView(typeof(AutoBossSettingsView), typeof(AutoBossSettingsViewModel))]
public class AutoBossTask : ISoloTask<AutoBossParam, ResinClaimData>
{
    /// <summary>The resin usage methods, types, gears and default settings supported by this task. </summary>
    public static ResinUsageCapability ResinCapability => ResinCapabilities.Boss;

    /// <summary>
    /// Task stability indicator.
    /// </summary>
    public const string TaskId = "auto_boss";

    /// <summary>
    /// The task name used in logs and notifications.
    /// </summary>
    private const string TaskName = "Auto Boss Hunt";

    private readonly ILogger<AutoBossTask> _logger = App.GetLogger<AutoBossTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The task parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private AutoBossParam _taskParam = null!;

    /// <summary>
    /// The actual combat strategy path after analysis is assigned in <see cref="Initialize"/>
    /// </summary>
    private string _combatStrategyPath = string.Empty;

    /// <summary>
    /// TXT combat strategy parsing result; null when using JSON/keyboard and mouse strategy
    /// </summary>
    private CombatScriptBag? _combatScriptBag;

    /// <summary>
    /// JSON/keyboard and mouse policy path executed by the unified portal; null for text policy
    /// </summary>
    private string? _entryCombatStrategyPath;
    private readonly ReturnMainUiTask _returnMainUiTask;
    private readonly Dictionary<string, int> _rewardSummary = new();
    private SwitchPartyTask? _switchPartyTask;
    private CancellationToken _ct;
    /// <summary>Unified accounting for the leader’s prize collection and pre-war replenishment. Only the original records of prize collection are recorded. </summary>
    private ResinClaimSelector _selector = null!;
    /// <summary>The reason for this end is divided into insufficient pre-war, insufficient reward and no use options found. </summary>
    private ResinStopReason _stopReason;
    /// <summary>Whether the boss battle has started or not. If the first pre-check is insufficient, it will be skipped. </summary>
    private bool _hasBattled;

    /// <summary>Whether all material targets have been achieved. </summary>
    private bool _itemStopReached;

    private static readonly TimeSpan OriginalResinRecoveryInterval = TimeSpan.FromMinutes(8);
    private const int MaxQuickUseQuantity = 20;

    private string PathingAssetFolder => Global.Absolute(@"GameTask\AutoBoss\Assets\Pathing");

    /// <summary>
    /// The material scaling ratio of this running environment
    /// </summary>
    private double AssetScale => _runtime.SystemInfo.AssetScale;

    /// <summary>
    /// Load AutoBoss materials according to the screen size of this running environment
    /// </summary>
    /// <param name="objectName">Material name</param>
    private RecognitionObject LoadRecognitionObject(string objectName)
    {
        return LoadRecognitionObject("AutoBoss", objectName);
    }

    /// <summary>
    /// Load materials with specified functions according to the screen size of this running environment
    /// </summary>
    /// <param name="taskName">The function to which the material belongs</param>
    /// <param name="objectName">Material name</param>
    private RecognitionObject LoadRecognitionObject(string taskName, string objectName)
    {
        var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        return RecognitionAssets.Get(taskName, objectName, captureRect.Width, captureRect.Height);
    }

    /// <summary>
    /// Build a locator to determine whether a large map has been opened
    /// </summary>
    /// <param name="page">Current visual positioning page</param>
    private BvLocator[] BuildBigMapLocators(BvPage page)
    {
        return
        [
            page.Locator(LoadRecognitionObject("QuickTeleport", "MapScaleButton")),
            page.Locator(LoadRecognitionObject("QuickTeleport", "MapSettingsButton"))
        ];
    }

    private sealed record OriginalResinInfo(int Count, int Limit);

    /// <summary>Additional options before the boss battle; categories are used for consumption accounting, and the template and panel process follow the original implementation. </summary>
    private sealed record SupplementalResinOption(ResinKind Kind, string Name, RecognitionObject Template);

    /// <summary>
    /// Create automated boss quests. Business parameters are passed in <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="config">Configure root. </param>
    public AutoBossTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    /// <summary>
    /// Run automatic boss crusade tasks, including parameter verification, resolution verification, death retry and final input state release.
    /// A failure result is returned when the parameters are invalid or the strategy does not exist; an unconfirmed result is returned with a reward summary when the process ends normally; an OperationCanceledException is thrown when cancelled.
    /// </summary>
    /// <param name="param">Automatic boss crusade parameters, including boss, team, battle strategy, number of crusade and resin replenishment switch. </param>
    /// <param name="ct">Task cancellation token. </param>
    /// <returns>Task results, the data is a summary of the rewards identified this time. </returns>
    public async Task<SoloTaskResult<ResinClaimData>> RunAsync(AutoBossParam param, CancellationToken ct)
    {
        _taskParam = param;
        _ct = ct;
        _rewardSummary.Clear();
        _itemStopReached = false;
        if (param.ResinUsage.Validate(ResinCapability) is { } problem)
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, problem);
        _selector = new ResinClaimSelector(param.ResinUsage, ResinCapability);
        _stopReason = ResinStopReason.NoUsableOption;
        _hasBattled = false;

        // 1. Business parameter verification, foreseeable parameter problems will directly return failure results
        var failure = ValidateParam(param, _runtime) ?? Initialize(param);
        if (failure != null)
        {
            _logger.LogError("{Name}：{Msg}", TaskName, failure.Message);
            return failure;
        }

        if (_taskParam.TargetItems.Count > 0)
        {
            _logger.LogInformation("{Name}: Material target {Targets}, end early after reaching it", TaskName,
                string.Join("，", _taskParam.TargetItems.Select(x => $"{x.ItemName}×{x.TargetCount}")));
        }

        // 2. Running environment verification: route resources and resolution
        ValidateRouteFiles();
        LogScreenResolution();

        Notify.Event("AutoBoss").Success($"{TaskName}Start");
        try
        {
            var retryCount = 0;
            while (true)
            {
                try
                {
                    await RunBossLoop();
                    break;
                }
                catch (RetryException e) when (retryCount < _taskParam.ReviveRetryCount)
                {
                    retryCount++;
                    _logger.LogWarning("{Name}：第 {Retry}/{MaxRetry} 次重试当前首领讨伐，原因：{Reason}", TaskName, retryCount, _taskParam.ReviveRetryCount, e.Message);
                    await _runtime.Delay(2000, _ct);
                }
                catch (RetryException e)
                {
                    _logger.LogWarning("{Name}: The number of retries after the character dies has reached the upper limit {MaxRetry}, and the mission is ended. Reason: {Reason}", TaskName, _taskParam.ReviveRetryCount, e.Message);
                    throw;
                }
            }
        }
        finally
        {
            InputHub.ReleaseAll();
            InputHub.Foreground.Mouse.LeftButtonUp();
            Notify.Event("AutoBoss").Success($"{TaskName}End");
        }

        // If either the number of expeditions or the material goal is achieved, it will be settled as goal completion and success will be returned; if the game ends early due to insufficient resin, it will be returned as unconfirmed, with a summary of rewards.
        return ResinClaimResults.Complete(_selector,
            _selector.IsTargetReached || _itemStopReached ? ResinStopReason.TargetReached : _stopReason,
            "The process of defeating the leader has ended", _hasBattled, RewardSummary.From(_rewardSummary), _itemStopReached);
    }

    /// <summary>
    /// Parse the combat strategy according to this parameter: if it is empty, generate the path according to the strategy name; if it is not an existing path, use <see cref="CombatStrategyResolver"/> to parse.
    /// </summary>
    /// <param name="param">Task parameters for this run. </param>
    /// <returns> Returns a failure result when the strategy does not exist or is not supported; returns null if successful. </returns>
    private SoloTaskResult? Initialize(AutoBossParam param)
    {
        _combatScriptBag = null;
        _entryCombatStrategyPath = null;

        // 1. When the policy path is not set, it is generated by the policy name (consistent with the behavior of the original constructor)
        if (string.IsNullOrWhiteSpace(param.CombatStrategyPath))
        {
            param.SetCombatStrategyPath(param.StrategyName);
        }

        // 2. If the path is not an existing one (for example, the task plan saves the policy name), parse it first.
        var strategy = CombatStrategyResolver.Parse(param.CombatStrategyPath);
        if (!strategy.Exists)
            return SoloTaskResult.Failed(SoloTaskReasons.StrategyNotFound, $"Battle strategy does not exist: {param.CombatStrategyPath}");
        var strategyPath = strategy.Path;

        // There is no corresponding file for the automatic combo strategy, and the boss crusade is not supported.
        if (strategy.Kind == CombatStrategyKind.Combo)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Automatic boss crusades do not support automatic combo strategies.");
        }

        _combatStrategyPath = strategyPath;

        // 3. Select the battle engine according to the strategy type: unified entrance (JSON, keyboard and mouse)/TXT
        if (strategy.Kind is not (CombatStrategyKind.Txt or CombatStrategyKind.AutoSelect))
        {
            _entryCombatStrategyPath = strategyPath;
            _logger.LogInformation("Automated boss crusade: Execute your chosen strategy using a unified battle portal");
        }
        else
        {
            _combatScriptBag = CombatScriptParser.ReadAndParse(strategyPath);
        }

        return null;
    }

    /// <summary>
    /// Perform a complete crusade cycle: prepare the environment, go to the boss, fight, find the reward, collect the reward and decide whether to continue to the next round.
    /// </summary>
    private async Task RunBossLoop()
    {
        // 1.Switch teams
        await Prepare();
        
        var shouldNavigateToBoss = true;
        //2. Determine whether to continue based on the remaining number of times
        while (ShouldContinueBeforeRound())
        {
            _ct.ThrowIfCancellationRequested();
            _logger.LogInformation("{Name}: Start the {Round} crusade {Boss}", TaskName, _selector.ClaimCount + 1, _taskParam.BossName);
            
            //3. Exit if there is insufficient resin.
            if (!await EnsureResinBeforeRound())
            {
                _stopReason = ResinStopReason.ResinExhausted;
                _logger.LogInformation("{Name}: The original resin is insufficient or the replenishment fails, the mission ends.", TaskName);
                break;
            }
            
            //4. For the first crusade or returning to the Seven Heavens Statue, you need to find the way to the leader again.
            if (shouldNavigateToBoss)
            {
                await NavigateToBoss();
            }
            
            //5. Start fighting
            _hasBattled = true;
            await RunAutoFight();
            
            //6. Find the way to the Flower of Conquest
            await NavigateToReward();
            
            //7. The flower of interactive conquest
            var rewardSuccess = await TakeReward();
            if (!rewardSuccess)
            {
                _logger.LogInformation("{Name}: The original resin is insufficient or the reward cannot be received, the mission ends.", TaskName);
                break;
            }

            _taskParam.RewardClaimedCallback?.Invoke();
            if (!ShouldContinueBeforeRound())
            {
                break;
            }
            
            if (_taskParam.ReturnToStatueAfterEachRound)
            {
                _logger.LogInformation("{Name}: Return to the Seven Heavens Statue", TaskName);
                await Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct).TpToStatueOfTheSeven();
                await _runtime.Delay(3000, _ct);
                shouldNavigateToBoss = true;
            }
            else
            {
                // Return to the nearest leader and continue the crusade
                await RepositionAfterFight();
                shouldNavigateToBoss = false;
            }
        }
    }

    /// <summary>
    /// Determine whether there are still times to continue the crusade before the start of this round: continue if the resin setting goal has not been reached and the material goal has not been reached.
    /// </summary>
    private bool ShouldContinueBeforeRound()
    {
        return !_selector.IsTargetReached && !_itemStopReached;
    }

    /// <summary>
    /// Before the battle, pre-check whether the original resin is enough to receive a world boss reward; if necessary, try to use the opened replenishing resin entrance.
    /// </summary>
    /// <returns>Returns true when the resin is sufficient or fails the pre-check and needs to be handed over to the pop-up window to claim the prize; returns false when it is confirmed that it is insufficient and cannot be replenished. </returns>
    private async Task<bool> EnsureResinBeforeRound()
    {
        try
        {
            await _returnMainUiTask.Start(_ct);

            OriginalResinInfo originalResin;
            try
            {
                originalResin = await RecognizeOriginalResinInfoFromBigMap();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning("{Name}: The pre-war original resin failed the pre-check and will continue to be collected through the prize collection interface. Reason: {Reason}", TaskName, e.Message);
                return true;
            }

            if (originalResin.Count >= 40)
            {
                return true;
            }

            _logger.LogInformation("{Name}：当前原粹树脂 {Count}/{Limit}，不足以领取首领奖励", TaskName, originalResin.Count, originalResin.Limit);
            // Both exhaustion and specified times are allowed to be replenished before the battle, which is only determined by this setting and ability.
            if (_selector.ReplenishKinds.Count == 0)
            {
                _logger.LogInformation("{Name}: The available replenishing resin is not enabled and the crusade is stopped.", TaskName);
                return false;
            }

            if (await TryUseSupplementalResinBeforeRound(originalResin))
            {
                return true;
            }

            _logger.LogInformation("{Name}: Replenishing resin failed, stop the crusade", TaskName);
            return false;
        }
        finally
        {
            await _returnMainUiTask.Start(_ct);
        }
    }

    /// <summary>
    /// Open the large map and work backwards through the full recovery time in the resin details for the current original resin.
    /// </summary>
    private async Task<OriginalResinInfo> RecognizeOriginalResinInfoFromBigMap()
    {
        var page = new BvPage(_runtime, _ct);
        //resin icon
        // When both the old and new abyss have records, the left border needs to be relaxed to 900
        var resinIconLocator = page
            .Locator(LoadRecognitionObject("OriginalResinTopIcon"))
            .WithRoi(ScaleRect(900, 25, 880, 50));
        
        await page.Flow()
            .Do((Action)(() =>
            {
                using var capture = _runtime.CaptureToRectArea();
                if (!Bv.IsInBigMapUi(capture))
                {
                    InputHub.Foreground.SimulateAction(GIActions.OpenMap);
                }
            }))
            .UntilAny(BuildBigMapLocators(page))
            .WaitUntil(resinIconLocator)
            // The resin details pop-up window moves to the left with the icon, the left border of the scan area is aligned with the new icon ROI, and the right border remains unchanged
            .Click().UntilAnyText(new[] { "Restore all", "The original resin has been fully restored" }, ScaleRect(900, 75, 900, 200))
            .Run();

        //Based on the position offset of the resin icon, the pop-up window position of the physical recovery time is calculated.
        var resinIconRegion = (await resinIconLocator.WaitFor()).First();
        var detailRect = new Rect(resinIconRegion.Left - 13, resinIconRegion.Bottom + 29, 220, 150);
        
        //According to the position of the pop-up window, OCR displays the current resin upper limit and total recovery time, and reverses the current original resin.
        using var clickedCapture = _runtime.CaptureToRectArea();
        var resinLimit = RecognizeOriginalResinLimit(clickedCapture, resinIconRegion.Right);
        var fullRecoveryTime = RecognizeFullRecoveryTime(clickedCapture, detailRect);
        var missingResin = (int)Math.Ceiling(fullRecoveryTime.TotalSeconds / OriginalResinRecoveryInterval.TotalSeconds);
        if (missingResin > resinLimit)
        {
            throw new InvalidOperationException($"Calculated missing resin {missingResin} exceeds resin upper limit {resinLimit}");
        }

        var originalResin = new OriginalResinInfo(resinLimit - missingResin, resinLimit);
        _logger.LogInformation("{Name}: Remaining resin {Count}", TaskName, originalResin.Count);
        return originalResin;
    }

    /// <summary>
    /// Press the original upper right corner OCR area to read the current/upper limit text, and take the last three digits of the numerical string as the resin upper limit.
    /// </summary>
    private int RecognizeOriginalResinLimit(ImageRegion capture, int resinIconRight)
    {
        var countRect = new Rect(resinIconRight + ScaleX(25), ScaleY(37), ScaleX(120), ScaleY(24));
        using var countRegion = capture.DeriveCrop(countRect);
        var countText = OcrFactory.Paddle.OcrWithoutDetector(countRegion.SrcMat);
        var digits = Regex.Replace(StringUtils.ConvertFullWidthNumToHalfWidth(countText), @"\D", "");
        if (digits.Length < 3)
        {
            throw new FormatException($"Original resin upper limit OCR failed: {countText}");
        }

        var limitText = digits[^3..];
        if (!int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var resinLimit) || resinLimit <= 0)
        {
            throw new FormatException($"Original resin upper limit analysis failed: {countText}");
        }

        _logger.LogDebug("{Name}: Original resin upper limit OCR: {Text} -> {Limit}", TaskName, countText, resinLimit);
        return resinLimit;
    }

    /// <summary>
    /// Read the full recovery time in the resin details pop-up window; return to zero time when fully recovered.
    /// </summary>
    private TimeSpan RecognizeFullRecoveryTime(ImageRegion capture, Rect detailRect)
    {
        using var detailRegion = capture.DeriveCrop(detailRect);
        var result = OcrFactory.Paddle.OcrResult(detailRegion.SrcMat);
        var text = string.Concat(result.Regions
            .OrderBy(region => region.Rect.Center.Y)
            .ThenBy(region => region.Rect.Center.X)
            .Select(region => region.Text));
        var normalizedText = NormalizeRecoveryText(text);
        _logger.LogDebug("{Name}: Original resin recovery details OCR: {Text}", TaskName, normalizedText);

        return ExtractFullRecoveryTime(normalizedText);
    }

    private static string NormalizeRecoveryText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = StringUtils.ConvertFullWidthNumToHalfWidth(text).Replace('：', ':');
        return Regex.Replace(normalized, @"\s+", "");
    }

    private static TimeSpan ExtractFullRecoveryTime(string text)
    {
        if (text.Contains("The original resin has been fully restored", StringComparison.Ordinal))
        {
            return TimeSpan.Zero;
        }

        var fullRecoveryMatch = Regex.Match(text, @"全部恢复(?<time>\d{1,3}:\d{2}:\d{2})");
        if (fullRecoveryMatch.Success)
        {
            return ParseRecoveryTime(fullRecoveryMatch.Groups["time"].Value);
        }

        var timeMatches = Regex.Matches(text, @"\d{1,3}:\d{2}:\d{2}");
        if (timeMatches.Count == 0)
        {
            throw new FormatException($"Not recognized full recovery time: {text}");
        }

        return ParseRecoveryTime(timeMatches[timeMatches.Count - 1].Value);
    }

    private static TimeSpan ParseRecoveryTime(string timeText)
    {
        var parts = timeText.Split(':');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || minutes < 0
            || minutes > 59
            || seconds < 0
            || seconds > 59)
        {
            throw new FormatException($"Invalid resin recovery time format: {timeText}");
        }

        return new TimeSpan(hours, minutes, seconds);
    }

    private static string FormatRecoveryTime(TimeSpan time)
    {
        return $"{(int)time.TotalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2}";
    }

    /// <summary>
    /// When you are currently in the big map resin details pop-up window, try to use Fragile or Fragile Resin to replenish the Original Resin.
    /// </summary>
    private async Task<bool> TryUseSupplementalResinBeforeRound(OriginalResinInfo originalResin)
    {
        var page = new BvPage(_runtime, _ct);
        var currentResin = originalResin;
        var unavailableResins = new HashSet<string>(StringComparer.Ordinal);

        while (currentResin.Count < 40)
        {
            var targetQuantity = CalculateSupplementalResinTargetQuantity(currentResin);
            if (targetQuantity <= 0)
            {
                _logger.LogInformation("{Name}：当前原粹树脂 {Count}/{Limit}，使用任意补充树脂都会超过上限，停止补充", TaskName, currentResin.Count, currentResin.Limit);
                return false;
            }

            if (!await TryOpenResinSupplementPane(page))
            {
                return false;
            }

            var usedAnyResin = false;
            foreach (var resin in BuildSupplementalResinOptions())
            {
                if (unavailableResins.Contains(resin.Name))
                {
                    continue;
                }

                if (!await TrySelectSupplementalResin(page, resin))
                {
                    unavailableResins.Add(resin.Name);
                    continue;
                }

                var usedQuantity = await TryUseSelectedSupplementalResin(page, resin, targetQuantity);
                if (usedQuantity <= 0)
                {
                    return false;
                }

                _selector.RecordConsumed(resin.Kind, usedQuantity);
                usedAnyResin = true;
                _logger.LogInformation("{Name}: {Quantity} pieces {ResinName} have been used to replenish the original resin", TaskName, usedQuantity, resin.Name);
                await _runtime.Delay(800, _ct);

                try
                {
                    currentResin = await RecognizeOriginalResinInfoFromBigMap();
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _logger.LogWarning("{Name}: Failed to re-identify the original resin after supplementation, stop crusade, reason: {Reason}", TaskName, e.Message);
                    return false;
                }

                _logger.LogInformation("{Name}：补充后原粹树脂 {Count}/{Limit}", TaskName, currentResin.Count, currentResin.Limit);
                if (currentResin.Count >= 40)
                {
                    return true;
                }

                break;
            }

            if (!usedAnyResin)
            {
                _logger.LogInformation("{Name}: No available ephemeral resin or fragile resin found", TaskName);
                return false;
            }
        }

        return true;
    }

    /// <summary>Create pre-war replenishment options in the momentary and fragile order provided by the selector, and replenishment will not be regarded as receiving a prize. </summary>
    private List<SupplementalResinOption> BuildSupplementalResinOptions()
    {
        return _selector.ReplenishKinds.Select(kind => new SupplementalResinOption(kind,
            ResinUsageText.DisplayName(kind), LoadRecognitionObject(kind == ResinKind.Transient
                ? "TransientResinInSupplementPane" : "FragileResinInSupplementPane"))).ToList();
    }

    private static int CalculateSupplementalResinTargetQuantity(OriginalResinInfo originalResin)
    {
        return Math.Max(0, (originalResin.Limit - originalResin.Count) / 60);
    }

    private async Task<bool> TryOpenResinSupplementPane(BvPage page)
    {
        var titleRect = ScaleRect(834, 247, 256, 60);
        var titleLocator = page.Locator("Replenish original resin", titleRect).WithRetryInterval(300);
        if ((await titleLocator.TryWaitFor(500)).Count > 0)
        {
            return true;
        }

        var openButtonLocator = page.Locator(LoadRecognitionObject("OpenResinSupplementPaneButton"))
            // When the concentrated resin is 0, no concentrated entries are displayed in the top bar. The "+" button moves to the left along with the original pill, and the search area is consistent with the icon ROI.
            .WithRoi(ScaleRect(900, 25, 880, 50))
            .WithRetryInterval(300);

        try
        {
            await titleLocator
                .WithRetryAction(_ =>
                {
                    var buttons = openButtonLocator.FindAll();
                    if (buttons.Count > 0)
                    {
                        buttons[0].Click();
                    }
                })
                .WaitFor(5000);
            return true;
        }
        catch (TimeoutException e)
        {
            _logger.LogWarning("{Name}: Failed to open the replenishing original resin panel, reason: {Reason}", TaskName, e.Message);
            return false;
        }
    }

    private async Task<bool> TrySelectSupplementalResin(BvPage page, SupplementalResinOption resin)
    {
        var iconLocator = page.Locator(resin.Template)
            .WithRoi(ScaleRect(644, 378, 620, 192))
            .WithRetryInterval(300);

        var icons = await iconLocator.TryWaitFor(1500);
        if (icons.Count == 0)
        {
            _logger.LogInformation("{Name}: The {ResinName} icon is not found in the supplementary panel and is considered unavailable.", TaskName, resin.Name);
            return false;
        }

        icons[0].Click();
        try
        {
            await page.Locator(resin.Name, ScaleRect(906, 587, 110, 31))
                .WithRetryInterval(300)
                .WithRetryAction(_ =>
                {
                    var currentIcons = iconLocator.FindAll();
                    if (currentIcons.Count > 0)
                    {
                        currentIcons[0].Click();
                    }
                })
                .WaitFor(3000);
            return true;
        }
        catch (TimeoutException e)
        {
            _logger.LogWarning("{Name}: Unable to confirm that {ResinName} has been selected, reason: {Reason}", TaskName, resin.Name, e.Message);
            return false;
        }
    }

    private async Task<int> TryUseSelectedSupplementalResin(BvPage page, SupplementalResinOption resin, int targetQuantity)
    {
        if (targetQuantity <= 0)
        {
            return 0;
        }

        if (!await TryClickTextButton(page, "use", ScaleRect(1131, 732, 126, 96), 3000))
        {
            return 0;
        }

        await _runtime.Delay(500, _ct);
        var quickUseRegions = await page.Locator("Quick to use", ScaleRect(875, 269, 184, 63)).TryWaitFor(1500);
        if (quickUseRegions.Count > 0)
        {
            return await TryUseQuickSupplementalResin(page, resin, targetQuantity);
        }

        if (await TryCloseSupplementObtainDialog(page))
        {
            return 1;
        }

        _logger.LogWarning("{Name}: No quick use or access interface was recognized after clicking {ResinName}.", TaskName, resin.Name);
        return 0;
    }

    /// <summary>
    /// Use the target amount of replenishing resin in the quick access panel, up to <see cref="MaxQuickUseQuantity"/> at a time.
    /// </summary>
    /// <param name="page">Current visual positioning page. </param>
    /// <param name="resin">Supplementary resin options to be used. </param>
    /// <param name="targetQuantity">The amount of resin you want to use this round. </param>
    /// <returns>Quantity used successfully; returns 0 on failure or unrecognizable. </returns>
    private async Task<int> TryUseQuickSupplementalResin(BvPage page, SupplementalResinOption resin, int targetQuantity)
    {
        var availableQuantity = RecognizeQuickUseAvailableCount();
        var targetQuickQuantity = Math.Min(Math.Min(targetQuantity, availableQuantity), MaxQuickUseQuantity);
        if (targetQuickQuantity <= 0)
        {
            _logger.LogWarning("{Name}: The quick use panel did not recognize the available quantity of {ResinName}", TaskName, resin.Name);
            return 0;
        }

        var actualQuantity = await AdjustQuickUseQuantity(page, targetQuickQuantity);
        if (actualQuantity <= 0 || actualQuantity > targetQuickQuantity)
        {
            _logger.LogWarning("{Name}: Quick use {ResinName} quantity is invalid, target {TargetQuantity}, identify {ActualQuantity}", TaskName, resin.Name, targetQuickQuantity, actualQuantity);
            return 0;
        }

        if (!await TryClickTextButton(page, "use", ScaleRect(1121, 709, 126, 96), 3000))
        {
            return 0;
        }

        if (!await TryCloseSupplementObtainDialog(page))
        {
            return 0;
        }

        return actualQuantity;
    }

    /// <summary>
    /// Identify the available quantity in the quick use panel and limit it to the upper limit of single quick use.
    /// </summary>
    /// <returns>The number that can be used for this quick use, the upper limit is <see cref="MaxQuickUseQuantity"/>. </returns>
    private int RecognizeQuickUseAvailableCount()
    {
        var text = NormalizeSupplementText(RecognizeTextWithoutDetector(ScaleRect(1191, 633, 72, 29)));
        var matches = Regex.Matches(text, @"\d+");
        var maxValue = 0;
        foreach (Match match in matches)
        {
            if (int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                maxValue = Math.Max(maxValue, value);
            }
        }

        var availableQuantity = Math.Min(maxValue, MaxQuickUseQuantity);
        _logger.LogDebug("{Name}: Available quantity for quick use OCR: {Text} -> {Quantity}", TaskName, text, availableQuantity);
        return availableQuantity;
    }

    /// <summary>
    /// Adjust the quick usage quantity to the target value by clicking the plus sign. If it cannot continue to increase, it will return to the current recognition quantity.
    /// </summary>
    /// <param name="page">Current visual positioning page. </param>
    /// <param name="targetQuantity">Target quick usage quantity. </param>
    /// <returns>The number of shortcuts finally recognized. </returns>
    private async Task<int> AdjustQuickUseQuantity(BvPage page, int targetQuantity)
    {
        var increaseLocator = page.Locator(LoadRecognitionObject("IncreaseResinUsageQuantityButton"))
            .WithRoi(ScaleRect(1265, 620, 59, 55))
            .WithRetryInterval(500);

        var actualQuantity = 0;
        var lastQuantity = -1;
        var unchangedTimes = 0;
        var retryTimes = Math.Max(6, targetQuantity * 3);
        var completed = await NewRetry.WaitForAction(_runtime, () =>
        {
            var quantity = TryRecognizeQuickUseQuantity();
            if (quantity == null)
            {
                return false;
            }

            actualQuantity = quantity.Value;
            if (actualQuantity >= targetQuantity)
            {
                return true;
            }

            if (actualQuantity == lastQuantity)
            {
                unchangedTimes++;
            }
            else
            {
                unchangedTimes = 0;
            }

            lastQuantity = actualQuantity;
            if (unchangedTimes >= 3)
            {
                return true;
            }

            var increaseButtons = increaseLocator.FindAll();
            if (increaseButtons.Count == 0)
            {
                return true;
            }

            increaseButtons[0].Click();
            return false;
        }, _ct, retryTimes, 500);

        if (!completed)
        {
            _logger.LogDebug("{Name}: Quick usage quantity adjustment timeout, target {TargetQuantity}, current {ActualQuantity}", TaskName, targetQuantity, actualQuantity);
        }

        return actualQuantity;
    }

    /// <summary>
    /// Parse current usage quantity from quick usage panel OCR text.
    /// </summary>
    /// <returns>The current number is returned when parsing successfully; null is returned when the text is incomplete or parsing fails. </returns>
    private int? TryRecognizeQuickUseQuantity()
    {
        var text = NormalizeSupplementText(RecognizeSortedOcrText(ScaleRect(915, 540, 93, 81)));
        if (!text.Contains("Quantity used", StringComparison.Ordinal))
        {
            _logger.LogDebug("{Name}: Quick usage quantity OCR does not include usage quantity: {Text}", TaskName, text);
            return null;
        }

        var match = Regex.Match(text, @"使用数量\D*(\d+)");
        if (!match.Success)
        {
            match = Regex.Match(text, @"\d+");
        }

        var quantityText = match.Groups.Count > 1 && match.Groups[1].Success ? match.Groups[1].Value : match.Value;
        if (!match.Success || !int.TryParse(quantityText, NumberStyles.None, CultureInfo.InvariantCulture, out var quantity))
        {
            _logger.LogDebug("{Name}: Quick usage number OCR parsing failed: {Text}", TaskName, text);
            return null;
        }

        _logger.LogDebug("{Name}: Quick usage quantity OCR: {Text} -> {Quantity}", TaskName, text, quantity);
        return quantity;
    }

    private async Task<bool> TryCloseSupplementObtainDialog(BvPage page)
    {
        try
        {
            var obtainRegion = (await page.Locator("get", ScaleRect(924, 279, 74, 38)).WaitFor(5000)).First();
            obtainRegion.Click();
            await _runtime.Delay(800, _ct);
            return true;
        }
        catch (TimeoutException e)
        {
            _logger.LogWarning("{Name}: The replenishing resin acquisition interface is not recognized, reason: {Reason}", TaskName, e.Message);
            return false;
        }
    }

    private async Task<bool> TryClickTextButton(BvPage page, string text, Rect rect, int timeout)
    {
        try
        {
            await page.Locator(text, rect).Click(timeout);
            return true;
        }
        catch (TimeoutException e)
        {
            _logger.LogWarning("{Name}: Failed to click text button {Text}, reason: {Reason}", TaskName, text, e.Message);
            return false;
        }
    }

    private string RecognizeTextWithoutDetector(Rect rect)
    {
        using var capture = _runtime.CaptureToRectArea();
        using var region = capture.DeriveCrop(rect);
        return OcrFactory.Paddle.OcrWithoutDetector(region.SrcMat);
    }

    private string RecognizeSortedOcrText(Rect rect)
    {
        using var capture = _runtime.CaptureToRectArea();
        using var region = capture.DeriveCrop(rect);
        var result = OcrFactory.Paddle.OcrResult(region.SrcMat);
        return string.Concat(result.Regions
            .OrderBy(r => r.Rect.Center.Y)
            .ThenBy(r => r.Rect.Center.X)
            .Select(r => r.Text));
    }

    private static string NormalizeSupplementText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = StringUtils.ConvertFullWidthNumToHalfWidth(text)
            .Replace('：', ':')
            .Replace('﹕', ':');
        return Regex.Replace(normalized, @"\s+", "");
    }

    /// <summary>
    /// Match the battle script based on the current team and switch to the first character in the script.
    /// </summary>
    /// <param name="combatScenes">Initialized battle scene. </param>
    /// <returns> Matched combat command list. </returns>
    /// <exception cref="Exception">Thrown when no combat script is available. </exception>
    private List<CombatCommand> FindCombatScriptAndSwitchAvatar(CombatScenes combatScenes)
    {
        var combatCommands = _combatScriptBag.FindCombatScript(combatScenes.GetAvatars());
        if (combatCommands.Count == 0)
        {
            throw new Exception("No battle script available");
        }

        var avatar = combatScenes.SelectAvatar(combatCommands[0].Name);
        avatar?.SwitchWithoutCts();
        _runtime.Sleep(200, _ct);
        return combatCommands;
    }

    /// <summary>
    /// Execute the boss fight using the selected auto-battle strategy and reuse the auto-battle end detection.
    /// </summary>
    private async Task RunAutoFight()
    {
        _logger.LogInformation("{Name}: Execute battle strategy", TaskName);

        if (_entryCombatStrategyPath != null)
        {
            await StartEntryFight();
        }
        else
        {
            var combatScenes = CombatScenes.GetCombatScenesWithRetry(_runtime, _config);
            FindCombatScriptAndSwitchAvatar(combatScenes);

            var taskParam = BuildAutoFightParamForBoss();
            SoloTaskResult<NoData>? fightResult = null;
            try
            {
                // Combined calls use RunAsync, retaining the semantics of subtask exception propagation outwards
                fightResult = await new AutoFightEntryTask(_runtime, _config).RunAsync(taskParam, _ct);
            }
            catch (NormalEndException e)
            {
                _logger.LogInformation("Combat operation interrupted: {Msg}", e.Message);
            }
            finally
            {
                combatScenes.AfterTask();
            }

            // It turns out that the business failure of the combat mission interrupts the leader crusade in the form of an exception. Now it is returned as a result, which is also interrupted and carries the failure reason of the sub-task.
            if (fightResult is { Kind: SoloTaskResultKind.Failed })
            {
                _logger.LogWarning("{Name}: Combat mission failed: {Msg}", TaskName, fightResult.Message);
                throw new SoloTaskAbortException(new SoloTaskResult(fightResult.Kind, fightResult.Message, fightResult.ReasonCode));
            }
        }
    }

    /// <summary>
    /// JSON/keyboard and mouse strategy battle entry: delegated to AutoFightEntryTask, which handles the battle end detection by itself.
    /// Suppressed post-battle pickup logic.
    /// </summary>
    private async Task StartEntryFight()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_ct);

        var jsonParam = new AutoFightParam
        {
            CombatStrategyPath = _entryCombatStrategyPath!,
            FightFinishDetectEnabled = true,
            ExpBasedPickupEnabled = false,
            KazuhaPickupEnabled = false,
            PickDropsAfterFightEnabled = false,
            Timeout = _taskParam.Timeout,
        };

        var jsonTask = new AutoFightEntryTask(_runtime, _config);

        try
        {
            // Use RunAsync for combined calls; JSON battles originally only recorded exceptions when swallowed, and only recorded failure results.
            var result = await jsonTask.RunAsync(jsonParam, cts.Token);
            if (result.Kind == SoloTaskResultKind.Failed)
            {
                _logger.LogWarning("JSON/键鼠战斗任务失败：{Msg}", result.Message);
            }
        }
        catch (OperationCanceledException) when (_ct.IsCancellationRequested) { throw; }
        catch (RetryException) { throw; }
        catch (NormalEndException e)
        {
            _logger.LogInformation("Combat operation interrupted: {Msg}", e.Message);
        }
        catch (Exception e)
        {
            _logger.LogWarning("JSON/键鼠战斗任务异常：{Msg}", e.Message);
        }
    }

    /// <summary>
    /// Construct AutoBoss-specific auto-combat parameters: reuse combat detection configuration, but do not perform any post-battle pickup.
    /// </summary>
    private AutoFightParam BuildAutoFightParamForBoss()
    {
        // It is used when the parameter explicitly provides combat configuration, otherwise the global automatic combat configuration is used.
        var taskParam = new AutoFightParam(_combatStrategyPath, _taskParam.FightConfig ?? _config.AutoFightConfig)
        {
            FightFinishDetectEnabled = true,
            PickDropsAfterFightEnabled = false,
            KazuhaPickupEnabled = false,
            QinDoublePickUp = false,
            ExpBasedPickupEnabled = false,
            KazuhaPartyName = string.Empty,
            BattleThresholdForLoot = -1,
            OnlyPickEliteDropsMode = "DisableAutoPickupForNonElite",
            Timeout = _taskParam.Timeout
        };
        return taskParam;
    }

    /// <summary>
    /// Verify the business parameters of automatic boss expeditions: Boss, number of expeditions, resin replenishment switch, number of retries, and combat timeout.
    /// </summary>
    /// <param name="param">Task parameters for this run. </param>
    /// <returns>Returns a failure result when the parameter is invalid; returns null when it is valid. </returns>
    private static SoloTaskResult? ValidateParam(AutoBossParam param, GameRuntime runtime)
    {
        if (string.IsNullOrWhiteSpace(param.BossName))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Please select a leader.");
        }

        if (!AutoBossData.IsSupportedBoss(param.BossName))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"Leader is not supported yet: {param.BossName}");
        }

        if (param.ReviveRetryCount < 0)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "The number of retries after the character dies cannot be less than 0");
        }

        // Resin mode, times and replenishment switches are uniformly verified by the task portal according to capabilities.

        if (param.Timeout < 1)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "Combat timeout must be greater than 0 seconds");
        }

        if (param.TargetItems.Count > 0)
        {
            if (!TargetItemCatalog.Instance.TryGetBossProfile(param.BossName, out var profile))
            {
                return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"The current boss has no reward data: {param.BossName}");
            }

            try
            {
                TargetItemCatalog.Instance.ValidateBossSettings(profile, param.TargetItems);
                RewardResultRecognizer.Instance.EnsureSupported(runtime);
            }
            catch (Exception e) when (e is TargetItemConfigurationException or InvalidOperationException)
            {
                return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, e.Message);
            }
        }

        return null;
    }

    /// <summary>
    /// Verify the route file that must exist before the current leader starts the task.
    /// </summary>
    /// <exception cref="FileNotFoundException">Thrown when the required route file does not exist. </exception>
    private void ValidateRouteFiles()
    {
        foreach (var route in GetRequiredRouteFiles(_taskParam.BossName))
        {
            if (!File.Exists(BuildPathingAssetPath(route)))
            {
                throw new FileNotFoundException($"Boss route file not found: {route}", BuildPathingAssetPath(route));
            }
        }
    }

    /// <summary>
    /// Gets the route file name that must exist before the specified Boss starts the task.
    /// </summary>
    /// <param name="bossName">Boss name. </param>
    /// <returns>The route file name sequence that needs to be verified. </returns>
    private static IEnumerable<string> GetRequiredRouteFiles(string bossName)
    {
        if (AutoBossData.IsNoPathingSupportBoss(bossName))
        {
            yield return $"{bossName}Force transmission.json";
            yield return $"{bossName}Keyboard and mouse to go to .json";
            yield break;
        }

        yield return $"{bossName}Go to .json";

        if (AutoBossData.IsTalkToStartBoss(bossName))
        {
            yield return $"{bossName}Quickly go to .json after the battle";
        }
    }

    /// <summary>
    /// Verify that the current game window meets the 16:9 resolution required for automatic boss hunts.
    /// </summary>
    /// <exception cref="Exception">Thrown when the game window is not 16:9. </exception>
    private void LogScreenResolution()
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(_runtime.Window.Handle);
        if (gameScreenSize.Width * 9 != gameScreenSize.Height * 16)
        {
            _logger.LogError("The game window resolution is not 16:9! The current resolution is {Width}x{Height}", gameScreenSize.Width, gameScreenSize.Height);
            throw new Exception("Game window resolution is not 16:9");
        }

        if (gameScreenSize.Width < 1920 || gameScreenSize.Height < 1080)
        {
            Logger.LogWarning("The game window resolution is smaller than 1920x1080! The current resolution is {Width}x{Height} , games with a resolution smaller than 1920x1080 may not be able to use the automatic boss function properly!",
                gameScreenSize.Width, gameScreenSize.Height);
        }
    }

    /// <summary>
    /// Return to the main interface and try to switch to the specified team according to the configuration.
    /// </summary>
    private async Task Prepare()
    {
        await _returnMainUiTask.Start(_ct);

        if (string.IsNullOrWhiteSpace(_taskParam.TeamName))
        {
            return;
        }

        _logger.LogInformation("{Name}：Switch team {TeamName}", TaskName, _taskParam.TeamName);
        _switchPartyTask ??= new SwitchPartyTask(_runtime);
        var success = await _switchPartyTask.Start(_taskParam.TeamName, _ct);
        if (!success)
        {
            throw new InvalidOperationException($"Failed to switch teams: {_taskParam.TeamName}");
        }
    }

    /// <summary>
    /// Execute the route according to the boss type. Special bosses use forced teleportation and keyboard and mouse macro routes.
    /// </summary>
    private async Task NavigateToBoss()
    {
        _logger.LogInformation("{Name}: Go to {Boss}", TaskName, _taskParam.BossName);
        if (AutoBossData.IsNoPathingSupportBoss(_taskParam.BossName))
        {
            await RunPathingFile($"{_taskParam.BossName}Force transmission.json");
            await RunKeyMouseFile($"{_taskParam.BossName}Keyboard and mouse to go to .json");
            return;
        }

        await RunPathingFile($"{_taskParam.BossName}Go to .json");
    }

    /// <summary>
    /// Load and execute the pathfinding JSON file in the AutoBoss asset catalog.
    /// </summary>
    /// <param name="fileName">Route file name. </param>
    private async Task RunPathingFile(string fileName)
    {
        await _returnMainUiTask.Start(_ct);
        var task = PathingTask.BuildFromFilePath(BuildPathingAssetPath(fileName)) ?? throw new Exception($"Path file parsing failed: {fileName}");
        await RunPathingTask(task);
    }

    /// <summary>
    /// Perform pathfinding missions using automatic boss crusade team configurations.
    /// </summary>
    /// <param name="task">The pathfinding task has been parsed. </param>
    private async Task RunPathingTask(PathingTask task)
    {
        var executor = new PathExecutor(_runtime, _config, _ct)
        {
            PartyConfig = BuildPathingPartyConfig()
        };
        // The leader process retains the original subsequent identification and combat judgment, and the results of this pathfinding do not replace business judgment.
        _ = await executor.Pathing(task);
    }

    /// <summary>
    /// Construct the team configuration used when executing the leader's route, and prohibit automatic team switching and automatic combat during the pathfinding process.
    /// </summary>
    /// <returns>Roadfinding mission team configuration. </returns>
    private static PathingPartyConfig BuildPathingPartyConfig()
    {
        var partyConfig = PathingPartyConfig.BuildDefault();
        partyConfig.SkipPartySwitch = true;
        partyConfig.AutoFightEnabled = false;
        return partyConfig;
    }

    /// <summary>
    /// Execute the keyboard and mouse macro route files in the AutoBoss asset directory.
    /// </summary>
    /// <param name="fileName">Keyboard and mouse macro file name. </param>
    private async Task RunKeyMouseFile(string fileName)
    {
        await _returnMainUiTask.Start(_ct);
        var json = await File.ReadAllTextAsync(BuildPathingAssetPath(fileName), _ct);
        await KeyMouseMacroPlayer.PlayMacro(_runtime, json, _ct, false);
    }

    /// <summary>
    /// Absolute path to the spliced ​​AutoBoss route asset.
    /// </summary>
    /// <param name="fileName">Route or keyboard and mouse macro file name. </param>
    /// <returns>The absolute path of the resource file. </returns>
    private string BuildPathingAssetPath(string fileName)
    {
        return Path.Combine(PathingAssetFolder, fileName);
    }

    /// <summary>
    /// After the battle, use templates and OCR to find the "Contact Flower of Conquest" and control the character to move to the interactable range.
    /// </summary>
    /// <exception cref="TimeoutException">Thrown when the Flower of Conquest cannot be found or approached for a long time. </exception>
    private async Task NavigateToReward()
    {
        using var navigationCts = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        var page = new BvPage(_runtime, navigationCts.Token);

        _logger.LogInformation("{Name}: Start looking for the Flower of Conquest", TaskName);

        var navigationStopwatch = Stopwatch.StartNew();
        var navigationTimeout = TimeSpan.FromSeconds(20);
        var adjustCameraTask = AdjustRewardCameraTask(page, navigationCts);
        var moveToRewardTask = MoveToRewardTask(page, navigationCts);
        var monitorRewardPromptTask = MonitorRewardPromptTask(page, navigationCts);

        try
        {
            while (true)
            {
                _ct.ThrowIfCancellationRequested();
                if (navigationStopwatch.Elapsed >= navigationTimeout)
                {
                    throw new TimeoutException("The Flower of Conquest reward interface was not found after timeout.");
                }

                var completedTask = await Task.WhenAny(Task.Delay(500, _ct),adjustCameraTask,moveToRewardTask,monitorRewardPromptTask);

                if (completedTask == monitorRewardPromptTask)
                {
                    await monitorRewardPromptTask;
                    _logger.LogInformation("{Name}: You have entered the Flower of Conquest reward interface", TaskName);
                    return;
                }

                if (completedTask == adjustCameraTask || completedTask == moveToRewardTask)
                {
                    navigationCts.Cancel();
                    await completedTask;
                    throw new TimeoutException("The mission to the Flower of Conquest ended abnormally");
                }
            }
        }
        finally
        {
            navigationCts.Cancel();
            try
            {
                await Task.WhenAll(adjustCameraTask, moveToRewardTask, monitorRewardPromptTask);
            }
            catch
            {
                // The main loop observes task failures; shutdown also cancels background tasks.
            }

            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
        }
    }

    private bool HasRewardInteractionPrompt(BvPage page)
    {
        var rewardRect = ScaleRect(1210, 300, 200, 400);
        return page.Ocr(rewardRect).Any(region => region.Text.Contains("Contact the Flower of Conquest", StringComparison.Ordinal));
    }

    private bool HasRewardPanelPrompt(BvPage page)
    {
        var rewardPanelRect = ScaleRect(850, 740, 250, 35);
        return page.Ocr(rewardPanelRect).Any(region =>
            region.Text.Contains("Use original resin", StringComparison.Ordinal)
            || region.Text.Contains("Replenish original resin", StringComparison.Ordinal));
    }

    private async Task MonitorRewardPromptTask(BvPage page, CancellationTokenSource navigationCts)
    {
        var ct = navigationCts.Token;
        var lastInteractAt = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();

            if (HasRewardPanelPrompt(page))
            {
                return;
            }

            if (HasRewardInteractionPrompt(page))
            {
                if (DateTime.UtcNow - lastInteractAt >= TimeSpan.FromMilliseconds(300))
                {
                    InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
                    lastInteractAt = DateTime.UtcNow;
                }
            }

            await _runtime.Delay(300, ct);
        }
    }

    private async Task AdjustRewardCameraTask(BvPage page, CancellationTokenSource navigationCts)
    {
        var ct = navigationCts.Token;
        var captureRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        //Control the icon in the middle of the screen, approximately between 45%-55% of the screenshot width
        var minTargetX = captureRect.Width * 0.45;
        var maxTargetX = captureRect.Width * 0.55;
        var centerX = captureRect.Width / 2.0;
        var halfHeight = captureRect.Height / 2.0;

        while (!ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            var boxRegions = page.Locator(LoadRecognitionObject("RewardBox")).FindAll();
            if (boxRegions.Count < 1)
            {
                _logger.LogWarning("{Name}: The Flower of Conquest icon was not found, adjust the viewing angle and try again", TaskName);
                InputHub.Foreground.Mouse.MoveMouseBy(ScaleX(200), 0);
                await _runtime.Delay(250, ct);
                continue;
            }

            var icon = boxRegions[0];

            if (icon.Y > halfHeight)
            {
                InputHub.Foreground.Mouse.MoveMouseBy(0, (int)Math.Round(halfHeight));
                await _runtime.Delay(125, ct);
                InputHub.Foreground.Mouse.MoveMouseBy((int)Math.Round(centerX), 0);
                await _runtime.Delay(125, ct);
                continue;
            }

            if (icon.X < minTargetX || icon.X > maxTargetX)
            {
                InputHub.Foreground.Mouse.MoveMouseBy((int)Math.Round(icon.X - centerX), 0);
            }

            await _runtime.Delay(250, ct);
        }
    }

    private async Task MoveToRewardTask(BvPage page, CancellationTokenSource navigationCts)
    {
        var ct = navigationCts.Token;
        var climbRect = ScaleRect(1686, 1030, 60, 23);
        var jumpCount = 0;
        var isMovingForward = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                ct.ThrowIfCancellationRequested();
                if (page.Locator("Space", climbRect).IsExist())
                {
                    if (isMovingForward)
                    {
                        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                        isMovingForward = false;
                    }

                    _logger.LogInformation("{Name}: Climbing status detected, try to escape", TaskName);
                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                    await _runtime.Delay(1000, ct);
                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
                    await _runtime.Delay(800, ct);
                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
                    continue;
                }

                if (!isMovingForward)
                {
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                    isMovingForward = true;
                }

                await _runtime.Delay(1000, ct);
                jumpCount++;
                if (jumpCount % 2 == 0)
                {
                    InputHub.Foreground.SimulateAction(GIActions.Jump);
                    await _runtime.Delay(100, ct);
                }

                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                isMovingForward = false;
                await _runtime.Delay(200, ct);
            }
        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
        }
    }

    /// <summary>
    /// Interact with the Flower of Conquest and click "Use Original Resin" on the World Boss dedicated reward interface to receive the reward.
    /// </summary>
    /// <returns>Returns true when the reward is successfully claimed and returns to the main interface; false is returned when the original resin is insufficient or cannot be claimed. </returns>
    private async Task<bool> TakeReward()
    {
        var page = new BvPage(_runtime, _ct);

        if (!await TryUseOriginalResinOnRewardPrompt(page))
        {
            await CloseResinSupplementPrompt(page);
            await _returnMainUiTask.Start(_ct);
            return false;
        }

        // World leader rewards only consume essence, and the replenishment record is separate from the reward record.
        _selector.RecordClaim(ResinKind.Original, 40);
        await TryRecognizeRewardResult(page);
        await CloseRewardResult();
        Notify.Event("AutoBoss").Success($"{TaskName}Reward collection");
        return true;
    }

    private async Task TryRecognizeRewardResult(BvPage page)
    {
        if (!_taskParam.RewardRecognitionEnabled && _taskParam.TargetItems.Count == 0)
        {
            return;
        }

        try
        {
            if (!await WaitForRewardResultReady(page))
            {
                _logger.LogWarning("{Name}: 'Click on the blank area to continue' was not detected on the reward result page, and this round of reward recognition has been skipped.", TaskName);
                return;
            }

            // Use multi-page recognition (automatically detect whether pages need to be turned)
            _logger.LogInformation("{Name}: Start reward recognition", TaskName);
            var rewards = RewardResultRecognizer.Instance.RecognizeMultiPage(_runtime);

            if (rewards.Count == 0)
            {
                _logger.LogWarning("{Name}: The reward identification result of this round is empty.", TaskName);
                return;
            }

            RewardResultRecognizer.MergeIntoSummary(_rewardSummary, rewards);
            _logger.LogInformation("{Name}: Reward identification result of this round {Rewards}", TaskName,
                string.Join(", ", rewards.Select(r => $"{r.Key} x{r.Value}")));

            if (_taskParam.TargetItems.Count > 0)
            {
                if (!TargetItemCatalog.Instance.TryGetBossProfile(_taskParam.BossName, out _))
                {
                    _logger.LogWarning("{Name}: The current leader has no reward data, and the material target progress calculation is skipped.", TaskName);
                    return;
                }

                var progress = TargetItemCatalog.Instance.CalculateBoss(_taskParam.TargetItems, _rewardSummary);
                _itemStopReached = progress.AllSatisfied;
                LogTargetProgress("material target", progress);

                if (_itemStopReached)
                {
                    _logger.LogInformation("{Name}: All material targets have been achieved", TaskName);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "{Name}: Reward recognition failed, this round of reward summary has been skipped", TaskName);
        }
    }

    /// <summary>
    /// Prints the progress of a set of material targets.
    /// </summary>
    private void LogTargetProgress(string label, TargetProgress progress)
    {
        _logger.LogInformation("{Name}: {Label}Progress {Targets}", TaskName, label,
            string.Join("，", progress.Targets.Select(x => $"{x.ItemName} {x.CountedCount}/{x.TargetCount}")));
    }

    private async Task<bool> WaitForRewardResultReady(BvPage page)
    {
        var closeRect = ScaleRect(850, 960, 220, 35);

        for (var i = 0; i < 20; i++)
        {
            var closeRegion = page.Ocr(closeRect)
                .FirstOrDefault(r => r.Text.Contains("Click on an empty area to continue", StringComparison.Ordinal));
            if (closeRegion != null)
            {
                return true;
            }

            await _runtime.Delay(300, _ct);
        }

        return false;
    }

    /// <summary>
    /// Click "Use Original Resin" in the fixed area of ​​the World Boss award interface.
    /// </summary>
    /// <param name="page">Current visual positioning page. </param>
    /// <returns>Return true when successfully clicked and waiting for the use button to disappear; return false when replenishing the original resin or timeout is recognized. </returns>
    private async Task<bool> TryUseOriginalResinOnRewardPrompt(BvPage page)
    {
        var useRect = ScaleRect(850, 740, 250, 35);

        try
        {
            await page.Locator("Use original resin", useRect).ClickUntilDisappears(3000);
            await _runtime.Delay(1000, _ct);
            return true;
        }
        catch (TimeoutException e)
        {
            var supplementRegions = await page.Locator("Replenish original resin", useRect).TryWaitFor(1000);
            if (supplementRegions.Count > 0)
            {
                _stopReason = ResinStopReason.ResinExhausted;
                _logger.LogInformation("{Name}: The award receiving interface prompts to replenish the original resin. The current original resin is insufficient.", TaskName);
            }
            else
            {
                _stopReason = ResinStopReason.NoUsableOption;
                _logger.LogWarning("{Name}: Failed to click “Use Original Resin” on the World Boss award interface, reason: {Reason}", TaskName, e.Message);
            }

            return false;
        }
    }

    /// <summary>
    /// Close prompt for replenishing original resin
    /// </summary>
    private async Task CloseResinSupplementPrompt(BvPage page)
    {
        var supplementRect = ScaleRect(850, 730, 250, 60);

        for (var i = 0; i < 50; i++)
        {
            _ct.ThrowIfCancellationRequested();
            var promptExists = page.Ocr(supplementRect).Any(region =>
                region.Text.Contains("Replenish", StringComparison.Ordinal)
                || region.Text.Contains("Original", StringComparison.Ordinal)
                || region.Text.Contains("Resin", StringComparison.Ordinal));
            if (!promptExists)
            {
                return;
            }

            page.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            await page.Wait(300);
        }

        throw new TimeoutException("Close replenishing original resin prompt timeout");
    }

    /// <summary>
    /// Close the award results page and wait to return to the main interface.
    /// </summary>
    /// <exception cref="Exception">Thrown when it fails to return to the main interface after multiple attempts. </exception>
    private async Task CloseRewardResult()
    {
        var page = new BvPage(_runtime, _ct);
        var closeRect = ScaleRect(850, 960, 220, 35);

        for (var i = 0; i < 20; i++)
        {
            using var capture = _runtime.CaptureToRectArea();
            if (Bv.IsInMainUi(capture))
            {
                return;
            }

            var closeRegion = capture.FindMulti(RecognitionObject.Ocr(closeRect))
                .FirstOrDefault(r => r.Text.Contains("Click on an empty area to continue", StringComparison.Ordinal));
            if (closeRegion != null)
            {
                closeRegion.Click();
            }
            else if (i > 5)
            {
                page.Click(960, 540);
            }

            await _runtime.Delay(300, _ct);
        }

        using var finalCapture = _runtime.CaptureToRectArea();
        if (!Bv.IsInMainUi(finalCapture))
        {
            throw new Exception("After receiving the reward, you failed to return to the main interface.");
        }
    }

    /// <summary>
    /// After receiving the prize, reposition for the next round of crusade: interactively start the boss to take the post-war route, the special boss to rerun the special route, and the ordinary boss to return to the end of the route.
    /// </summary>
    private async Task RepositionAfterFight()
    {
        if (AutoBossData.IsTalkToStartBoss(_taskParam.BossName))
        {
            _logger.LogInformation("{Name}: Approach the interaction point again after the battle", TaskName);
            await RunPathingFile($"{_taskParam.BossName}Quickly go to .json after the battle");
            return;
        }

        if (AutoBossData.IsNoPathingSupportBoss(_taskParam.BossName))
        {
            _logger.LogInformation("{Name}: Re-execute the special route to get closer to the boss", TaskName);
            await NavigateToBoss();
            return;
        }

        if (AutoBossData.ShouldRerunRoute(_taskParam.BossName))
        {
            _logger.LogInformation("{Name}: Re-execute the complete route close to the boss", TaskName);
            await RunPathingFile($"{_taskParam.BossName}Go to .json");
            return;
        }

        _logger.LogInformation("{Name}: Approach the boss again and wait 4 seconds", TaskName);
        var routePath = BuildPathingAssetPath($"{_taskParam.BossName}Go to .json");
        var originalTask = PathingTask.BuildFromFilePath(routePath) ?? throw new Exception($"Path file parsing failed: {routePath}");
        var lastPosition = originalTask.Positions.LastOrDefault() ?? throw new Exception("Route file is missing waypoints");
        var repositionTask = new PathingTask
        {
            Info = originalTask.Info,
            Config = originalTask.Config,
            Positions = [lastPosition]
        };

        await RunPathingTask(repositionTask);
        await _runtime.Delay(4000, _ct);
    }

    /// <summary>
    /// Scale the 1080P base rectangle to the current resource scale.
    /// </summary>
    /// <param name="x">Datum X coordinate. </param>
    /// <param name="y">Datum Y coordinate. </param>
    /// <param name="width">base width. </param>
    /// <param name="height">Reference height. </param>
    /// <returns>The scaled rectangle. </returns>
    private Rect ScaleRect(int x, int y, int width, int height)
    {
        return new Rect(ScaleX(x), ScaleY(y), ScaleX(width), ScaleY(height));
    }

    /// <summary>
    /// Scale the 1080P base X length to the current resource scale.
    /// </summary>
    /// <param name="value">Datum length or coordinate. </param>
    /// <returns>The scaled integer value. </returns>
    private int ScaleX(int value)
    {
        return (int)Math.Round(value * AssetScale);
    }

    /// <summary>
    /// Scale the 1080P base Y length to the current asset scale.
    /// </summary>
    /// <param name="value">Datum length or coordinate. </param>
    /// <returns>The scaled integer value. </returns>
    private int ScaleY(int value)
    {
        return (int)Math.Round(value * AssetScale);
    }

}
