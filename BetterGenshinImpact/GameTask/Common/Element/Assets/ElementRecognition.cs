using System.Collections.Generic;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Model;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Element.Assets;

public static class ElementRecognition
{
    public static RecognitionObject Get(string objectName, Region region)
    {
        return RecognitionAssets.Get(@"Common\Element", objectName, region);
    }

    public static RecognitionObject Get(string objectName, int captureWidth, int captureHeight)
    {
        return RecognitionAssets.Get(@"Common\Element", objectName, captureWidth, captureHeight);
    }

    /// <summary>
    /// Obtain the recognition object according to the screen size of the running environment. Use it first when you have a full frame screenshot on hand <see cref="Get(string, Region)"/>
    /// </summary>
    public static RecognitionObject Get(string objectName, ISystemInfo systemInfo)
    {
        return RecognitionAssets.Get(@"Common\Element", objectName, systemInfo);
    }

    /// <summary>
    /// The back button in the upper left corner of the chat interface. Material size is derived based on screenshot frame
    /// </summary>
    /// <param name="region">Screenshot area, used to derive the size of the screenshot frame</param>
    public static RecognitionObject GetChatBackButton(Region region)
    {
        var assetScale = region.GetAssetScale();
        var frameSize = region.GetScaleMax1080PFrameSize();
        return new RecognitionObject
        {
            Name = "ChatBackButton",
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage(@"UseRedeemCode", "esc_return_button.png", frameSize.Width, frameSize.Height),
            RegionOfInterest = new Rect(0, 0, (int)(220 * assetScale), (int)(160 * assetScale)),
            Threshold = 0.72,
            DrawOnWindow = false
        }.InitTemplate();
    }

    public static IReadOnlyList<RecognitionObject> GetIndexList(Region region)
    {
        return
        [
            Get("Index1", region),
            Get("Index2", region),
            Get("Index3", region),
            Get("Index4", region),
        ];
    }
}
