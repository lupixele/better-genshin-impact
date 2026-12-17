using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;

/// <summary>
/// Read the number of molas from the lower left corner of the backpack.
/// </summary>
public sealed class MoraFromInventoryScanner
{
    private const double MatchThreshold = 0.8;

    /// <summary>The operating environment of this task. </summary>
    private readonly GameRuntime _runtime;

    /// <summary>Log. </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Create a Mora backpack scanner.
    /// </summary>
    /// <param name="runtime">The operating environment of this task. </param>
    /// <param name="logger">Log. </param>
    public MoraFromInventoryScanner(GameRuntime runtime, ILogger logger)
    {
        _runtime = runtime;
        _logger = logger;
    }

    /// <summary>
    /// Mora icon template path.
    /// </summary>
    private static string TemplatePath => Global.Absolute(@"GameTask\AutoLeyLineOutcrop\Assets\1920x1080\mora_icon.png");

    /// <summary>
    /// Open the backpack, template match the Mora icon in the lower left corner, and press the fixed area OCR offset to the right of the icon.
    /// </summary>
    /// <returns>The number of molas; if the scan fails, null is returned. </returns>
    public async Task<int?> ScanAsync(IInputChannel input, CancellationToken ct)
    {
        try
        {
            await AutoArtifactSalvageTask.OpenInventory(_runtime, GridScreenName.CharacterDevelopmentItems, input, _logger, ct);
            await Task.Delay(300, ct);

            using var capture = _runtime.CaptureToRectArea();
            using var template = Mat.FromStream(File.OpenRead(TemplatePath), ImreadModes.Color);

            var scale = capture.Width / 1920d;
            Mat? scaledTemplate = null;
            try
            {
                if (Math.Abs(scale - 1) > 0.01)
                {
                    scaledTemplate = ResizeHelper.Resize(template, scale);
                }

                var matchTemplate = scaledTemplate ?? template;
                var searchRect = new Rect(
                    0,
                    (int)Math.Round(900 * scale),
                    (int)Math.Round(600 * scale),
                    (int)Math.Round(180 * scale));
                searchRect = searchRect.Intersect(new Rect(0, 0, capture.Width, capture.Height));

                using var searchMat = new Mat(capture.SrcMat, searchRect);
                using var result = new Mat();
                Cv2.MatchTemplate(searchMat, matchTemplate, result, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(result, out _, out var maxValue, out _, out var maxLocation);
                if (maxValue < MatchThreshold)
                {
                    _logger.LogWarning("Mora backpack scan: No Mora icon was matched, the highest matching degree is {Score:F3}", maxValue);
                    return null;
                }

                var iconX = searchRect.X + maxLocation.X;
                var iconY = searchRect.Y + maxLocation.Y;
                var iconWidth = matchTemplate.Width;

                // OCR area offset by icon: 25px from right, 10px up, 220 wide by 40 high (1920 baseline).
                var ocrRect = new Rect(
                    iconX + iconWidth + 25,
                    iconY - (int)Math.Round(10 * scale),
                    (int)Math.Round(220 * scale),
                    (int)Math.Round(40 * scale));
                ocrRect = ocrRect.Intersect(new Rect(0, 0, capture.Width, capture.Height));
                using var countRegion = capture.DeriveCrop(ocrRect);
                var text = OcrFactory.Paddle.Ocr(countRegion.SrcMat);
                var digits = new string((text ?? string.Empty).Where(char.IsDigit).ToArray());
                if (string.IsNullOrEmpty(digits) || !int.TryParse(digits, out var mora))
                {
                    _logger.LogWarning("Mora backpack scan: OCR result cannot be parsed: {Text}", text ?? "<空>");
                    return null;
                }

                _logger.LogInformation("Mora backpack scan: {Mora} identified", mora);
                return mora;
            }
            finally
            {
                scaledTemplate?.Dispose();
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Mora backpack scan failed");
            return null;
        }
        finally
        {
            try
            {
                await new ReturnMainUiTask(_runtime).Start(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logger.LogWarning(e, "Failed to return to the main interface after scanning Mora's backpack");
            }
        }
    }
}
