using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition.OCR;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>Identify the "Required Role" marker in the bonus area. </summary>
internal static class TrainingGuideDemandReader
{
    public static async Task<bool> ReadAsync(string entry, Mat frame, Rect band, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = $"demand-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        var started = Stopwatch.GetTimestamp();
        if (TrainingGuideDiagnostics.Enabled)
            TrainingGuideDiagnostics.Save(frame, "frame", id);
        var ocr = OcrFactory.Paddle;
        // Cancellation cannot end the waiting early, and ensure that the caller releases the Mat before and after the OCR is completed.
        var result = await Task.Run(() =>
        {
            var ocrStarted = Stopwatch.GetTimestamp();
            var text = ocr.Ocr(frame);
            return (Text: text, Milliseconds: Stopwatch.GetElapsedTime(ocrStarted).TotalMilliseconds);
        });
        ct.ThrowIfCancellationRequested();
        var found = TrainingGuideMaterialCatalog.Normalize(result.Text).Contains("demand role");
        TrainingGuideDiagnostics.LogEntryVerification(id,
            $"Single frame required; entry ={entry};area={band};Identification time-consuming ={result.Milliseconds:F0}ms; total time taken ={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0}ms；原文=[{result.Text}]；需求存在={found}");
        return found;
    }
}
