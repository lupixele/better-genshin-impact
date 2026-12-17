using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using static BetterGenshinImpact.GameTask.Common.TaskControl;


namespace BetterGenshinImpact.Core.BgiVision;

/// <summary>
/// Packaging for the Region system
/// </summary>
public class BvLocator
{
    private static readonly ILogger Logger = App.GetLogger<BvLocator>();
    private readonly CancellationToken _cancellationToken;
    private readonly IReadOnlyList<string> _anyTexts;
    private int? _timeout;
    private int? _retryInterval;

    /// <summary>
    /// The running environment of the locator binding (passed in by the BvPage that created it), screenshots, waiting and ROI conversion are all based on it
    /// </summary>
    private readonly GameRuntime _runtime;

    public RecognitionObject RecognitionObject { get; }

    public Func<List<Region>, Task>? RetryAction { get; set; }

    public static int DefaultTimeout { get; set; } = 10000;

    public static int DefaultRetryInterval { get; set; } = 250;

    /// <summary>
    /// Create a locator bound to a specified runtime environment
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="recognitionObject">Recognize object</param>
    /// <param name="cancellationToken">Cancel token</param>
    public BvLocator(GameRuntime runtime, RecognitionObject recognitionObject, CancellationToken cancellationToken)
        : this(runtime, recognitionObject, cancellationToken, [])
    {
    }

