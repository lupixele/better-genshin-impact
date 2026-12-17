using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.BgiVision;

public class BvPage
{
    private static readonly ILogger Logger = App.GetLogger<BvPage>();
    private readonly CancellationToken _cancellationToken;

    /// <summary>
    /// The running environment bound to this page, screenshots, waiting and clicking all act on it
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// The running environment bound to this page (for use by BvFlow equivalent directory components)
    /// </summary>
    internal GameRuntime Runtime => _runtime;

    public IKeyboardInput Keyboard => InputHub.Foreground.Keyboard;

    public IMouseInput Mouse => InputHub.Foreground.Mouse;

    /// <summary>
    /// Default timeout for operations in milliseconds
    /// </summary>
    public int DefaultTimeout { get; set; } = 10000;

    /// <summary>
    /// Default retry interval in milliseconds
    /// </summary>
    public int DefaultRetryInterval { get; set; } = 1000;

    /// <summary>
    /// Create a page object bound to the specified runtime environment
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="cancellationToken">Cancel token</param>
    public BvPage(GameRuntime runtime, CancellationToken cancellationToken = default)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _cancellationToken = cancellationToken;
    }

    public BvFlow Flow()
    {
        return new BvFlow(this, DefaultTimeout, DefaultRetryInterval);
    }

    /// <summary>
    /// screenshot
    /// </summary>
    /// <returns></returns>
    public ImageRegion Screenshot()
    {
        return _runtime.CaptureToRectArea();
    }

    /// <summary>
    /// wait
    /// </summary>
    /// <param name="milliseconds"></param>
    /// <returns></returns>
    public async Task<BvPage> Wait(int milliseconds)
    {
        await _runtime.Delay(milliseconds, _cancellationToken);
        return this;
    }

    internal void ThrowIfCancellationRequested()
    {
        if (_cancellationToken.IsCancellationRequested)
        {
            throw new NormalEndException("Cancel automatic tasks");
        }
    }

    /// <summary>
    /// Locate image location
    /// </summary>
    /// <param name="image"></param>
    /// <returns></returns>
    public BvLocator Locator(BvImage image)
    {
        return new BvLocator(_runtime, image.ToRecognitionObject(), _cancellationToken);
    }

    /// <summary>
    /// Position text
    /// </summary>
    /// <param name="text"></param>
    /// <param name="rect"></param>
    /// <returns></returns>
    public BvLocator Locator(string text, Rect rect = default)
    {
        return Locator(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = rect,
            Text = text
        });
    }


    /// <summary>
    /// Position the location represented by the RecognitionObject
    /// </summary>
    /// <param name="ro"></param>
    /// <returns></returns>
    public BvLocator Locator(RecognitionObject ro)
    {
        return new BvLocator(_runtime, ro, _cancellationToken);
    }

    public BvLocator GetByText(string text = "", Rect rect = default)
    {
        return Locator(text, rect);
    }

    public BvLocator GetByAnyText(object texts, Rect rect = default)
    {
        var matchTexts = ParseCollection<string>(texts, nameof(texts));
        if (matchTexts.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Candidate text cannot contain empty strings or plain whitespace strings", nameof(texts));
        }

        matchTexts = matchTexts.Distinct(StringComparer.Ordinal).ToList();
        return new BvLocator(_runtime, new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = rect
        }, _cancellationToken, matchTexts);
    }

    public BvLocator GetByImage(BvImage image)
    {
        return Locator(image);
    }


    public List<Region> Ocr(Rect rect = default)
    {
        return Locator(string.Empty, rect).FindAll();
    }


    /// <summary>
    /// Click coordinates at 1080P resolution
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    public void Click(double x, double y)
    {
        _runtime.GameRegion1080PPosClick(x, y);
    }

    internal static List<T> ParseCollection<T>(object values, string paramName)
    {
        ArgumentNullException.ThrowIfNull(values, paramName);
        if (values is string || values is not IEnumerable enumerable)
        {
            throw new ArgumentException($"{paramName} Must be a collection or JS Array", paramName);
        }

        List<T> result = [];
        foreach (var value in enumerable)
        {
            if (value is not T typedValue)
            {
                throw new ArgumentException($"Every element in {paramName} must be {typeof(T).Name}", paramName);
            }

            result.Add(typedValue);
        }

        if (result.Count == 0)
        {
            throw new ArgumentException($"{paramName} cannot be empty", paramName);
        }

        return result;
    }
}
