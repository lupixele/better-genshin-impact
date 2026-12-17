using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.GetGridIcons;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoEat;

/// <summary>
/// Automatic medication taking task
/// Detect red blood and automatically use portable nutrition bag
/// </summary>
public class AutoEatTask : BaseIndependentTask, ISoloTask<AutoEatParam, AutoEatData>
{
    /// <summary>
    /// The running environment used in this run, only use it for screenshots, waiting and mask cleaning.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// The task parameters for this run are assigned at the beginning of <see cref="RunAsync"/>
    /// </summary>
    private AutoEatParam _taskParam = null!;

    private readonly AutoEatConfig _config;
    private readonly ILogger _logger = App.GetLogger<AutoEatTask>();
    private IInputChannel _input => InputHub.Foreground;
    private CancellationToken _ct;

    /// <summary>
    /// Create automatic medication taking tasks
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoEatTask(GameRuntime runtime, AllConfig config) : base(runtime.SystemInfo)
    {
        _runtime = runtime;
        _config = config.AutoEatConfig;
    }

    /// <summary>
    /// Run automatic medication. Continue to test red blood and use portable nutrition bags when no food is prescribed until canceled;
    /// When food is specified, the backpack is opened to eat one portion, and the remaining quantity is returned in the result data. Throws exception when canceling
    /// </summary>
    /// <param name="param">Task parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task result, <see cref="AutoEatData.Count"/> is the original return value </returns>
    public async Task<SoloTaskResult<AutoEatData>> RunAsync(AutoEatParam param, CancellationToken ct)
    {
        _taskParam = param;
        _ct = ct;

        Init();
        _logger.LogInformation("Automatically taking medicine task starts");

        if (String.IsNullOrWhiteSpace(_taskParam.FoodName))
        {
            if (!IsTakeFood())
            {
                _logger.LogWarning("Not equipped \'{Tool}\', unable to enable automatic medication function", "Portable nutrition bag");
                return SoloTaskResult.Failed("gadget_not_equipped", "If the 'portable nutrition bag' is not equipped, the automatic medication function cannot be enabled.");
            }

            try
            {
                await AutoEatLoop();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "An exception occurred in the automatic medication task");
                throw;
            }
            finally
            {
                _logger.LogInformation("Automatically taking medicine task ends");
            }

            // The main loop will only end due to cancellation, and will be thrown upward when cancelled.
            _ct.ThrowIfCancellationRequested();
            return SoloTaskResult.Unverified(new AutoEatData(), "Automatically taking medicine task ends");
        }
        else
        {
            _logger.LogInformation("Open the backpack to find {name}……", _taskParam.FoodName);
            await new ReturnMainUiTask(_runtime).Start(ct);
            await AutoArtifactSalvageTask.OpenInventory(_runtime, GridScreenName.Food, _input, _logger, _ct);

            using IItemIconRecognizer iconRecognizer = ItemIconRecognizerFactory.CreateConfigured();

            GridScreen gridScreen = new GridScreen(_runtime, GridParams.Templates[GridScreenName.Food], _logger, _ct);
            gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
            gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();
            int? count = null;
            try
            {
                await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
                {
                    using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                    using Mat icon = itemRegion.SrcMat.GetGridIcon();
                    string? predName = iconRecognizer.Recognize(icon);
                    if (predName == _taskParam.FoodName)
                    {
                        // Click on item
                        itemRegion.Click();

                        #region 识别数量
                        string ocrText = itemRegion.SrcMat.GetGridItemIconText(OcrFactory.Paddle);
                        string numStr = StringUtils.ConvertFullWidthNumToHalfWidth(ocrText);
                        if (int.TryParse(numStr, out int num))
                        {
                            count = num - 1;    // Counting the one eaten
                        }
                        else
                        {
                            count = -2;
                            _logger.LogWarning("Unable to recognize food quantity: {text}, still try to use", numStr);
                        }
                        #endregion

                        await _runtime.Delay(300, ct);
                        // Click OK
                        using var ra0 = _runtime.CaptureToRectArea();
                        using var ra = ra0.Find(ElementRecognition.Get("BtnWhiteConfirm", ra0));
                        if (ra.IsExist())
                        {
                            ra.Click();
                        }
                        _logger.LogInformation("I ate a serving of {name}, it was so delicious!", predName);
                        break;
                    }
                }
            }
            finally
            {
                _runtime.MaskWindowDrawingBoard.ClearAll();
            }
            if (count == null)
            {
                count = -1;
                _logger.LogInformation("Not found{name}", _taskParam.FoodName);
            }
            await new ReturnMainUiTask(_runtime).Start(ct);

            var data = new AutoEatData { Count = count };
            if (count == -1)
            {
                // The food is not in the backpack: the business fails, but still carries the original return value -1
                return new SoloTaskResult<AutoEatData>(SoloTaskResultKind.Failed, $"Not found{_taskParam.FoodName}",
                    "food_not_found", data);
            }

            // After clicking Confirm, I did not confirm whether I actually ate it, and the result was Unconfirmed.
            return SoloTaskResult.Unverified(data, $"Ate one serving{_taskParam.FoodName}");
        }
    }

    private void Init()
    {
        _logger.LogInformation("→ {Text} Detection interval: {Interval}ms", "Take medicine automatically,", _config.CheckInterval);
        _logger.LogInformation("→ {Text} Medication interval: {Interval}ms", "Take medicine automatically,", _config.EatInterval);
    }

    /// <summary>
    /// Automatic medicine taking main loop
    /// </summary>
    private async Task AutoEatLoop()
    {
        var lastEatTime = DateTime.MinValue;

        while (!_ct.IsCancellationRequested)
        {
            try
            {
                // Check whether the current character has red blood
                using var capture = _runtime.CaptureToRectArea();
                if (Bv.CurrentAvatarIsLowHp(capture))
                {
                    var now = DateTime.Now;
                    // Check whether the interval between taking medicines has exceeded and avoid taking medicines repeatedly
                    if ((now - lastEatTime).TotalMilliseconds >= _config.EatInterval)
                    {
                        // Simulate button "Z" to use portable nutrition bag
                        InputHub.Foreground.SimulateAction(GIActions.QuickUseGadget);
                        lastEatTime = now;

                        _logger.LogInformation("Detect red blood and automatically take medicine");
                    }
                }

                await _runtime.Delay(_config.CheckInterval, _ct);
            }
            catch (OperationCanceledException)
            {
                // The task was canceled and exited normally.
                break;
            }
            catch (Exception e)
            {
                _logger.LogDebug(e, "An exception occurred during automatic medication detection");
                await _runtime.Delay(1000, _ct); // Wait for an exception
            }
        }
    }

    /// <summary>
    /// Check whether a portable nutrition bag is equipped
    /// </summary>
    private bool IsTakeFood()
    {
        try
        {
            // Get image
            using var ra = _runtime.CaptureToRectArea();
            // Identify whether there are numbers under the prop icon
            var s = AssetScale;
            var countArea = ra.DeriveCrop(1800 * s, 845 * s, 40 * s, 20 * s);
            var count = OcrFactory.Paddle.OcrWithoutDetector(countArea.CacheGreyMat);
            return int.TryParse(count, out _);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "An exception occurred while detecting the portable nutrition bag");
            return false;
        }
    }
}