    /// <summary>
    /// Create a locator with candidate text bound to a specified runtime environment
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="recognitionObject">Recognize object</param>
    /// <param name="cancellationToken">Cancel token</param>
    /// <param name="anyTexts">OCR candidate text, hitting any one is deemed to have found </param>
    internal BvLocator(
        GameRuntime runtime,
        RecognitionObject recognitionObject,
        CancellationToken cancellationToken,
        IReadOnlyList<string> anyTexts)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        RecognitionObject = recognitionObject.Clone();
        _cancellationToken = cancellationToken;
        _anyTexts = anyTexts.ToArray();
    }

    internal IReadOnlyList<string> AnyTexts => _anyTexts;

    internal BvLocator Clone()
    {
        return new BvLocator(_runtime, RecognitionObject, _cancellationToken, _anyTexts);
    }

    /// <summary>
    /// Position elements based on incoming location information
    /// Not recommended for external calls
    /// </summary>
    /// <returns></returns>
    /// <exception cref="NotSupportedException"></exception>
    public List<Region> FindAll()
    {
        using var screen = _runtime.CaptureToRectArea();
        return FindAll(screen);
    }

    internal List<Region> FindAll(ImageRegion screen)
    {
        if (RecognitionObject.RecognitionType == RecognitionTypes.TemplateMatch)
        {
            var region = screen.Find(RecognitionObject);
            if (region.IsExist())
            {
                return [region];
            }

            return [];
        }
        else if (RecognitionObject.RecognitionType == RecognitionTypes.Ocr)
        {
            var results = screen.FindMulti(RecognitionObject);
            return FilterOcrResults(results, _anyTexts, RecognitionObject.Text);
        }
        else
        {
            throw new NotSupportedException($"Identification type not supported by Locator: {RecognitionObject.RecognitionType}");
        }
    }

    internal static List<Region> FilterOcrResults(
        List<Region> results,
        IReadOnlyList<string> anyTexts,
        string text)
    {
        if (anyTexts.Count > 0)
        {
            return results.FindAll(region =>
                anyTexts.Any(candidate => region.Text.Contains(candidate, StringComparison.Ordinal)));
        }

        return string.IsNullOrEmpty(text)
            ? results
            : results.FindAll(region => region.Text.Contains(text, StringComparison.Ordinal));
    }

    public bool IsExist()
    {
        return FindAll().Count > 0;
    }

    public async Task<Region> Click(int? timeout = null)
    {
        return (await WaitFor(timeout)).First().Click();
    }

    public async Task<Region> ClickUntilDisappears(int? timeout = null)
    {
        var region = (await WaitFor(timeout)).First().Click();
        await Clone()
            .WithRetryAction(resList => { resList.First().Click(); }).WaitForDisappear();
        return region;
    }

    public async Task<Region> DoubleClick(int? timeout = null)
    {
        var list = await WaitFor(timeout);
        return list.First().DoubleClick();
    }

    public async Task<List<Region>> WaitFor(int? timeout = null)
    {
        var actualTimeout = timeout ?? _timeout ?? DefaultTimeout;
        var actualRetryInterval = _retryInterval ?? DefaultRetryInterval;
        var retryCount = Math.Max(1, actualTimeout / actualRetryInterval);

        List<Region> results = [];
        var retryRes = await NewRetry.WaitForAction(_runtime, async () =>
        {
            results = FindAll();
            var b = results.Count > 0;
            if (!b && RetryAction != null)
            {
                await RetryAction(results);
            }
            return b;
        }, _cancellationToken, retryCount, actualRetryInterval);

        if (retryRes)
        {
            return results;
        }
        else
        {
            throw BuildTimeoutException(actualTimeout);
        }
    }

    private TimeoutException BuildTimeoutException(int actualTimeout)
    {
        if (RecognitionObject.RecognitionType == RecognitionTypes.Ocr)
        {
            if (_anyTexts.Count > 0)
            {
                return new TimeoutException(
                    $"Recognize any text[{string.Join('|', _anyTexts)}]exist{actualTimeout}Timeout did not occur after ms!");
            }

            return new TimeoutException($"Recognize text[{RecognitionObject.Text}]exist{actualTimeout}Timeout did not occur after ms!");
        }
        else if (RecognitionObject.RecognitionType == RecognitionTypes.TemplateMatch)
        {
            return new TimeoutException($"Recognize image[{RecognitionObject.Name}]exist{actualTimeout}Timeout did not occur after ms!");
        }
        else
        {
            return new TimeoutException($"The identification element timed out after {actualTimeout}ms!");
        }
    }

    public async Task<List<Region>> TryWaitFor(int? timeout = null)
    {
        try
        {
            return await WaitFor(timeout);
        }
        catch
        {
            return [];
        }
    }

    public async Task WaitForDisappear(int? timeout = null)
    {
        var actualTimeout = timeout ?? _timeout ?? DefaultTimeout;
        var actualRetryInterval = _retryInterval ?? DefaultRetryInterval;
        var retryCount = Math.Max(1, actualTimeout / actualRetryInterval);

        var retryRes = await NewRetry.WaitForAction(_runtime, async () =>
        {
            var results = FindAll();
            var b = results.Count == 0;
            if (!b && RetryAction != null)
            {
                await RetryAction(results);
            }

            return b;
        }, _cancellationToken, retryCount, actualRetryInterval);

        if (!retryRes)
        {
            throw new TimeoutException($"The identified element times out after {actualTimeout}ms!");
        }
    }

    public async Task TryWaitForDisappear(int? timeout = null)
    {
        try
        {
            await WaitForDisappear(timeout);
        }
        catch
        {
            // ignored
        }
    }

    /// <summary>
    /// Convenient and elegant setting of regions of interest (ROI)
    /// This method overrides the value of RecognitionObject.RegionOfInterest.
    /// </summary>
    /// <param name="rect"></param>
    /// <returns></returns>
    public BvLocator WithRoi(Rect rect)
    {
        RecognitionObject.RegionOfInterest = rect;
        return this;
    }

    public BvLocator WithRoi(Func<Rect, Rect> deltaFunc)
    {
        // Use the SystemInfo of the running environment passed by the creator BvPage to convert the screenshot area under 1080P
        var captureAreaRect = _runtime.SystemInfo.ScaleMax1080PCaptureRect;
        var rect = deltaFunc(captureAreaRect);
        RecognitionObject.RegionOfInterest = rect;
        return this;
    }

    public BvLocator WithRetryAction(Action<List<Region>>? action)
    {
        if (action == null)
        {
            RetryAction = null;
        }
        else
        {
            RetryAction = (results) =>
            {
                action(results);
                return Task.CompletedTask;
            };
        }
        return this;
    }

    /// <summary>
    /// Set timeout (milliseconds)
    /// </summary>
    /// <param name="timeout">Timeout (milliseconds) </param>
    /// <returns></returns>
    public BvLocator WithTimeout(int timeout)
    {
        if (timeout <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "timeout must be greater than 0");
        }
        _timeout = timeout;
        return this;
    }

    /// <summary>
    /// Set retry interval (milliseconds)
    /// </summary>
    /// <param name="retryInterval">Retry interval (ms) </param>
    /// <returns></returns>
    public BvLocator WithRetryInterval(int retryInterval)
    {
        if (retryInterval <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(retryInterval), "retryInterval must be greater than 0");
        }
        _retryInterval = retryInterval;
        return this;
    }

    /// <summary>
    /// Dynamic parameter overloading for JavaScript
    /// Resolve an issue where ClearScript cannot implicitly convert JS functions to Action delegates
    /// Supports synchronous and asynchronous JS functions
    /// </summary>
    /// <param name="action">JS callback function</param>
    /// <returns></returns>
    public BvLocator WithRetryAction(dynamic action)
    {
        if (action == null)
        {
            RetryAction = null;
        }
        else
        {
            RetryAction = async (results) =>
            {
                var taskResult = action(results);
                // If JS returns a Promise/Task, wait for its completion
                if (taskResult is Task task)
                {
                    await task;
                }
            };
        }
        return this;
    }

}
