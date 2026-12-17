using System;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>Positive evidence of "leaving the conversation": You see the Paimon menu on the main interface, and there is no confirmation box, and you are not in the conversation interface. </summary>
public static class DialogueExitDetector
{
    /// <summary>Only borrows the frame copied by the caller in the background; template failure indicates unknown, and exit is never presumed. </summary>
    public static bool HasConfirmedExit(Mat frame)
    {
        try
        {
            // The region only has a new Mat header, does not have the lifetime of the outer frame, and no longer copies pixels.
            using var capture = new GameCaptureRegion(new Mat(frame, new Rect(0, 0, frame.Width, frame.Height)), 0, 0);
            using var region = capture.DeriveTo1080P();
            // Bv.IsInMainUi includes recovery pop-up OCR; only its forward HUD template is reused here to avoid introducing another OCR path.
            using var main = region.Find(ElementRecognition.Get("PaimonMenu", region));
            if (!main.IsExist()) return false;
            using var confirm = region.Find(RecognitionAssets.Get("AutoFight", "Confirm", region));
            return confirm.IsEmpty() && !Bv.IsInTalkUi(region);
        }
        catch (Exception) { return false; }
    }
}
