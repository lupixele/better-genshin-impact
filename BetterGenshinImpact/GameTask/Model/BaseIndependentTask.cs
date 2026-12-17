using OpenCvSharp;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Model;

/// <summary>
/// Independent task base class: Provides screen information of the operating environment to which it belongs
/// </summary>
/// <param name="info">The screen information of the running environment to which it belongs (GameRuntime.SystemInfo) </param>
public class BaseIndependentTask(ISystemInfo info)
{
    /// <summary>
    /// Screen information of the operating environment to which it belongs
    /// </summary>
    protected ISystemInfo Info { get; } = info ?? throw new System.ArgumentNullException(nameof(info));

    /// <summary>
    /// Capture area (scaled to 1080P when larger than 1080P)
    /// </summary>
    protected Rect CaptureRect => Info.ScaleMax1080PCaptureRect;

    /// <summary>
    /// Material scaling based on 1080P
    /// </summary>
    protected double AssetScale => Info.AssetScale;
}
