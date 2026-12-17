using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.GetGridIcons;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Core.Mask;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage;

/// <summary>
/// Holy relics automatically decompose
/// </summary>
[SoloTaskInfo(TaskId, "Auto Salvage Artifacts", Group = "tool", Order = 410)]
public class AutoArtifactSalvageTask : ISoloTask<AutoArtifactSalvageTaskParam, NoData>
{
    /// <summary>
    /// Independent task stability flag.
    /// </summary>
    public const string TaskId = "auto_artifact_salvage";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    private readonly ILogger logger;
    private IInputChannel input => InputHub.Foreground;

    private CancellationToken ct;

    /// <summary>
    /// Maximum star rating for decomposition, assigned from parameters at the beginning of RunAsync.
    /// </summary>
    private int star;

    /// <summary>
    /// The localized matching string of the "Quick Select" button is initialized with the language in the parameter.
    /// </summary>
    private string quickSelectLocalizedString = string.Empty;

    /// <summary>
    /// 1-4 The localized matching string of the Star Holy Relic option, initialized with the language in the parameter.
    /// </summary>
    private string[] numOfStarLocalizedString = [];

    /// <summary>
    /// The localized matching string for the holy relic adverb entry to be activated is initialized with the language in the parameter.
    /// </summary>
    private string artifactAffixUnactivatedFlagStr = string.Empty;

    /// <summary>
    /// JavaScript used to filter 5-star holy relics one by one; only do quick decomposition when empty.
    /// </summary>
    private string? javaScript;

    /// <summary>
    /// Package filters.
    /// </summary>
    private string? artifactSetFilter;

    /// <summary>
    /// The maximum number of checks when filtering one by one.
    /// </summary>
    private int? maxNumToCheck;

    /// <summary>
    /// Identify failed processing strategies when filtering one by one.
    /// </summary>
    private RecognitionFailurePolicy? recognitionFailurePolicy;

    private readonly bool returnToMainUi = true;

    /// <summary>
    /// Game language, used to parse entry values, initialized with parameters.
    /// </summary>
    private CultureInfo? cultureInfo;

    /// <summary>
    /// Mapping of term types to localized names, initialized with the language in the parameter.
    /// </summary>
    private FrozenDictionary<ArtifactAffixType, string> artifactAffixStrDic = FrozenDictionary<ArtifactAffixType, string>.Empty;

    /// <summary>
    /// Create a relic decomposition mission. Business parameters are passed in through <see cref="RunAsync"/> or identification methods.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="logger">Logger, use default log </param> when empty
    public AutoArtifactSalvageTask(GameRuntime runtime, ILogger? logger = null)
    {
        _runtime = runtime;
        this.logger = logger ?? App.GetLogger<AutoArtifactSalvageTask>();
    }

    /// <summary>
    /// Initialize the business fields and localized strings of this run from parameters (the parameter-dependent part of the original constructor).
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    private void InitializeFromParam(AutoArtifactSalvageTaskParam param)
    {
        this.star = param.Star;
        this.javaScript = param.JavaScript;
        this.artifactSetFilter = param.ArtifactSetFilter;
        this.maxNumToCheck = param.MaxNumToCheck;
        this.recognitionFailurePolicy = param.RecognitionFailurePolicy;
        ApplyLocalization(param);
    }

    /// <summary>
    /// Initialize the game text for recognition according to the game language in the parameters.
    /// </summary>
    /// <param name="param">Provide game language parameters</param>
    private void ApplyLocalization(AutoArtifactSalvageTaskParam param)
    {
        this.cultureInfo = param.GameCultureInfo;
        var gameText = GameTextService.Instance;
        var language = param.GameCultureInfo.Name;
        quickSelectLocalizedString = gameText.Get(GameTextKeys.Artifact.QuickSelect, language);
        numOfStarLocalizedString =
        [
            gameText.Get(GameTextKeys.Artifact.Star1, language),
            gameText.Get(GameTextKeys.Artifact.Star2, language),
            gameText.Get(GameTextKeys.Artifact.Star3, language),
            gameText.Get(GameTextKeys.Artifact.Star4, language)
        ];

        artifactAffixUnactivatedFlagStr = gameText.Get(GameTextKeys.Artifact.AffixUnactivated, language);
        artifactAffixStrDic = ArtifactAffix.GameTextKeyDic.Select(kvp => new KeyValuePair<ArtifactAffixType, string>(kvp.Key, gameText.Get(kvp.Value, language))).ToFrozenDictionary();
    }

