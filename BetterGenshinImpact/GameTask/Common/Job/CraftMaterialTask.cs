using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.GetGridIcons;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// The execution result of synthesizing the specified material.
/// </summary>
public class CraftMaterialResult
{
    /// <summary>
    /// Whether the synthesis completed successfully.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Target material name.
    /// </summary>
    public string MaterialName { get; set; } = string.Empty;

    /// <summary>
    /// The number of target combinations.
    /// </summary>
    public int TargetQuantity { get; set; }

    /// <summary>
    /// The actual number of compositions set to the interface.
    /// </summary>
    public int ActualQuantity { get; set; }

    /// <summary>
    /// The type of material screening used this time.
    /// </summary>
    public string MaterialType { get; set; } = string.Empty;

    /// <summary>
    /// Summary of products synthesized this time.
    /// </summary>
    public List<RewardItem> Rewards { get; set; } = [];

    /// <summary>
    /// Create successful results.
    /// </summary>
    /// <param name="materialName">Target material name. </param>
    /// <param name="targetQuantity">Target synthesis number. </param>
    /// <param name="actualQuantity">The actual number of settings. </param>
    /// <param name="materialType">Material screening type. </param>
    /// <param name="rewards"> Summary of the products synthesized this time. </param>
    /// <returns>Successful result. </returns>
    public static CraftMaterialResult CreateSuccess(string materialName, int targetQuantity, int actualQuantity, string materialType,
        List<RewardItem> rewards)
    {
        return new CraftMaterialResult
        {
            Success = true,
            MaterialName = materialName,
            TargetQuantity = targetQuantity,
            ActualQuantity = actualQuantity,
            MaterialType = materialType,
            Rewards = rewards
        };
    }

}

/// <summary>
/// Materials are automatically synthesized according to their names in the current synthesis interface.
/// </summary>
public class CraftMaterialTask
{
    private static readonly Regex PositiveIntRegex = new(@"\d+", RegexOptions.Compiled);
    private static readonly Regex FractionRegex = new(@"(\d+)\s*/\s*(\d+)", RegexOptions.Compiled);
    private static readonly Lazy<Dictionary<string, string>> MaterialTypes = new(LoadMaterialTypes);

    private const string BonusMaterialReturn = "Probability of returning materials";
    private const string BonusDoubleOutput = "Probability of extra output";

    /// <summary>
    /// There is a material filter type for synthesizing bonus characters.
    /// </summary>
    private static readonly string[] BonusMaterialTypes = ["Character and weapon training materials", "Weapon breakthrough material", "Character talent material", "Potion"];

    private readonly ILogger<CraftMaterialTask> _logger = App.GetLogger<CraftMaterialTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;
    private IInputChannel _input => InputHub.Foreground;
    private readonly string _materialName;
    private readonly int _targetQuantity;
    private readonly string? _materialType;
    private readonly string? _bonusType;
    private BvPage? _page;
    private CancellationToken _ct;

    /// <summary>
    /// The BvPage instance used by the current task.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the task has not been started. </exception>
    private BvPage Page => _page ?? throw new InvalidOperationException("CraftMaterialTask ​​BvPage has not been initialized yet.");

    /// <summary>
    /// Create an automatic synthesis task for the current synthesis interface.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    /// <param name="materialName">Target material name. </param>
    /// <param name="targetQuantity">Target synthesis number. </param>
    /// <param name="materialType">Material filter type; read from item CSV when empty. </param>
    /// <param name="bonusType">Synthesize the bonus character type; when empty, the bonus will not be switched. </param>
    public CraftMaterialTask(GameRuntime runtime, string materialName, int targetQuantity, string? materialType = null, string? bonusType = null)
    {
        _runtime = runtime;
        _materialName = materialName?.Trim() ?? string.Empty;
        _targetQuantity = targetQuantity;
        _materialType = string.IsNullOrWhiteSpace(materialType) ? null : materialType.Trim();
        _bonusType = string.IsNullOrWhiteSpace(bonusType) ? null : bonusType.Trim();
    }

