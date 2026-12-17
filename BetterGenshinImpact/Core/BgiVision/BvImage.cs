using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.BgiVision;

public class BvImage
{
    public RecognitionObject RecognitionObject { get; }
    
    /// <summary>
    /// Create a template matching object based on the material name
    /// </summary>
    /// <param name="runtime">Running environment, used to load materials according to the current game resolution</param>
    /// <param name="templateAssert">The material name, the format is "function name: file name" </param>
    /// <param name="roi">Area of ​​Interest</param>
    /// <param name="threshold">Match threshold</param>
    public BvImage(GameRuntime runtime, string templateAssert, Rect roi = default, double threshold = 0.8)
    {
        var args = templateAssert.Split(':');
        var featureName = args[0];
        var assertName = args[1];

        RecognitionObject = new RecognitionObject
        {
            Name = templateAssert,
            RecognitionType = RecognitionTypes.TemplateMatch,
            TemplateImageMat = GameTaskManager.LoadAssetImage(featureName, assertName, runtime.SystemInfo),
            RegionOfInterest = roi,
            Threshold = threshold
        }.InitTemplate();
    }

    public RecognitionObject ToRecognitionObject()
    {
        return RecognitionObject;
    }
}
