using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary> Floating window partial OCR. Each preprocessing method reads two frames continuously, and only accepts the key numbers if they are consistent. </summary>
/// <param name="runtime">The running environment used for this run, only use it for screenshots and waiting. </param>
/// <param name="logger">Task log. </param>
/// <param name="ct">Cancel token. </param>
public sealed class TrainingGuidePopupRecognizer(GameRuntime runtime, ILogger logger, CancellationToken ct)
{
    public async Task<TrainingGuideMaterialReading?> ReadStable(TrainingGuideMaterial expectedMaterial,
        TrainingGuideEntry? entry = null)
    {
        ArgumentNullException.ThrowIfNull(expectedMaterial);
        TrainingGuideMaterialReading? previous = null;
        var diagnostic = string.Empty;
        var parsedCount = 0;
        var hadIssue = false;
        var captureId = $"popup-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        var debugId = TrainingGuideDiagnostics.Enabled ? captureId : null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var capture = runtime.CaptureToRectArea();
            var mode = attempt / 2;
            var debugPrefix = debugId == null ? null : $"{debugId}-attempt-{attempt + 1}-mode-{mode}";
            SaveDebugImage(capture.SrcMat, debugPrefix, "capture");
            // Under 1080P, Y=830~1028, leave about one line of text above and below the quantity column.
            var footerTop = (int)Math.Floor(capture.Height * (830d / 1080));
            var footerRect = new Rect(
                (int)(capture.Width * .365), footerTop,
                (int)(capture.Width * .27),
                (int)Math.Ceiling(capture.Height * (1028d / 1080)) - footerTop);
            var footer = ReadLines(capture, footerRect, mode, debugPrefix, "footer");
            var current = TrainingGuidePopupParser.ParseQuantities(expectedMaterial, string.Join("\n", footer));
            diagnostic = $"Icon material:{expectedMaterial.Name};bottom:{string.Join(" | ", footer)}";
            var consistent = current != null && SameNumbers(current, previous);
            var issue = current == null || (previous != null && !consistent);
            hadIssue |= issue;
            TrainingGuideDiagnostics.LogEntryVerification(captureId,
                $"try ={attempt + 1}/6；预处理={mode};Secret Realm={entry?.Domain};entry ={entry?.Entry};crop={footerRect}；{diagnostic};Inventory ={current?.Stock}; target ={current?.Required};There is demand ={current?.IsTarget};Two frames are consistent ={consistent};Exception={issue}");
            if (current != null) parsedCount++;
            if (current != null && consistent)
            {
                if (hadIssue)
                    TrainingGuideDiagnostics.AppendOcrIssue(captureId,
                        $"Final result = retry successfully; number of attempts ={attempt + 1};Material ={expectedMaterial.Name};Inventory ={current.Stock}; target ={(current.IsTarget ? current.Required.ToString() : "-")}");
                return current;
            }
            // After changing the preprocessing method, the consistent results of the two frames were obtained again.
            previous = attempt % 2 == 0 ? current : null;
            await runtime.Delay(300, ct);
        }
        TrainingGuideDiagnostics.AppendOcrIssue(captureId,
            $"Final result = retry exhausted; material ={expectedMaterial.Name};Effective parsing times={parsedCount}/6；未取得同一预处理方式下连续两帧一致结果");
        logger.LogWarning("Failed to cultivate floating window OCR: {ParsedCount} field parsing was successful in 6 attempts, but two consecutive valid and consistent results were not obtained; the last time: {Detail}", parsedCount, diagnostic);
        return null;
    }

    private static bool SameNumbers(TrainingGuideMaterialReading current, TrainingGuideMaterialReading? previous) =>
        previous != null && current.Material == previous.Material && current.Stock == previous.Stock &&
        current.Required == previous.Required && current.IsTarget == previous.IsTarget;

    private void SaveDebugImage(Mat image, string? prefix, string part)
    {
        if (prefix == null) return;
        TrainingGuideDiagnostics.Save(image, part, prefix);
    }

    private IReadOnlyList<string> ReadLines(ImageRegion capture, Rect bounds, int mode, string? debugPrefix, string part)
    {
        using var crop = capture.DeriveCrop(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        using var prepared = new Mat();
        if (mode == 0) crop.SrcMat.CopyTo(prepared);
        else
        {
            using var enlarged = new Mat();
            Cv2.Resize(crop.SrcMat, enlarged, new Size(crop.Width * 2, crop.Height * 2), 0, 0, InterpolationFlags.Cubic);
            if (mode == 1) enlarged.CopyTo(prepared);
            else
            {
                using var gray = new Mat();
                Cv2.CvtColor(enlarged, gray, enlarged.Channels() == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
                using var binary = new Mat();
                Cv2.Threshold(gray, binary, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
                Cv2.CvtColor(binary, prepared, ColorConversionCodes.GRAY2BGR);
            }
        }
        SaveDebugImage(prepared, debugPrefix, part);
        using var region = new ImageRegion(prepared.Clone(), 0, 0);
        var blocks = region.FindMulti(RecognitionObject.Ocr(0, 0, region.Width, region.Height));
        try
        {
            // Labels and red stocks may be split into multiple OCR boxes, first merged on the same line, and then the numbers parsed.
            var lines = new List<(double Y, List<Region> Blocks)>();
            var tolerance = capture.Height * .012 * (mode == 0 ? 1 : 2);
            foreach (var block in blocks.OrderBy(b => b.Y + b.Height / 2d))
            {
                var center = block.Y + block.Height / 2d;
                if (lines.Count == 0 || Math.Abs(lines[^1].Y - center) > tolerance)
                    lines.Add((center, new List<Region>()));
                lines[^1].Blocks.Add(block);
            }
            return lines.Select(line => string.Concat(line.Blocks.OrderBy(b => b.X).Select(b => b.Text))).ToArray();
        }
        finally { foreach (var block in blocks) block.Dispose(); }
    }
}
