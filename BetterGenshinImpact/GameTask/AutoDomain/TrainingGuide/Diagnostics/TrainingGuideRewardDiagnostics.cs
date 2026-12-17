using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>Save the recognition results of the award page and the abnormal reward card for diagnosis. </summary>
internal static class TrainingGuideRewardDiagnostics
{
    public static void RecordComparison(Mat screen, int page,
        IReadOnlyList<(string Name, int Count)> previous, IReadOnlyList<(string Name, int Count)> current,
        string reason)
    {
        if (!TrainingGuideDiagnostics.Enabled) return;
        var id = $"reward-compare-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}";
        TrainingGuideDiagnostics.LogReward(id,
            $"Reason={reason}; Previous page={page - 1}; Current page={page};" +
            $"前页结果=[{string.Join(" | ", previous.Select(r => $"{r.Name}={r.Count}"))}]；" +
            $"当前结果=[{string.Join(" | ", current.Select(r => $"{r.Name}={r.Count}"))}]");
        TrainingGuideDiagnostics.Save(screen, "comparison", id);
    }

    public static void Record(Mat screen, IReadOnlyList<Rect> rects,
        IReadOnlyList<(string? Name, int Count)> results, int page, ILogger logger,
        Func<string, bool>? allowUnreliableCount = null)
    {
        if (!TrainingGuideDiagnostics.Enabled) return;
        var id = $"reward-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}-page-{page}";
        try
        {
            TrainingGuideDiagnostics.Save(screen, "screen", id);
            TrainingGuideDiagnostics.LogReward(id,
                $"Page number={page}; Positioning card={rects.Count}; Recognition result={results.Count}; Quantity=-1 means not recognized. When the name is empty, the original process has not been executed. Quantity OCR");
            using var band = new Mat(screen, new Rect(220, 444, 1480, 220));
            for (var i = 0; i < rects.Count; i++)
            {
                try
                {
                    var result = i < results.Count ? results[i] : (Name: (string?)null, Count: -1);
                    TrainingGuideDiagnostics.LogReward(id,
                        $"location ={i + 1};area={rects[i]}(relative reward bar); actual name ={result.Name ?? "Not recognized"}; Actual quantity ={result.Count};Strict verification passed ={!string.IsNullOrEmpty(result.Name) && ((result.Name != null && allowUnreliableCount?.Invoke(result.Name) == true) || result.Count > 0)}");
                    if (string.IsNullOrEmpty(result.Name) ||
                        (!(result.Name != null && allowUnreliableCount?.Invoke(result.Name) == true) && result.Count <= 0))
                    {
                        using var card = new Mat(band, rects[i]);
                        TrainingGuideDiagnostics.Save(card, $"card-{i + 1}", id);
                    }
                }
                catch (Exception e)
                {
                    TrainingGuideDiagnostics.LogReward(id,
                        $"location ={i + 1};diagnosis failed={e.GetBaseException().Message}");
                }
            }
        }
        catch (Exception e)
        {
            logger.LogWarning("培养领奖诊断失败 [{Id}]：{Message}", id, e.GetBaseException().Message);
        }
    }
}
