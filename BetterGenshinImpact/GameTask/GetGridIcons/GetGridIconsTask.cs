using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Helpers.Extensions;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// Get the item icon of the Grid interface
/// </summary>
[SoloTaskInfo(TaskId, "Intercept item icon", Group = "debug", Order = 610, Scopes = SoloTaskScopes.Standalone)]
public class GetGridIconsTask : ISoloTask<GetGridIconsParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "get_grid_icons";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    private readonly ILogger logger = App.GetLogger<GetGridIconsTask>();
    private IInputChannel input => InputHub.Foreground;

    private CancellationToken ct;

    /// <summary>
    /// The maximum number to obtain, empty means no limit; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private int? maxNumToGet;

    /// <summary>
    /// Target Grid interface; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private GridScreenName gridScreenName;

    /// <summary>
    /// Whether to use the star rating as the file name suffix; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private bool starAsSuffix;

    /// <summary>
    /// Create a task to obtain Grid interface item icons
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public GetGridIconsTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Traverse the target Grid interface, intercept item icons and save them to the timestamp directory under log/gridIcons by item name.
    /// </summary>
    /// <param name="param">Intercept parameter </param>
    /// <param name="ct">Cancel token</param>
    /// <returns>The process ends and returns Unverified (the picture is saved in the background thread without waiting for the saving result). </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(GetGridIconsParam param, CancellationToken ct)
    {
        this.ct = ct;
        this.gridScreenName = param.GridName;
        this.starAsSuffix = param.StarAsSuffix;
        this.maxNumToGet = param.MaxNumToGet;

        int count = this.maxNumToGet ?? int.MaxValue;
        string directory = Path.Combine(AppContext.BaseDirectory, "log/gridIcons", $"{this.gridScreenName}{DateTime.Now:yyyyMMddHHmmss}");
        Directory.CreateDirectory(directory);

        switch (this.gridScreenName)
        {
            case GridScreenName.Weapons:
            case GridScreenName.Artifacts:
            case GridScreenName.CharacterDevelopmentItems:
            case GridScreenName.Food:
            case GridScreenName.Materials:
            case GridScreenName.Gadget:
            case GridScreenName.Quest:
            case GridScreenName.PreciousItems:
            case GridScreenName.Furnishings:
                await new ReturnMainUiTask(_runtime).Start(ct);
                await AutoArtifactSalvageTask.OpenInventory(_runtime, this.gridScreenName, this.input, this.logger, this.ct);
                break;
            case GridScreenName.ArtifactSetFilter:
                logger.LogInformation("{name}Automatic opening is not supported at the moment. Please open the interface manually in advance.", gridScreenName.GetDescription());
                await GetArtifactSetFilterGridIcons(count, directory);
                return SoloTaskResult.Unverified($"{gridScreenName.GetDescription()}Icon interception is completed, save directory: {directory}");
            default:
                logger.LogInformation("{name}Automatic opening is not supported at the moment. Please open the interface manually in advance.", gridScreenName.GetDescription());
                break;
        }

        await GetInventoryGridIcons(count, directory);
        return SoloTaskResult.Unverified($"{gridScreenName.GetDescription()}Icon interception is completed, save directory: {directory}");
    }

    private async Task GetInventoryGridIcons(int count, string directory)
    {
        GridScreen gridScreen = new GridScreen(_runtime, GridParams.Templates[this.gridScreenName], this.logger, this.ct);
        gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
        gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();
        HashSet<string> fileNames = new HashSet<string>();
        try
        {
            await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
            {
                using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                itemRegion.Click();
                await _runtime.Delay(300, ct);

                using var ra1 = _runtime.CaptureToRectArea();
                using ImageRegion nameRegion = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.682), (int)(ra1.Width * 0.0625), (int)(ra1.Width * 0.256), (int)(ra1.Width * 0.03125)));
                var ocrResult = OcrFactory.Paddle.OcrResult(nameRegion.SrcMat);
                string itemName = ocrResult.Text;
                string itemStar = "";
                if (this.starAsSuffix)
                {
                    using ImageRegion starRegion = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.682), (int)(ra1.Width * 0.1823), (int)(ra1.Width * 0.105), (int)(ra1.Width * 0.02345)));
                    itemStar = String.Join(string.Empty, Enumerable.Repeat("★", GetStars(starRegion.SrcMat)));
                }

                string fileName = itemName + itemStar;
                if (fileNames.Add(fileName))
                {
                    string filePath = Path.Combine(directory, $"{fileName}.png");
                    SaveGridIconAsync(filePath, fileName, itemRegion.SrcMat);
                }
                else
                {
                    logger.LogInformation("Duplicate items: {Text}", fileName);
                }

                count--;
                if (count <= 0)
                {
                    logger.LogInformation("The number of checks has been exhausted");
                    break;
                }
            }
        }
        finally
        {
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }

    private async Task GetArtifactSetFilterGridIcons(int count, string directory)
    {
        ArtifactSetFilterScreen gridScreen = new ArtifactSetFilterScreen(_runtime, new GridParams(new Rect(40, 100, 1300, 852), 2, 3, 40, 40, 0.024), this.logger, this.ct);
        HashSet<string> fileNames = new HashSet<string>();
        await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
        {
            using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
            itemRegion.Click();
            await _runtime.Delay(300, ct);

            static bool tryGetFlower(GameRuntime runtime, out string flowerName)
            {
                using var ra1 = runtime.CaptureToRectArea();
                using ImageRegion nameRegion = ra1.DeriveCrop(new Rect((int)(ra1.Width * 0.714), (int)(ra1.Width * 0.284), (int)(ra1.Width * 0.256), (int)(ra1.Width * 0.208)));
                var ocrResult = OcrFactory.Paddle.OcrResult(nameRegion.SrcMat);

                var flowerWithGlyph = ocrResult.Regions.OrderBy(r => r.Rect.Center.Y).SkipWhile(r => !r.Text.Contains("Set contains")).Skip(1).FirstOrDefault();
                if (flowerWithGlyph == default)
                {
                    nameRegion.Move();
                    flowerName = string.Empty;
                    return false;
                }
                // May have flower symbols
                Rect flowerWithGlyphRect = flowerWithGlyph.Rect.BoundingRect();
                // What is puzzling is that there is no problem in recognizing the original image, but in order to exclude the flower-shaped symbols before the names, whether the symbols are cut or not cut and the symbols are just painted white, some flower names will be recognized as old-style characters.
                // Flower-shaped symbols are often recognized as spaces, making it impossible to distinguish them by the position of the recognition box.

                // Intercept the area without symbols and identify it again
                Rect flowerWithoutGlyph = new Rect((int)(ra1.Width * 0.028), (int)(flowerWithGlyphRect.Y - flowerWithGlyphRect.Height * 0), (int)(ra1.Width * 0.228), (int)(flowerWithGlyphRect.Height * 1));
                using Mat roi = nameRegion.SrcMat.SubMat(flowerWithoutGlyph);
                var whiteOcrResult = OcrFactory.Paddle.OcrResult(roi);
                flowerName = whiteOcrResult.Text;
                // So I had to recognize it twice, trim it and then get the OCR result of the original screenshot based on the number of words...
                flowerName = flowerWithGlyph.Text.Trim().Substring(flowerWithGlyph.Text.Trim().Length - flowerName.Trim().Length);
                return true;
            }

            if (!tryGetFlower(_runtime, out string flowerName))
            {
                await _runtime.Delay(100, this.ct);
                for (int i = 0; i < 5; i++)
                {
                    this.input.Mouse.VerticalScroll(-2);
                    await _runtime.Delay(40, this.ct);
                }
                await _runtime.Delay(300, this.ct);
                if (!tryGetFlower(_runtime, out flowerName))
                {
                    throw new Exception("Attempt to obtain Flower of Life failed");
                    //flowerName = $"Recognition failed{nameRegion.GetHashCode()}";
                }
            }

            string fileName = flowerName;
            if (fileNames.Add(fileName))
            {
                string filePath = Path.Combine(directory, $"{fileName}.png");
                using Mat img125 = CropResizeArtifactSetFilterGridIcon(itemRegion, _runtime.SystemInfo);
                SaveGridIconAsync(filePath, fileName, img125);
            }
            else
            {
                logger.LogInformation("Duplicate items: {Text}", fileName);
            }

            count--;
            if (count <= 0)
            {
                logger.LogInformation("The number of checks has been exhausted");
                break;
            }
        }
    }

    /// <summary>
    /// The calling thread immediately deep copies the pixel, and the background thread only uses this private <see cref="Mat"/>.
    /// The ownership of <paramref name="src"/> is not obtained, and the external release of <paramref name="src"/> after the call returns does not affect the save.
    /// </summary>
    private void SaveGridIconAsync(string filePath, string fileName, Mat src)
    {
        Mat privateMat = src.Clone();
        Thread saveThread = new Thread(() =>
        {
            try
            {
                using (privateMat)
                using (var bitmap = privateMat.ToBitmap())
                using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    bitmap.Save(fs, System.Drawing.Imaging.ImageFormat.Png);
                }
                logger.LogInformation("Picture saved successfully: {Text}", fileName);
            }
            catch (Exception e)
            {
                logger.LogError(e, "Image saving failed: {Text}", fileName);
            }
        });
        saveThread.IsBackground = true;
        saveThread.Start();
    }

    /// <summary>
    /// Cut the flower of birth icon from the grid in the set filter interface and scale it to 125x125
    /// </summary>
    /// <param name="itemRegion">Grid area</param>
    /// <param name="systemInfo">Screen information of the running environment, used to convert the material scaling ratio</param>
    internal static Mat CropResizeArtifactSetFilterGridIcon(ImageRegion itemRegion, ISystemInfo systemInfo)
    {
        double scale = systemInfo.AssetScale;
        double width = 60;
        double height = 60; // The width and height scaling seems to be inconsistent. It seems to be between 2.05:2.15, but I don’t know how to measure it.
        // At low resolution, the offset of 237 * scale may be greater than the center position of itemRegion, causing X to be negative, add protection
        Rect iconRect = new Rect(
            (int)(itemRegion.Width / 2 - 237 * scale - width / 2),
            (int)(itemRegion.Height / 2 - height / 2),
            (int)width, (int)height).ClampTo(itemRegion.SrcMat);
        using Mat crop = itemRegion.SrcMat.SubMat(iconRect);
        return crop.Resize(new Size(125, 125));
    }

    /// <summary>
    /// OCR detection of ★ characters is very unstable, so cv is used
    /// Very simple color detection, please pass in the focused image and do not introduce possible interference.
    /// </summary>
    /// <param name="mat"></param>
    /// <returns></returns>
    public static int GetStars(Mat mat)
    {
        Scalar yellowLower = new Scalar(50 - 5, 204 - 5, 255 - 5);
        Scalar yellowUpper = new Scalar(50 + 5, 204 + 5, 255 + 0);
        using Mat mask = mat.InRange(yellowLower, yellowUpper);
        var contours = mask.FindContoursAsArray(RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        return contours?.Length ?? 0;
    }
}