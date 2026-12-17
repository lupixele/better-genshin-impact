using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoWood.Utils;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Genshin.Settings;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using static Vanara.PInvoke.User32;
using GC = System.GC;

namespace BetterGenshinImpact.GameTask.AutoWood;

/// <summary>
/// Auto Woodcutting
/// </summary>
[SoloTaskInfo(TaskId, "Auto Woodcutting", Group = "Collection and life", Order = 310)]
public partial class AutoWoodTask : ISoloTask<WoodTaskParam, NoData>
{
    /// <summary>
    /// Stable task ID
    /// </summary>
    public const string TaskId = "auto_wood";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    private bool _first = true;

    /// <summary>
    /// Timber statistics, created starting with <see cref="RunAsync"/>
    /// </summary>
    private WoodStatisticsPrinter _printer = null!;

    private readonly Login3rdParty _login3rdParty;

    // private VK _zKey = VK.VK_Z;

    /// <summary>
    /// The logging parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private WoodTaskParam _taskParam = null!;

    private CancellationToken _ct;

    /// <summary>
    /// The job of refreshing the CD in and out of Thousand Stars is created at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private EnterAndExitWonderlandJob _enterAndExitWonderlandJob = null!;

    /// <summary>
    /// Create automated logging tasks
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoWoodTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _login3rdParty = new(runtime);
    }

    private static RecognitionObject GetRecognitionObject(string objectName, Region region)
    {
        return RecognitionAssets.Get("AutoWood", objectName, region);
    }

    /// <summary>
    /// Run automatic logging. If "Wang Shu Ruiyu" is not equipped and the wood is not recognized for the first time, a failure result of <see cref="SoloTaskAbortException"/> will be thrown;
    /// Throws exception when canceling
    /// </summary>
    /// <param name="param">Logging parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task result: If the wood reaches the upper limit, the return is successful, and the rest ends normally and returns unconfirmed</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(WoodTaskParam param, CancellationToken ct)
    {
        _taskParam = param;
        _printer = new WoodStatisticsPrinter(_runtime, _config);
        _enterAndExitWonderlandJob = new EnterAndExitWonderlandJob(_runtime);
        var runTimeWatch = new Stopwatch();
        _ct = ct;
        _printer.Ct = _ct;

        try
        {
            Kernel32.SetThreadExecutionState(Kernel32.EXECUTION_STATE.ES_CONTINUOUS | Kernel32.EXECUTION_STATE.ES_SYSTEM_REQUIRED | Kernel32.EXECUTION_STATE.ES_DISPLAY_REQUIRED);
            Logger.LogInformation("→ {Text} Set the total number of fellings: {Cnt}, set the upper limit of wood quantity: {MaxCnt}", "Automatic logging, start!", _taskParam.WoodRoundNum, _taskParam.WoodDailyMaxCount);

            _login3rdParty.RefreshAvailabled();
            if (_login3rdParty.Type == Login3rdParty.The3rdPartyType.Bilibili)
            {
                Logger.LogInformation("Automatic logging enables B server mode");
            }

            // SettingsContainer settingsContainer = new();
            //
            // if (settingsContainer.OverrideController?.KeyboardMap?.ActionElementMap.Where(item => item.ActionId == ActionId.Gadget).FirstOrDefault()?.ElementIdentifierId is ElementIdentifierId key)
            // {
            //     if (key != ElementIdentifierId.Z)
            //     {
            //         _zKey = key.ToVK();
            //         Logger.LogInformation($"Automatic logging detected that the user changed the key {ElementIdentifierId.Z.ToName()} to {key.ToName()}");
            //         if (key == ElementIdentifierId.LeftShift || key == ElementIdentifierId.RightShift)
            //         {
            //             Logger.LogInformation($"User-modified keys {key.ToName()} may not be supported by simulation, and will be ignored if used normally");
            //         }
            //     }
            // }

            _runtime.Window.Activate();
            // Timing starts for logging
            runTimeWatch.Start();
            for (var i = 0; i < _taskParam.WoodRoundNum; i++)
            {
                if (_config.AutoWoodConfig.WoodCountOcrEnabled)
                {
                    if (_printer.WoodStatisticsAlwaysEmpty())
                    {
                        Logger.LogInformation("The number of wood obtained {Cnt} times in a row is 0. It is determined that there are no nearby trees that can respond to 'Wang Shu Ruiyu'! Or the daily quantity limit has been reached", _printer.NothingCount);
                        return SoloTaskResult.Unverified($"The number of wood obtained for {_printer.NothingCount} consecutive times is 0, and logging ends.");
                    }

                    if (_printer.ReachedWoodMaxCount)
                    {
                        // The cumulative quantity of wood in OCR has been confirmed to have reached the upper limit and is deemed completed.
                        Logger.LogInformation("{Names}The set upper limit has been reached: {MaxCnt}", _printer.WoodTotalDict.Keys, _taskParam.WoodDailyMaxCount);
                        return SoloTaskResult.Success($"The wood has reached the set upper limit: {_taskParam.WoodDailyMaxCount}");
                    }
                }

                Logger.LogInformation("The {Cnt}th logging", i + 1);
                // Throw upward when canceling and no longer end silently
                _ct.ThrowIfCancellationRequested();

                await Felling(_taskParam, i + 1 == _taskParam.WoodRoundNum);
                _runtime.MaskWindowDrawingBoard.ClearAll();
                _runtime.Sleep(500, _ct);
            }

            // After running the set number of rounds, the actual wood obtained was not confirmed.
            return SoloTaskResult.Unverified($"Completed set {_taskParam.WoodRoundNum} fellings");
        }
        finally
        {
            // Logging end timer
            runTimeWatch.Stop();
            Kernel32.SetThreadExecutionState(Kernel32.EXECUTION_STATE.ES_CONTINUOUS);
            var elapsedTime = runTimeWatch.Elapsed;
            Logger.LogInformation(@"本次伐木总耗时：{Time:hh\:mm\:ss}", elapsedTime);
        }
    }

    /// <summary>
    /// Logging statistics (OCR identifies the amount of wood harvested and accumulates it)
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    private partial class WoodStatisticsPrinter(GameRuntime runtime, AllConfig config)
    {
        /// <summary>
        /// The operating environment used for this run
        /// </summary>
        private readonly GameRuntime _runtime = runtime;

        /// <summary>
        /// Configure root
        /// </summary>
        private readonly AllConfig _config = config;

        public bool ReachedWoodMaxCount;
        public int NothingCount;
        public readonly ConcurrentDictionary<string, int> WoodTotalDict = new();

        private bool _firstWoodOcr = true;
        private string _firstWoodOcrText = "";
        private readonly Dictionary<string, int> _woodMetricsDict = [];
        private readonly Dictionary<string, bool> _woodNotPrintDict = [];

        // from:https://api-static.mihoyo.com/common/blackboard/ys_obc/v1/home/content/list?app_sn=ys_obc&channel_id=13
        private static readonly List<string> ExistWoods =
        [
            "sycamore", "white ash", "Torchwood", "basswood", "cedar", "thornwood", "Tamaki", "Hua wood", "Ye Guomu", "enlightenment wood", "maple", "fragrant wood",
            "Chinese fir", "Bamboo knot", "Quesha wood", "pine", "Cuihua wood", "birch", "Peacock wood", "dream about wood", "Ogamu",
            "Explosive wood", "peach coconut wood", "gray forest trees", "white chestnut oak"
        ];

        public CancellationToken Ct { get; set; }

        [GeneratedRegex("([^\\d\\n]+)[×x](\\d+)")]
        private static partial Regex _parseWoodStatisticsRegex();

        public bool WoodStatisticsAlwaysEmpty()
        {
            return NothingCount >= 3;
        }

        public void PrintWoodStatistics(WoodTaskParam taskParam)
        {
            var woodStatisticsText = GetWoodStatisticsText(taskParam);
            if (string.IsNullOrEmpty(woodStatisticsText))
            {
                NothingCount++;
                Logger.LogWarning("Failed to identify logging statistics");
                if (_woodMetricsDict.Count == 0)
                {
                    _config.AutoWoodConfig.WoodCountOcrEnabled = false;
                    throw new SoloTaskAbortException(SoloTaskResult.Failed("wood_count_not_recognized",
                        "The wood data was not recognized when logging for the first time, and the [OCR recognition and accumulation of wood count] function has been automatically turned off. Please restart the [automatic logging] function!"));
                }

                return;
            }

            ParseWoodStatisticsText(taskParam, woodStatisticsText);
            CheckAndPrintWoodQuantities(taskParam);
        }

        private string GetWoodStatisticsText(WoodTaskParam taskParam)
        {
            var firstOcrResultList = new List<string>();
            // Create a timer that loops to recognize text until it times out
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.ElapsedMilliseconds < 3500)
            {
                // OCR recognition of wood text
                var recognizedText = WoodTextAreaOcr();
                if (_firstWoodOcr)
                {
                    // OCR recognition will be repeated the first time, and then the best OCR result (i.e. the longest one) will be found.
                    var isFound = HasDetectedWoodText(recognizedText);
                    if (isFound) firstOcrResultList.Add(recognizedText);
                    if (firstOcrResultList.Count != 0 && !isFound) break;
                    SleepDurationBetweenOcrs(taskParam);
                }
                else
                {
                    var isFound = HasDetectedWoodText(recognizedText);
                    if (!isFound)
                    {
                        SleepDurationBetweenOcrs(taskParam);
                        continue;
                    }

                    NothingCount = 0;
                    // The total quantity of timber waiting to be logged is displayed and OCR identified again.
                    // SleepDurationBetweenOcrs(taskParam);
                    // return WoodTextAreaOcr();

                    // Directly return the first recognition result
                    return _firstWoodOcrText;
                }
            }

            stopwatch.Stop(); // Stop timing
            _firstWoodOcrText = FindBestOcrResult(firstOcrResultList);
            return _firstWoodOcrText;
        }

        private void SleepDurationBetweenOcrs(WoodTaskParam taskParam)
        {
            _runtime.Sleep(_firstWoodOcr ? 300 : 100, Ct);
        }

        private string WoodTextAreaOcr()
        {
            // OCR recognize text area
            using var gameCaptureRegion = _runtime.CaptureToRectArea();
            var assetScale = Math.Min(gameCaptureRegion.Width / 1920d, 1d);
            var woodCountRect = new Rect(
                (int)(100 * assetScale),
                (int)(450 * assetScale),
                (int)(300 * assetScale),
                (int)(250 * assetScale));
            using var woodCountRegion = gameCaptureRegion.DeriveCrop(woodCountRect);
            return OcrFactory.Paddle.Ocr(woodCountRegion.SrcMat);
        }

        private bool HasDetectedWoodText(string recognizedText)
        {
            if (!_firstWoodOcr)
            {
                return !string.IsNullOrEmpty(recognizedText) &&
                       recognizedText.Contains("get");
            }

            return !string.IsNullOrEmpty(recognizedText) &&
                   recognizedText.Contains("get") &&
                   (recognizedText.Contains('×') || recognizedText.Contains('x'));
        }

        private void ParseWoodStatisticsText(WoodTaskParam taskParam, string text)
        {
            // Extract wood name and quantity from recognized text
            // Format example: "Get \nBamboo ×30\nFir ×20"
            if (!text.Contains('×') && !text.Contains('X'))
            {
                Logger.LogWarning("Failed to parse wood information format correctly: {woodText}", text);
                return;
            }

            // Match pattern "name × quantity"
            var matches = _parseWoodStatisticsRegex().Matches(text);

            // If OCR identifies that the type of wood is less than or equal to the first saved, the first wood quantity is used directly.
            if (!_firstWoodOcr && 1 <= matches.Count && matches.Count <= _woodMetricsDict.Count)
            {
                foreach (var entry in _woodMetricsDict.Where(entry => entry.Value <= taskParam.WoodDailyMaxCount))
                {
                    UpdateWoodCount(entry.Key, entry.Value);
                }
            }
            else
            {
                foreach (Match match in matches)
                {
                    if (match.Success)
                    {
                        var materialName = match.Groups[1].Value.Trim();
                        var quantityStr = match.Groups[2].Value.Trim();
                        var quantity = int.Parse(quantityStr);
                        Debug.WriteLine($"The name of the wood obtained for the first time: {materialName}, quantity: {quantity}");
                        UpdateWoodCount(materialName, quantity);
                    }
                    else
                    {
                        Logger.LogWarning("The quantity recognized is not a valid integer: {woodText}", text);
                    }
                }

                // After all the data is saved, the first OCR recognition is completed.
                _firstWoodOcr = false;
            }
        }

        private void UpdateWoodCount(string materialName, int quantity)
        {
            // Check if this wood name is already included in the dictionary
            if (!ExistWoods.Contains(materialName))
            {
                Logger.LogWarning("Unknown wood name: {woodName}, quantity {Cnt}", materialName, quantity);
                return;
            }

            WoodTotalDict.AddOrUpdate(
                key: materialName,
                addValue: quantity,
                updateValueFactory: (_, existingValue) => existingValue + quantity
            );
            if (_firstWoodOcr)
            {
                // Record the value of a single acquisition of wood
                _woodMetricsDict.TryAdd(materialName, quantity);
            }
        }

        private static string FindBestOcrResult(List<string> firstOcrResultList)
        {
            // return firstOcrResultList.Count == 0 ? "" : firstOcrResultList.OrderByDescending(s => s.Length).First();
            if (firstOcrResultList.Count == 0) return "";

            // Sort first and then search
            var sortedOcrResults = firstOcrResultList.OrderByDescending(s => s.Length).ToList();
            int? targetLength = null;

            foreach (var ocrResult in sortedOcrResults)
            {
                if (targetLength == null)
                {
                    targetLength = ocrResult.Length;
                }
                else if (ocrResult.Length != targetLength)
                {
                    // Skip if current result length is different than first match's length
                    continue;
                }

                // Explode multiple entries in OCR results
                var matches = _parseWoodStatisticsRegex().Matches(ocrResult);
                var isFound = true;
                foreach (Match match in matches)
                {
                    if (!match.Success)
                    {
                        isFound = false;
                        continue;
                    }

                    var materialName = match.Groups[1].Value.Trim();
                    Debug.WriteLine($"The name of the wood obtained for the first time: {materialName}");
                    if (!ExistWoods.Contains(materialName))
                    {
                        isFound = false;
                    }
                }

                if (isFound) return ocrResult;
            }

            // If no matching results are found
            return "";
        }

        private void CheckAndPrintWoodQuantities(WoodTaskParam taskParam)
        {
            if (WoodTotalDict.IsEmpty)
            {
                ReachedWoodMaxCount = false;
                NothingCount++;
                return;
            }

            foreach (var entry in WoodTotalDict)
            {
                if (_woodNotPrintDict.GetValueOrDefault(entry.Key)) continue;
                // Print the key (timber name) and value (quantity) of each entry
                Logger.LogInformation("Cumulative quantity of wood {woodName} acquired: {Cnt}", entry.Key, entry.Value);

                // Check whether the wood exceeds the upper limit
                if (entry.Value < taskParam.WoodDailyMaxCount) continue;
                Logger.LogInformation("Wood {Name} has reached the upper limit set by quantity: {Count}", entry.Key, taskParam.WoodDailyMaxCount);
                _woodNotPrintDict.TryAdd(entry.Key, true);
            }

            // If the minimum values ​​of wood statistics are greater than the set upper limit, logging will be stopped.
            ReachedWoodMaxCount = WoodTotalDict.Values.Min() >= taskParam.WoodDailyMaxCount;
        }
    }

    private async Task Felling(WoodTaskParam taskParam, bool isLast = false)
    {
        // 1. Press z to trigger "Wang Shu Ruiyou"
        PressZ(taskParam);

        if (isLast)
        {
            return;
        }

        // Print logging statistics (optional)
        if (_config.AutoWoodConfig.WoodCountOcrEnabled)
        {
            _printer.PrintWoodStatistics(taskParam);
            if (_printer.WoodStatisticsAlwaysEmpty() || _printer.ReachedWoodMaxCount) return;
        }

        if (_config.AutoWoodConfig.UseWonderlandRefresh)
        {
            // Use Entering and Entering the Thousand Stars to Refresh the CD
            await _enterAndExitWonderlandJob.Start(_ct);
        }
        else
        {
            // 2. Press ESC to open the menu and exit the game
            PressEsc(taskParam);

            // 3. Wait to enter the game
            EnterGame(taskParam);
        }

        // Manual GC
        GC.Collect();
    }

    private void PressZ(WoodTaskParam taskParam)
    {
        // IMPORTANT: MUST try focus before press Z
        SystemControl.FocusWindow(_runtime.Window.Handle);

        if (_first)
        {
            using var contentRegion = _runtime.CaptureToRectArea();
            using var ra = contentRegion.Find(GetRecognitionObject("TheBoonOfTheElderTree", contentRegion));
            if (ra.IsEmpty())
            {
#if !TEST_WITHOUT_Z_ITEM
                throw new SoloTaskAbortException(SoloTaskResult.Failed("gadget_not_equipped",
                    "Please equip the prop 'Wang Shu Ruiyou' first! If this prompt still appears after you have already equipped it, please read the 'Quick Start' in the document again!"));
#else
                System.Threading.Thread.Sleep(2000);
                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                Debug.WriteLine("[AutoWood] Z");
                _first = false;
#endif
            }
            else
            {
                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                Debug.WriteLine("[AutoWood] Z");
                _first = false;
            }
        }
        else
        {
            NewRetry.Do(() =>
            {
                _runtime.Sleep(1, _ct);
                using var contentRegion = _runtime.CaptureToRectArea();
                using var ra = contentRegion.Find(GetRecognitionObject("TheBoonOfTheElderTree", contentRegion));
                if (ra.IsEmpty())
                {
#if !TEST_WITHOUT_Z_ITEM
                    throw new RetryException("'Wang Shuruiyou' not found");
#else
                    System.Threading.Thread.Sleep(15000);
#endif
                }

                InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                Debug.WriteLine("[AutoWood] Z");
                _runtime.Sleep(500, _ct);
            }, TimeSpan.FromSeconds(1), 120);
        }

        _runtime.Sleep(300, _ct);
        _runtime.Sleep(_config.AutoWoodConfig.AfterZSleepDelay, _ct);
    }

    private void PressEsc(WoodTaskParam taskParam)
    {
        SystemControl.FocusWindow(_runtime.Window.Handle);
        InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
        // if (_config.AutoWoodConfig.PressTwoEscEnabled)
        // {
        //     Sleep(1500, _cts);
        //     InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
        // }
        Debug.WriteLine("[AutoWood] Esc");
        _runtime.Sleep(800, _ct);
        // Confirm in the menu interface
        try
        {
            NewRetry.Do(() =>
            {
                _runtime.Sleep(1, _ct);
                using var contentRegion = _runtime.CaptureToRectArea();
                using var ra = contentRegion.Find(GetRecognitionObject("MenuBag", contentRegion));
                if (ra.IsEmpty())
                {
                    InputHub.Foreground.Keyboard.KeyPress(VK.VK_ESCAPE);
                    throw new RetryException("Popup menu not detected");
                }
            }, TimeSpan.FromSeconds(1.2), 5);
        }
        catch (Exception e)
        {
            Logger.LogInformation(e.Message);
            Logger.LogInformation("Still click the exit button");
        }

        // Click to exit
        _runtime.GameRegionClick((size, scale) => (50 * scale, size.Height - 50 * scale));

        Debug.WriteLine("[AutoWood] Click exit button");

        _runtime.Sleep(500, _ct);

        // Click to exit to the main interface to confirm
        using var contentRegion = _runtime.CaptureToRectArea();
        contentRegion.Find(GetRecognitionObject("Confirm", contentRegion), ra =>
        {
            ra.Click();
            Debug.WriteLine("[AutoWood] Click confirm button");
            ra.Dispose();
        });
    }

    private void EnterGame(WoodTaskParam taskParam)
    {
        if (_login3rdParty.IsAvailabled)
        {
            _runtime.Sleep(1, _ct);
            _login3rdParty.Login(_ct);
        }

        var clickCnt = 0;
        for (var i = 0; i < 50; i++)
        {
            _runtime.Sleep(1, _ct);

            using var contentRegion = _runtime.CaptureToRectArea();
            using var ra = contentRegion.Find(GetRecognitionObject("EnterGame", contentRegion));
            if (!ra.IsEmpty())
            {
                clickCnt++;
                _runtime.GameRegion1080PPosClick(960, 630);
                Debug.WriteLine("[AutoWood] Click entry");
            }
            else
            {
                if (clickCnt > 2)
                {
                    _runtime.Sleep(5000, _ct);
                    break;
                }
            }

            _runtime.Sleep(1000, _ct);
        }

        if (clickCnt == 0)
        {
            throw new RetryException("Undetected and entering the game interface");
        }
    }
}
