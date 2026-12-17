using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Script.Utils;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.Area.Converter;
using BetterGenshinImpact.GameTask.Runtime;
using Compunet.YoloSharp;
using Compunet.YoloSharp.Data;
using Compunet.YoloSharp.Metadata;
using Microsoft.ClearScript;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// The YOLO predictor factory exposed to JS, the predictors created all infer the screenshots of the running environment of this script.
/// </summary>
/// <param name="runtime">The running environment used to run this script</param>
/// <param name="rootPath">Script project root directory</param>
public sealed class YoloPredictorFactory(GameRuntime runtime, string rootPath)
{
    /// <summary>
    /// Create a YOLO predictor based on the ONNX model
    /// </summary>
    /// <param name="modelPath">Model path </param> relative to script project root directory
    /// <param name="options"> Optional inference configuration; unspecified properties use <see cref="YoloConfiguration"/> default value </param>
    /// <remarks>
    /// <paramref name="options"/> Use the attribute name of <see cref="YoloConfiguration"/> as the baseline configuration of the predictor
    /// The following common items are supported:
    /// <list type="bullet">
    ///   <item><description><c>confidence</c>: Confidence threshold (default 0.3) </description></item>
    ///   <item><description><c>iou</c>: IoU threshold of NMS (default 0.45) </description></item>
    ///   <item><description><c>keepAspectRatio</c>: Whether to keep the aspect ratio and leave edges (default true) </description></item>
    ///   <item><description><c>applyAutoOrient</c>: Whether to correct the image according to the image orientation mark (default true)/></description></item>
    ///   <item><description><c>suppressParallelInference</c>: Whether to wait for concurrent inference (default false) </description></item>
    /// </list>
    /// </remarks>
    public ScriptYoloPredictor CreatePredictor(string modelPath, ScriptObject? options = null)
    {
        modelPath = ScriptUtils.NormalizePath(rootPath, modelPath);
        if (!modelPath.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("模型文件必须是.onnx");
        }

        var configuration = MergeConfiguration(YoloConfiguration.Default, options);
        return new ScriptYoloPredictor(runtime, modelPath, configuration);
    }

    internal static YoloConfiguration MergeConfiguration(YoloConfiguration baseConfiguration, ScriptObject? options)
    {
        var configuration = new YoloConfiguration();
        var properties = typeof(YoloConfiguration)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.CanWrite);

        foreach (var property in properties)
        {
            property.SetValue(configuration, property.GetValue(baseConfiguration));

            var propertyName = options?.PropertyNames.FirstOrDefault(name =>
                string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase));
            if (propertyName is null) continue;

            var value = options!.GetProperty(propertyName);
            if (value is not Undefined and not null)
            {
                property.SetValue(configuration, Convert.ChangeType(value, property.PropertyType));
            }
        }

        return configuration;
    }
}

public sealed class ScriptYoloPredictor : IDisposable
{
    private readonly object _gate = new();
    private readonly YoloConfiguration _configuration;
    private readonly string _modelPath;
    private BgiYoloPredictor? _bgiPredictor;
    private bool _disposed;

    /// <summary>
    /// The runtime environment bound to the predictor, detection and classification are screenshots of its current screen
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create a script YOLO predictor bound to the specified runtime environment
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="modelPath">Model absolute path</param>
    /// <param name="configuration">Baseline Inference Configuration</param>
    internal ScriptYoloPredictor(GameRuntime runtime, string modelPath, YoloConfiguration configuration)
    {
        _runtime = runtime;
        _modelPath = modelPath;
        _configuration = configuration;
    }

    /// <summary>
    /// Detect the current game screen (you can choose to use custom detection parameters)
    /// </summary>
    public List<YoloRegion> Detect(ScriptObject? options = null)
    {
        return RunDetection(options is null ? _configuration : YoloPredictorFactory.MergeConfiguration(_configuration, options));
    }

    private List<YoloRegion> RunDetection(YoloConfiguration configuration)
    {
        using var ra = _runtime.CaptureToRectArea();
        return GetInnerPredictor(YoloTask.Detect).Detect(ra.CacheImage, configuration).Select(box =>
        {
            var bounds = box.Bounds;
            return new YoloRegion(bounds.X, bounds.Y, bounds.Width, bounds.Height, box, ra);
        }).ToList();
    }

    /// <summary>
    /// Classify the current game screen (optional using custom reasoning parameters)
    /// </summary>
    /// <returns>Classification results arranged from high to low with confidence, the first item is the most likely category </returns>
    /// <remarks>
    /// Classification models will return all categories; <see cref="YoloConfiguration.Confidence"/> and
    /// <see cref="YoloConfiguration.IoU"/> Classification results will not be filtered.
    /// </remarks>
    public List<YoloClassification> Classify(ScriptObject? options = null)
    {
        var configuration = options is null
            ? _configuration
            : YoloPredictorFactory.MergeConfiguration(_configuration, options);

        using var ra = _runtime.CaptureToRectArea();
        return GetInnerPredictor(YoloTask.Classify).Classify(ra.CacheImage, configuration)
            .Select(classification => new YoloClassification(classification))
            .ToList();
    }

    private YoloPredictor GetInnerPredictor(YoloTask expectedTask)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var predictor = (_bgiPredictor ??= CreateBgiPredictor()).Predictor;
            if (predictor.Metadata.Task != expectedTask)
            {
                throw new InvalidOperationException($"The task type of the current model is {predictor.Metadata.Task} and cannot perform {expectedTask} inference.");
            }

            return predictor;
        }
    }

    private BgiYoloPredictor CreateBgiPredictor()
    {
        // The compilation cache is uniformly placed in Data/Cache/Inference according to the model content during the inference runtime.
        var model = new BgiOnnxModel(Path.GetFileNameWithoutExtension(_modelPath), _modelPath);
        var predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(model);
        try
        {
            var yolo = predictor.Predictor;
            if (yolo.Metadata.Task is not (YoloTask.Detect or YoloTask.Classify) || yolo.Metadata.Names.Length == 0)
            {
                throw new InvalidOperationException("The model must be a detection or classification model with a non-empty category name");
            }

            return predictor;
        }
        catch
        {
            predictor.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _bgiPredictor?.Dispose();
            _bgiPredictor = null;
        }
    }
}

public class YoloRegion(int x, int y, int width, int height, YoloPrediction detection, Region owner)
    : Region(x, y, width, height, owner, new TranslationConverter(x, y), owner.DrawingBoard)
{
    public int Id { get; } = detection.Name.Id;

    public string Name { get; } = detection.Name.Name;

    public float Confidence { get; } = detection.Confidence;
}

public sealed class YoloClassification(Classification classification)
{
    public int Id { get; } = classification.Name.Id;

    public string Name { get; } = classification.Name.Name;

    public float Confidence { get; } = classification.Confidence;
}
