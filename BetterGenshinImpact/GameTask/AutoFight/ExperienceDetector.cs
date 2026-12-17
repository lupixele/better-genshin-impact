using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>
/// Experience value detector: Asynchronously detects the experience value digital icon dropped by the monster on the screen when it dies during the battle.
/// It is used to determine whether an elite monster has been killed, thereby deciding whether to pick it up after the war.
/// </summary>
public sealed class ExperienceDetector : IDisposable
{
    private static readonly ILogger Logger = TaskControl.Logger;

    /// <summary>
    /// The horizontal offset of the characteristic pixel to the left of the experience value icon (relative to the template matching position)
    /// </summary>
    private const int ExpIconPixelOffsetX = -147;

    /// <summary>
    /// Experience value icon feature color BGR range (used for secondary verification of template matching results)
    /// </summary>
    private static readonly Vec3b ExpColorMin = new(200, 200, 150);
    private static readonly Vec3b ExpColorMax = new(255, 255, 200);

    /// <summary>
    /// Detection loop interval (milliseconds)
    /// </summary>
    private const int DetectionIntervalMs = 100;

    private readonly IReadOnlyList<RecognitionObject> _experienceRos;
    private readonly CancellationTokenSource _linkedCts;
    private readonly TaskCompletionSource<bool> _resultTcs;
    private Task? _detectionTask;
    private bool _disposed;

    /// <summary>
    /// Get detection results: whether the experience value icon is detected
    /// </summary>
    public bool HasDetectedExperience =>
        _resultTcs.Task.IsCompletedSuccessfully && _resultTcs.Task.Result;

    /// <summary>
    /// Detect the running environment used for loop screenshots
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create an experience value detector
    /// </summary>
    /// <param name="runtime">Detect the running environment used for loop screenshots</param>
    /// <param name="experienceRos">Experience value template identification object list</param>
    /// <param name="externalToken">External cancellation token</param>
    public ExperienceDetector(
        GameRuntime runtime,
        IReadOnlyList<RecognitionObject> experienceRos,
        CancellationToken externalToken)
    {
        _runtime = runtime;
        _experienceRos = experienceRos ?? throw new ArgumentNullException(nameof(experienceRos));
        _linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        _resultTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// Start background experience value detection loop
    /// </summary>
    public void 
        Start()
    {
        if (_experienceRos.Count == 0)
        {
            Logger.LogWarning("Experience value detection: no template available, skip detection");
            return;
        }

        _detectionTask = Task.Run(() => DetectionLoop(_linkedCts.Token), _linkedCts.Token);
    }

    /// <summary>
    /// Stop detection and wait for the background task to end
    /// </summary>
    public async Task StopAsync()
    {
        _linkedCts.Cancel();
        if (_detectionTask != null)
        {
            try
            {
                await _detectionTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancel normally, ignore
            }
        }

        // Make sure the result has a value (set to false if not detected)
        _resultTcs.TrySetResult(false);
    }

    /// <summary>
    /// Background detection loop: screenshot → template matching → pixel color verification
    /// </summary>
    private void DetectionLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var capture = _runtime.CaptureToRectArea();

                foreach (var ro in _experienceRos)
                {
                    ct.ThrowIfCancellationRequested();

                    var matchResult = capture.Find(ro);
                    if (!matchResult.IsExist())
                        continue;

                    // Template matching is successful, perform secondary verification of pixel color
                    if (ValidateExpPixelColor(capture, matchResult))
                    {
                        Logger.LogInformation("Judgment based on experience value: {Name} experience value icon detected, post-battle pickup enabled", ro.Name.Replace("Experience_", ""));
                        _resultTcs.TrySetResult(true);
                        return; // Exit the loop after detecting
                    }
                }

                // After a short wait, proceed to the next round of testing.
                Thread.Sleep(DetectionIntervalMs);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (NormalEndException)
            {
                // The running environment has stopped, screenshots will no longer be successful, and the detection will end instead of retrying repeatedly.
                break;
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "An exception occurs in the experience value detection cycle, continue to the next round");
            }
        }
    }

    /// <summary>
    /// Pixel color verification: Check whether the pixel at the left offset of the matching position matches the empirical value icon characteristic color
    /// </summary>
    private static bool ValidateExpPixelColor(ImageRegion capture, Region matchResult)
    {
        var checkX = matchResult.X + ExpIconPixelOffsetX;
        var checkY = matchResult.Y;

        // Boundary checking
        if (checkX < 0 || checkX >= capture.SrcMat.Cols || checkY < 0 || checkY >= capture.SrcMat.Rows)
            return false;

        var pixel = capture.SrcMat.At<Vec3b>(checkY, checkX);
        return pixel[0] >= ExpColorMin[0] && pixel[0] <= ExpColorMax[0]  // B
            && pixel[1] >= ExpColorMin[1] && pixel[1] <= ExpColorMax[1]  // G
            && pixel[2] >= ExpColorMin[2] && pixel[2] <= ExpColorMax[2]; // R
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _linkedCts.Cancel();
        _linkedCts.Dispose();
        _resultTcs.TrySetResult(false);
        _detectionTask = null;
    }
}
