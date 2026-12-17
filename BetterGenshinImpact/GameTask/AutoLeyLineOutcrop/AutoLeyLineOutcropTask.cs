using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Handler;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Core.Mask;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;

namespace BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;

/// <summary>
/// Automatic Leyline Flower: Locate the Leyline Flower according to the adventure certificate, go along the node route, fight and receive rewards.
/// </summary>
[SoloTaskInfo(TaskId, "Auto Ley Line Blossom", Group = "Resin and Fighting", Order = 240)]
[SoloTaskSettingsView(typeof(AutoLeyLineOutcropSettingsView), typeof(AutoLeyLineOutcropSettingsViewModel))]
public class AutoLeyLineOutcropTask : ISoloTask<AutoLeyLineOutcropParam, ResinClaimData>
{
    /// <summary>The resin usage methods, types, gears and default settings supported by this task. </summary>
    public static ResinUsageCapability ResinCapability => ResinCapabilities.LeyLineOutcrop;

    /// <summary>
    /// Independent task stability flag.
    /// </summary>
    public const string TaskId = "auto_ley_line_outcrop";

    /// <summary>
    /// Dedicated reason code for this task: The resin has been exhausted and the Leyline Flower challenge has not been executed.
    /// </summary>
    public const string ResinExhaustedReason = SoloTaskReasons.ResinExhausted;

    /// <summary>
    /// Special reason code for this task: There is no matching route strategy for the current Leyline Flower location.
    /// </summary>
    public const string RouteStrategyNotFoundReason = "ley_line_route_not_found";

    /// <summary>
    /// The task name used in logs and notifications.
    /// </summary>
    private const string TaskName = "Auto Ley Line Blossom";

    private readonly ILogger<AutoLeyLineOutcropTask> _logger = App.GetLogger<AutoLeyLineOutcropTask>();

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
    private AutoLeyLineOutcropParam _taskParam = null!;

    /// <summary>
    /// Whether it is a dragon mode (without teleporting to the Seven-Heaven Statue first), assign values ​​from parameters at the beginning of RunAsync.
    /// </summary>
    private bool _oneDragonMode;

    /// <summary>
    /// Did "The corresponding Leyline Flower strategy not found" appear during this run?
    /// </summary>
    private bool _routeStrategyNotFound;
    private ITpTask _tpTask = null!;

    /// <summary>
    /// Backpack Mora Scanner
    /// </summary>
    private MoraFromInventoryScanner _moraFromInventoryScanner = null!;
    private readonly ReturnMainUiTask _returnMainUiTask;
    private SwitchPartyTask? _switchPartyTask;
    private ISystemInfo _systemInfo = null!;

    private CancellationToken _ct;

    /// <summary>
    /// Automatic pickup enabled for this task will be revoked at the end of the task
    /// </summary>
    private IDisposable? _autoPickLease;

    private AutoLeyLineConfigData? _configData;
    private NodeData? _nodeData;

    private double _leyLineX;
    private double _leyLineY;
    /// <summary>The prize collection target and consumption record are unified this time. </summary>
    private ResinClaimSelector _selector = null!;
    /// <summary>The internal upper limit of the number of times to receive rewards in this batch, and the parameters will not be rewritten. </summary>
    private int _targetRunTimes;
    /// <summary>Subsequent routes and challenges will be stopped after there are no available options to claim the prize. </summary>
    private bool _rewardStopped;
    /// <summary>The reason for the end of this resin. </summary>
    private ResinStopReason _stopReason;
    private int _currentRunTimes;
    private int _recheckCount;
    private int _consecutiveFailureCount;

    /// <summary>Whether all material targets have been achieved. </summary>
    private bool _itemStopReached;

    /// <summary>Flower of Revelation reward stopped backpack baseline. </summary>
    private Dictionary<string, int>? _expBaseline;

    /// <summary>The hidden gold flower reward stops the Mora baseline. </summary>
    private int? _moraBaseline;
    private DateTime _lastRewardNavLog = DateTime.MinValue;

    private RecognitionObject? _paimonMenuRo;
    private RecognitionObject? _boxIconRo;
    private RecognitionObject? _mapSettingButtonRo;
    private RecognitionObject? _handbookTrackActionRo;
    private RecognitionObject? _ocrRo1;
    private RecognitionObject? _ocrRo2;
    private RecognitionObject? _ocrRo3;
    private readonly RecognitionObject _ocrRoThis = RecognitionObject.OcrThis;

    private readonly Dictionary<string, Mat> _templateCache = new();

    private const int MaxRecheckCount = 3;
    private const int MaxConsecutiveFailures = 5;
    private const int MaxCountryScrollAttempts = 8;
    private const int CountryScrollDelayMs = 250;
    private const double CountryListLeftRatio = 0.55;
    private const double CountryListTopRatio = 0.15;
    private const double CountryListRightRatio = 0.95;
    private const double CountryListVisibleBottomRatio = 0.74;
    private const string OcrFlowOverlayKey = "AutoLeyLineOutcrop.OcrFlow";
    private const string OcrFightOverlayKey = "AutoLeyLineOutcrop.OcrFight";
    private const int OcrOverlayRenderLeadMs = 300;
    private const int KazuhaPickupPostSkillWaitMs = 3000;
    private static readonly TimeSpan LeyLineFightSeekInitialDelay = TimeSpan.FromSeconds(2);
    private static readonly Rect HandbookTrackActionButtonRoi = new(ScaleTo1080(1120), ScaleTo1080(680), ScaleTo1080(700), ScaleTo1080(320));
    private static readonly System.Drawing.Pen OcrOverlayPen = new(System.Drawing.Color.Lime, 2);
    private static readonly object PickLock = new();
    private bool _friendshipTeamSwitched;

