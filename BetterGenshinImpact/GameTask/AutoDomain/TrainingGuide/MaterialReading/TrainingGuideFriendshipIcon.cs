using System;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>Only verify whether the third item is a favorable experience; if it does not match, it will still be handed over to the material identifier. </summary>
internal static class TrainingGuideFriendshipIcon
{
    private const double Threshold = .85;

    public static bool Matches(Mat normalized, ILogger logger, string captureId, string level)
    {
        try
        {
            using var template = Cv2.ImRead(Global.Absolute(
                @"GameTask\AutoDomain\Assets\1920x1080\training_friendship_top.png"), ImreadModes.Color);
            if (template.Empty()) throw new InvalidOperationException("The first half of the favorability experience template is missing");
            // Both the input and reference images are 125×125. Only the upper part is searched, excluding the black bars and quantity numbers at the bottom; leaving a small positioning margin.
            using var top = new Mat(normalized, new Rect(0, 0, normalized.Width, 90));
            using var scores = new Mat();
            Cv2.MatchTemplate(top, template, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double score, out _, out _);
            var matched = double.IsFinite(score) && score >= Threshold;
            TrainingGuideDiagnostics.LogIconLocation(captureId,
                $"The third favorability check: entrance ={level};position=3;candidate=favorable experience;score={score:F6};threshold ={Threshold:F4};match ={matched};result={(matched ? "Skip the third item and identify the material from the fourth item" : "The third item continues with material identification")}");
            return matched;
        }
        catch (Exception e)
        {
            logger.LogWarning("第三项好感核验失败 [{CaptureId}]：{Message}，第三项继续进行材料识别",
                captureId, e.GetBaseException().Message);
            return false;
        }
    }
}