    /// <summary>
    /// Press the B key to open the backpack and switch to the target category
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="gridScreenName">Target backpack classification. </param>
    /// <param name="input">Enter the simulator. </param>
    /// <param name="logger">Logger. </param>
    /// <param name="ct">Cancel token. </param>
    public static async Task OpenInventory(GameRuntime runtime, GridScreenName gridScreenName, IInputChannel input, ILogger logger, CancellationToken ct)
    {
        var (recognitionObjectChecked, recognitionObjectUnchecked) = GetTabRecognitionObjects(gridScreenName, runtime.SystemInfo);

        // B key opens the backpack
        input.SimulateAction(GIActions.OpenInventory);
        await runtime.Delay(1200, ct);

        var openBagSuccess = await NewRetry.WaitForAction(runtime, () =>
        {
            using var ra = runtime.CaptureToRectArea();

            // Determine whether there is a prompt dialog box (item expiration prompt)
            if (Bv.IsInPromptDialog(ra))
            {
                // If there is an item expiration prompt, click the confirm button
                Bv.ClickWhiteConfirmButton(ra, new Rect(0, 0, ra.Width, (int)Math.Round(ra.Height - ra.Height * 0.2)));
                runtime.Sleep(300, ct);
                return false;
            }

            using var artifactBtn = ra.Find(recognitionObjectChecked);
            if (artifactBtn.IsEmpty())
            {
                using var artifactBtn2 = ra.Find(recognitionObjectUnchecked);
                if (artifactBtn2.IsExist())
                {
                    artifactBtn2.Click();
                    return true;
                }
            }
            else
            {
                return true;
            }

            // If you are still on the main interface, try pressing the B key again to open the backpack.
            if (Bv.IsInMainUi(ra))
            {
                Debug.WriteLine("Failed to open the backpack, try opening the backpack again");
                input.SimulateAction(GIActions.OpenInventory);
            }

            return false;
        }, ct, 5);

        if (!openBagSuccess)
        {
            logger.LogError("The {name}menu button in the backpack was not found and failed to open the backpack.", gridScreenName.GetDescription());
            return;
        }


        await runtime.Delay(800, ct);
    }

    /// <summary>
    /// Get the selected/unselected element identification object of the backpack classification tab.
    /// </summary>
    /// <param name="gridScreenName">Target backpack classification. </param>
    /// <param name="systemInfo">Screen information of the running environment, used to scale materials according to the screen size. </param>
    /// <returns>(selected element, unselected element). </returns>
    /// <exception cref="NotSupportedException">Thrown when classification is not supported. </exception>
    private static (RecognitionObject Checked, RecognitionObject Unchecked) GetTabRecognitionObjects(GridScreenName gridScreenName, ISystemInfo systemInfo)
    {
        return gridScreenName switch
        {
            GridScreenName.Weapons => (ElementRecognition.Get("BagWeaponChecked", systemInfo), ElementRecognition.Get("BagWeaponUnchecked", systemInfo)),
            GridScreenName.Artifacts => (ElementRecognition.Get("BagArtifactChecked", systemInfo), ElementRecognition.Get("BagArtifactUnchecked", systemInfo)),
            GridScreenName.CharacterDevelopmentItems => (ElementRecognition.Get("BagCharacterDevelopmentItemChecked", systemInfo), ElementRecognition.Get("BagCharacterDevelopmentItemUnchecked", systemInfo)),
            GridScreenName.Food => (ElementRecognition.Get("BagFoodChecked", systemInfo), ElementRecognition.Get("BagFoodUnchecked", systemInfo)),
            GridScreenName.Materials => (ElementRecognition.Get("BagMaterialChecked", systemInfo), ElementRecognition.Get("BagMaterialUnchecked", systemInfo)),
            GridScreenName.Gadget => (ElementRecognition.Get("BagGadgetChecked", systemInfo), ElementRecognition.Get("BagGadgetUnchecked", systemInfo)),
            GridScreenName.Quest => (ElementRecognition.Get("BagQuestChecked", systemInfo), ElementRecognition.Get("BagQuestUnchecked", systemInfo)),
            GridScreenName.PreciousItems => (ElementRecognition.Get("BagPreciousItemChecked", systemInfo), ElementRecognition.Get("BagPreciousItemUnchecked", systemInfo)),
            GridScreenName.Furnishings => (ElementRecognition.Get("BagFurnishingChecked", systemInfo), ElementRecognition.Get("BagFurnishingUnchecked", systemInfo)),
            _ => throw new NotSupportedException($"Interface not supported by backpack: {gridScreenName.GetDescription()}")
        };
    }

    /// <summary>
    /// In the opened backpack interface, switch to the target category tab (without returning to the main interface).
    /// If you are already in the target tab, return directly; otherwise, click the unselected button and wait for the switch to complete.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="targetTab">Target backpack classification. </param>
    /// <param name="input">Enter the simulator. </param>
    /// <param name="logger">Logger. </param>
    /// <param name="ct">Cancel token. </param>
    public static async Task SwitchInventoryTab(GameRuntime runtime, GridScreenName targetTab, IInputChannel input, ILogger logger, CancellationToken ct)
    {
        var (checkedObj, uncheckedObj) = GetTabRecognitionObjects(targetTab, runtime.SystemInfo);

        // Already in the target tab, return directly
        using (var ra0 = runtime.CaptureToRectArea())
        using (var checkedBtn0 = ra0.Find(checkedObj))
        {
            if (checkedBtn0.IsExist())
            {
                return;
            }
        }

        // Find and click the unchecked button
        bool clicked = false;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using var ra = runtime.CaptureToRectArea();
            using var uncheckedBtn = ra.Find(uncheckedObj);
            if (uncheckedBtn.IsExist())
            {
                uncheckedBtn.Click();
                clicked = true;
                break;
            }
            await runtime.Delay(300, ct);
        }

