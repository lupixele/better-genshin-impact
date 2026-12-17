using System;
using System.Threading;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common;

/// <summary>
/// Task public facilities that are independent of the running environment: logs, independent task locks, frame taking for the specified screenshotter.
/// For operations bound to a certain running environment (screenshot, waiting, clicking according to 1080P coordinates), see <see cref="GameRuntimeExtensions"/>
/// </summary>
public class TaskControl
{
    /// <summary>
    /// Task public log
    /// </summary>
    public static ILogger Logger { get; } = App.GetLogger<TaskControl>();

    /// <summary>
    /// Independent task lock: only one independent task is allowed to run at the same time
    /// </summary>
    public static readonly SemaphoreSlim TaskSemaphore = new(1, 1);

    /// <summary>
    /// Interval between failed retries (milliseconds)
    /// </summary>
    private const int CaptureRetryIntervalMilliseconds = 30;

    /// <summary>
    /// Takes a frame from the specified screenshotr, retrying 3 times on failure
    /// </summary>
    /// <exception cref="Exception">The screenshot still failed after multiple retries</exception>
    public static Mat CaptureGameImage(IGameCapture? gameCapture)
    {
        var captureFrame = gameCapture?.Capture();
        var image = captureFrame?.Frame;
        if (image != null)
        {
            return image;
        }

        captureFrame?.Dispose();
        Logger.LogWarning("Screenshot failed!");
        // Retry 3 times. Only a short backoff is done here, and the pause and focus check are handled by the caller's wait.
        for (var i = 0; i < 3; i++)
        {
            captureFrame = gameCapture?.Capture();
            image = captureFrame?.Frame;
            if (image != null)
            {
                return image;
            }

            captureFrame?.Dispose();
            Thread.Sleep(CaptureRetryIntervalMilliseconds);
        }

        throw new Exception("After trying many times, the screenshot failed!");
    }

    /// <summary>
    /// Takes a frame from the specified screenshot without retrying; returns null on failure
    /// </summary>
    public static Mat? CaptureGameImageNoRetry(IGameCapture? gameCapture)
    {
        return gameCapture?.Capture()?.Frame;
    }
}
