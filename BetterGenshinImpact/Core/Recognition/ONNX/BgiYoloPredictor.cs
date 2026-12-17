using System;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Compunet.YoloSharp;
using Compunet.YoloSharp.Data;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public class BgiYoloPredictor : IDisposable
{
    private readonly BgiOnnxModel _model;


    private readonly Lazy<YoloPredictor> _lazyPredictor;
    private readonly SessionOptions _sessionOptions;
    /// <summary>Non-spacetime detection (Detect) uses the alternative backend (ncnn Vulkan); classification and Predictor attributes (script API) still use ORT. </summary>
    private readonly IYoloPredictorBackend? _backendPredictor;
    private readonly object _syncRoot = new();
    private bool _disposed;

    /// <summary>
    /// Create an instance of this class using BgiOnnxFactory
    /// </summary>
    /// <param name="onnxModel">Model</param>
    /// <param name="modelPath">The absolute path of the actual model file to be loaded may be different in the scenario where the model cache is used</param>
    /// <param name="sessionOptions">sessionOptions</param>
    /// <param name="backendPredictor">Replacement inference backend; when empty, detect YoloSharp (ORT) </param>
    internal BgiYoloPredictor(BgiOnnxModel onnxModel, string modelPath, SessionOptions sessionOptions,
        IYoloPredictorBackend? backendPredictor = null)
    {
        _model = onnxModel;
        _sessionOptions = sessionOptions;
        _backendPredictor = backendPredictor;
        _lazyPredictor = new Lazy<YoloPredictor>(() =>
        {
            try
            {
                return new YoloPredictor(modelPath, new YoloPredictorOptions
                {
                    SessionOptions = _sessionOptions
                });
            }
            finally
            {
                // Configuration is no longer required after the session is created (including failure); it is released by Dispose when it is not initialized.
                _sessionOptions.Dispose();
            }
        });
    }

    public YoloPredictor Predictor
    {
        get
        {
            // Serialization delays initialization and release to avoid early release of configuration when creating a session.
            lock (_syncRoot)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _lazyPredictor.Value;
            }
        }
    }

    /// <summary>
    /// Detection
    /// </summary>
    /// <param name="region">Image</param>
    /// <returns>Category-Rectangular Box</returns>
    public Dictionary<string, List<Rect>> Detect(ImageRegion region)
    {
        var result = DetectCore(region.CacheImage);


        var dict = new Dictionary<string, List<Rect>>();
        foreach (var box in result)
        {
            if (!dict.TryGetValue(box.Name.Name, out var value))
            {
                dict[box.Name.Name] = [new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height)];
            }
            else
            {
                value.Add(new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height));
            }
        }

        Debug.WriteLine("YOLO recognition results:" + JsonSerializer.Serialize(dict));

        var list = result
            .Select(box => new Rect(box.Bounds.X, box.Bounds.Y, box.Bounds.Width, box.Bounds.Height))
            .Select(rect => region.ToMaskWindowDrawingRect(rect)).ToList();

        region.DrawingBoard.Set(_model.Name, list);

        return dict;
    }

    /// <summary>Detection. For use by callers who directly call YoloSharp to return the original detection results (the same applies when the alternative backend is in effect). </summary>
    public YoloResult<Detection> Detect(Image<Rgb24> image)
    {
        return DetectCore(image);
    }

    /// <summary>Detect (Detect) whether the alternative backend is currently used; when false, detect YoloSharp (ORT). </summary>
    public bool IsBackendDetection => _backendPredictor is { IsClassifier: false };

    /// <summary>The description name of the alternative backend; it is an empty string when the alternative backend is not enabled. </summary>
    public string BackendConfigName => _backendPredictor?.ConfigName ?? "";

    /// <summary>When the alternative backend is in effect, use its backend, otherwise use YoloSharp (ORT). </summary>
    private YoloResult<Detection> DetectCore(Image<Rgb24> image)
        => _backendPredictor is { IsClassifier: false } backend ? backend.Detect(image) : Predictor.Detect(image);

    /// <summary>
    /// Classification. When replacing the backend with a classification model, the backend is also used; it is used by callers who directly call YoloSharp.
    /// Returns the original classification results (all categories, in descending order of confidence).
    /// </summary>
    public YoloResult<Classification> Classify(Image<Rgb24> image)
        => _backendPredictor is { IsClassifier: true } backend ? backend.Classify(image) : Predictor.Classify(image);

    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_lazyPredictor.IsValueCreated)
                {
                    _lazyPredictor.Value.Dispose();
                }
            }
            finally
            {
                _backendPredictor?.Dispose();
                _sessionOptions.Dispose();
                GC.SuppressFinalize(this);
            }
        }
    }

    ~BgiYoloPredictor()
    {
        Dispose();
    }
}