    /// <summary>
    /// Create automatic Leyline Flower tasks. Business parameters are passed in via <see cref="RunAsync"/>.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoLeyLineOutcropTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _returnMainUiTask = new ReturnMainUiTask(runtime);
    }

    /// <summary>
    /// Run automatic leyline flowers.
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>
    /// If the parameter is invalid, it returns Failed(invalid_parameter); if the resin is exhausted and not executed, it returns Skipped(resin_exhausted);
    /// If an unmatched Leyline route strategy occurs, it returns Failed(ley_line_route_not_found); otherwise, it returns Unverified if it ends normally.
    /// </returns>
    public async Task<SoloTaskResult<ResinClaimData>> RunAsync(AutoLeyLineOutcropParam param, CancellationToken ct)
    {
        param.ResolveResinUsage();
        if (param.ResinUsage.Validate(ResinCapability) is { } problem)
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, problem);
        _selector = new ResinClaimSelector(param.ResinUsage, ResinCapability);
        _currentRunTimes = 0;
        _recheckCount = 0;
        _rewardStopped = false;
        _stopReason = ResinStopReason.ResinExhausted;
        // 1. Parameter verification: Invalid parameters will directly return failure without any game operation.
        var invalidReason = ValidateParam(param);
        if (invalidReason != null)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, invalidReason);
        }

        // 2. Save the parameters of this run (original constructor parameters)
        _taskParam = param;
        _oneDragonMode = param.OneDragonMode;
        _routeStrategyNotFound = false;
        _ct = ct;
        _itemStopReached = false;
        _expBaseline = null;
        _moraBaseline = null;
        Notify.Event(NotificationEvent.LeyLineStart).Success($"{TaskName}Start");

        try
        {
            Initialize();
            var runTimesValue = await CalculateTargetRunTimes();
            if (runTimesValue <= 0)
            {
                // Resin exhausted: conditions not met, challenge not executed
                Logger.LogInformation("Mission ended: {Msg}", "The resin is exhausted and the mission is over.");
                return SoloTaskResult.Skipped(SoloTaskReasons.ResinExhausted, ResinUsageText.Skipped);
            }

            await PrepareForLeyLineRun();
            await CaptureLeylineBaselineAsync();
            await RunLeyLineChallenges();

            if (_taskParam.ResinUsage.Mode == ResinUsageMode.Exhaust && !_rewardStopped)
            {
                await RecheckResinAndContinue();
            }

            // 3. Summary results: Unmatched route strategies in the process are considered business failures.
            if (_routeStrategyNotFound)
            {
                return SoloTaskResult.Failed(RouteStrategyNotFoundReason, "No corresponding Leyline Flower strategy found");
            }

            // Any achievement of the number of awards or material targets will be settled as target completion and a success will be returned; premature termination due to insufficient resin will be regarded as "executed, not verified".
            return ResinClaimResults.Complete(_selector,
                _selector.IsTargetReached || _itemStopReached ? ResinStopReason.TargetReached : _stopReason,
                "The Leyline Flower process has ended", true, targetItemsReached: _itemStopReached);
        }
        catch (Exception e) when (e is NormalEndException or OperationCanceledException)
        {
            // Cancel or the running environment is stopped: continue to throw upward after recording and no longer swallow it
            Logger.LogInformation("Mission ended: {Msg}", e.Message);
            throw;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Automatic Leyline Flower execution failed");
            _logger.LogError("Automatic Leyline Flower execution failed:" + e.Message);
            Notify.Event(NotificationEvent.LeyLineInfo).Error($"Mission failed: {e.Message}");
            throw new Exception($"Automatic Leyline Flower execution failed: {e.Message}", e);
        }
        finally
        {
            try
            {
                try
                {
                    await EnsureExitRewardPage();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "After the Leyline Flower ended, the attempt to exit the reward interface failed.");
                }
                finally
                {
                    _autoPickLease?.Dispose();
                    _autoPickLease = null;
                    ClearOcrOverlayKeys();
                }
            }
            finally
            {
                Notify.Event(NotificationEvent.LeyLineEnd).Success($"{TaskName}End");
            }
        }
    }

    private void Initialize()
    {
        _systemInfo = _runtime.SystemInfo;
        _tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, _ct);
        _moraFromInventoryScanner = new MoraFromInventoryScanner(_runtime, _logger);
        NormalizeSettings();
        LoadConfigData();
        LoadRecognitionObjects();
    }

    /// <summary>
    /// Verify the business parameters of this run (number of times, type, country, team and material goals).
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <returns>The Chinese reason is returned when the parameter is invalid; null</returns> is returned when it is valid.
    private static string? ValidateParam(AutoLeyLineOutcropParam param)
    {
        // The number of times and timeout must be positive numbers (consistent with the verification of Pulonia’s original executor)
        if (param.Timeout < 1)
        {
            return "Leyline flower timeout must be a positive number.";
        }

        if (string.IsNullOrWhiteSpace(param.LeyLineOutcropType))
        {
            return "Leyline flower type not selected";
        }

        if (param.LeyLineOutcropType != "flower of revelation" && param.LeyLineOutcropType != "Hidden gold flower")
        {
            return "Leyline flower type is invalid, please choose again";
        }

        if (string.IsNullOrWhiteSpace(param.Country))
        {
            return "Country is not configured";
        }

        if (!string.IsNullOrWhiteSpace(param.FriendshipTeam) && string.IsNullOrWhiteSpace(param.Team))
        {
            return "When configuring a favor team, you must configure a combat team";
        }

        if (param.TargetItems.Count > 0)
        {
            try
            {
                TargetItemCatalog.Instance.ValidateLeylineSettings(param.LeyLineOutcropType, param.TargetItems);
            }
            catch (TargetItemConfigurationException e)
            {
                return e.Message;
            }
        }

        return null;
    }

    /// <summary>
    /// Standardize the combat configuration and timeout in this parameter (the parameter has passed <see cref="ValidateParam"/> verification).
    /// </summary>
    private void NormalizeSettings()
    {
        _taskParam.FightConfig ??= new AutoLeyLineOutcropFightConfig();

        if (string.IsNullOrWhiteSpace(_taskParam.FightConfig.StrategyName) && _taskParam.Timeout > 0)
        {
            _taskParam.FightConfig.Timeout = _taskParam.Timeout;
        }

        if (_taskParam.FightConfig.Timeout <= 0)
        {
            _taskParam.FightConfig.Timeout = _taskParam.Timeout > 0 ? _taskParam.Timeout : 120;
        }
        else
        {
            _taskParam.Timeout = _taskParam.FightConfig.Timeout;
        }
    }

    private void LoadConfigData()
    {
        // Load and validate the static ley line route config from disk.
        var workDir = Global.Absolute(@"GameTask\AutoLeyLineOutcrop");
        var configPath = Path.Combine(workDir, "Assets", "config.json");
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException("config.json not found", configPath);
        }

        var json = File.ReadAllText(configPath);
        _configData = JsonSerializer.Deserialize<AutoLeyLineConfigData>(json)
                      ?? throw new Exception("config.json parsing failed");
    }

    private void LoadRecognitionObjects()
    {
        // Template ROIs are tuned for the 1080p capture region.
        _paimonMenuRo = BuildTemplate("Assets/icon/paimon_menu.png", new Rect(0, 0, ScaleTo1080(640), ScaleTo1080(216)));
        _boxIconRo = BuildTemplate("Assets/icon/box.png");
        _mapSettingButtonRo = BuildTemplate("Assets/icon/map_setting_button.bmp");
        _handbookTrackActionRo = BuildTemplate("Assets/icon/handbook_track_action_left.png", HandbookTrackActionButtonRoi, 0.72);

        _ocrRo1 = RecognitionObject.Ocr(ScaleTo1080(800), ScaleTo1080(200), ScaleTo1080(300), ScaleTo1080(100));
        _ocrRo2 = RecognitionObject.Ocr(ScaleTo1080(0), ScaleTo1080(200), ScaleTo1080(300), ScaleTo1080(300));
        // The creations placed by other players will have additional options such as "Demolition" to push the "Contact Leyline Overflow" upwards out of the original identification area.
        _ocrRo3 = RecognitionObject.Ocr(ScaleTo1080(1200), ScaleTo1080(300), ScaleTo1080(300), ScaleTo1080(520));
    }

    private static int ScaleTo1080(int value)
    {
        // CaptureToRectArea returns a 1080p region already.
        return value;
    }

    private RecognitionObject BuildTemplate(string relativePath, Rect? roi = null, double threshold = 0.8)
    {
        // Cache + scale templates to the current asset scale to keep matching stable.
        var mat = LoadTemplate(relativePath);
        var ro = RecognitionObject.TemplateMatch(mat);
        ro.Threshold = threshold;
        if (roi.HasValue)
        {
            ro.RegionOfInterest = roi.Value;
        }

        return ro;
    }

    private Mat LoadTemplate(string relativePath)
    {
        if (_templateCache.TryGetValue(relativePath, out var cached))
        {
            return cached;
        }

        var workDir = Global.Absolute(@"GameTask\AutoLeyLineOutcrop");
        var fullPath = Path.Combine(workDir, relativePath.Replace("/", Path.DirectorySeparatorChar.ToString()));
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Template material not found", fullPath);
        }

        var mat = Mat.FromStream(File.OpenRead(fullPath), ImreadModes.Color);
        // Resize once and reuse to avoid repeated scaling during recognition.
        var scaled = ResizeHelper.Resize(mat, _systemInfo.AssetScale);
        _templateCache[relativePath] = scaled;
        return scaled;
    }

    /// <summary>Only precalculate the batch upper limit based on the resin allowed this time, and do not rewrite the JS compatible Count or unified parameters. </summary>
    private async Task<int> CalculateTargetRunTimes()
    {
        var result = await CalCountByResin();
        var remaining = ResinExecutionRules.TargetRunCount(_taskParam.ResinUsage, result.Count, _selector.ClaimCount);
        _targetRunTimes = _currentRunTimes + remaining;
        var text = "Resin usage statistics results:\n"
            + $"Original resin times: {result.OriginalResinTimes}\nConcentrated resin times: {result.CondensedResinTimes}\n"
            + $"The number of instant resins: {result.TransientResinTimes}\nThe number of fragile resins: {result.FragileResinTimes}\n"
            + $"Number of times in this batch: {remaining}";
        Notify.Event(NotificationEvent.LeyLineInfo).Send(text);
        return remaining;
    }

    private async Task PrepareForLeyLineRun()
    {
        await EnsureExitRewardPage();
        await _returnMainUiTask.Start(_ct);
        if (!_oneDragonMode)
        {
            await _tpTask.TpToStatueOfTheSeven();
        }

        if (!string.IsNullOrWhiteSpace(_taskParam.Team))
        {
            await TrySwitchPartyAndSync(_taskParam.Team);
        }

        _autoPickLease?.Dispose();
        _autoPickLease = TaskTriggerDispatcher.Instance().AddTrigger("AutoPick");
    }

    private async Task RunLeyLineChallenges()
    {
        while (!_itemStopReached && _currentRunTimes < _targetRunTimes && !_rewardStopped && !_selector.IsTargetReached)
        {
            await FindLeyLineOutcropByBook(_taskParam.Country, _taskParam.LeyLineOutcropType);

            var foundStrategy = await ExecuteMatchingStrategy();
            if (!foundStrategy)
            {
                HandleNoStrategyFound();
                return;
            }
        }
    }

    private async Task<bool> ExecuteMatchingStrategy()
    {
        if (_configData?.LeyLinePositions == null)
        {
            throw new Exception("Leyline flower strategy configuration is missing");
        }

        if (!_configData.LeyLinePositions.TryGetValue(_taskParam.Country, out var positions))
        {
            return false;
        }

        foreach (var position in positions)
        {
            if (IsNearPosition(_leyLineX, _leyLineY, position.X, position.Y, _configData.ErrorThreshold))
            {
                _logger.LogInformation("Matching strategy: {Strategy} order={Order}", position.Strategy, position.Order);
                await ExecutePathsUsingNodeData(position);
                return true;
            }
        }

        return false;
    }

    private static bool IsNearPosition(double x1, double y1, double x2, double y2, double threshold)
    {
        return Math.Abs(x1 - x2) <= threshold && Math.Abs(y1 - y2) <= threshold;
    }

    private async Task ExecutePathsUsingNodeData(LeyLinePosition position)
    {
        try
        {
            // Map node graph provides the walking routes for each ley line position.
            var nodeData = await LoadNodeData();
            var targetNode = FindTargetNodeByPosition(nodeData, position.X, position.Y);
            if (targetNode == null)
            {
                await EnsureExitRewardPage();
                return;
            }

            var paths = FindPathsToTarget(nodeData, targetNode);
            if (paths.Count == 0)
            {
                await EnsureExitRewardPage();
                return;
            }

            var optimal = SelectOptimalPath(paths);
            await ExecutePath(optimal);

            if (_itemStopReached || _currentRunTimes >= _targetRunTimes || _rewardStopped || _selector.IsTargetReached)
            {
                return;
            }

            var currentNode = targetNode;
            while (!_itemStopReached && currentNode.Next.Count > 0 && _currentRunTimes < _targetRunTimes && !_rewardStopped && !_selector.IsTargetReached)
            {
                if (currentNode.Next.Count == 1)
                {
                    var next = currentNode.Next[0];
                    var nextNode = nodeData.Nodes.FirstOrDefault(n => n.Id == next.Target);
                    if (nextNode == null)
                    {
                        await EnsureExitRewardPage();
                        return;
                    }

                    var path = new PathInfo
                    {
                        StartNode = currentNode,
                        TargetNode = nextNode,
                        Routes = [next.Route]
                    };
                    await ExecutePath(path);
                    currentNode = nextNode;
                }
                else
                {
                    // Multiple branches: re-locate the ley line position before deciding the route.
                    var originalX = _leyLineX;
                    var originalY = _leyLineY;

                    await _returnMainUiTask.Start(_ct);
                    await _tpTask.OpenBigMapUi();
                    var found = await LocateLeyLineOutcrop(_taskParam.LeyLineOutcropType);
                    await _returnMainUiTask.Start(_ct);

                    if (!found)
                    {
                        _leyLineX = originalX;
                        _leyLineY = originalY;
                        await EnsureExitRewardPage();
                        return;
                    }

                    var selected = SelectBranchRoute(nodeData, currentNode);
                    if (selected == null)
                    {
                        _leyLineX = originalX;
                        _leyLineY = originalY;
                        await EnsureExitRewardPage();
                        return;
                    }

                    var path = new PathInfo
                    {
                        StartNode = currentNode,
                        TargetNode = selected.Value.Node,
                        Routes = [selected.Value.Route]
                    };
                    await ExecutePath(path);
                    currentNode = selected.Value.Node;
                }
            }
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("Battle lost", StringComparison.OrdinalIgnoreCase))
            {
                _consecutiveFailureCount++;
                if (_consecutiveFailureCount >= MaxConsecutiveFailures)
                {
                    await EnsureExitRewardPage();
                    throw new Exception($"Failed {MaxConsecutiveFailures} consecutive battles, the mission is terminated");
                }

                await EnsureExitRewardPage();
                _logger.LogInformation("The battle failed, and we searched for the Leyline Flower again.");
                return;
            }

            await EnsureExitRewardPage();
            throw;
        }
    }

    private (string Route, Node Node)? SelectBranchRoute(NodeData nodeData, Node currentNode)
    {
        string? selectedRoute = null;
        Node? selectedNode = null;
        var closest = double.MaxValue;

        foreach (var next in currentNode.Next)
        {
            var branchNode = nodeData.Nodes.FirstOrDefault(n => n.Id == next.Target);
            if (branchNode == null)
            {
                continue;
            }

            var distance = Calculate2DDistance(_leyLineX, _leyLineY, branchNode.Position.X, branchNode.Position.Y);
            if (distance < closest)
            {
                closest = distance;
                selectedRoute = next.Route;
                selectedNode = branchNode;
            }
        }

        if (selectedRoute == null || selectedNode == null)
        {
            return null;
        }

        return (selectedRoute, selectedNode);
    }

    private static double Calculate2DDistance(double x1, double y1, double x2, double y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private Node? FindTargetNodeByPosition(NodeData nodeData, double x, double y)
    {
        const double errorThreshold = 50;
        return nodeData.Nodes.FirstOrDefault(node =>
            node.Type == "blossom" &&
            Math.Abs(node.Position.X - x) <= errorThreshold &&
            Math.Abs(node.Position.Y - y) <= errorThreshold);
    }

    private List<PathInfo> FindPathsToTarget(NodeData nodeData, Node targetNode)
    {
        return BreadthFirstPathSearch(nodeData, targetNode);
    }

    private List<PathInfo> BreadthFirstPathSearch(NodeData nodeData, Node targetNode)
    {
        var validPaths = new List<PathInfo>();
        var teleportNodes = nodeData.Nodes.Where(n => n.Type == "teleport").ToList();
        var nodeMap = nodeData.Nodes.ToDictionary(n => n.Id, n => n);

        foreach (var startNode in teleportNodes)
        {
            var queue = new Queue<(Node Node, PathInfo Path, HashSet<int> Visited)>();
            // BFS ensures we prefer shorter paths from each teleport node.
            queue.Enqueue((startNode, new PathInfo
            {
                StartNode = startNode,
                TargetNode = targetNode,
                Routes = new List<string>()
            }, new HashSet<int> { startNode.Id }));

            while (queue.Count > 0)
            {
                var (current, path, visited) = queue.Dequeue();
                if (current.Id == targetNode.Id)
                {
                    validPaths.Add(path);
                    continue;
                }

                foreach (var next in current.Next)
                {
                    if (visited.Contains(next.Target))
                    {
                        continue;
                    }

                    if (!nodeMap.TryGetValue(next.Target, out var nextNode))
                    {
                        continue;
                    }

                    var newRoutes = new List<string>(path.Routes) { next.Route };
                    var newVisited = new HashSet<int>(visited) { next.Target };
                    queue.Enqueue((nextNode, new PathInfo
                    {
                        StartNode = path.StartNode,
                        TargetNode = targetNode,
                        Routes = newRoutes
                    }, newVisited));
                }
            }
        }

        validPaths.AddRange(FindReversePathsIfNeeded(nodeData, targetNode, validPaths));
        return validPaths;
    }

    private static List<PathInfo> FindReversePathsIfNeeded(NodeData nodeData, Node targetNode, List<PathInfo> existingPaths)
    {
        if (existingPaths.Count > 0 || targetNode.Prev.Count == 0)
        {
            return [];
        }

        // Fallback: allow a single hop into the target when no forward path exists.
        var reversePaths = new List<PathInfo>();
        var nodeMap = nodeData.Nodes.ToDictionary(n => n.Id, n => n);

        foreach (var prevNodeId in targetNode.Prev)
        {
            if (!nodeMap.TryGetValue(prevNodeId, out var prevNode))
            {
                continue;
            }

            var teleportNodes = nodeData.Nodes.Where(node =>
                node.Type == "teleport" && node.Next.Any(route => route.Target == prevNode.Id)).ToList();

            foreach (var teleportNode in teleportNodes)
            {
                var route = teleportNode.Next.FirstOrDefault(r => r.Target == prevNode.Id);
                var nextRoute = prevNode.Next.FirstOrDefault(r => r.Target == targetNode.Id);
                if (route == null || nextRoute == null)
                {
                    continue;
                }

                reversePaths.Add(new PathInfo
                {
                    StartNode = teleportNode,
                    TargetNode = targetNode,
                    Routes = [route.Route, nextRoute.Route]
                });
            }
        }

        return reversePaths;
    }

    private static PathInfo SelectOptimalPath(List<PathInfo> paths)
    {
        if (paths.Count == 0)
        {
            throw new Exception("No path available");
        }

        return paths.OrderBy(p => p.Routes.Count).First();
    }

    private async Task ExecutePath(PathInfo path)
    {
        foreach (var routePath in path.Routes)
        {
            await RunPathingFile(routePath);
        }

        var lastRoute = path.Routes.Last();
        var targetRoute = BuildTargetRoute(lastRoute);
        var rerunRoute = BuildRerunRoute(lastRoute);
        var fromTeleportStart = "teleport".Equals(path.StartNode.Type, StringComparison.OrdinalIgnoreCase);
        await ProcessLeyLineOutcrop(_taskParam.FightConfig.Timeout, targetRoute, rerunRoute, fromTeleportStart);

        var rewardSuccess = await AttemptReward();
        if (!rewardSuccess)
        {
            // The resin reason ends normally and will not be treated as route or battle failure and retried; the material target mode is also settled based on the resin result.
            if (_rewardStopped)
            {
                if (_taskParam.TargetItems.Count > 0)
                {
                    _logger.LogInformation("Leyline Flower: Insufficient resin or no available resin options, not all material goals achieved");
                }

                return;
            }

            throw new Exception("Unable to claim rewards");
        }

        await TryScanDropsAfterReward();
        await TryEvaluateLeylineTargetItemAsync();
        _consecutiveFailureCount = 0;
    }

    /// <summary>
    /// When the material target mode is started, the backpack baseline is recorded, and subsequent judgments are made in increments.
    /// </summary>
    private async Task CaptureLeylineBaselineAsync()
    {
        if (_taskParam.TargetItems.Count == 0)
        {
            return;
        }

        if (_taskParam.LeyLineOutcropType == "Hidden gold flower")
        {
            _moraBaseline = await ScanMoraWithRetryAsync();
            if (_moraBaseline == null)
            {
                throw new Exception("Mora backpack scan failed, unable to establish reward baseline");
            }

            _logger.LogInformation("Leyline Flower: Mora Baseline {Mora}", _moraBaseline.Value);
        }
        else if (_taskParam.LeyLineOutcropType == "flower of revelation")
        {
            _expBaseline = await ScanExpBooksWithRetryAsync();
            if (_expBaseline == null)
            {
                throw new Exception("The experience book backpack scan failed and the reward baseline could not be established.");
            }

            _logger.LogInformation("Leyline Flower: Experience Book Baseline {Baseline}",
                string.Join("，", _expBaseline.Select(x => $"{x.Key} {x.Value}")));
        }
    }

    /// <summary>
    /// After each round of receiving rewards, the backpack is scanned again, and the material target is determined according to the increment of this task.
    /// </summary>
    private async Task TryEvaluateLeylineTargetItemAsync()
    {
        if (_taskParam.TargetItems.Count == 0)
        {
            return;
        }

        try
        {
            var catalog = TargetItemCatalog.Instance;
            var gains = new Dictionary<string, int>(StringComparer.Ordinal);
            if (_taskParam.LeyLineOutcropType == "Hidden gold flower")
            {
                var current = await ScanMoraWithRetryAsync();
                if (current == null)
                {
                    _logger.LogWarning("Leyline Flower: Mora scan failed this round and the material target progress is not updated.");
                    return;
                }

                gains[catalog.LeylineMoraItemName] = Math.Max(0, current.Value - (_moraBaseline ?? 0));
            }
            else
            {
                var current = await ScanExpBooksWithRetryAsync();
                if (current == null)
                {
                    _logger.LogWarning("Leyline Flower: This round of experience book scanning failed, and the material target progress will not be updated.");
                    return;
                }

                foreach (var item in catalog.LeylineExpItems)
                {
                    var baseline = _expBaseline?.TryGetValue(item.Name, out var value) == true ? value : 0;
                    var currentCount = current.TryGetValue(item.Name, out var count) ? count : 0;
                    gains[item.Name] = Math.Max(0, currentCount - baseline);
                }
            }

            var progress = catalog.CalculateLeyline(_taskParam.TargetItems, gains);
            _itemStopReached = progress.AllSatisfied;
            _logger.LogInformation("Leyline Flower: Material Target Progress {Progress}",
                string.Join("，", progress.Targets.Select(x => $"{x.ItemName} {x.CountedCount}/{x.TargetCount}")));
            if (_itemStopReached)
            {
                _logger.LogInformation("Leyline Flower: All material goals have been achieved");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Leyline Flower: This round of backpack scan failed, continue the mission");
        }
    }

    /// <summary>
    /// Count the current number of backpacks in the three levels of experience books.
    /// </summary>
    private async Task<Dictionary<string, int>> CountExpBooksAsync()
    {
        var itemNames = TargetItemCatalog.Instance.LeylineExpItems.Select(x => x.Name).ToList();
        var param = new CountInventoryItemParam
        {
            ItemNames = itemNames,
            StopByItemSort = true
        };
        var result = await new CountInventoryItem(_runtime).RunAsync(param, _ct);
        return result.Data?.Counts ?? [];
    }

    /// <summary>
    /// Scan for Mora and try again if failed, for a total of two attempts.
    /// </summary>
    private async Task<int?> ScanMoraWithRetryAsync()
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                var result = await _moraFromInventoryScanner.ScanAsync(InputHub.Foreground, _ct);
                if (result != null)
                {
                    return result;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Leyline Flower: Mora scan failed ({Attempt}th time)", attempt);
            }

            _ct.ThrowIfCancellationRequested();
            if (attempt < 2)
            {
                await _runtime.Delay(500, _ct);
            }
        }

        return null;
    }

    /// <summary>
    /// Scan the experience book and try again if it fails, for a total of two attempts.
    /// </summary>
    private async Task<Dictionary<string, int>?> ScanExpBooksWithRetryAsync()
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                var result = await CountExpBooksAsync();
                // Backpack scanning will not return 0; unrecognized items will be omitted, and empty results cannot distinguish "three levels are 0"
                // and "No target was identified", so it is required to recognize at least one target to avoid taking recognition failure as a 0 baseline.
                if (result.Count > 0 && result.Values.All(x => x >= 0))
                {
                    return result;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Leyline Flower: Experience book scan failed ({Attempt}th time)", attempt);
            }

            _ct.ThrowIfCancellationRequested();
            if (attempt < 2)
            {
                await _runtime.Delay(500, _ct);
            }
        }

        return null;
    }

    private static string BuildTargetRoute(string routePath)
    {
        return routePath
            .Replace("assets/pathing/", "assets/pathing/target/", StringComparison.OrdinalIgnoreCase)
            .Replace("-rerun", "", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildRerunRoute(string routePath)
    {
        var rerunRoute = routePath
            .Replace("assets/pathing/target/", "assets/pathing/rerun/", StringComparison.OrdinalIgnoreCase)
            .Replace("assets/pathing/", "assets/pathing/rerun/", StringComparison.OrdinalIgnoreCase);

        if (!rerunRoute.Contains("-rerun", StringComparison.OrdinalIgnoreCase))
        {
            rerunRoute = rerunRoute.Replace(".json", "-rerun.json", StringComparison.OrdinalIgnoreCase);
        }

        return rerunRoute;
    }

    private bool PathingFileExists(string routePath)
    {
        var workDir = Global.Absolute(@"GameTask\AutoLeyLineOutcrop");
        var localPath = routePath.Replace("/", Path.DirectorySeparatorChar.ToString());
        var fullPath = Path.Combine(workDir, localPath);
        return File.Exists(fullPath);
    }

    private async Task RunPathingFile(string routePath)
    {
        await _returnMainUiTask.Start(_ct);

        var workDir = Global.Absolute(@"GameTask\AutoLeyLineOutcrop");
        var localPath = routePath.Replace("/", Path.DirectorySeparatorChar.ToString());
        var fullPath = Path.Combine(workDir, localPath);

        var task = PathingTask.BuildFromFilePath(fullPath) ?? throw new Exception("Path file parsing failed");
        var executor = new PathExecutor(_runtime, _config, _ct);
        executor.PartyConfig = BuildLeyLinePathingPartyConfig();
        // The ground vein process retains the original subsequent flower identification, and the pathfinding results do not replace business judgment.
        _ = await executor.Pathing(task);
    }

    private static PathingPartyConfig BuildLeyLinePathingPartyConfig()
    {
        // The leyline path uses programmed default configuration and does not use the fallback logic when the configuration group is disabled.
        return new PathingPartyConfig
        {
            Enabled = true,
            AutoFightEnabled = true,
            SkipPartySwitch = true
        };
    }

    private async Task<NodeData> LoadNodeData()
    {
        if (_nodeData != null)
        {
            return _nodeData;
        }

        var workDir = Global.Absolute(@"GameTask\AutoLeyLineOutcrop");
        var nodePath = Path.Combine(workDir, "Assets", "LeyLineOutcropData.json");
        if (!File.Exists(nodePath))
        {
            throw new FileNotFoundException("LeyLineOutcropData.json not found", nodePath);
        }

        var raw = JsonSerializer.Deserialize<RawNodeData>(File.ReadAllText(nodePath))
                  ?? throw new Exception("Node data parsing failed");
        _nodeData = AdaptNodeData(raw);
        return _nodeData;
    }

    private static NodeData AdaptNodeData(RawNodeData raw)
    {
        var nodes = new List<Node>();
        foreach (var teleport in raw.Teleports)
        {
            nodes.Add(new Node
            {
                Id = teleport.Id,
                Region = teleport.Region,
                Position = teleport.Position,
                Type = "teleport",
                Next = new List<NodeRoute>(),
                Prev = new List<int>()
            });
        }

        foreach (var blossom in raw.Blossoms)
        {
            nodes.Add(new Node
            {
                Id = blossom.Id,
                Region = blossom.Region,
                Position = blossom.Position,
                Type = "blossom",
                Next = new List<NodeRoute>(),
                Prev = new List<int>()
            });
        }

        foreach (var edge in raw.Edges)
        {
            var sourceNode = nodes.FirstOrDefault(n => n.Id == edge.Source);
            var targetNode = nodes.FirstOrDefault(n => n.Id == edge.Target);
            if (sourceNode == null || targetNode == null)
            {
                continue;
            }

            sourceNode.Next.Add(new NodeRoute { Target = edge.Target, Route = edge.Route });
            targetNode.Prev.Add(edge.Source);
        }

        return new NodeData
        {
            Nodes = nodes,
            Indexes = raw.Indexes
        };
    }

    private async Task<bool> LocateLeyLineOutcrop(string type)
    {
        await _runtime.Delay(500, _ct);
        double currentZoom;
        using (var zoomCapture = _runtime.CaptureToRectArea())
        {
            currentZoom = _tpTask.GetBigMapZoomLevel(zoomCapture);
        }
        await _tpTask.AdjustMapZoomLevel(currentZoom, 3.0);

        var iconPath = type == "flower of revelation"
            ? "Assets/icon/Blossom_of_Revelation.png"
            : "Assets/icon/Blossom_of_Wealth.png";

        using var ra = _runtime.CaptureToRectArea();
        var iconRo = BuildTemplate(iconPath);
        var list = ra.FindMulti(iconRo);
        if (list.Count == 0)
        {
            return false;
        }

        var flower = list[0];
        var center = _tpTask.GetBigMapCenterPoint(MapTypes.Teyvat.ToString());
        double mapZoomLevel;
        using (var zoomCapture = _runtime.CaptureToRectArea())
        {
            mapZoomLevel = _tpTask.GetBigMapZoomLevel(zoomCapture);
        }
        var mapScaleFactor = _config.TpConfig.MapScaleFactor;
        _leyLineX = (960 - flower.X - 25) * mapZoomLevel / mapScaleFactor + center.X;
        _leyLineY = (540 - flower.Y - 25) * mapZoomLevel / mapScaleFactor + center.Y;
        return true;
    }

    private void HandleNoStrategyFound()
    {
        // Record business failure, and RunAsync will return Failed after the process ends (the original subsequent process will not be changed)
        _routeStrategyNotFound = true;
        _logger.LogError("No corresponding Leyline Flower strategy found");
        Notify.Event(NotificationEvent.LeyLineInfo).Error("No corresponding Leyline Flower strategy found");
    }

    private async Task<bool> ProcessLeyLineOutcrop(int timeoutSeconds, string targetPath, string rerunPath, bool fromTeleportStart, int retries = 0)
    {
        const int maxRetries = 3;
        if (retries >= maxRetries)
        {
            await EnsureExitRewardPage();
            throw new Exception("Failed to open the Leyline Flower. The maximum number of retries has been reached.");
        }

        await _runtime.Delay(500, _ct);
        _logger.LogDebug("检测地脉花交互状态，重试次数: {Retries}/{MaxRetries}", retries + 1, maxRetries);
        using var capture = _runtime.CaptureToRectArea();
        using var ocrOverlayScope = DrawOcrOverlayScope(capture, OcrFlowOverlayKey, _ocrRo2!.RegionOfInterest, _ocrRo3!.RegionOfInterest);
        await WaitOcrOverlayRenderTick();
        string result1Text;
        string result2Text;
        var result1 = FindSafe(capture, _ocrRo2!);
        var result2 = FindSafe(capture, _ocrRo3!);
        result1Text = result1.Text;
        result2Text = result2.Text;
        _logger.LogDebug("OCR results: result1='{Text1}', result2='{Text2}'", result1Text, result2Text);

        if (IsLeyLineRewardReadyState(capture, result1Text, result2Text))
        {
            _logger.LogDebug("Recognition of Leyline Flower award status");
            await SwitchToFriendshipTeamIfNeeded();
            return true;
        }

        if (ContainsLeyLineFlowerText(result2Text))
        {
            _logger.LogDebug("Recognize the entrance to the Flower of the Earth and try to contact it");
            InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
            await _runtime.Delay(800, _ct);

            using var postInteractCapture = _runtime.CaptureToRectArea();
            result1 = FindSafe(postInteractCapture, _ocrRo2!);
            result2 = FindSafe(postInteractCapture, _ocrRo3!);
            result1Text = result1.Text;
            result2Text = result2.Text;
            _logger.LogDebug("OCR results after contact: result1='{Text1}', result2='{Text2}'", result1Text, result2Text);

            if (IsLeyLineRewardReadyState(postInteractCapture, result1Text, result2Text))
            {
                _logger.LogDebug("After contact, the status of Leyline Flower for receiving prizes is recognized.");
                await SwitchToFriendshipTeamIfNeeded();
                return true;
            }
        }

        if (result2Text.Contains("overflow", StringComparison.Ordinal))
        {
            _logger.LogDebug("Overflow prompt recognized, try to interact");
            InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
            await _runtime.Delay(300, _ct);
            InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
            await _runtime.Delay(500, _ct);
        }
        else if (!ContainsFightText(result1Text))
        {
            var recoverPath = retries == 0
                ? targetPath
                : fromTeleportStart
                    ? targetPath
                    : rerunPath;
            if (!PathingFileExists(recoverPath))
            {
                _logger.LogWarning("The correction path does not exist, fallback target path: {Path}", recoverPath);
                recoverPath = targetPath;
            }

            _logger.LogDebug("The combat prompt is not recognized, and the corrective path is executed: {Path}", recoverPath);
            await RunPathingFile(recoverPath);
            return await ProcessLeyLineOutcrop(timeoutSeconds, targetPath, rerunPath, fromTeleportStart, retries + 1);
        }

        var fightResult = await AutoFight(timeoutSeconds);
        if (!fightResult)
        {
            await EnsureExitRewardPage();
            if (await ProcessResurrect())
            {
                return await ProcessLeyLineOutcrop(timeoutSeconds, targetPath, rerunPath, fromTeleportStart, retries + 1);
            }

            throw new Exception("Battle lost");
        }

        await TryCollectDropsAfterFight();
        await SwitchToFriendshipTeamIfNeeded();
        await AutoNavigateToReward();
        return true;
    }

    private async Task TryCollectDropsAfterFight()
    {
        if (!_taskParam.FightConfig.KazuhaPickupEnabled)
        {
            return;
        }

        try
        {
            var combatScenes = await RunnerContext.Instance.GetCombatScenes(_runtime, _config, _ct);
            if (combatScenes == null)
            {
                _logger.LogWarning("Gathering and picking up after the battle: Team identification failed, skipped");
                return;
            }

            var kazuha = combatScenes.SelectAvatar("Maplehara Manyo");
            if (kazuha != null)
            {
                await TryKazuhaCollect(kazuha);
                return;
            }

            var qin = combatScenes.SelectAvatar("piano");
            if (qin != null)
            {
                await TryQinCollect(combatScenes, qin);
                return;
            }

            _logger.LogDebug("战后聚集拾取：当前队伍无万叶/琴，跳过");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Abnormal gathering pickup after battle");
        }
        finally
        {
            InputHub.ReleaseAll();
        }
    }

    /// <summary>
    /// After receiving the Leyline Flower reward, scan the surrounding drop light beams for a short time and try to get closer to pick it up.
    /// </summary>
    private async Task TryScanDropsAfterReward()
    {
        if (!_taskParam.ScanDropsAfterRewardEnabled)
        {
            return;
        }

        const int maxScanSeconds = 60;
        var scanSeconds = Math.Clamp(_taskParam.ScanDropsAfterRewardSeconds, 0, maxScanSeconds);
        if (scanSeconds <= 0)
        {
            return;
        }

        try
        {
            _logger.LogInformation("After receiving the reward, start scanning the dropped object light beam for {Seconds} seconds", scanSeconds);
            await new ScanPickTask(_runtime, _config).Start(_ct, scanSeconds);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "After receiving the reward, the light beam of the dropped object is abnormal when scanning.");
        }
        finally
        {
            InputHub.ReleaseAll();
        }
    }

    private async Task TryKazuhaCollect(Avatar kazuha)
    {
        _logger.LogInformation("After-war gathering pickup: Start using Maplehara Manyo CEO E pickup");
        await _runtime.Delay(200, _ct);
        if (!kazuha.TrySwitch(10))
        {
            _logger.LogWarning("Post-battle gathering pickup: Failed to switch to Manyo, skipped");
            return;
        }

        _logger.LogInformation("Gather and pick up after the battle: Manyo has been switched, waiting for the elemental combat skills CD");
        await kazuha.WaitSkillCd(_ct);
        await _runtime.SimulateHoldElementalSkillAsync(1000, _ct);
        await _runtime.Delay(200, _ct);

        // Obtain the game screen and conduct double verification of OCR and visual status to confirm whether the long E skill is actually released successfully.
        using (var region = _runtime.CaptureToRectArea())
        {
            // Crop the skill CD area and do HSV color filtering to isolate the white CD numbers
            using var eRa = region.DeriveCrop(AutoFightAssets.Get(region).ECooldownRect);
            using var eRaWhite = OpenCvCommonHelper.InRangeHsv(eRa.SrcMat, new Scalar(0, 0, 235), new Scalar(0, 25, 255));
            var text = OcrFactory.Paddle.OcrWithoutDetector(eRaWhite);
            
            // If a CD value greater than 0 is successfully read, it means that the skill has been released
            var hasOcrCd = double.TryParse(text, out var ocrCd) && ocrCd > 0;  
            // Visually determine whether the current skill icon is highlighted and ready. If it is not lit (false), it also means that the skill release has entered the cooldown period.
            var isVisualReady = Bv.IsSkillReady(region, kazuha.Index, false);  
            
            // When OCR does not read the CD (maybe the skill is not released due to network lag), and the skill icon is still visually lit and ready, it is judged that the release failed.
            if (!hasOcrCd && isVisualReady)
            {
                _logger.LogWarning("Gathering and picking up after the battle: Manyo Cho E release confirmation failed (OCR: {Text}), and subsequent pickup actions are skipped", text);
                return;
            }

            // Updated skill cooling records to prevent interference with subsequent cooling judgments
            kazuha.AfterUseSkill(region);
        }
        await _runtime.SimulateMouseLeftClickLoopAsync(6, _ct);
        await _runtime.Delay(1500, _ct);
        _logger.LogInformation("Gather and pick up after the battle: Manyo's E action is completed, wait for the end of the pick up action");
        await _runtime.Delay(KazuhaPickupPostSkillWaitMs, _ct);
        _logger.LogInformation("Gathering and picking up after the battle: Manyo Cho E’s gathering action is completed");
    }

    private async Task TryQinCollect(CombatScenes combatScenes, Avatar qin)
    {
        _logger.LogInformation("Gathering and picking up after the battle: Use Qin-Chang E to pick up dropped items");
        var find = _taskParam.FightConfig.QinDoublePickUp;
        await _runtime.Delay(150, _ct);
        if (qin.TrySwitch(10))
        {
            var actionsToUse = PickUpCollectHandler.PickUpActions
                .Where(action => action.StartsWith("Qin-long E", StringComparison.OrdinalIgnoreCase))
                .Select(action => action.Replace("Qin-long E", "piano", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            foreach (var actionStr in actionsToUse)
            {
                var pickUpAction = CombatScriptParser.ParseContext(actionStr);
                for (var i = 0; i < 2; i++)
                {
                    await qin.WaitSkillCd(_ct);
                    foreach (var command in pickUpAction.CombatCommands)
                    {
                        command.Execute(combatScenes);
                        Task.Run(() =>
                        {
                            if (Monitor.TryEnter(PickLock))
                            {
                                try
                                {
                                    if (find)
                                    {
                                        using var imagePick = _runtime.CaptureToRectArea();
                                        if (imagePick.Find(AutoPickAssets.Get(imagePick, _config.AutoPickConfig.PickKey).PickRo).IsExist())
                                        {
                                            find = false;
                                        }
                                    }
                                }
                                finally
                                {
                                    Monitor.Exit(PickLock);
                                }
                            }
                        });
                    }

                    if (!find)
                    {
                        break;
                    }

                    if (i == 0)
                    {
                        _logger.LogInformation("Post-War Gathering Pickup: Try performing the Qin-Long E pickup again");
                        qin.AfterUseSkill();
                    }
                    else
                    {
                        break;
                    }
                }

                InputHub.ReleaseAll();
            }
        }
        else
        {
            _logger.LogWarning("Post-battle gathering pickup: Switching to Qin failed, skipped");
        }
    }

    private Region FindSafe(ImageRegion capture, RecognitionObject ro)
    {
        var roi = ro.RegionOfInterest;
        if (roi == default)
        {
            return capture.Find(ro);
        }

        var clamped = roi.ClampTo(capture.Width, capture.Height);
        if (clamped.Width <= 0 || clamped.Height <= 0)
        {
            return new Region();
        }

        if (clamped == roi)
        {
            return capture.Find(ro);
        }

        var cloned = ro.Clone();
        cloned.RegionOfInterest = clamped;
        return capture.Find(cloned);
    }

    private async Task<bool> AutoFight(int timeoutSeconds)
    {
        var fightCts = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        using var autoFightConfigScope = UseLeyLineAutoFightConfigScope();
        // The Leyline Flower battle is split into two parallel links:
        // 1. AutoFightTask continues to execute the combat script and is not responsible for any end determination.
        // 2. RecognizeTextInRegion only determines victory or defeat through OCR, and provides an internal enemy search assistance during the polling gap.
        var fightTask = StartAutoFightWithoutFinishDetect(fightCts.Token);
        var fightResult = await RecognizeTextInRegion(timeoutSeconds * 1000);
        fightCts.Cancel();

        try
        {
            await fightTask;
        }
        catch (Exception ex) when (ex is NormalEndException or TaskCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Auto combat mission ends");
        }
        finally
        {
            InputHub.ReleaseAll();
        }

        return fightResult;
    }

    private Task StartAutoFightWithoutFinishDetect(CancellationToken ct)
    {
        var autoFightConfig = BuildLeyLineAutoFightConfig();
        var strategyPath = BuildAutoFightStrategyPath(autoFightConfig);

        if (CombatStrategyResolver.Parse(strategyPath).Kind is not (CombatStrategyKind.Txt or CombatStrategyKind.AutoSelect))
        {
            var jsonParam = new AutoFightParam
            {
                CombatStrategyPath = strategyPath,
                FightFinishDetectEnabled = false,
                ExpBasedPickupEnabled = false,
                KazuhaPickupEnabled = false,
                PickDropsAfterFightEnabled = false,
                Timeout = autoFightConfig.Timeout > 0 ? autoFightConfig.Timeout : 600,
            };
            // The end of the battle is determined by OCR and the ct control is canceled. The results of the subtask are not involved in the judgment.
            return new AutoFightEntryTask(_runtime, _config).RunAsync(jsonParam, ct);
        }
        else
        {
            var taskParam = new AutoFightParam(strategyPath, autoFightConfig)
            {
                FightFinishDetectEnabled = false,
                CheckBeforeBurst = false
            };
            taskParam.FinishDetectConfig.FastCheckEnabled = false;
            taskParam.FinishDetectConfig.RotateFindEnemyEnabled = false;
            taskParam.PickDropsAfterFightEnabled = false;
            taskParam.KazuhaPickupEnabled = false;
            taskParam.QinDoublePickUp = false;
            taskParam.OnlyPickEliteDropsMode = "DisableAutoPickupForNonElite";
            return new AutoFightEntryTask(_runtime, _config).RunAsync(taskParam, ct);
        }
    }

    private IDisposable UseLeyLineAutoFightConfigScope()
    {
        var allConfig = _config;
        var original = allConfig.AutoFightConfig;
        allConfig.AutoFightConfig = BuildLeyLineAutoFightConfig();
        return new AutoFightConfigScope(allConfig, original);
    }

    private AutoFightConfig BuildLeyLineAutoFightConfig()
    {
        var globalAutoFightConfig = _config.AutoFightConfig;
        var fightConfig = _taskParam.FightConfig;
        if (string.IsNullOrWhiteSpace(fightConfig.StrategyName))
        {
            fightConfig.CopyFromAutoFightConfig(globalAutoFightConfig);
        }

        if (fightConfig.Timeout <= 0)
        {
            fightConfig.Timeout = _taskParam.Timeout > 0 ? _taskParam.Timeout : Math.Max(globalAutoFightConfig.Timeout, 1);
        }

        _taskParam.Timeout = fightConfig.Timeout;
        return fightConfig.ToAutoFightConfig();
    }

    private static string BuildAutoFightStrategyPath(AutoFightConfig config)
    {
        var strategy = CombatStrategyResolver.Resolve(config.StrategyName);
        if (strategy.Kind == CombatStrategyKind.Combo)
            throw new InvalidOperationException("Leyline Flower does not support automatic combo strategy");
        return strategy.Path;
    }

    private async Task<bool> RecognizeTextInRegion(int timeoutMs)
    {
        var start = DateTime.UtcNow;
        var noTextCount = 0;
        var fightTextDetectedAt = DateTime.MinValue;
        var lastSeekAssistAt = DateTime.MinValue;
        // The keyboard and mouse macros have exclusive input and recording perspectives, and external enemy-finding assistance cannot be operated concurrently.
        var seekEnemyEnabled = _taskParam.FightConfig.SeekEnemyEnabled
            && CombatStrategyResolver.Parse(_taskParam.FightConfig.StrategyName).Kind != CombatStrategyKind.KeyMouse;
        var seekEnemyInterval = TimeSpan.FromSeconds(Math.Clamp(_taskParam.FightConfig.SeekEnemyIntervalSeconds, 1, 60));
        var seekEnemyRotaryFactor = Math.Clamp(_taskParam.FightConfig.SeekEnemyRotaryFactor, 1, 13);
        var successKeywords = new[] { "Challenge accomplished", "battle victory", "Challenge successful" };
        var failureKeywords = new[] { "Challenge failed" };

        while ((DateTime.UtcNow - start).TotalMilliseconds < timeoutMs)
        {
            string text;
            bool foundText;
            using (var capture = _runtime.CaptureToRectArea())
            using (var ocrOverlayScope = DrawOcrOverlayScope(capture, OcrFightOverlayKey, _ocrRo1!.RegionOfInterest, _ocrRo2!.RegionOfInterest))
            {
                await WaitOcrOverlayRenderTick();
                var result = capture.Find(_ocrRo1!);
                text = result.Text;
                foundText = RecognizeFightText(capture);
            }

            if (successKeywords.Any(text.Contains))
            {
                // OCR recognizes victory text; treat as success.
                return true;
            }

            if (failureKeywords.Any(text.Contains))
            {
                // OCR recognizes failure text; stop early.
                return false;
            }

            if (!foundText)
            {
                noTextCount++;
                if (noTextCount >= 10)
                {
                    return false;
                }
            }
            else
            {
                var now = DateTime.UtcNow;
                if (fightTextDetectedAt == DateTime.MinValue)
                {
                    fightTextDetectedAt = now;
                }

                noTextCount = 0;
                if (ShouldRunLeyLineFightSeek(seekEnemyEnabled, now, fightTextDetectedAt, lastSeekAssistAt, seekEnemyInterval))
                {
                    lastSeekAssistAt = now;
                    await TrySeekEnemyDuringLeyLineFight(seekEnemyRotaryFactor);
                }
            }

            await _runtime.Delay(1000, _ct);
        }

        return false;
    }

    private static bool ShouldRunLeyLineFightSeek(bool seekEnemyEnabled, DateTime now, DateTime fightTextDetectedAt, DateTime lastSeekAssistAt, TimeSpan seekEnemyInterval)
    {
        if (!seekEnemyEnabled)
        {
            return false;
        }

        if (fightTextDetectedAt == DateTime.MinValue)
        {
            return false;
        }

        if (now - fightTextDetectedAt < LeyLineFightSeekInitialDelay)
        {
            return false;
        }

        return lastSeekAssistAt == DateTime.MinValue || now - lastSeekAssistAt >= seekEnemyInterval;
    }

    private async Task TrySeekEnemyDuringLeyLineFight(int rotaryFactor)
    {
        try
        {
            // isEndCheck=true prevents AutoFightSeek from falling back to any party-screen finish check.
            await AutoFightSeek.SeekAndFightAsync(_runtime, _logger, 0, 0, _ct, true, rotaryFactor);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Internal enemy hunting is abnormal during the Leyline Flower battle");
        }
    }

    private bool RecognizeFightText(ImageRegion captureRegion)
    {
        var result = captureRegion.Find(_ocrRo2!);
        var text = result.Text;
        return ContainsFightText(text);
    }

    private bool IsLeyLineRewardReadyState(ImageRegion capture, string result1Text, string result2Text)
    {
        if (ContainsFightText(result1Text))
        {
            return false;
        }

        return ContainsRewardPromptActionText(result2Text) || HasRewardPrompt(capture);
    }

    private static bool ContainsFightText(string text)
    {
        text = NormalizeLeyLineOcrText(text);
        var keywords = new[] { "knock down", "all", "enemy" };
        return keywords.Any(text.Contains);
    }

    private async Task AutoNavigateToReward()
    {
        const int maxRetry = 3;
        for (var retry = 0; retry < maxRetry; retry++)
        {
            // Reset camera and move in short bursts to re-acquire the chest icon.
            _logger.LogInformation("开始导航到地脉花奖励，尝试 {Retry}/{Max}", retry + 1, maxRetry);
            InputHub.Foreground.Mouse.MiddleButtonClick();
            await _runtime.Delay(300, _ct);

            if (await NavigateTowardReward(60000))
            {
                _logger.LogInformation("Reached the reward claim page");
                return;
            }

            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_X);
            await _runtime.Delay(500, _ct);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
            await _runtime.Delay(1000, _ct);
            InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
            await _runtime.Delay(500, _ct);
        }

        throw new Exception("Navigation to Leyline Flower failed: No reward or interactive text detected after timeout");
    }

    private async Task<bool> NavigateTowardReward(int timeoutMs)
    {
        var start = DateTime.UtcNow;
        try
        {
            while ((DateTime.UtcNow - start).TotalMilliseconds < timeoutMs)
            {
                // If reward UI is detected, stop moving.
                if (await DetectRewardPage())
                {
                    _logger.LogInformation("检测到奖励/交互文字，停止导航");
                    return true;
                }

                using var capture = _runtime.CaptureToRectArea();
                if (_paimonMenuRo != null && capture.Find(_paimonMenuRo).IsEmpty())
                {
                    LogRewardNav("Entered another interface by mistake, try to return to the main interface");
                    await _returnMainUiTask.Start(_ct);
                }

                if (!AdjustViewForReward(capture))
                {
                    // Wait for the icon to re-enter view before moving forward.
                    LogRewardNav("Leyline flower icon misaligned, waiting for repositioning");
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    await _runtime.Delay(1000, _ct);
                    continue;
                }

                LogRewardNav("The Leyline Flower icon has been aligned, let’s start moving forward");
                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                await _runtime.Delay(200, _ct);
            }
        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        }

        return false;
    }

    private bool AdjustViewForReward(ImageRegion capture)
    {
        if (_boxIconRo == null)
        {
            return false;
        }

        // Use the chest icon position to align the camera before moving forward.
        var iconRes = capture.Find(_boxIconRo);
        if (iconRes.IsEmpty())
        {
            LogRewardNav("Leyline flower icon not found");
            return false;
        }

        const int screenCenterX = 960;
        const int screenCenterY = 540;
        const double maxAngle = 10;

        var xOffset = iconRes.X - screenCenterX;
        var yOffset = screenCenterY - iconRes.Y;
        var angleInRadians = Math.Atan2(Math.Abs(xOffset), yOffset);
        var angleInDegrees = angleInRadians * (180 / Math.PI);
        var isAboveCenter = iconRes.Y < screenCenterY;
        var isWithinAngle = angleInDegrees <= maxAngle;

        if (isAboveCenter && isWithinAngle)
        {
            LogRewardNav("The Leyline Flower icon has been aligned, angle: {Angle}", angleInDegrees);
            return true;
        }

        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);

        var moveX = Math.Clamp(xOffset, -300, 300);
        LogRewardNav("Adjust the viewing angle, xOffset={XOffset}, yOffset={YOffset}, angle={Angle}", xOffset, yOffset, angleInDegrees);
        InputHub.Foreground.Mouse.MoveMouseBy(moveX, 0);

        if (!isAboveCenter)
        {
            InputHub.Foreground.Mouse.MoveMouseBy(0, 500);
        }

        return false;
    }

    private async Task<bool> DetectRewardPage()
    {
        using var capture = _runtime.CaptureToRectArea();
        // Bv.FindF is faster for common keywords and avoids OCR misses.
        if (Bv.FindF(capture, "touch") || Bv.FindF(capture, "ley lines") || Bv.FindF(capture, "flower"))
        {
            return true;
        }

        var list = capture.FindMulti(_ocrRoThis);
        foreach (var res in list)
        {
            if (res.Text.Contains("Original resin", StringComparison.Ordinal))
            {
                return true;
            }

            if (res.Text.Contains("touch", StringComparison.Ordinal)
                || res.Text.Contains("ley lines", StringComparison.Ordinal)
                || res.Text.Contains("flower", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private void LogRewardNav(string message, params object[] args)
    {
        var now = DateTime.UtcNow;
        // Throttle log spam during navigation loops.
        if ((now - _lastRewardNavLog).TotalSeconds < 3)
        {
            return;
        }

        _lastRewardNavLog = now;
        if (args.Length == 0)
        {
            _logger.LogInformation(message);
        }
        else
        {
            _logger.LogInformation(message, args);
        }
    }

    private async Task<bool> ProcessResurrect()
    {
        using var capture = _runtime.CaptureToRectArea();
        var list = capture.FindMulti(_ocrRoThis);
        foreach (var res in list)
        {
            if (res.Text.Contains("recovery", StringComparison.Ordinal))
            {
                res.Click();
                await _runtime.Delay(2000, _ct);
                return true;
            }
        }

        return false;
    }

    private async Task SwitchToFriendshipTeamIfNeeded()
    {
        if (string.IsNullOrWhiteSpace(_taskParam.FriendshipTeam))
        {
            _friendshipTeamSwitched = false;
            return;
        }

        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        try
        {
            _friendshipTeamSwitched = await TrySwitchPartyAndSync(_taskParam.FriendshipTeam);
            if (!_friendshipTeamSwitched)
            {
                _logger.LogWarning("Failed to switch favored team, keep current team");
            }
        }
        catch (Exception ex)
        {
            _friendshipTeamSwitched = false;
            _logger.LogWarning(ex, "Failed to switch favorability team!");
        }
    }

    private async Task SwitchBackToCombatTeam()
    {
        if (!_friendshipTeamSwitched || string.IsNullOrWhiteSpace(_taskParam.Team))
        {
            return;
        }

        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        await TrySwitchPartyAndSync(_taskParam.Team);
        _friendshipTeamSwitched = false;
    }

    private async Task<bool> TrySwitchPartyAndSync(string partyName)
    {
        if (string.IsNullOrWhiteSpace(partyName))
        {
            return false;
        }

        _switchPartyTask ??= new SwitchPartyTask(_runtime);
        var success = await _switchPartyTask.Start(partyName, _ct);
        if (success)
        {
            RunnerContext.Instance.PartyName = partyName;
        }

        return success;
    }

    private async Task<bool> AttemptReward(int retryCount = 0)
    {
        const int maxRetry = 3;
        if (retryCount >= maxRetry)
        {
            throw new Exception("Failed to claim rewards");
        }

        InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract);
        await _runtime.Delay(800, _ct);

        if (!await VerifyRewardPage())
        {
            await _returnMainUiTask.Start(_ct);
            await AutoNavigateToReward();
            return await AttemptReward(retryCount + 1);
        }

        if (!await TryUseRewardResin())
        {
            await EnsureExitRewardPage();
            return false;
        }

        if (_friendshipTeamSwitched)
        {
            await SwitchBackToCombatTeam();
        }
        else if (!string.IsNullOrWhiteSpace(_taskParam.FriendshipTeam))
        {
            _logger.LogDebug("This time, the switch to the favored team was not successful. Skip switching back to the combat team.");
        }

        await _runtime.Delay(1200, _ct);
        await EnsureExitRewardPage();
        return true;
    }

    private async Task<bool> VerifyRewardPage()
    {
        using var capture = _runtime.CaptureToRectArea();
        return HasRewardPrompt(capture);
    }

    /// <summary>
    /// Mark the area for this OCR on the mask. Function prompt grouping is not affected by the "Display recognition results" switch and is cleared when Dispose
    /// </summary>
    private IDisposable DrawOcrOverlayScope(ImageRegion capture, string key, params Rect[] rois)
    {
        var group = new MaskWindowDrawingGroup(key, MaskWindowDrawingKind.Feature);
        var drawList = new List<MaskWindowDrawingShape>(rois.Length);
        foreach (var roi in rois)
        {
            var clamped = roi.ClampTo(capture.Width, capture.Height);
            if (clamped.Width <= 0 || clamped.Height <= 0)
            {
                continue;
            }

            drawList.Add(capture.ToMaskWindowDrawingRect(clamped, OcrOverlayPen));
        }

        capture.DrawingBoard.Set(group, drawList);
        return capture.DrawingBoard.Scope(group);
    }

    private void ClearOcrOverlayKeys()
    {
        // At the end of the task, the screenshot area has been released and is taken from the current running environment; when the running environment has been stopped, the unbinding process has cleared the mask and nothing is done here.
        if (_runtime.IsStopping)
        {
            return;
        }

        var drawingBoard = _runtime.MaskWindowDrawingBoard;
        drawingBoard.Clear(OcrFlowOverlayKey);
        drawingBoard.Clear(OcrFightOverlayKey);
    }

    private async Task WaitOcrOverlayRenderTick()
    {
        await Task.Yield();
        await Task.Delay(OcrOverlayRenderLeadMs, _ct);
    }

    /// <summary>Continue to use two-click verification; only record a success after the prize pop-up window disappears to avoid retrying and duplicating accounting. </summary>
    private async Task<bool> TryUseRewardResin()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var (pressed, kind, spent) = await TryUseRewardResinOnce();
            if (pressed)
            {
                await _runtime.Delay(1000, _ct);
                if (!await VerifyRewardPage())
                {
                    _selector.RecordClaim(kind, spent);
                    _currentRunTimes = _selector.ClaimCount;
                    return true;
                }
                _stopReason = ResinStopReason.NoUsableOption;
                _logger.LogDebug("The reward page still exists after clicking on the resin. Be ready to try again after the {Attempt}th time.", attempt + 1);
            }
            await _runtime.Delay(300, _ct);
        }
        _rewardStopped = true;
        return false;
    }

    /// <summary>Try the resins provided by the interface in a fixed order of use; switching gears only affects the original candidates. </summary>
    private async Task<(bool Success, ResinKind Kind, int OriginalSpent)> TryUseRewardResinOnce()
    {
        await ActivateRewardPrompt();
        var regions = CaptureRewardPromptRegions();
        var offered = ResinRewardPrompt.DetectOffered(regions,
            _runtime.SystemInfo.ScaleMax1080PCaptureRect.Width / 2d, _taskParam.GameCultureInfo);
        var candidates = _selector.Candidates(offered);
        if (candidates.Count == 0)
        {
            _stopReason = _selector.IsTargetReached ? ResinStopReason.TargetReached
                : ResinExecutionRules.NoCandidateReason(offered,
                    ResinRewardPrompt.HasShortageHint(regions, _taskParam.GameCultureInfo));
            return (false, default, 0);
        }
        foreach (var kind in candidates)
        {
            if (kind == ResinKind.Original)
            {
                var lines = BuildPromptTextLines(regions);
                var originalLines = lines.Where(text => text.Contains("Original", StringComparison.Ordinal)).ToArray();
                var has20 = originalLines.Any(text => text.Contains("20", StringComparison.Ordinal));
                var has40 = originalLines.Any(text => text.Contains("40", StringComparison.Ordinal));
                var hasDouble = lines.Any(text => text.Contains("double", StringComparison.Ordinal)
                    || text.Contains("2 times", StringComparison.Ordinal));
                var tier = _taskParam.ResinUsage.OriginalTier;
                // By default, double active switching 40 is used, and the rest maintain the current interface; the specified gear is automatically switched.
                var expected = tier == OriginalResinTier.Only20 ? 20
                    : tier == OriginalResinTier.Prefer40 || hasDouble ? 40 : 0;
                if (expected != 0 && !(expected == 20 ? has20 : has40))
                {
                    var switched = await TrySwitchOriginalTier(expected);
                    if (!switched && tier == OriginalResinTier.Only20) continue;
                    if (!switched && tier == OriginalResinTier.Prefer40 && !has20
                        && !await TrySwitchOriginalTier(20)) continue;
                    await _runtime.Delay(300, _ct);
                    regions = CaptureRewardPromptRegions();
                }
            }
            var (success, spent) = await TryPressRewardResin(regions, kind);
            if (success) return (true, kind, spent);
        }
        _stopReason = ResinStopReason.NoUsableOption;
        return (false, default, 0);
    }

    private async Task ActivateRewardPrompt()
    {
        using var capture = _runtime.CaptureToRectArea();
        var titleRoi = GetRewardPromptTitleRoi(capture);
        var titleRegion = CaptureRewardPromptTitleRegion(capture, titleRoi);

        // To align the automatic secret realm processing, first click the title area to activate the pop-up window, and then click the resin use button.
        InputHub.Foreground.Mouse.LeftButtonUp();
        await _runtime.Delay(60, _ct);

        if (titleRegion != null)
        {
            titleRegion.Click();
            _logger.LogDebug("Click on the title of the reward page to activate the pop-up window: text={Text}, x={X}, y={Y}", titleRegion.Text, titleRegion.X, titleRegion.Y);
        }
        else
        {
            capture.Derive(titleRoi).Click();
            _logger.LogDebug("The title OCR of the reward page is split. Go back and click the center of the title area to activate the pop-up window.");
        }

        await _runtime.Delay(800, _ct);
    }

    private Region? CaptureRewardPromptTitleRegion(ImageRegion capture, Rect titleRoi)
    {
        var titleRegions = capture.FindMulti(RecognitionObject.Ocr(titleRoi));
        var mergedLines = MergeTextRegionsByLine(capture, titleRegions);
        return mergedLines.FirstOrDefault(r => IsRewardPromptTitleText(r.Text));
    }

    private static bool IsRewardPromptTitleText(string text)
    {
        text = NormalizeLeyLineOcrText(text);
        return text.Contains("Activate Leyline Flower", StringComparison.Ordinal)
               || text.Contains("Choose activation method", StringComparison.Ordinal)
               || text.Contains("Flower of the Earth Line", StringComparison.Ordinal);
    }

    private List<Region> CaptureRewardPromptRegions()
    {
        using var capture = _runtime.CaptureToRectArea();
        return capture.FindMulti(RecognitionObject.Ocr(GetRewardPromptContentRoi(capture)));
    }

    /// <summary>Always use lifting the left button and waiting, and then call the common line matching and double-click logic. </summary>
    private async Task<(bool Success, int OriginalSpent)> TryPressRewardResin(List<Region> promptRegions, ResinKind kind)
    {
        // Some links will remain in the left-click state, so you need to explicitly lift them once before clicking the use button.
        InputHub.Foreground.Mouse.LeftButtonUp();
        await _runtime.Delay(60, _ct);
        return ResinRewardPrompt.PressUseResin(_runtime, promptRegions, kind, _logger, TaskName, _ct, _taskParam.GameCultureInfo);
    }

    /// <summary> Use the original cutting template of Leyma Flower to cut to 20 or 40, and keep the 800 ms recognition wait after clicking. </summary>
    private async Task<bool> TrySwitchOriginalTier(int expectedNum)
    {
        var switchRo = BuildTemplate("Assets/icon/switch_button.png", null, 0.7);
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(switchRo);
        if (res.IsEmpty())
        {
            return false;
        }

        res.Click();
        await _runtime.Delay(800, _ct);

        using var check = _runtime.CaptureToRectArea();
        var lineTexts = BuildPromptTextLines(check.FindMulti(_ocrRoThis));
        return lineTexts.Any(text => text.Contains(expectedNum.ToString(), StringComparison.Ordinal) && text.Contains("Original", StringComparison.Ordinal));
    }

    private static Rect GetRewardPromptTitleRoi(ImageRegion capture)
    {
        return new Rect(capture.Width / 4, capture.Height * 3 / 20, capture.Width / 2, capture.Height / 4);
    }

    private static Rect GetRewardPromptContentRoi(ImageRegion capture)
    {
        return new Rect(capture.Width / 4, capture.Height / 5, capture.Width / 2, capture.Height * 3 / 5);
    }

    private static List<string> BuildPromptTextLines(IEnumerable<Region> regions)
    {
        return GroupPromptRegionsByLine(regions)
            .Select(line => NormalizeLeyLineOcrText(string.Concat(line.OrderBy(r => r.X).Select(r => r.Text.Trim()))))
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();
    }

    private bool HasRewardPrompt(ImageRegion capture)
    {
        var titleRoi = GetRewardPromptTitleRoi(capture);
        if (CaptureRewardPromptTitleRegion(capture, titleRoi) != null)
        {
            return true;
        }

        var promptRegions = capture.FindMulti(RecognitionObject.Ocr(GetRewardPromptContentRoi(capture)));
        var lineTexts = BuildPromptTextLines(promptRegions);
        return lineTexts.Any(ContainsRewardPromptContentText);
    }

    private static string NormalizeLeyLineOcrText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return text
            .Replace("pulse", "pulse", StringComparison.Ordinal)
            .Replace("touch", "touch", StringComparison.Ordinal)
            .Replace("tree", "Tree", StringComparison.Ordinal)
            .Replace("choose", "select", StringComparison.Ordinal)
            .Replace("choose", "select", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Trim();
    }

    private static bool ContainsLeyLineFlowerText(string text)
    {
        text = NormalizeLeyLineOcrText(text);
        return text.Contains("Flower of the Earth Line", StringComparison.Ordinal)
               || (text.Contains("ley lines", StringComparison.Ordinal) && text.Contains("flower", StringComparison.Ordinal));
    }

    private static bool ContainsRewardPromptActionText(string text)
    {
        text = NormalizeLeyLineOcrText(text);
        return text.Contains("use", StringComparison.Ordinal);
    }

    private static bool ContainsRewardPromptContentText(string text)
    {
        text = NormalizeLeyLineOcrText(text);
        return text.Contains("Original resin", StringComparison.Ordinal)
               || text.Contains("Concentrated resin", StringComparison.Ordinal)
               || text.Contains("Transient Resin", StringComparison.Ordinal)
               || text.Contains("fragile resin", StringComparison.Ordinal)
               || text.Contains("Activate Leyline Flower", StringComparison.Ordinal)
               || text.Contains("Choose activation method", StringComparison.Ordinal)
               || (text.Contains("Resin", StringComparison.Ordinal) && text.Contains("use", StringComparison.Ordinal))
               || text.Contains("Replenish", StringComparison.Ordinal);
    }

    private static List<Region> MergeTextRegionsByLine(Region owner, IEnumerable<Region> regions)
    {
        var merged = new List<Region>();
        foreach (var line in GroupPromptRegionsByLine(regions))
        {
            var orderedLine = line.OrderBy(r => r.X).ToList();
            var left = orderedLine.Min(r => r.X);
            var top = orderedLine.Min(r => r.Y);
            var right = orderedLine.Max(r => r.Right);
            var bottom = orderedLine.Max(r => r.Bottom);
            var mergedRegion = owner.Derive(left, top, right - left, bottom - top);
            mergedRegion.Text = string.Concat(orderedLine.Select(r => r.Text.Trim()));
            merged.Add(mergedRegion);
        }

        return merged.OrderBy(r => r.Y).ThenBy(r => r.X).ToList();
    }

    private static List<List<Region>> GroupPromptRegionsByLine(IEnumerable<Region> regions)
    {
        var ordered = regions
            .Where(r => !string.IsNullOrWhiteSpace(r.Text))
            .OrderBy(r => r.Y)
            .ThenBy(r => r.X)
            .ToList();

        var lines = new List<List<Region>>();
        foreach (var region in ordered)
        {
            var line = lines.FirstOrDefault(candidate => IsSamePromptLine(candidate[0], region));
            if (line == null)
            {
                lines.Add(new List<Region> { region });
            }
            else
            {
                line.Add(region);
            }
        }

        return lines;
    }

    private static bool IsSamePromptLine(Region first, Region second)
    {
        var firstCenter = first.Y + first.Height / 2.0;
        var secondCenter = second.Y + second.Height / 2.0;
        var tolerance = Math.Max(first.Height, second.Height) * 0.6;
        return Math.Abs(firstCenter - secondCenter) <= tolerance;
    }

    private async Task EnsureExitRewardPage()
    {
        const int maxAttempts = 5;
        for (var i = 0; i < maxAttempts; i++)
        {
            if (!await VerifyRewardPage())
            {
                return;
            }

            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            await _runtime.Delay(800, _ct);
        }
    }

    private async Task FindLeyLineOutcropByBook(string country, string type)
    {
        await OpenLeyLineOutcropCountryInHandbook(country, type);

        for (var retry = 0; retry < 3; retry++)
        {
            if (await TryOpenBigMapFromHandbook())
            {
                break;
            }

            if (retry < 2)
            {
                _logger.LogDebug("Failed to open the big map through the Adventure Certificate, reopen the Adventure Certificate, the {Retry}th time", retry + 1);
                await OpenLeyLineOutcropCountryInHandbook(country, type);
            }
            else
            {
                throw new Exception("Failed to open big map");
            }
        }

        var center = _tpTask.GetBigMapCenterPoint(MapTypes.Teyvat.ToString());
        _leyLineX = center.X;
        _leyLineY = center.Y;

        await CancelTrackingInMap();
    }

    private async Task OpenLeyLineOutcropCountryInHandbook(string country, string type)
    {
        await _returnMainUiTask.Start(_ct);
        await _runtime.Delay(1000, _ct);

        InputHub.Foreground.SimulateAction(GIActions.OpenAdventurerHandbook);
        await _runtime.Delay(2500, _ct);

        _runtime.GameRegion1080PPosClick(300, 550);
        await _runtime.Delay(1000, _ct);
        _runtime.GameRegion1080PPosClick(500, 200);
        await _runtime.Delay(1000, _ct);
        _runtime.GameRegion1080PPosClick(500, 500);
        await _runtime.Delay(1000, _ct);

        if (type == "flower of revelation")
        {
            _runtime.GameRegion1080PPosClick(700, 350);
        }
        else
        {
            _runtime.GameRegion1080PPosClick(500, 350);
        }

        await _runtime.Delay(1000, _ct);
        _runtime.GameRegion1080PPosClick(1300, 800);
        await _runtime.Delay(1000, _ct);

        await FindAndClickCountry(country);
    }

    private async Task<bool> CheckBigMapOpened()
    {
        if (_mapSettingButtonRo == null)
        {
            return false;
        }

        using var capture = _runtime.CaptureToRectArea();
        return capture.Find(_mapSettingButtonRo).IsExist();
    }

    private async Task FindAndClickCountry(string country)
    {
        var match = country == "nordekale" ? "Nodka" : country;

        for (var attempt = 0; attempt <= MaxCountryScrollAttempts; attempt++)
        {
            using var capture = _runtime.CaptureToRectArea();
            var list = capture.FindMulti(_ocrRoThis);
            var matchingTargets = list.Where(r => r.Text.Contains(match, StringComparison.Ordinal)).ToList();
            var target = matchingTargets.FirstOrDefault(r => IsCountryOptionFullyVisible(r, capture));
            if (target != null)
            {
                target.Click();
                return;
            }

            if (matchingTargets.Count > 0)
            {
                _logger.LogDebug("Country {Country} is only recognized in the Adventure Certificate dropdown crop, continue scrolling down", country);
            }

            if (attempt == MaxCountryScrollAttempts)
            {
                break;
            }

            _runtime.GameRegion1080PPosMove(1500, 600);
            InputHub.Foreground.Mouse.VerticalScroll(-1);
            await _runtime.Delay(CountryScrollDelayMs, _ct);
        }

        _logger.LogWarning("Adventure Certificate No country found after scrolling down {ScrollAttempts} times: {Country}", MaxCountryScrollAttempts, country);
        throw new Exception($"Adventure Certificate not found country: {country}");
    }

    private static bool IsCountryOptionFullyVisible(Region region, ImageRegion capture)
    {
        return region.Left >= capture.Width * CountryListLeftRatio
               && region.Top >= capture.Height * CountryListTopRatio
               && region.Right <= capture.Width * CountryListRightRatio
               && region.Bottom <= capture.Height * CountryListVisibleBottomRatio;
    }

    private async Task<bool> TryOpenBigMapFromHandbook()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var button = FindHandbookTrackActionButtonByIcon();
            if (button == null)
            {
                break;
            }

            button.Click();
            _logger.LogDebug("Click the operation button at the bottom of the adventure certificate through icon recognition, the {Attempt}th time", attempt + 1);
            await _runtime.Delay(1500, _ct);
            if (await CheckBigMapOpened())
            {
                return true;
            }
        }

        _runtime.GameRegion1080PPosClick(1500, 850);
        _logger.LogDebug("The icon is not hit or the big map is not opened after clicking, and the fixed coordinate click is returned.");
        await _runtime.Delay(2500, _ct);
        return await CheckBigMapOpened();
    }

    private Region? FindHandbookTrackActionButtonByIcon()
    {
        if (_handbookTrackActionRo == null)
        {
            return null;
        }

        using var capture = _runtime.CaptureToRectArea();
        var button = capture.Find(_handbookTrackActionRo);
        if (!button.IsExist())
        {
            return null;
        }

        return button;
    }

    private async Task CancelTrackingInMap()
    {
        _runtime.GameRegion1080PPosClick(960, 540);
        await _runtime.Delay(1000, _ct);

        using var capture = _runtime.CaptureToRectArea();
        var list = capture.FindMulti(_ocrRoThis);
        var stop = list.FirstOrDefault(r => r.Text.Contains("Stop", StringComparison.Ordinal));
        if (stop != null)
        {
            stop.Click();
            return;
        }

        var leyLine = list.FirstOrDefault(r => r.Text.Contains("ley lines", StringComparison.Ordinal) || r.Text.Contains("derived", StringComparison.Ordinal));
        if (leyLine != null)
        {
            leyLine.Click();
            await _runtime.Delay(1000, _ct);
            _runtime.GameRegion1080PPosClick(1700, 1010);
            await _runtime.Delay(1000, _ct);
        }
    }

    /// <summary>The depletion method will review the balance after the batch ends and expand the internal target, maintaining the original review upper limit and not modifying the parameters; no recheck will be performed when the material target has been achieved. </summary>
    private async Task RecheckResinAndContinue()
    {
        while (!_rewardStopped && !_itemStopReached && ++_recheckCount <= MaxRecheckCount)
        {
            var count = await CalculateTargetRunTimes();
            if (count <= 0 || count > 50) return;
            await RunLeyLineChallenges();
        }
    }

    /// <summary>According to this switch or the remaining times of various types, the inventory will be converted into the number of times that can be claimed. </summary>
    private async Task<ResinCountResult> CalCountByResin()
    {
        var counts = await CountAllResin();
        var claims = ResinExecutionRules.AvailableClaims(_taskParam.ResinUsage, new ResinKindValues<int>
        {
            Original = counts.OriginalResinCount, Condensed = counts.CondensedResinCount,
            Transient = counts.TransientResinCount, Fragile = counts.FragileResinCount
        }, _selector.RemainingCounts);
        return new ResinCountResult
        {
            Count = ResinKinds.InOrder.Sum(kind => claims[kind]),
            OriginalResinTimes = claims.Original, CondensedResinTimes = claims.Condensed,
            TransientResinTimes = claims.Transient, FragileResinTimes = claims.Fragile
        };
    }

    /// <summary>Only recognize the inventory that is still allowed this time; the types that have been completed when specifying separately will no longer be counted. </summary>
    private async Task<ResinCounts> CountAllResin()
    {
        await _returnMainUiTask.Start(_ct);
        await _runtime.Delay(1500, _ct);
        InputHub.Foreground.SimulateAction(GIActions.OpenMap);
        await _runtime.Delay(1500, _ct);
        var result = new ResinCounts
        {
            OriginalResinCount = ResinExecutionRules.CanUse(_taskParam.ResinUsage, _selector, ResinKind.Original) ? await CountOriginalResin() : 0,
            CondensedResinCount = ResinExecutionRules.CanUse(_taskParam.ResinUsage, _selector, ResinKind.Condensed) ? await CountCondensedResin() : 0
        };
        var transient = ResinExecutionRules.CanUse(_taskParam.ResinUsage, _selector, ResinKind.Transient);
        var fragile = ResinExecutionRules.CanUse(_taskParam.ResinUsage, _selector, ResinKind.Fragile);
        if (transient || fragile)
        {
            await OpenReplenishResinUi();
            await _runtime.Delay(1500, _ct);
            if (transient) result.TransientResinCount = await CountTransientResin();
            if (fragile) result.FragileResinCount = await CountFragileResin();
        }
        await _returnMainUiTask.Start(_ct);
        return result;
    }

    private async Task<int> CountOriginalResin()
    {
        var icon = BuildTemplate("Assets/1920x1080/original_resin.png");
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(icon);
        if (res.IsEmpty())
        {
            return 0;
        }

        var roi = new Rect(res.X, res.Y, ScaleTo1080(200), ScaleTo1080(40));
        using var region = capture.DeriveCrop(roi);
        var text = OcrFactory.Paddle.OcrWithoutDetector(region.CacheGreyMat);
        var match = Regex.Match(text, @"(\d{1,3})\s*/\s*\d+");
        if (match.Success)
        {
            return int.TryParse(match.Groups[1].Value, out var value) ? value : 0;
        }

        return 0;
    }

    private async Task<int> CountCondensedResin()
    {
        var icon = BuildTemplate("Assets/1920x1080/condensed_resin.png");
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(icon);
        if (res.IsEmpty())
        {
            return 0;
        }

        var roi = new Rect(res.Right, res.Y, ScaleTo1080(90), ScaleTo1080(40));
        using var region = capture.DeriveCrop(roi);
        var text = OcrFactory.Paddle.OcrWithoutDetector(region.CacheGreyMat);
        if (int.TryParse(Regex.Match(text, @"\d+").Value, out var value))
        {
            return value;
        }

        return await RecognizeWhiteNumber(region, capture);
    }

    private async Task<int> CountTransientResin()
    {
        var icon = BuildTemplate("Assets/1920x1080/transient_resin.png");
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(icon);
        if (res.IsEmpty())
        {
            return 0;
        }

        var roi = new Rect(res.X, res.Bottom, res.Width, ScaleTo1080(60));
        using var region = capture.DeriveCrop(roi);
        return await RecognizeNumberWithFallback(region);
    }

    private async Task<int> CountFragileResin()
    {
        var icon = BuildTemplate("Assets/1920x1080/fragile_resin.png");
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(icon);
        if (res.IsEmpty())
        {
            return 0;
        }

        var roi = new Rect(res.X, res.Bottom, res.Width, ScaleTo1080(60));
        using var region = capture.DeriveCrop(roi);
        return await RecognizeNumberWithFallback(region);
    }

    private async Task<int> RecognizeNumberWithFallback(ImageRegion region)
    {
        var text = OcrFactory.Paddle.OcrWithoutDetector(region.CacheGreyMat);
        if (int.TryParse(Regex.Match(text, @"\d+").Value, out var value))
        {
            return value;
        }

        return await RecognizeNumberByTemplate(region, false);
    }

    private async Task<int> RecognizeWhiteNumber(ImageRegion region, ImageRegion capture)
    {
        return await RecognizeNumberByTemplate(region, true);
    }

    private async Task<int> RecognizeNumberByTemplate(ImageRegion region, bool white)
    {
        var icons = white
            ? new Dictionary<int, string>
            {
                { 0, "Assets/1920x1080/num0_white.png" },
                { 1, "Assets/1920x1080/num1_white.png" },
                { 2, "Assets/1920x1080/num2_white.png" },
                { 3, "Assets/1920x1080/num3_white.png" },
                { 4, "Assets/1920x1080/num4_white.png" },
                { 5, "Assets/1920x1080/num5_white.png" }
            }
            : new Dictionary<int, string>
            {
                { 1, "Assets/1920x1080/num1.png" },
                { 2, "Assets/1920x1080/num2.png" },
                { 3, "Assets/1920x1080/num3.png" },
                { 4, "Assets/1920x1080/num4.png" }
            };

        foreach (var kvp in icons)
        {
            var ro = BuildTemplate(kvp.Value);
            var result = region.Find(ro);
            if (result.IsExist())
            {
                return kvp.Key;
            }
        }

        return 0;
    }

    private async Task OpenReplenishResinUi()
    {
        var ro = BuildTemplate("Assets/icon/replenish_resin_button.png");
        using var capture = _runtime.CaptureToRectArea();
        var res = capture.Find(ro);
        if (res.IsExist())
        {
            res.Click();
        }
    }

    private class AutoLeyLineConfigData
    {
        [JsonPropertyName("errorThreshold")]
        public double ErrorThreshold { get; set; }

        [JsonPropertyName("leyLinePositions")]
        public Dictionary<string, List<LeyLinePosition>> LeyLinePositions { get; set; } = [];
    }

    private class LeyLinePosition
    {
        [JsonPropertyName("x")]
        public double X { get; set; }

        [JsonPropertyName("y")]
        public double Y { get; set; }

        [JsonPropertyName("strategy")]
        public string Strategy { get; set; } = string.Empty;

        [JsonPropertyName("steps")]
        public int Steps { get; set; }

        [JsonPropertyName("order")]
        public int Order { get; set; }
    }

    private class RawNodeData
    {
        [JsonPropertyName("teleports")]
        public List<RawNode> Teleports { get; set; } = [];

        [JsonPropertyName("blossoms")]
        public List<RawNode> Blossoms { get; set; } = [];

        [JsonPropertyName("edges")]
        public List<RawEdge> Edges { get; set; } = [];

        [JsonPropertyName("indexes")]
        public Dictionary<string, Dictionary<string, List<int>>> Indexes { get; set; } = [];
    }

    private class RawNode
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("region")]
        public string Region { get; set; } = string.Empty;

        [JsonPropertyName("position")]
        public NodePosition Position { get; set; } = new();
    }

    private class RawEdge
    {
        [JsonPropertyName("source")]
        public int Source { get; set; }

        [JsonPropertyName("target")]
        public int Target { get; set; }

        [JsonPropertyName("route")]
        public string Route { get; set; } = string.Empty;
    }

    private class NodeData
    {
        public List<Node> Nodes { get; set; } = [];
        public Dictionary<string, Dictionary<string, List<int>>> Indexes { get; set; } = [];
    }

    private class Node
    {
        public int Id { get; set; }
        public string Region { get; set; } = string.Empty;
        public NodePosition Position { get; set; } = new();
        public string Type { get; set; } = string.Empty;
        public List<NodeRoute> Next { get; set; } = [];
        public List<int> Prev { get; set; } = [];
    }

    private class NodeRoute
    {
        public int Target { get; set; }
        public string Route { get; set; } = string.Empty;
    }

    private class NodePosition
    {
        [JsonPropertyName("x")]
        public double X { get; set; }

        [JsonPropertyName("y")]
        public double Y { get; set; }
    }

    private class PathInfo
    {
        public Node StartNode { get; set; } = new();
        public Node TargetNode { get; set; } = new();
        public List<string> Routes { get; set; } = [];
    }

    private class ResinCounts
    {
        public int OriginalResinCount { get; set; }
        public int CondensedResinCount { get; set; }
        public int TransientResinCount { get; set; }
        public int FragileResinCount { get; set; }
    }

    private class ResinCountResult
    {
        public int Count { get; set; }
        public int OriginalResinTimes { get; set; }
        public int CondensedResinTimes { get; set; }
        public int TransientResinTimes { get; set; }
        public int FragileResinTimes { get; set; }
    }

    private sealed class AutoFightConfigScope(AllConfig allConfig, AutoFightConfig originalConfig) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            allConfig.AutoFightConfig = originalConfig;
        }
    }

}
