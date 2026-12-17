using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.GameTask.I18n;
using System.Globalization;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;


namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Go to the synthesis station: Go to the synthesis station in the designated country and enter the synthesis interface; when running as an independent task, synthesize concentrated resin according to the number of reserved resins.
/// </summary>
[SoloTaskInfo(TaskId, "Synthetic concentrated resin", Group = "daily rewards", Order = 120)]
[SoloTaskSettingsView(typeof(CraftCondensedResinSettingsView), typeof(CraftCondensedResinSettingsViewModel))]
public class GoToCraftingBenchTask : ISoloTask<CraftCondensedResinParam, CraftCondensedResinData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "craft_condensed_resin";

    /// <summary>
    /// Reason code: All retries failed, and the process of going to the synthesis station and synthesizing concentrated resin failed.
    /// </summary>
    public const string CraftFailedReason = "craft_failed";

    /// <summary>
    /// Task name used in logs
    /// </summary>
    private const string TaskName = "Go to synthesis table";

    /// <summary>
    /// The maximum number of attempts for the entire process
    /// </summary>
    private readonly int _retryTimes = 2;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Continue the conversation and select the option subtask
    /// </summary>
    private readonly ChooseTalkOptionTask _chooseTalkOptionTask;
    
    private readonly string craftLocalizedString;

    /// <summary>
    /// Create a mission to the crafting station
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public GoToCraftingBenchTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _chooseTalkOptionTask = new ChooseTalkOptionTask(runtime);
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.craftLocalizedString = GameTextService.Instance.Get(GameTextKeys.Crafting.Craft, gameLanguage);
    }
    
    /// <summary>
    /// Go to the crafting station to synthesize concentrated resin, and retry the entire process if it fails.
    /// </summary>
    /// <param name="param">Synthetic concentrated resin parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>If the parameter is invalid, return Failed(invalid_parameter); if all retries fail, return Failed(craft_failed); if the process ends normally, return Unverified. Cancel and the runtime environment stop being thrown out. </returns>
    public async Task<SoloTaskResult<CraftCondensedResinData>> RunAsync(CraftCondensedResinParam param, CancellationToken ct)
    {
        // The country decides to synthesize the station route file, which cannot be executed if it is empty.
        if (string.IsNullOrWhiteSpace(param.Country))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "The country to which the synthesis station is headed is not specified.");
        }

        // When specifying the number of copies, it must be a non-negative number; 0 copies do not need to go to the synthesis station
        if (param.CraftCount is < 0)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, "The number of composite copies cannot be negative.");
        }

        if (param.CraftCount == 0)
        {
            return SoloTaskResult.Unverified(new CraftCondensedResinData { CraftedCount = 0 }, "Specified to synthesize 0 copies and did not go to the synthesis station.");
        }

        Logger.LogInformation("→ {Name} Start", TaskName);
        for (int i = 0; i < _retryTimes; i++)
        {
            try
            {
                var (message, craftedCount) = await CraftResinOnce(param, ct);
                Logger.LogInformation("→ {Name} End", TaskName);
                return SoloTaskResult.Unverified(new CraftCondensedResinData { CraftedCount = craftedCount }, message);
            }
            catch (Exception e) when (e is not NormalEndException and not OperationCanceledException)
            {
                // Cancellation and running environment stop (NormalEndException) do not participate in retries and are thrown directly.
                Logger.LogError("Execution exception when going to the synthesis platform to receive rewards:" + e.Message);
                if (i == _retryTimes - 1)
                {
                    // If all retries fail, the caller will be notified with the business failure result.
                    return SoloTaskResult.Failed(CraftFailedReason, $"Failed to synthesize concentrated resin at the synthesis station: {e.Message}");
                }

                await _runtime.Delay(1000, ct);
                Logger.LogInformation("Try again and go to the synthesis station to claim the reward.");
            }
        }

        // It will return every iteration in the loop, and it will only be reached when the number of retries is configured as 0.
        return SoloTaskResult.Failed(CraftFailedReason, "Failed to synthesize concentrated resin at the crafting station: No attempts were made.");
    }

    /// <summary>
    /// Execute the complete process of "go to the synthesis station and synthesize concentrated resin" once, and then return to the main interface.
    /// </summary>
    /// <param name="param">Synthetic concentrated resin parameters</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Summary of results from this process</returns>
    private async Task<(string Message, int? CraftedCount)> CraftResinOnce(CraftCondensedResinParam param, CancellationToken ct)
    {
        string message;
        int? craftedCount = null;
        var minResinToKeep = ResinUsageLegacyMapper.NormalizeMinResinToKeep(param.MinResinToKeep);
        // 1. Go to the synthesis table and interact
        await GoToCraftingBenchOnce(param.Country, ct);

        // Determine if concentrated resin is present
        // What does it look like when TODO is full?
        using var ra = _runtime.CaptureToRectArea();
        var resin = ra.Find(ElementRecognition.Get("CraftCondensedResin", ra));
        
        if (resin.IsExist())
        {
            // 3. Click Synthetic Resin: When specifying the number of copies or the retention amount is greater than 0, the quantity will be identified first and then the number of synthesis times will be calculated.
            if (param.CraftCount is > 0 || minResinToKeep > 0)
            {
                var originalResinCount = 0;
                var condensedResinCount = 0;
                var originalResinCountRa = ra.Find(ElementRecognition.Get("fragileResinCount", ra));
                if (!originalResinCountRa.IsEmpty())
                {
                    // Below the image is the amount of virgin resin; the resource key follows the fragileResinCount of the external resource pack.
                    var countArea = ra.DeriveCrop(originalResinCountRa.X, originalResinCountRa.Y + originalResinCountRa.Height,
                        originalResinCountRa.Width, originalResinCountRa.Height);
                    var count = OcrFactory.Paddle.OcrWithoutDetector(countArea.SrcMat);
                    // Logger.LogInformation("Identified number of original resins: {Count}", count);
                    var match = System.Text.RegularExpressions.Regex.Match(count, @"(\d+)\s*[/17]\s*(6|60)");
                    if (match.Success)
                    {
                        var numericPart = match.Groups[1].Value;
                        originalResinCount = StringUtils.TryParseInt(numericPart);
                        Logger.LogInformation("Amount of original resin extracted: {originalResinCount}", originalResinCount);
                    }
                }
                
                //Condensed Entanglement Retry
                var condensed =await NewRetry.WaitForAction(_runtime, () =>
                {
                    var condensedResinCountRa = ra.Find(ElementRecognition.Get("CondensedResinCount", ra));
                    if (!condensedResinCountRa.IsEmpty())
                    {
                        // The right side of the image is the amount of concentrated resin.
                        var countArea = ra.DeriveCrop(condensedResinCountRa.X + condensedResinCountRa.Width,
                            condensedResinCountRa.Y, condensedResinCountRa.Width*5/3, condensedResinCountRa.Height);
                        var count = OcrFactory.Paddle.OcrWithoutDetector(countArea.CacheGreyMat);
                        condensedResinCount = StringUtils.TryParseInt(count);
                    }
                    return condensedResinCount >= 0 && condensedResinCount <=5;
                },ct,3,200); 
                if (!condensed)
                {
                    InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
                    await new ReturnMainUiTask(_runtime).Start(ct);
                    throw new Exception($"Failed to identify concentrated resin quantity: {condensedResinCount}");
                }
                
                // Amount consumed for each synthesis
                const int resinConsumedPerCraft = 60;
                // The maximum number of times it can be synthesized
                int maxCraftsPossible = 5 - condensedResinCount;
                int craftsNeeded;
                if (param.CraftCount is { } requested && requested > 0)
                {
                    // Specified number of copies: the number of vacancies that do not exceed the upper limit and the number of copies that can be combined with the current essence
                    craftsNeeded = Math.Min(requested, Math.Min(maxCraftsPossible, originalResinCount / resinConsumedPerCraft));
                    Logger.LogInformation("Original resin: {OriginalResinCount}, Concentrated resin: {CondensedResinCount}, specified synthesis {Requested} parts, actual synthesis {CraftsNeeded} parts",
                        originalResinCount, condensedResinCount, requested, craftsNeeded);
                }
                else
                {
                    // Retained amount has been normalized on entry according to old field rules; amount of resin that can be used to craft
                    int resinAvailableForCrafting = originalResinCount - minResinToKeep;
                    // Calculate the number of times required to synthesize
                    craftsNeeded = resinAvailableForCrafting / resinConsumedPerCraft;
                    // Calculate the maximum number of combinations
                    craftsNeeded = Math.Min(maxCraftsPossible, craftsNeeded);
                    Logger.LogInformation("Original resin: {OriginalResinCount}, Concentrated resin: {CondensedResinCount}, Maximum number of synthesis times: {maxCraftsPossible}", originalResinCount,
                        condensedResinCount, maxCraftsPossible);
                    Logger.LogInformation("Reserve {MinResinToKeep} The number of times the original resin needs to be synthesized: {craftsNeeded}",minResinToKeep,craftsNeeded);
                }

                if (craftsNeeded < 0)
                {
                    craftsNeeded = 0;
                }
                craftedCount = craftsNeeded;
                if (craftsNeeded > 0)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        Bv.ClickReduceButton(ra);
                        await _runtime.Delay(150, ct);
                    }
                    await _runtime.Delay(300, ct);
                    for (int i = 0; i < craftsNeeded-1; i++)
                    {
                        Bv.ClickAddButton(ra);
                        await _runtime.Delay(150, ct);
                    }
                    await _runtime.Delay(200, ct);
                    //await Delay(100000, ct);//Debug delay==========
                    Bv.ClickWhiteConfirmButton(ra);
                    Logger.LogInformation("Synthesis{Text}", "Concentrated resin");
                    await _runtime.Delay(300, ct);
                    using var confirmCapture = _runtime.CaptureToRectArea();
                    Bv.ClickBlackConfirmButton(confirmCapture);
                    message = $"Concentrated Resin has been synthesized {craftsNeeded} times.";
                }
                else
                {
                    Logger.LogInformation("No need for synthetic resin concentrates");
                    message = "No need for synthetic resin concentrates.";
                }
            }
            else
            {
                //await Delay(100000, ct);//Debug delay==========
                Bv.ClickWhiteConfirmButton(ra);
                Logger.LogInformation("Synthesis{Text}", "Concentrated resin");
                await _runtime.Delay(300, ct);
                using var confirmCapture = _runtime.CaptureToRectArea();
                Bv.ClickBlackConfirmButton(confirmCapture);
                message = "Concentrated resin has been synthesized.";
            }
            await _runtime.Delay(1300, ct);
            // Simply exit with ESC
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
        }
        else
        {
            Logger.LogInformation("No need for synthetic resin concentrates");
            message = "No need for synthetic resin concentrates.";
            craftedCount = 0;
        }

        await new ReturnMainUiTask(_runtime).Start(ct);
        return (message, craftedCount);
    }

    /// <summary>
    /// Go to the crafting station and enter the crafting interface, and try again if failed. No compositing is performed.
    /// </summary>
    /// <param name="country">Which country to go to for synthesis station</param>
    /// <param name="ct">Cancel token</param>
    /// <remarks>The last exception is thrown when all retries fail. </remarks>
    public async Task GoToCraftingBench(string country, CancellationToken ct)
    {
        Logger.LogInformation("→ {Name} Start", TaskName);
        for (int i = 0; i < _retryTimes; i++)
        {
            try
            {
                await GoToCraftingBenchOnce(country, ct);
                break;
            }
            catch (Exception e)
            {
                Logger.LogError("Go to the synthesis platform to execute exception:" + e.Message);
                if (i == _retryTimes - 1)
                {
                    throw;
                }

                await _runtime.Delay(1000, ct);
                Logger.LogInformation("Try going to the crafting station again");
            }
        }

        Logger.LogInformation("→ {Name} End", TaskName);
    }

    /// <summary>
    /// Execute once to go to the synthesis station and enter the synthesis interface without retrying.
    /// </summary>
    /// <param name="country">Which country to go to for synthesis station</param>
    /// <param name="ct">Cancel token</param>
    public async Task GoToCraftingBenchOnce(string country, CancellationToken ct)
    {
        var task = PathingTask.BuildFromFilePath(Global.Absolute(@$"GameTask\Common\Element\Assets\Json\合成台_{country}.json"));
        if (task == null)
        {
            throw new Exception("Map tracking file failed to load");
        }

        var pathingTask = new PathExecutor(_runtime, _config, ct)
        {
            PartyConfig = new PathingPartyConfig
            {
                Enabled = true,
                AutoSkipEnabled = true,
                AutoRunEnabled = country != "Fontaine",
            },
            EndAction = region => Bv.FindFAndPress(region, text: this.craftLocalizedString)
        };
        // Allow EndAction to end the route early when a crafting pad is found, and still check the crafting pad interface later.
        _ = await pathingTask.Pathing(task);

        await _runtime.Delay(700, ct);
        
        // Various attempts Responsibility chain
        if (!IsInCraftingTalkUi())
        {
            // Just try again
            await TryPressCrafting(ct);
            
            if (!IsInCraftingTalkUi())
            {
                // Go back a step and try again
                InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                await _runtime.Delay(200, ct);
                InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                
                await TryPressCrafting(ct);
            
                // final check
                if (!IsInCraftingTalkUi())
                {
                    throw new Exception("Did not enter the interactive dialogue interface with the synthesis station");
                }
            
            }
        }

        // Waiting to enter the synthesis interface
        await _chooseTalkOptionTask.SelectLastOptionUntilEnd(ct,
            region => region.Find(ElementRecognition.Get("BtnWhiteConfirm", region)).IsExist()
        );
        await _runtime.Delay(800, ct);
    }


    private bool IsInCraftingTalkUi()
    {
        using var ra = _runtime.CaptureToRectArea();
        return Bv.IsInTalkUi(ra);
    }
    
    private async Task<bool> TryPressCrafting( CancellationToken ct)
    {
        using var ra1 = _runtime.CaptureToRectArea();
        var res = Bv.FindFAndPress(ra1, text: this.craftLocalizedString);
        if (res)
        {
            await _runtime.Delay(1000, ct);
        }
        return res;
    }
}
