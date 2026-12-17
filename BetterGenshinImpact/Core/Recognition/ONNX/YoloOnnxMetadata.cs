using System;
using System.Collections.Concurrent;
using Compunet.YoloSharp.Metadata;
using Microsoft.ML.OnnxRuntime;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
///     YOLO ONNX model metadata reading (category name, static input size, task type) is shared by alternative backends such as ncnn.
///     Read once with a disposable CPU session, cached in-process by model path.
/// </summary>
internal static class YoloOnnxMetadata
{
    private static readonly ConcurrentDictionary<string, (YoloName[] Names, int Width, int Height, bool IsClassifier)> Cache = new();

    public static (YoloName[] Names, int Width, int Height, bool IsClassifier) GetOrRead(string onnxPath)
        => Cache.GetOrAdd(onnxPath, Read);

    /// <summary>Read Ultralytics metadata (names/tasks) with static input sizes using a one-time CPU session; only detection/classification available. </summary>
    private static (YoloName[] Names, int Width, int Height, bool IsClassifier) Read(string onnxPath)
    {
        using var options = new SessionOptions();
        options.AppendExecutionProvider_CPU();
        using var session = new InferenceSession(onnxPath, options);
        var metadata = session.ModelMetadata.CustomMetadataMap;
        var isClassifier = false;
        if (metadata.TryGetValue("task", out var task))
        {
            switch (task)
            {
                case "detect": break;
                case "classify": isClassifier = true; break;
                default: throw new InvalidOperationException($"The backend does not support task type {task}: {onnxPath}");
            }
        }

        if (!metadata.TryGetValue("names", out var namesText))
            throw new InvalidOperationException($"Model is missing names metadata: {onnxPath}");
        var names = ParseNames(namesText);
        if (names.Length == 0)
            throw new InvalidOperationException($"names metadata resolves to empty: {namesText}");

        foreach (var input in session.InputMetadata.Values)
        {
            var dims = input.Dimensions;
            if (dims.Length == 4 && dims[2] > 0 && dims[3] > 0)
                return (names, dims[3], dims[2], isClassifier);
        }

        throw new InvalidOperationException($"Model input is not static NCHW: {onnxPath}");
    }

    /// <summary>
    ///     Parse Ultralytics names metadata, character-by-character reproduction YoloSharp YoloMetadata.ParseNames
    ///     (Remove braces, ", " split, ": " split, remove quotation marks, replace underscores with spaces), ensure that it is completely consistent with the category name of the route being replaced.
    ///     (e.g. 'health_bar' → "health bar").
    /// </summary>
    private static YoloName[] ParseNames(string text)
    {
        text = text[1..^1]; // '{0: 'a', 1: 'b'}' => '0: 'a', 1: 'b''
        var split = text.Split(", ");
        var names = new YoloName[split.Length];
        for (var i = 0; i < split.Length; i++)
        {
            var valueSplit = split[i].Split(": ");
            var id = int.Parse(valueSplit[0]);
            var name = valueSplit[1][1..^1].Replace('_', ' ');
            names[id] = new YoloName(id, name);
        }

        return names;
    }
}