    /// <summary>
    /// Perform synthesis tasks.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Synthetic execution result. </returns>
    /// <exception cref="ArgumentException">Thrown when the material name is empty or the synthesis bonus type is illegal. </exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the number of synthesis is less than or equal to 0. </exception>
    /// <exception cref="InvalidOperationException">Thrown when the synthesis interface, material filtering, material search or quantity setting fails. </exception>
    public async Task<CraftMaterialResult> Start(CancellationToken ct)
    {
        _ct = ct;
        _page = new BvPage(_runtime, ct);
        ValidateArguments();

        var materialType = ResolveMaterialType();
        await EnsureInCraftingUi();

        _logger.LogInformation("Start synthesizing materials: {MaterialName}, target number: {Quantity}, filter type: {MaterialType}", _materialName, _targetQuantity, materialType);

        var filterSelection = await SelectMaterialType(materialType);
        await _runtime.Delay(300, _ct);

        if (ConfirmSelectedMaterial())
        {
            _logger.LogInformation("The target material {MaterialName} has been selected in the details area, skipping the list search.", _materialName);
        }
        else
        {
            //Switching filters will automatically return you to the top of the list. If you do not need to switch filters, manually pull it to the top.
            if (filterSelection == FilterSelection.AlreadySelected)
            {
                await ResetMaterialListScroll();
            }
            
            await FindAndSelectMaterial();
        }

        await TrySwitchCraftBonus(materialType, _bonusType);

        var adjustedQuantity = await SetCraftQuantity(_targetQuantity);

        var rewards = await SubmitCraftAndClaimResult(adjustedQuantity);

        _logger.LogInformation("Material {MaterialName} synthesis completed, actual set number: {Quantity}, product: {Rewards}",
            _materialName,
            adjustedQuantity,
            FormatRewards(rewards));
        return CraftMaterialResult.CreateSuccess(_materialName, _targetQuantity, adjustedQuantity, materialType, rewards);
    }

    /// <summary>
    /// Verify task construction parameters.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the material name is empty or the synthesis bonus type is illegal. </exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the number of synthesis is less than or equal to 0. </exception>
    private void ValidateArguments()
    {
        if (string.IsNullOrWhiteSpace(_materialName))
        {
            throw new ArgumentException("Material name cannot be empty.", nameof(_materialName));
        }

        if (_targetQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(_targetQuantity), _targetQuantity, "The number of composites must be greater than 0.");
        }

