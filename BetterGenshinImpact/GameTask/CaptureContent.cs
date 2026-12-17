using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using System;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Captured content
/// And some content that multiple triggers will use
/// </summary>
public class CaptureContent : IDisposable
{
    public static readonly int MaxFrameIndexSecond = 60;
    public int FrameIndex { get; }
    public double TimerInterval { get; }

    public int FrameRate => (int)(1000 / TimerInterval);

    public ImageRegion CaptureRectArea { get; }
    
    public GameUiCategory CurrentGameUiCategory;

    /// <summary>
    /// Construct an area tree from a frame screenshot: derive the game capture area with the desktop as the root, and then scale it to 1080P when it is larger than 1080P
    /// </summary>
    /// <param name="image">Screenshot frame, ownership is given to area tree</param>
    /// <param name="frameIndex">Frame number</param>
    /// <param name="interval">Scheduling interval (milliseconds) </param>
    /// <param name="systemInfo">Screenshot the screen information of the running environment to which the screenshot belongs, providing the regional tree root and capture area location</param>
    public CaptureContent(Mat image, int frameIndex, double interval, ISystemInfo systemInfo)
    {
        FrameIndex = frameIndex;
        TimerInterval = interval;

        var gameCaptureRegion = systemInfo.DesktopRectArea.Derive(image, systemInfo.CaptureAreaRect.X, systemInfo.CaptureAreaRect.Y);
        CaptureRectArea = gameCaptureRegion.DeriveTo1080P();
    }

    /// <summary>
    /// For compatibility with new ImageRegion
    /// </summary>
    /// <param name="ra"></param>
    public CaptureContent(ImageRegion ra)
    {
        CaptureRectArea = ra;
    }

    public void Dispose()
    {
        CaptureRectArea.Dispose();
        GC.SuppressFinalize(this);
    }
}
