using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FontStyle = System.Drawing.FontStyle;
using ImageRegion = BetterGenshinImpact.GameTask.Model.Area.ImageRegion;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// Number of target pages for OCR comparison; the first three items will be automatically opened and scanned, and the current page only processes existing images.
/// </summary>
public enum InventoryCountComparisonTarget
{
    /// <summary>Open the development props and scan all its pages. </summary>
    [Description("Develop props")]
    CharacterDevelopmentItems,

    /// <summary>Open the food and scan all its pages. </summary>
    [Description("food")]
    Food,

    /// <summary>Open the material and scan all its pages. </summary>
    [Description("Material")]
    Materials,

    /// <summary>No navigation, only capture and identify the current page. </summary>
    [Description("Current page")]
    CurrentPage,
}

/// <summary>
/// Compare regular OCR to digital region cropped OCR on the backpack page and save annotated screenshots and CSV results.
/// </summary>
[SoloTaskInfo(TaskId, "Quantity OCR comparison", Group = "debug", Order = 630, Scopes = SoloTaskScopes.Standalone)]
internal sealed class InventoryCountComparisonTask : ISoloTask<InventoryCountComparisonParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "inventory_count_comparison";

    private const int MaxPages = 100;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// The comparison target of this run; assigned by parameters at the beginning of RunAsync
    /// </summary>
    private InventoryCountComparisonTarget target;
    private readonly ILogger logger = App.GetLogger<InventoryCountComparisonTask>();
    private IInputChannel input => InputHub.Foreground;

    /// <summary>
    /// Create a quantity OCR comparison task.
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation. </param>
    public InventoryCountComparisonTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Create a timestamp output directory and perform one or more page OCR comparisons.
    /// The current page target will be returned early before the navigation logic, so the interface will not be opened, scrolled, or returned to the main interface.
    /// </summary>
    /// <param name="param">Comparison parameters. </param>
    /// <param name="ct">Cancellation token used to stop screenshot, page turning and OCR processing. </param>
    /// <returns> Returns Failed(invalid_parameter) when the target value is undefined; returns Success after the comparison is completed. </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(InventoryCountComparisonParam param, CancellationToken ct)
    {
        // When the target value is undefined, the output directory is not created and the parameters returned directly are invalid.
        if (!Enum.IsDefined(param.Target))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"Unsupported recognition target: {param.Target}");
        }

        target = param.Target;

        // Each run uses a separate directory and saves page screenshots, CSV, and normalized images of abnormal samples.
        string directory = Path.Combine(AppContext.BaseDirectory, "log", "InventoryCountComparison",
            DateTime.Now.ToString("yyyyMMddHHmmss"));
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "normalized"));
        File.WriteAllText(
            Path.Combine(directory, "results.csv"),
            "category,page,row,column,regular_text,regular_count,cropped_text,cropped_count,components,bounds,reason\r\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        if (target == InventoryCountComparisonTarget.CurrentPage)
        {
            // The current page must be completed before all navigation operations, and only one frame capture is allowed.
            SaveCurrentPage(directory, ct);
            return SoloTaskResult.Success($"OCR comparison of the current page number is completed, output directory: {directory}");
        }

        if (!TryGetGridScreenName(target, out GridScreenName category))
        {
            return SoloTaskResult.Failed(SoloTaskReasons.InvalidParameter, $"Unable to open recognition target: {target}");
        }

        // The number of output pages, incremented during the page turning event, used to summarize the results after the end
        int pageNumber = 0;
        try
        {
            // The backpack is opened only when the target is classified; GridScreen only saves one comparison screenshot for each subsequent page turning event.
            await new ReturnMainUiTask(_runtime).Start(ct);
            await AutoArtifactSalvageTask.OpenInventory(_runtime, category, input, logger, ct);

            GridScreen gridScreen = new(_runtime, GridParams.Templates[category], logger, ct);
            gridScreen.OnAfterTurnToNewPage += data =>
            {
                pageNumber++;
                SaveComparisonPage(data.Item1, data.Item2.Select(x => x.Item1).ToArray(),
                    OcrFactory.Paddle, directory, target, pageNumber, logger);
            };

            await foreach (var _ in gridScreen.WithCancellation(ct))
            {
                if (pageNumber >= MaxPages)
                {
                    break;
                }
            }

            logger.LogInformation("{Category} Quantity OCR comparison completed, a total of {PageCount} pages output",
                GetTargetName(target), pageNumber);
        }
        finally
        {
            await new ReturnMainUiTask(_runtime).Start(ct);
        }

        return SoloTaskResult.Success($"{GetTargetName(target)}Quantity OCR comparison completed, a total of {pageNumber} pages output, output directory: {directory}");
    }

    private void SaveCurrentPage(string directory, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The three target categories share the ROI of the prop template; the current page can position the grid without relying on the category name.
        GridParams gridParams = GridParams.Templates[GridScreenName.CharacterDevelopmentItems];
        // The grid area is converted according to the material scaling ratio of the running environment
        Rect gridRoi = gridParams.GetRoi(_runtime.SystemInfo.AssetScale);
        using ImageRegion capture = _runtime.CaptureToRectArea();
        using ImageRegion page = capture.DeriveCrop(gridRoi);
        // Reuse GridScreen's contour extraction and phantom grid post-processing, but do not create an enumerator to avoid triggering scrolling.
        IEnumerable<Rect> rects = GridScreen.GridEnumerator.GetGridItems(page.SrcMat, gridParams.Columns);
        GridCell[] cells = GridScreen.GridEnumerator
            .PostProcess(page.SrcMat, rects, (int)(0.025 * gridRoi.Height))
            .OrderBy(cell => cell.RowNum)
            .ThenBy(cell => cell.ColNum)
            .ToArray();

        if (cells.Length == 0)
        {
            logger.LogWarning("The backpack item grid is not located on the current page, and the screenshot of the current grid area is still saved.");
        }

        SaveComparisonPage(page, cells.Select(cell => cell.Rect).ToArray(), OcrFactory.Paddle,
            directory, target, 1, logger);
        logger.LogInformation("Current page number OCR comparison completed");
    }

    /// <summary>
    /// Annotate two OCR results on a page screenshot and append structured CSV records.
    /// </summary>
    /// <param name="page">A page image that has been cropped to the backpack grid. </param>
    /// <param name="itemRects">A rectangular grid of items arranged in rows and columns. </param>
    /// <param name="ocrService">OCR service shared by regular OCR and cropped OCR. </param>
    /// <param name="directory">The timestamp output directory of this run. </param>
    /// <param name="target">The target to which the current output belongs. </param>
    /// <param name="pageNumber">Output page number. </param>
    /// <param name="logger">A logger used to record identification statistics for this page. </param>
    internal static void SaveComparisonPage(
        ImageRegion page,
        Rect[] itemRects,
        IOcrService ocrService,
        string directory,
        InventoryCountComparisonTarget target,
        int pageNumber,
        ILogger logger)
    {
        // Create graphics resources at the same time, ensuring that annotations, pictures, and brushes are released at the end of processing on this page.
        using Bitmap bitmap = page.SrcMat.ToBitmap();
        using Graphics graphics = Graphics.FromImage(bitmap);
        using Font font = new("Microsoft YaHei UI", 10, FontStyle.Bold, GraphicsUnit.Pixel);
        using Brush backgroundBrush = new SolidBrush(Color.FromArgb(210, 24, 24, 24));
        using Brush sameBrush = new SolidBrush(Color.LimeGreen);
        using Brush improvedBrush = new SolidBrush(Color.Gold);
        using Brush failedBrush = new SolidBrush(Color.Red);
        using StringFormat format = new()
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        int regularFailures = 0;
        int croppedFailures = 0;
        int validMismatches = 0;
        List<string> csvLines = [];
        for (int index = 0; index < itemRects.Length; index++)
        {
            Rect itemRect = itemRects[index];
            using Mat item = page.SrcMat.SubMat(itemRect);
            // The regular path retains the original detection OCR; the clipping path only processes a fixed number of areas.
            string regularText = item.GetGridItemIconText(ocrService);
            int regularCount = GridItemCountRecognizer.TryParseStrict(regularText, out int parsedRegularCount)
                ? parsedRegularCount
                : -2;
            using GridItemCountRecognitionResult croppedResult =
                GridItemCountRecognizer.RecognizeCropped(item, ocrService);
            regularFailures += regularCount < 0 ? 1 : 0;
            croppedFailures += croppedResult.Count < 0 ? 1 : 0;
            validMismatches += regularCount >= 0 && regularCount != croppedResult.Count ? 1 : 0;

            bool allEqual = regularCount >= 0 && regularCount == croppedResult.Count;
            // Cropping failures are displayed in red, valid but inconsistent results are displayed in yellow, and other valid results are displayed in green.
            Brush textBrush = croppedResult.Count < 0
                ? failedBrush
                : allEqual
                    ? sameBrush
                    : improvedBrush;
            var labelRect = new RectangleF(itemRect.X + 2, itemRect.Y + 2, itemRect.Width - 4, 18);
            graphics.FillRectangle(backgroundBrush, labelRect);
            string croppedLabel = croppedResult.Reason == null
                ? $"Regular:{regularCount} Crop:{croppedResult.Count}"
                : $"conventional:{regularCount}Crop:{croppedResult.Count}/{croppedResult.Reason}";
            graphics.DrawString(croppedLabel, font, textBrush, labelRect, format);

            int row = index / 8;
            int column = index % 8;
            csvLines.Add(string.Join(",",
                target,
                pageNumber,
                row,
                column,
                CsvEscape(regularText),
                regularCount,
                CsvEscape(croppedResult.RawText),
                croppedResult.Count,
                croppedResult.ComponentCount,
                CsvEscape(croppedResult.ForegroundBounds.ToString()),
                CsvEscape(croppedResult.Reason ?? string.Empty)));

            // Normalized digital maps are saved only for grids that fail conventionally, have inconsistent results, or fail crop correction.
            bool needsDiagnostic = !allEqual || regularCount < 0;
            if (needsDiagnostic && croppedResult.NormalizedImage != null)
            {
                string normalizedPath = Path.Combine(directory, "normalized",
                    $"{GetFilePrefix(target)}_page_{pageNumber:D3}_row_{row:D2}_col_{column:D2}.png");
                Cv2.ImWrite(normalizedPath, croppedResult.NormalizedImage);
            }
        }

        string filePath = Path.Combine(directory,
            $"{GetFilePrefix(target)}_page_{pageNumber:D3}.png");
        bitmap.Save(filePath, ImageFormat.Png);
        File.AppendAllLines(Path.Combine(directory, "results.csv"), csvLines, Encoding.UTF8);
        logger.LogInformation(
            "{Category} Quantity OCR comparison page {PageNumber} saved, total {ItemCount} items, regular OCR failed {RegularFailures} items, cropped OCR failed {CroppedFailures} items, both are valid but different {ValidMismatches} items",
            GetTargetName(target), pageNumber, itemRects.Length, regularFailures, croppedFailures, validMismatches);
    }

    private static string CsvEscape(string value)
    {
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    /// <summary>
    /// Map navigable comparison targets to backpack grid names.
    /// </summary>
    /// <param name="target">Compare target. </param>
    /// <param name="category">Backpack classification after mapping. </param>
    /// <returns>Returns true when the target is navigable and the mapping is successful; returns false for the current page. </returns>
    internal static bool TryGetGridScreenName(InventoryCountComparisonTarget target, out GridScreenName category)
    {
        category = target switch
        {
            InventoryCountComparisonTarget.CharacterDevelopmentItems => GridScreenName.CharacterDevelopmentItems,
            InventoryCountComparisonTarget.Food => GridScreenName.Food,
            InventoryCountComparisonTarget.Materials => GridScreenName.Materials,
            _ => default,
        };
        return target != InventoryCountComparisonTarget.CurrentPage && Enum.IsDefined(target);
    }

    private static string GetTargetName(InventoryCountComparisonTarget target)
    {
        return target.GetType().GetField(target.ToString())?
            .GetCustomAttributes(typeof(DescriptionAttribute), false)
            .Cast<DescriptionAttribute>()
            .FirstOrDefault()?.Description ?? target.ToString();
    }

    private static string GetFilePrefix(InventoryCountComparisonTarget target)
    {
        return target == InventoryCountComparisonTarget.CurrentPage
            ? "currentpage"
            : target.ToString().ToLowerInvariant();
    }
}
