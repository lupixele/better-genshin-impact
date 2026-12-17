using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.BgiVision;

/// <summary>
/// Some basic image recognition operations
/// </summary>
public static partial class Bv
{
    
    public static Mat ImRead(string fileName, ImreadModes flags = ImreadModes.Color)
    {
        return Mat.FromStream(File.OpenRead(fileName), flags);
    }
    
    /// <summary>
    /// Wait for the image to be found
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="ro">Recognize object</param>
    /// <param name="ct">Task cancellation token</param>
    /// <param name="retryTimes">Number of retries</param>
    /// <param name="delayMs">Retry interval</param>
    /// <returns></returns>
    public static async Task<bool> WaitUntilFound(GameRuntime runtime, RecognitionObject ro, CancellationToken ct, int retryTimes = 5, int delayMs = 1000)
    {
        return await NewRetry.WaitForAction(runtime, () =>
        {
            using var region = runtime.CaptureToRectArea();
            return region.Find(ro).IsExist();
        }, ct, retryTimes, delayMs);
    }

    /// <summary>
    /// Repeat screenshot until you find the image, click on it once you find it
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="ro"></param>
    /// <param name="ct"></param>
    /// <param name="retryTimes"></param>
    /// <param name="delayMs"></param>
    /// <returns></returns>
    public static async Task<bool> ClickUntilFound(GameRuntime runtime, RecognitionObject ro, CancellationToken ct, int retryTimes = 5, int delayMs = 1000)
    {
        return await NewRetry.WaitForAction(runtime, () =>
        {
            using var region = runtime.CaptureToRectArea();
            var foundRa = region.Find(ro);
            if (foundRa.IsExist())
            {
                foundRa.Click();
                return true;
            }

            return false;
        }, ct, retryTimes, delayMs);
    }


    /// <summary>
    /// Whether the corresponding identification object is found
    /// </summary>
    /// <param name="region">Image area</param>
    /// <param name="ro">Recognize target</param>
    /// <returns></returns>
    public static bool Find(ImageRegion region, RecognitionObject ro)
    {
        return region.Find(ro).IsExist();
    }
}