        if (!clicked)
        {
            logger.LogError("The {name}menu button in the backpack was not found, and the category switching failed.", targetTab.GetDescription());
            return;
        }

        // Wait for the target tab to become selected
        var switched = await NewRetry.WaitForElementAppear(runtime, checkedObj, retryAction: null, ct, maxAttemptCount: 5, retryInterval: 500);
        if (!switched)
        {
            logger.LogWarning("After switching to {name}, it failed to confirm that it was selected and continued to try to scan.", targetTab.GetDescription());
        }
        await runtime.Delay(800, ct);
    }

    /// <summary>
    /// Run the decomposition of holy relics: Open the backpack decomposition interface and quickly decompose them by star level; when JavaScript is configured, 5-star holy relics will be filtered one by one.
    /// </summary>
    /// <param name="param">Business parameters for this run</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Returns to Failed(page_not_reached) when the decomposition interface is not entered or the quick selection related button cannot be found; otherwise it returns to Unverified after normal completion. </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoArtifactSalvageTaskParam param, CancellationToken ct)
    {
        // Initialization of dependent parameters (original constructor logic)
        InitializeFromParam(param);

        this.ct = ct;
        if (returnToMainUi)
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
        }

        await OpenInventory(_runtime, GridScreenName.Artifacts, this.input, this.logger, this.ct);

        // Click the decompose button to open the decomposition interface
        using var ra2 = _runtime.CaptureToRectArea();
        using var salvageBtn = ra2.Find(ElementRecognition.Get("BtnArtifactSalvage", ra2));
        if (salvageBtn.IsExist())
        {
            salvageBtn.Click();
            await _runtime.Delay(1000, ct);
        }
        else
        {
            logger.LogError("Relic disassembly button not found");
            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "Relic disassembly button not found");
        }

        // Quick selection (buttons may be slower to appear, retry recognition up to 10 times)
        var quickSelectBtnFound = await NewRetry.WaitForAction(_runtime, () =>
        {
            using var ra3 = _runtime.CaptureToRectArea();
            var quickSelectBtn = ra3.FindMulti(RecognitionObject.Ocr(ra3.ToRect().CutLeftBottom(0.25, 0.1)))
                .FirstOrDefault(ocr => Regex.IsMatch(ocr.Text, quickSelectLocalizedString));
            if (quickSelectBtn == null)
            {
                return false;
            }

            quickSelectBtn.Click();
            return true;
        }, ct, retryTimes: 10, delayMs: 500);
        if (!quickSelectBtnFound)
        {
            logger.LogError("After retrying for 10 times, no button matching {regex} was found, and the decomposition was terminated.", quickSelectLocalizedString);
            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, $"No matching button found for {quickSelectLocalizedString}, terminate decomposition");
        }
        await _runtime.Delay(500, ct);

        // Confirm selection
        // 5.5 becomes a reverse election
        using var ra4 = _runtime.CaptureToRectArea();
        if (star < 4)
        {
            List<Region> ocrList2 = ra4.FindMulti(RecognitionObject.Ocr(ra4.ToRect().CutLeft(0.20)));
            for (int i = star; i < 4; i++)
            {
                bool numOfStarFound = false;
                foreach (var ocr in ocrList2)
                {
                    if (Regex.IsMatch(ocr.Text, numOfStarLocalizedString[i]))
                    {
                        numOfStarFound = true;
                        ocr.Click();
                        await _runtime.Delay(500, ct);
                        break;
                    }
                }
                if (!numOfStarFound)
                {
                    logger.LogError("No matching button found for {regex}, terminate decomposition", numOfStarLocalizedString[i]);
                    return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, $"No matches found{numOfStarLocalizedString[i]}button to terminate decomposition");
                }
            }
        }

        using var quickSelectConfirmBtn = ra4.Find(ElementRecognition.Get("BtnWhiteConfirm", ra4));
        if (quickSelectConfirmBtn.IsExist())
        {
            quickSelectConfirmBtn.Click();
        }
        await _runtime.Delay(1500, ct);


        // Click to explode
        using var ra5 = _runtime.CaptureToRectArea();
        var salvageBtnConfirm = ra5.Find(ElementRecognition.Get("BtnArtifactSalvageConfirm", ra5));
        if (salvageBtnConfirm.IsExist())
        {
            salvageBtnConfirm.Click();
            await _runtime.Delay(1000, ct);
            // Click to confirm
            using var ra6 = _runtime.CaptureToRectArea();
            if (Bv.ClickBlackConfirmButton(ra6))
            {
                logger.LogInformation("Completed {Star}quick decomposition of Star Saint relics", star);
                await _runtime.Delay(400, ct);
                if (javaScript != null)
                {
                    input.Mouse.LeftButtonClick();
                    await _runtime.Delay(1000, ct);
                }
            }
            else
            {
                logger.LogInformation("The decompose button was not found. There may be a glitch.");
            }
        }
        else
        {
            logger.LogInformation("The holy relic decomposition button was not found. There may be no holy relics that need to be decomposed quickly.");
        }

        // Decompose 5 stars
        if (javaScript != null)
        {
            if (!string.IsNullOrWhiteSpace(this.artifactSetFilter))
            {
                // In fact, click the filter button... The button for quick selection and confirmation coincides with the position of the filter button, so it can be used directly.
                quickSelectConfirmBtn.Click();
                await _runtime.Delay(400, ct);
                // Click on the package
                ra5.ClickTo(315, 190);
                await _runtime.Delay(1000, ct);
                // Traverse the set Grid and select the set
                using IItemIconRecognizer iconRecognizer = ItemIconRecognizerFactory.CreateConfigured();
                ArtifactSetFilterScreen gridScreen = new ArtifactSetFilterScreen(_runtime, new GridParams(new Rect(40, 100, 1300, 852), 2, 3, 40, 40, 0.024), this.logger, this.ct);
                string drawKey = "ArtifactSetFilter";
                var drawShapes = new List<MaskWindowDrawingShape>();
                gridScreen.OnBeforeScroll += () => { _runtime.MaskWindowDrawingBoard.Clear(drawKey); drawShapes.Clear(); };
                try
                {
                    await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
                    {
                        using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                        using Mat img125 = GetGridIconsTask.CropResizeArtifactSetFilterGridIcon(itemRegion, _runtime.SystemInfo);
                        string? predName = iconRecognizer.Recognize(img125);
                        if (predName == null)
                        {
                            var rect = itemRegion.SelfToMaskWindowDrawingRect();
                            drawShapes.Add(rect);
                            drawShapes.Add(new MaskWindowDrawingText("Recognition failed", new System.Windows.Point(rect.Bounds.X + rect.Bounds.Width / 3, rect.Bounds.Y)));
                            itemRegion.DrawingBoard.Set(drawKey, drawShapes);
                        }
                        else
                        {
                            var rect = itemRegion.SelfToMaskWindowDrawingRect(System.Drawing.Pens.Lime);
                            drawShapes.Add(rect);
                            drawShapes.Add(new MaskWindowDrawingText(predName, new System.Windows.Point(rect.Bounds.X + rect.Bounds.Width / 3, rect.Bounds.Y)));
                            itemRegion.DrawingBoard.Set(drawKey, drawShapes);
                            if (this.artifactSetFilter.Contains(predName))
                            {
                                itemRegion.Click();
                                await _runtime.Delay(100, ct);
                            }
                        }
                    }
                }
                finally
                {
                    _runtime.MaskWindowDrawingBoard.ClearAll();
                }
                // Click to confirm filtering
                using var confirmFilterBtnRegion = _runtime.CaptureToRectArea();
                Bv.ClickWhiteConfirmButton(confirmFilterBtnRegion);
                await _runtime.Delay(1500, ct);
                // Click to confirm
                using var confirmBtnRegion = _runtime.CaptureToRectArea();
                Bv.ClickWhiteConfirmButton(confirmBtnRegion);
                await _runtime.Delay(600, ct);
            }

            // Click to view panel filters
            await Salvage5Star();
            logger.LogInformation("After screening, please review and manually decompose");
            return SoloTaskResult.Unverified("After screening, please review and manually decompose");
        }
        else
        {
            input.Keyboard.KeyPress(User32.VK.VK_ESCAPE);

            if (returnToMainUi)
            {
                await new ReturnMainUiTask(_runtime).Start(ct);
            }
        }

        // The existing process does not have a confirmation method for the decomposition results, and the result is "executed, not verified"
        return SoloTaskResult.Unverified("The decomposition process of holy relics has ended.");
    }

    private async Task Salvage5Star()
    {
        string javaScript = this.javaScript ?? throw new ArgumentException($"{nameof(this.javaScript)}cannot be empty");
        int count = this.maxNumToCheck ?? throw new ArgumentException($"{nameof(this.maxNumToCheck)}cannot be empty");
        RecognitionFailurePolicy recognitionFailurePolicy = this.recognitionFailurePolicy ?? throw new ArgumentException($"{nameof(this.recognitionFailurePolicy)}cannot be empty");

        GridParams gridParams = GridParams.Templates[GridScreenName.ArtifactSalvage];
        GridScreen gridScreen = new GridScreen(_runtime, gridParams, this.logger, this.ct); // The Holy Relic Decomposition Grid has 4 rows and 9 columns
        gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
        gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();
        // The grid area is converted according to the material scaling ratio of the running environment
        Rect gridRoi = gridParams.GetRoi(_runtime.SystemInfo.AssetScale);
        try
        {
            await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
            {
                using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                Rect gridRect = itemRegion.ToRect();
                if (GetArtifactStatus(itemRegion.SrcMat) == ArtifactStatus.None)
                {
                    itemRegion.Click();
                    await _runtime.Delay(300, ct);

                    using var ra1 = _runtime.CaptureToRectArea();
                    using ImageRegion itemRegion1 = ra1.DeriveCrop(gridRect + new Point(gridRoi.X, gridRoi.Y));
                    if (GetArtifactStatus(itemRegion1.SrcMat) == ArtifactStatus.Selected)
                    {
                        using ImageRegion card = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.70), (int)(ra1.Height * 0.112), (int)(ra1.Width * 0.275), (int)(ra1.Height * 0.50)));

                        ArtifactStat artifact;
                        try
                        {
                            artifact = RecognizeArtifactStat(card.SrcMat, OcrFactory.Paddle, out string allText);
                        }
                        catch (Exception e)
                        {
                            if (recognitionFailurePolicy == RecognitionFailurePolicy.Skip)
                            {
                                logger.LogError("Recognition failed, skipping the current holy relic: {msg}", e.Message);

                                itemRegion.Click(); // Cancel the election
                                await _runtime.Delay(100, ct);
                                continue;
                            }
                            else
                            {
                                throw;
                            }
                        }

                        if (await IsMatchJavaScript(artifact, javaScript))
                        {
                            // logger.LogInformation(message: msg);
                        }
                        else
                        {
                            itemRegion.Click(); // Cancel the election
                            await _runtime.Delay(100, ct);
                        }
                    }

                    count--;
                    if (count <= 0)
                    {
                        logger.LogInformation("The number of checks has been exhausted");
                        break;
                    }
                }
            }
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }

    /// <summary>
    /// Whether to match JavaScript calculation results
    /// </summary>
    /// <param name="artifact"> is used as JS input parameter, and JS uses “ArtifactStat” to obtain </param>
    /// <param name="javaScript"></param>
    /// If <param name="cts"> is empty, a cts</param> with a 3-second delay will be created by default.
    /// Whether <returns> matches. Take the "Output" of JS as the output parameter</returns>
    /// <exception cref="InvalidOperationException"></exception>
    /// <exception cref="Exception"></exception>
    public async static Task<bool> IsMatchJavaScript(ArtifactStat artifact, string javaScript, ILogger? logger = null, TimeProvider? timeProvider = null)
    {
        logger = logger ?? App.GetLogger<AutoArtifactSalvageTask>();
        using V8ScriptEngine engine = new V8ScriptEngine(V8ScriptEngineFlags.UseCaseInsensitiveMemberBinding | V8ScriptEngineFlags.DisableGlobalMembers);
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3), timeProvider ?? TimeProvider.System);    // Here we just use JS to write a custom judgment method. Since each holy relic will be executed once, this method should not be executed for too long.
        cts.Token.Register(() =>
        {
            try
            {
                engine.Interrupt();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Interrupt failed: {ex.Message}");
            }
        });
        try
        {
            // Pass in input parameters
            engine.Script.ArtifactStat = artifact;

            // Execute JavaScript code
            await Task.Run(() => engine.Execute(javaScript));

            // Check if there is output
            if (!engine.Script.propertyIsEnumerable("Output"))
            {
                throw new InvalidOperationException("JavaScript does not set Output output");
            }

            if (engine.Script.Output is not bool)
            {
                throw new InvalidOperationException("JavaScript Output output is not of boolean type");
            }

            return (bool)engine.Script.Output;
        }
        catch (ScriptInterruptedException)
        {
            logger.LogWarning("The script execution exceeds the 3-second limit, please use the correct JS code (JavaScript execution timeout!)");
            throw;
        }
        catch (ScriptEngineException ex)
        {
            throw new Exception($"JavaScript execution error: {ex.Message}", ex);
        }
    }

    public static bool IsMatchRegularExpression(string affixes, string regularExpression, out string msg)
    {
        Match match = Regex.Match(affixes, regularExpression);
        if (match.Success)
        {
            if (string.IsNullOrEmpty(match.Value))
            {
                msg = "Match successful!";
            }
            else
            {
                msg = $"Match successful: {match.Value}";
            }
        }
        else
        {
            msg = "Match failed!";
        }

        return match.Success;
    }

    /// <summary>
    /// Identify the holy relic attribute cards. It can be called directly by scenarios such as OCR dialog boxes and unit tests that do not run tasks.
    /// The localization string used for initialization recognition will be initialized according to the game language and localizer in the parameters.
    /// </summary>
    /// <param name="src">Screenshot of holy relic attribute card</param>
    /// <param name="ocrService">OCR Service</param>
    /// <param name="param"> Provide game language and localizer parameters (only use the language-related parts) </param>
    /// <param name="allText">All recognized texts</param>
    /// <returns>Structured Relic Properties</returns>
    public ArtifactStat GetArtifactStat(Mat src, IOcrService ocrService, AutoArtifactSalvageTaskParam param, out string allText)
    {
        ApplyLocalization(param);
        return RecognizeArtifactStat(src, ocrService, out allText);
    }

    /// <summary>
    /// Use an initialized localized string to identify relic attribute cards. <see cref="ApplyLocalization"/> must have been executed before calling.
    /// </summary>
    /// <param name="src">Screenshot of holy relic attribute card</param>
    /// <param name="ocrService">OCR Service</param>
    /// <param name="allText">All recognized texts</param>
    /// <returns>Structured Relic Properties</returns>
    private ArtifactStat RecognizeArtifactStat(Mat src, IOcrService ocrService, out string allText)
    {
        using Mat gray = src.CvtColor(ColorConversionCodes.BGR2GRAY);
        using Mat hatKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(15, 15)/*Need to be adjusted according to actual text size*/);   // top hat computing core

        using Mat nameRoi = gray.SubMat(new Rect(0, 0, src.Width, (int)(src.Height * 0.106)));
        //Cv2.ImShow("name", nameRoi);
        using Mat typeRoi = gray.SubMat(new Rect(0, (int)(src.Height * 0.106), src.Width, (int)(src.Height * 0.106)));
        #region 主词条预处理 去除背景干扰
        using Mat mainAffixRoi = gray.SubMat(new Rect(0, (int)(src.Height * 0.22), (int)(src.Width * 0.55), (int)(src.Height * 0.30)));
        using Mat mainAffixRoiBottomHat = mainAffixRoi.MorphologyEx(MorphTypes.TopHat, hatKernel);
        using Mat mainAffixRoiThreshold = mainAffixRoiBottomHat.Threshold(30, 255, ThresholdTypes.Binary);
        //Cv2.ImShow("mainAffix", mainAffixRoiThreshold);
        #endregion
        #region 副词条预处理 还是不处理效果最好……
        using Mat levelAndMinorAffixRoi = gray.SubMat(new Rect(0, (int)(src.Height * 0.52), src.Width, (int)(src.Height * 0.48)));
        //using Mat levelAndMinorAffixRoiThreshold = new Mat(); // otsu determines that the threshold is about 170
        //double otsu = Cv2.Threshold(levelAndMinorAffixRoi, levelAndMinorAffixRoiThreshold, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
        //Cv2.ImShow($"levelAndMinorAffixRoi = {otsu}", levelAndMinorAffixRoiThreshold);
        //Cv2.WaitKey();
        //using Mat levelAndMinorAffixRoiThreshold = levelAndMinorAffixRoi.Threshold(170, 255, ThresholdTypes.Binary);
        #endregion

        var nameOcrResult = ocrService.OcrResult(nameRoi);
        var typeOcrResult = ocrService.OcrResult(typeRoi);
        var mainAffixOcrResult = ocrService.OcrResult(mainAffixRoiThreshold);
        string mainAffixText = string.Join("\n", mainAffixOcrResult.Regions.Where(r => r.Score > 0.5).OrderBy(r => r.Rect.Center.Y).ThenBy(r => r.Rect.Center.X).Select(r => r.Text));
        var mainAffixLines = mainAffixText.Split('\n');
        var levelAndMinorAffixOcrResult = ocrService.OcrResult(levelAndMinorAffixRoi);
        (string Text, Rect Rect)[] levelAndMinorAffixResult = levelAndMinorAffixOcrResult.Regions.Where(r => r.Score > 0.5)
            .Where(r => r.Rect.BoundingRect().Left < levelAndMinorAffixRoi.Width * 0.1) // It must be on the left side. There is also a situation like +15% when excluding the set effect text.
            .OrderBy(r => r.Rect.Center.Y).ThenBy(r => r.Rect.Center.X).Select(r => (r.Text, r.Rect.BoundingRect())).ToArray();
        var levelAndMinorAffixLines = levelAndMinorAffixResult.Select(r => r.Text).ToArray();
        allText = string.Join('\n', new[]
        {
            nameOcrResult.Text,
            typeOcrResult.Text,
            mainAffixText
        }.Concat(levelAndMinorAffixLines));

        string percentStr = "%";

        // Name
        string name = nameOcrResult.Text;

        #region 主词条
        var defaultMainAffix = this.artifactAffixStrDic.Select(kvp => kvp.Value).Distinct();
        string mainAffixTypeLine = mainAffixLines.SingleOrDefault(l => defaultMainAffix.Contains(l)) ?? throw new Exception($"The row corresponding to the main entry was not found: \n{mainAffixText}");
        ArtifactAffixType mainAffixType = this.artifactAffixStrDic.First(kvp => kvp.Value == mainAffixTypeLine).Key;
        string mainAffixValueLine = mainAffixLines.Select(l =>
        {
            string pattern = @"^([\d., ]*)(%?)$";
            pattern = pattern.Replace("%", percentStr);   // Writing this line by line is just so that the IDE can keep the regular string highlighted.
            Match match = Regex.Match(l, pattern);
            if (match.Success)
            {
                if (mainAffixType == ArtifactAffixType.ATK && !String.IsNullOrEmpty(match.Groups[2].Value))
                {
                    mainAffixType = ArtifactAffixType.ATKPercent;
                }
                if (mainAffixType == ArtifactAffixType.DEF && !String.IsNullOrEmpty(match.Groups[2].Value))
                {
                    mainAffixType = ArtifactAffixType.DEFPercent;
                }
                if (mainAffixType == ArtifactAffixType.HP && !String.IsNullOrEmpty(match.Groups[2].Value))
                {
                    mainAffixType = ArtifactAffixType.HPPercent;
                }
                return match.Groups[1].Value;
            }
            else
            {
                return null;
            }
        }).Where(l => l != null).Cast<string>().SingleOrDefault() ?? throw new Exception($"The row corresponding to the main entry value was not found: \n{mainAffixText}");
        if (!float.TryParse(mainAffixValueLine, NumberStyles.Any, this.cultureInfo, out float value))
        {
            throw new Exception($"Unrecognized main entry value: {mainAffixValueLine}");
        }
        ArtifactAffix mainAffix = new ArtifactAffix(mainAffixType, value);
        #endregion

        #region 副词条
        var minorAffixes = new List<ArtifactAffix>();
        string pattern = @"^([^+:：]+)\+([\d., 。]*)(%?)(.*)$";
        pattern = pattern.Replace("%", percentStr);
        foreach (var r in levelAndMinorAffixResult)
        {
            Match match = Regex.Match(r.Text, pattern);
            if (!match.Success)
            {
                continue;
            }
            ArtifactAffixType artifactAffixType;
            var dic = this.artifactAffixStrDic;
            if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.ATK]))
            {
                if (String.IsNullOrEmpty(match.Groups[3].Value))
                {
                    artifactAffixType = ArtifactAffixType.ATK;
                }
                else
                {
                    artifactAffixType = ArtifactAffixType.ATKPercent;
                }
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.DEF]))
            {
                if (String.IsNullOrEmpty(match.Groups[3].Value))
                {
                    artifactAffixType = ArtifactAffixType.DEF;
                }
                else
                {
                    artifactAffixType = ArtifactAffixType.DEFPercent;
                }
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.HP]))
            {
                if (String.IsNullOrEmpty(match.Groups[3].Value))
                {
                    artifactAffixType = ArtifactAffixType.HP;
                }
                else
                {
                    artifactAffixType = ArtifactAffixType.HPPercent;
                }
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.CRITRate]))
            {
                artifactAffixType = ArtifactAffixType.CRITRate;
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.CRITDMG]))
            {
                artifactAffixType = ArtifactAffixType.CRITDMG;
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.ElementalMastery]))
            {
                artifactAffixType = ArtifactAffixType.ElementalMastery;
            }
            else if (match.Groups[1].Value.Contains(dic[ArtifactAffixType.EnergyRecharge]))
            {
                artifactAffixType = ArtifactAffixType.EnergyRecharge;
            }
            else
            {
                throw new Exception($"Unrecognized adverb entry:{match.Groups[1].Value}");
            }

            if (!float.TryParse(match.Groups[2].Value.Replace("。", "."), NumberStyles.Any, cultureInfo, out float affixValue))
            {
                throw new Exception($"Unrecognized adverb entry value:{match.Groups[2].Value}");
            }

            bool isUnactivated = false;
            // If it can be displayed that the judgment is not activated
            if (match.Groups[4].Value.Contains(this.artifactAffixUnactivatedFlagStr)) {
                isUnactivated = true;
            }
            // Otherwise, additional histogram analysis is performed only after at least 3 terms have been successfully identified.
            else if (minorAffixes.Count >= 3)
            {
                using var lineRoi = levelAndMinorAffixRoi.SubMat(r.Rect);
                using var lineHistogram = new Mat();
                Cv2.CalcHist(
                    images: [lineRoi],
                    channels: [0],
                    mask: null,
                    hist: lineHistogram,
                    dims: 1,
                    histSize: [256],
                    ranges: [new Rangef(0, 256)]
                );
                lineHistogram.GetArray(out float[] histogramFrequencies);
                // Check whether background and foreground pixels match inactive features.
                const int backgroundIntensity = 222;
                const int foregroundIntensity = 152;
                var backgroundFrequency = histogramFrequencies[backgroundIntensity];
                var foregroundFrequency = histogramFrequencies[foregroundIntensity];
                var noiseFrequencyUpperBound = Math.Min(backgroundFrequency, foregroundFrequency);
                // Check if these two intensities are more common than all other intensities
                isUnactivated = backgroundFrequency > 0 &&
                                foregroundFrequency > 0 &&
                                backgroundFrequency > foregroundFrequency &&
                                !histogramFrequencies
                                    .Where((frequency, intensity) =>
                                        intensity != backgroundIntensity &&
                                        intensity != foregroundIntensity &&
                                        frequency > noiseFrequencyUpperBound)
                                    .Any();
            }
            minorAffixes.Add(new ArtifactAffix(artifactAffixType, affixValue, isUnactivated));
        }
        #endregion

        #region 等级
        string levelLine = levelAndMinorAffixLines.Select(l =>
        {
            string pattern = @"^\+(\d*)$";
            Match match = Regex.Match(l, pattern);
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
            else
            {
                return null;
            }
        }).Where(l => l != null).Cast<string>().SingleOrDefault() ?? throw new Exception($"The row corresponding to the level was not found: \n{levelAndMinorAffixLines}");
        if (!int.TryParse(levelLine, out int level) || level < 0 || level > 20)
        {
            throw new Exception($"Unrecognized level: {levelLine}");
        }
        #endregion

        return new ArtifactStat(name, mainAffix, minorAffixes.ToArray(), level);
    }

    public static ArtifactStatus GetArtifactStatus(Mat src)
    {
        using Mat upperLine = new Mat(src, new Rect(0, 0, src.Width, (int)(src.Height * 0.19)));
        //using Mat hsvMat = upperLine.CvtColor(ColorConversionCodes.BGR2HSV_FULL);
        //var pixel_hsv_pink = hsvMat.At<Vec3b>(17, 12); // Note that it is (Y, X)
        //var pixel_hsv_grren = hsvMat.At<Vec3b>(8, 105); // Note that it is (Y, X)

        // pink locks
        Scalar pinkhsv = OpenCvCommonHelper.CommonHSV2OpenCVHSVFull(new Scalar(9, 0.54, 1.00));
        var lowPink = new Scalar(pinkhsv.Val0 - 3, pinkhsv.Val1 - 25, pinkhsv.Val2 - 25);
        var highPink = new Scalar(pinkhsv.Val0 + 3, pinkhsv.Val1 + 25, pinkhsv.Val2);
        using Mat pinkMask = OpenCvCommonHelper.InRangeHsvFull(upperLine, lowPink, highPink);

        using Mat pinkThreshold = pinkMask.Threshold(0, 255, ThresholdTypes.Binary); //binarization

        Cv2.FindContours(pinkThreshold, out var contours, out _, RetrievalModes.External,
            ContourApproximationModes.ApproxSimple, null);

        var allPinkContours = contours.Where(c => c.Max(p => p.X) < pinkMask.Width * 0.2) // all on the left
            .SelectMany(c => c); // Piecing together fragmented pixels
        if (allPinkContours.Any())
        {
            var bounding = Cv2.BoundingRect(allPinkContours);
            if (bounding.Width > pinkMask.Width * 0.07 && bounding.Height > pinkMask.Height * 0.3) //not too small
            {
                return ArtifactStatus.Locked;
            }
        }

        // green line
        Scalar greenhsv = OpenCvCommonHelper.CommonHSV2OpenCVHSVFull(new Scalar(80, 0.76, 1.00));
        var lowGreen = new Scalar(greenhsv.Val0 - 3, greenhsv.Val1 - 10, greenhsv.Val2 - 5);
        var highGreen = new Scalar(greenhsv.Val0 + 3, greenhsv.Val1 + 10, greenhsv.Val2);
        using Mat greenMask = OpenCvCommonHelper.InRangeHsvFull(upperLine, lowGreen, highGreen);

        Cv2.Threshold(greenMask, greenMask, 0, 255, ThresholdTypes.Binary); //binarization

        Cv2.FindContours(greenMask, out contours, out _, RetrievalModes.External,
            ContourApproximationModes.ApproxSimple, null);

        var allGreenContours = contours.SelectMany(c => c); // Piecing together fragmented pixels
        if (allGreenContours.Any())
        {
            var bounding = Cv2.BoundingRect(allGreenContours);
            if (bounding.Width > greenMask.Width * 0.2 && bounding.Height > greenMask.Height * 0.8) //It cannot be too small; at least there is a green background of the check mark in the upper right corner, ignoring the green line on the upper bottom edge (due to the scaling animation, the unfavorable reduction steps must be reframed every time)
            {
                return ArtifactStatus.Selected;
            }
        }

        return ArtifactStatus.None;
    }

    /// <summary>
    /// The status of the Grid element in the holy relic decomposition interface
    /// </summary>
    public enum ArtifactStatus
    {
        /// <summary>
        /// Nothing
        /// </summary>
        None,

        /// <summary>
        /// There is a pink lock mark in the upper left corner
        /// </summary>
        Locked,

        /// <summary>
        /// There are green selection boxes above and below
        /// </summary>
        Selected
    }
}
