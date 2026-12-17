// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>OcrResultAssembler: Genshin Impact’s automatic dubbing business type. </summary>
public static class OcrResultAssembler
{
    /// <summary>Accept: Execute the corresponding verification or calculation step in OcrResultAssembler. </summary>
    public static IReadOnlyList<OcrRegionResult> Accept(IEnumerable<OcrRegionResult> regions, double nameThreshold, double dialogueThreshold) =>
        regions.Select(region =>
        {
            var trimmed = region.RawText.Trim();
            var threshold = region.Region.Kind == OcrRegionKind.Speaker ? nameThreshold : dialogueThreshold;
            var reason = trimmed.Length == 0 ? OcrRejectionReason.Empty
                : !double.IsFinite(region.Confidence) || region.Confidence < threshold ? OcrRejectionReason.LowConfidence : OcrRejectionReason.None;
            return region with { AcceptedText = reason == OcrRejectionReason.None ? trimmed : "", RejectionReason = reason };
        }).ToArray();
    /// <summary>Dialogue: Execute the corresponding verification or calculation steps in OcrResultAssembler. </summary>
    public static string Dialogue(IEnumerable<OcrRegionResult> regions) => string.Concat(regions
        .Where(r=>r.Region.Kind == OcrRegionKind.Dialogue).OrderBy(r=>r.Region.Order).Select(r=>r.AcceptedText));
    /// <summary>Speaker: Execute the corresponding verification or calculation steps in OcrResultAssembler. </summary>
    public static string? Speaker(IEnumerable<OcrRegionResult> regions) => regions
        .FirstOrDefault(r=>r.Region.Kind == OcrRegionKind.Speaker && r.AcceptedText.Length > 0)?.AcceptedText;
}