        if (_bonusType is not null && _bonusType != BonusMaterialReturn && _bonusType != BonusDoubleOutput)
        {
            throw new ArgumentException($"The synthesis bonus type can only be '{BonusMaterialReturn}' or '{BonusDoubleOutput}'.", nameof(_bonusType));
        }
    }

    /// <summary>
    /// When parsing material filtering types, the types explicitly passed in by the caller will be used first.
    /// </summary>
    /// <returns>Material screening type. </returns>
    /// <exception cref="InvalidOperationException">Thrown when no material type is passed in and there is no corresponding material type in the CSV. </exception>
    private string ResolveMaterialType()
    {
        if (!string.IsNullOrWhiteSpace(_materialType))
        {
            return _materialType;
        }

        if (MaterialTypes.Value.TryGetValue(_materialName, out var materialType) && !string.IsNullOrWhiteSpace(materialType))
        {
            return materialType;
        }

        throw new InvalidOperationException($"Material type not found for material {_materialName}, please pass in materialType or check the item data.");
    }

    /// <summary>
    /// Read material type mapping from item prototype CSV.
    /// </summary>
    /// <returns>Mapping of material name to material type. </returns>
    private static Dictionary<string, string> LoadMaterialTypes()
    {
        var path = Global.Absolute(@"Assets\Model\ItemV2\item.csv");
        var result = new Dictionary<string, string>();

        using var parser = new TextFieldParser(path, Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        var headers = parser.ReadFields()!;

        int nameIndex = FindHeaderIndex(headers, "item_name");
        int typeIndex = FindHeaderIndex(headers, "material_type");

        while (!parser.EndOfData)
        {
            var columns = parser.ReadFields()!;
            var name = columns[nameIndex].Trim();
            var materialType = columns[typeIndex].Trim();
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(materialType))
            {
                result[name] = materialType;
            }
        }

        return result;
    }

    /// <summary>
    /// Finds the first matching column index in the CSV header.
    /// </summary>
    /// <param name="headers">CSV header. </param>
    /// <param name="candidates">Acceptable candidates for listing. </param>
    /// <returns>The matched column index; returns -1 if not found. </returns>
    private static int FindHeaderIndex(string[] headers, params string[] candidates)
    {
        for (int i = 0; i < headers.Length; i++)
        {
            var header = headers[i]?.Trim();
            if (candidates.Any(candidate => string.Equals(header, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Confirm that the current interface is a synthetic interface and retry up to 5 times with an interval of 0.3 seconds.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when not currently in the synthesis interface. </exception>
    private async Task EnsureInCraftingUi()
    {
        if (await NewRetry.WaitForAction(_runtime, IsInCraftingUi, _ct, 5, 500))
        {
            return;
        }

        throw new InvalidOperationException("Please open the synthesis interface first.");
    }

    /// <summary>
    /// Determine whether you are currently in the synthesis interface.
    /// </summary>
    /// <returns>Returns true when in the synthesis interface. </returns>
    private bool IsInCraftingUi()
    {
        return ContainsText(Rect1080(40, 960, 720, 105), "filter")
               && ContainsText(Rect1080(0, 0, 260, 95), "synthesis");
    }

    /// <summary>
    /// The selection result of the material screening type.
    /// </summary>
    private enum FilterSelection
    {
        /// <summary>
        /// The target type is already selected and the interface does not switch to filtering.
        /// </summary>
        AlreadySelected,

        /// <summary>
        /// This click switches the filter type.
        /// </summary>
        Switched,

        /// <summary>
        /// Failed to select target filter type.
        /// </summary>
        Failed
    }

    /// <summary>
    /// Select the material filtering type and throw an exception on failure.
    /// </summary>
    /// <param name="materialType">Material screening type. </param>
    /// <returns>Selection results of filter type. </returns>
    /// <exception cref="InvalidOperationException">Thrown when the filter type is not found or cannot be clicked. </exception>
    private async Task<FilterSelection> SelectMaterialType(string materialType)
    {
        var selection = await TrySelectMaterialType(materialType);
        if (selection == FilterSelection.Failed)
        {
            throw new InvalidOperationException($"Failed to select material filter type: {materialType}");
        }

        return selection;
    }

    /// <summary>
    /// Select the specified material type in the filter pop-up window.
    /// </summary>
    /// <param name="materialType">Material screening type. </param>
    /// <returns>Selection results of filter type. </returns>
    private async Task<FilterSelection> TrySelectMaterialType(string materialType)
    {
        try
        {
            var confirmation = await Page.GetByText(materialType, Rect1080(165, 1000, 279, 34)).TryWaitFor(300);
            if (confirmation.Count > 0)
            {
                return FilterSelection.AlreadySelected;
            }
            await Page.GetByText("filter", Rect1080(90, 1000, 60, 33)).Click(3000);
            await Page.GetByText(materialType, Rect1080(35, 124, 243, 615)).Click(5000);
            return FilterSelection.Switched;
        }
        catch (TimeoutException e)
        {
            _logger.LogWarning("Select Material Filter Type {MaterialType} Timeout: {Message}", materialType, e.Message);
            return FilterSelection.Failed;
        }
    }

    /// <summary>
    /// Long press the list area and scroll up to reset the material list to the top.
    /// </summary>
    /// <returns>Asynchronous tasks. </returns>
    private async Task ResetMaterialListScroll()
    {
        _runtime.GameRegion1080PPosMove(763, 195);
        await _runtime.Delay(80, _ct);
        _input.Mouse.LeftButtonDown();
        await _runtime.Delay(1000, _ct);
        _input.Mouse.LeftButtonUp();

        var deadline = DateTime.Now.AddMilliseconds(500);
        while (DateTime.Now < deadline) 
        {
            _input.Mouse.VerticalScroll(2);
            await _runtime.Delay(40, _ct);
        }

        await _runtime.Delay(300, _ct);
    }

    /// <summary>
    /// Find and select the target material, throwing an exception on failure.
    /// </summary>
    /// <returns>Asynchronous tasks. </returns>
    /// <exception cref="InvalidOperationException">Thrown when the target material is not found. </exception>
    private async Task FindAndSelectMaterial()
    {
        if (!await TryFindAndSelectMaterial())
        {
            throw new InvalidOperationException($"Material not found: {_materialName}");
        }
    }

    /// <summary>
    /// Use the icon model to find and select the target material in the synthesis list.
    /// </summary>
    /// <returns>Returns true when the target material is found and selected. </returns>
    private async Task<bool> TryFindAndSelectMaterial()
    {
        using IItemIconRecognizer itemRecognizer = ItemIconRecognizerFactory.CreateConfigured();
        GridScreen gridScreen = new(_runtime, GridParams.Templates[GridScreenName.Crafting], _logger, _ct);
        gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
        gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();

        try
        {
            await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
            {
                using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                using Mat icon = itemRegion.SrcMat.GetGridIcon();
                string? recognizedName = itemRecognizer.Recognize(icon);
                if (recognizedName != _materialName)
                {
                    continue;
                }

                itemRegion.Click();
                await _runtime.Delay(500, _ct);

                if (!ConfirmSelectedMaterial())
                {
                    _logger.LogWarning("The model recognizes {Name}, but the icon in the details area does not confirm the material with the same name. Continue searching.", _materialName);
                    continue;
                }

                return true;
            }
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }

        return false;
    }

    /// <summary>
    /// Confirm whether the currently selected material is the target material through the icon in the details area on the right.
    /// </summary>
    /// <returns>Returns true when the icon in the details area is identified as the target material name. </returns>
    private bool ConfirmSelectedMaterial()
    {
        using IItemIconRecognizer itemRecognizer = ItemIconRecognizerFactory.CreateConfigured();
        using ImageRegion ra = Page.Screenshot();
        using ImageRegion iconRegion = ra.DeriveCrop(Rect1080(1275, 320, 138, 138));//The icon position of the target material on the right under 1080P, other resolutions have not been tested.
        using Mat icon = iconRegion.SrcMat.Resize(new Size(125, 125));
        return itemRecognizer.Recognize(icon) == _materialName;
    }

    /// <summary>
    /// Switch the synthetic bonus character according to the target bonus type. If the filter type is not applicable or you do not have the corresponding character, only the log will be recorded.
    /// </summary>
    /// <param name="materialType">Current material filtering type. </param>
    /// <param name="bonusType">Target synthesis bonus type; does not switch when empty. </param>
    /// <returns>Asynchronous tasks. </returns>
    /// <exception cref="InvalidOperationException">Thrown when entering the character selection interface fails or the bonus fails to be applied. </exception>
    private async Task TrySwitchCraftBonus(string materialType, string? bonusType)
    {
        if (bonusType is null)
        {
            return;
        }

        if (!BonusMaterialTypes.Contains(materialType))
        {
            _logger.LogInformation("Filter type {MaterialType} There is no synthesized bonus character, skip bonus switching.", materialType);
            return;
        }

        var bonusRect = Rect1080(1710, 744, 151, 41);
        if (ContainsText(bonusRect, bonusType))
        {
            _logger.LogInformation("The current synthesis bonus is already {BonusType}, no need to switch.", bonusType);
            return;
        }

        _logger.LogInformation("Switch the synthesis bonus character to {BonusType}.", bonusType);
        await Page.Flow()
            .WithDefaultTimeout(5000)
            .WithDefaultRetryInterval(500)
            .Click(1600, 860)
            .UntilText("Character selection", Rect1080(0, 0, 300, 100))
            .Run();
        await _runtime.Delay(300, _ct);

        var effectText = bonusType == BonusDoubleOutput ? "Get 2x the output" : "Return some synthetic materials";
        var target = Page.Ocr(Rect1080(0, 0, 960, 1080))
            .FirstOrDefault(region => StringUtils.RemoveAllSpace(region.Text).Contains(effectText));

        if (target is null)
        {
            _logger.LogWarning("If you do not own a character that provides {BonusType} bonus, exit the character selection interface.", bonusType);
            await Page.Flow()
                .Do((Action)(() => Page.Keyboard.KeyPress(Vanara.PInvoke.User32.VK.VK_ESCAPE)))
                .UntilText("synthesis", Rect1080(0, 0, 300, 100))
                .Run();
            return;
        }

        target.Click();
        await Page.Flow()
            .WithDefaultTimeout(5000)
            .WithDefaultRetryInterval(500)
            .WaitUntilText(bonusType, bonusRect)
            .Run();
    }

    /// <summary>
    /// Set the quantity for this synthesis and verify the final quantity.
    /// </summary>
    /// <param name="targetQuantity">Target synthesis number. </param>
    /// <returns>The number of composites finally verified. </returns>
    /// <exception cref="InvalidOperationException">The maximum number that can be synthesized and the current number of synthesis failed to be read, thrown out when the materials are insufficient or the final quantity does not match. </exception>
    private async Task<int> SetCraftQuantity(int targetQuantity)
    {
        var addButton = (X: 1614, Y: 672);
        var reduceButton = (X: 1074, Y: 672);

        var maxQuantity = ReadMaxCraftQuantity();
        if (maxQuantity <= 0)
        {
            throw new InvalidOperationException("The maximum number that can be synthesized could not be recognized.");
        }

        if (targetQuantity > maxQuantity)
        {
            throw new InvalidOperationException($"There are not enough materials to synthesize the specified number. The target is {targetQuantity}. Currently, the maximum number that can be synthesized is {maxQuantity}.");
        }

        if (maxQuantity == 1)
        {
            return 1;
        }

        await DragSliderToRatio(0);
        await _runtime.Delay(250, _ct);

        var ratio = Math.Clamp((targetQuantity - 1d) / (maxQuantity - 1d), 0d, 1d);
        await DragSliderToRatio(ratio);
        await _runtime.Delay(350, _ct);

        var actualQuantity = ReadCurrentCraftQuantity();
        if (actualQuantity <= 0)
        {
            throw new InvalidOperationException("Failed to read current synthesis number.");
        }

        if (Math.Abs(actualQuantity - targetQuantity) > 30)
        {
            await DragSliderToRatio(ratio);
            await _runtime.Delay(350, _ct);
            actualQuantity = ReadCurrentCraftQuantity();
            if (actualQuantity <= 0 || Math.Abs(actualQuantity - targetQuantity) > 30)
            {
                throw new InvalidOperationException($"The verification failed after the slider adjusts the synthesis number. The target is {targetQuantity} and the current value is {actualQuantity}.");
            }
        }

        while (actualQuantity < targetQuantity)
        {
            _runtime.GameRegion1080PPosClick(addButton.X, addButton.Y);
            await _runtime.Delay(60, _ct);
            actualQuantity++;
        }

        while (actualQuantity > targetQuantity)
        {
            _runtime.GameRegion1080PPosClick(reduceButton.X, reduceButton.Y);
            await _runtime.Delay(60, _ct);
            actualQuantity--;
        }

        await _runtime.Delay(200, _ct);
        var verifiedQuantity = ReadCurrentCraftQuantity();
        if (verifiedQuantity <= 0)
        {
            throw new InvalidOperationException("Failed to read the final synthesis number.");
        }

        if (verifiedQuantity != targetQuantity)
        {
            throw new InvalidOperationException($"The final synthesis number is inconsistent with the target, the target is {targetQuantity}, and the current number is {verifiedQuantity}.");
        }

        return verifiedQuantity;
    }

    /// <summary>
    /// Read the current synthesis number on the right.
    /// </summary>
    /// <returns>The current number of combinations recognized; returns 0 on failure. </returns>
    private int ReadCurrentCraftQuantity()
    {
        var text = StringUtils.ConvertFullWidthNumToHalfWidth(ReadOcrText(Rect1080(1248, 615, 221, 34)));
        return ReadFirstPositiveInt(text);
    }

    /// <summary>
    /// Read the maximum number of current materials that can be synthesized.
    /// </summary>
    /// <returns>The maximum number that can be synthesized; returns 0 when recognition fails. </returns>
    private int ReadMaxCraftQuantity()
    {
        var maxText = StringUtils.ConvertFullWidthNumToHalfWidth(ReadOcrText(Rect1080(1522, 653, 72, 32)));
        var maxQuantity = ReadFirstPositiveInt(maxText);
        if (maxQuantity > 0)
        {
            return maxQuantity;
        }

        var materialText = StringUtils.ConvertFullWidthNumToHalfWidth(ReadOcrText(Rect1080(933, 912, 561, 33)));
        var counts = FractionRegex.Matches(materialText)
            .Select(match =>
            {
                var owned = StringUtils.TryParseInt(match.Groups[1].Value, 0);
                var required = StringUtils.TryParseInt(match.Groups[2].Value, 0);
                return required > 0 ? owned / required : 0;
            })
            .ToList();

        return counts.Count > 0 ? counts.Min() : 0;
    }

    /// <summary>
    /// Read the first positive integer from text.
    /// </summary>
    /// <param name="text">Text to be parsed. </param>
    /// <returns>The first positive integer; returns 0 if there is no number. </returns>
    private static int ReadFirstPositiveInt(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var match = PositiveIntRegex.Match(StringUtils.RemoveAllSpace(text));
        return match.Success ? StringUtils.TryParseInt(match.Value, 0) : 0;
    }

    /// <summary>
    /// Drag the Composition Amount slider to the specified proportion.
    /// </summary>
    /// <param name="ratio">Slider scale, 0 means leftmost, 1 means rightmost. </param>
    /// <returns>Asynchronous tasks. </returns>
    private async Task DragSliderToRatio(double ratio)
    {
        const int sliderStartX = 1173;
        const int sliderEndX = 1521;
        const int sliderY = 672;

        var x = sliderStartX + (sliderEndX - sliderStartX) * Math.Clamp(ratio, 0d, 1d);
        _runtime.GameRegion1080PPosMove(sliderStartX, sliderY);
        await _runtime.Delay(80, _ct);
        _input.Mouse.LeftButtonDown();
        try
        {
            const int steps = 12;
            for (int step = 0; step <= steps; step++)
            {
                var currentX = sliderStartX + (x - sliderStartX) * step / steps;
                _runtime.GameRegion1080PPosMove(currentX, sliderY);
                await _runtime.Delay(25, _ct);
            }
        }
        finally
        {
            _input.Mouse.LeftButtonUp();
        }
    }

    /// <summary>
    /// Submit the synthesis and confirm the synthesis consumption and product acquisition pop-up window in order.
    /// </summary>
    /// <param name="actualQuantity">The actual number of synthesized items. </param>
    /// <returns> Summary of the products synthesized this time. </returns>
    /// <exception cref="InvalidOperationException">Thrown when a synthetic submit or any confirm button fails to recognize the click. </exception>
    private async Task<List<RewardItem>> SubmitCraftAndClaimResult(int actualQuantity)
    {
        try
        {
            var rewards = CreateDefaultCraftRewards(actualQuantity);

            // They are the synthesis button in the lower right corner, the pop-up window confirmation synthesis button, and the pop-up window product confirmation button.
            await Page.GetByText("synthesis", Rect1080(1588, 967, 332, 113)).Click(5000);
            await Page.GetByText("Confirm", Rect1080(980, 725, 370, 70)).Click(5000);

            var resultConfirmButtons = await Page.GetByText("Confirm", Rect1080(790, 875, 340, 65)).WaitFor(5000);
            rewards = RecognizeCraftRewards(actualQuantity);

            resultConfirmButtons.First().Click();
            return rewards;
        }
        catch (TimeoutException e)
        {
            throw new InvalidOperationException("The synthesis submission and confirmation process failed.", e);
        }
    }

    /// <summary>
    /// Identify the actual synthesis product in the product pop-up window and fall back to the default product in case of failure.
    /// </summary>
    /// <param name="actualQuantity">The actual number of synthesized items. </param>
    /// <returns> Summary of identified products. </returns>
    private List<RewardItem> RecognizeCraftRewards(int actualQuantity)
    {
        try
        {
            var rewardSummary = RewardResultRecognizer.Instance.RecognizeMultiPage(_runtime, 1);
            var rewards = rewardSummary
                .Where(pair => pair.Value > 0)
                .Select((pair, index) => new RewardItem(pair.Key, -1, pair.Value, index))
                .ToList();

            if (rewards.Count > 0)
            {
                return rewards;
            }

            _logger.LogWarning("The synthesis product identification result is empty and has fallen back to the default product.");
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The synthesis product identification failed and has fallen back to the default product.");
        }

        return CreateDefaultCraftRewards(actualQuantity);
    }

    /// <summary>
    /// Creates a default synthesis product if product identification fails.
    /// </summary>
    /// <param name="actualQuantity">The actual number of synthesized items. </param>
    /// <returns>Default synthesis product summary. </returns>
    private List<RewardItem> CreateDefaultCraftRewards(int actualQuantity)
    {
        return [new RewardItem(_materialName, -1, actualQuantity, 0)];
    }

    /// <summary>
    /// Format product summary log text.
    /// </summary>
    /// <param name="rewards">Product summary. </param>
    /// <returns>The product text used for log output. </returns>
    private static string FormatRewards(IEnumerable<RewardItem> rewards)
    {
        return string.Join(", ", rewards.Select(reward => reward.ToString()));
    }

    /// <summary>
    /// Read OCR text in the specified area.
    /// </summary>
    /// <param name="rect">The area to be identified. </param>
    /// <returns>OCR text spliced ​​in order from top to bottom and from left to right. </returns>
    private string ReadOcrText(Rect rect)
    {
        return string.Concat(Page.Ocr(rect)
            .OrderBy(region => region.Y)
            .ThenBy(region => region.X)
            .Select(region => region.Text));
    }

    /// <summary>
    /// Determine whether the specified area contains the target text.
    /// </summary>
    /// <param name="rect">The area to be identified. </param>
    /// <param name="text">Target text. </param>
    /// Returns true if <returns>contains the target text. </returns>
    private bool ContainsText(Rect rect, string text)
    {
        var normalizedText = StringUtils.RemoveAllSpace(ReadOcrText(rect));
        return normalizedText.Contains(StringUtils.RemoveAllSpace(text), StringComparison.Ordinal);
    }

    /// <summary>
    /// Convert the 1080P base rectangle to the current screenshot size rectangle.
    /// </summary>
    /// <param name="x">1080P Base upper left corner X. </param>
    /// <param name="y">1080P Reference upper left corner Y. </param>
    /// <param name="width">1080P base width. </param>
    /// <param name="height">1080P reference height. </param>
    /// <returns>Rectangle at the current screenshot size. </returns>
    private Rect Rect1080(int x, int y, int width, int height)
    {
        var scale = _runtime.SystemInfo.AssetScale;
        return new Rect(
            (int)Math.Round(x * scale),
            (int)Math.Round(y * scale),
            (int)Math.Round(width * scale),
            (int)Math.Round(height * scale));
    }
}
