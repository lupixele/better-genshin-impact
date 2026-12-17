using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Compunet.YoloSharp.Data;
using Compunet.YoloSharp.Metadata;
using SixLabors.ImageSharp;using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Processing.Processors.Transforms;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     YOLO detector for ncnn Vulkan backend (experimental): alternative to YoloSharp's full Detect path.
///     Preprocessing/decoding/NMS multiplexing <see cref="ONNX.YoloBackendShared" /> (replicate YoloSharp 6.0.3 piece by piece),
///     This class is only responsible for ncnn conversation and inference.
///     The model is the product of pnnx fixed shape conversion, with layer names in0/out0.
///     The shim is injected by the assembly method and holds the life cycle. This class is only responsible for conversation and reasoning.
/// </summary>
internal sealed class NcnnYoloPredictor : IYoloPredictorBackend
{
    /// <summary> is consistent with YoloConfiguration.Default (the configuration is not passed when calling Detect in production). </summary>
        private readonly NcnnSession _session;
    private readonly NcnnTuningSettings _tuning;
    private readonly YoloName[] _names;
    private readonly int _width;
    private readonly int _height;
    private readonly int _channels;
    private readonly float _confidence;
    private readonly float _iou;
    private readonly object _inferLock = new();
    private bool _disposed;

    /// <summary>Whether it is a classification model (output [1,nc] score); otherwise, it is a detection model (output [1,4+nc,N]). </summary>
    public bool IsClassifier { get; }

    public string ConfigName { get; }

    public NcnnYoloPredictor(INcnnShim shim, string paramPath, string modelPath,
        YoloName[] names, int width, int height, int channels = 3,
        float confidence = YoloBackendShared.DefaultConfidence, float iou = YoloBackendShared.DefaultIou,
        NcnnTuningSettings? tuning = null, int gpuIndex = 0, bool isClassifier = false)
    {
        if (names.Length == 0) throw new ArgumentException("Category name cannot be empty", nameof(names));
        ConfigName = $"YOLO ncnn ({Path.GetFileNameWithoutExtension(paramPath)})";
        _names = names;
        _width = width;
        _height = height;
        _channels = channels;
        _confidence = confidence;
        _iou = iou;
        IsClassifier = isClassifier;
        _tuning = (tuning ?? NcnnTuningSettings.CreateDefault()).NormalizedCopy();
        // The detection only runs one way at a time, and the session pool can be fixed to 1 session.
        _session = new NcnnSession(shim, _tuning.ToNetOptions(paramPath, modelPath, gpuIndex), 1,
            channels * height * width);
        try
        {
            // Warm-up: The first extract will compile the Vulkan pipeline and avoid being counted in the first detection when moving to the construction
            _ = _session.Infer(NcnnInput.FromFloat("in0", _session.InputBuffer, _width, _height, _channels));
        }
        catch
        {
            _session.Dispose();
            throw;
        }
    }

    /// <summary>Detection: letterbox preprocessing + ncnn inference + decoding + NMS, returning the same result type as YoloSharp. </summary>
    public YoloResult<Detection> Detect(Image<Rgb24> image)
    {
        lock (_inferLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var sw = Stopwatch.StartNew();
            var (output, outCount, info, preMs, inferMs) = InferPreprocessed(image);
            try
            {
                var (anchorCount, attributeCount) = YoloBackendShared.ResolveOutputLayout(info?.Width, info?.Height, info?.Channels,
                    outCount, _names.Length);
                var rawBoxes = YoloBackendShared.DecodeAndNmsCore(output, anchorCount, attributeCount, _names.Length,
                    _confidence, _iou);
                var (adjPadX, adjPadY, ratio) = YoloBackendShared.ComputeAdjustment(image.Size, _width, _height);
                var detections = new Detection[rawBoxes.Count];
                for (var i = 0; i < rawBoxes.Count; i++)
                {
                    var b = rawBoxes[i];
                    detections[i] = new Detection
                    {
                        Name = _names[b.ClassIndex],
                        Bounds = new Rectangle(
                            (int)((b.X - adjPadX) * ratio),
                            (int)((b.Y - adjPadY) * ratio),
                            (int)(b.W * ratio),
                            (int)(b.H * ratio)),
                        Confidence = b.Confidence,
                    };
                }

                var postMs = sw.Elapsed.TotalMilliseconds - preMs - inferMs;
                return new YoloResult<Detection>(detections)
                {
                    ImageSize = new Size(image.Width, image.Height),
                    Speed = new SpeedResult(
                        TimeSpan.FromMilliseconds(preMs),
                        TimeSpan.FromMilliseconds(inferMs),
                        TimeSpan.FromMilliseconds(postMs)),
                };
            }
            finally
            {
                ArrayPool<float>.Shared.Return(output);
            }
        }
    }

    /// <summary>
    ///     Classification: Same semantics as YoloSharp ClassificationParser - output [1,nc] to read the score directly (the model comes with softmax),
    ///     All categories are returned in descending order of confidence, without threshold filtering.
    /// </summary>
    public YoloResult<Classification> Classify(Image<Rgb24> image)
    {
        lock (_inferLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var sw = Stopwatch.StartNew();
            var (output, count, info, preMs, inferMs) = InferPreprocessed(image);
            try
            {
                if (count < _names.Length)
                    throw new InvalidOperationException(
                        $"ncnn classification output dimension anomaly:{count}< number of categories{_names.Length}（{info?.Describe() ?? "No tensor element information"}）");
                var classifications = new Classification[_names.Length];
                for (var i = 0; i < _names.Length; i++)
                {
                    classifications[i] = new Classification
                    {
                        Name = _names[i],
                        Confidence = output[i],
                    };
                }

                Array.Sort(classifications, static (x, y) => y.Confidence.CompareTo(x.Confidence));
                var postMs = sw.Elapsed.TotalMilliseconds - preMs - inferMs;
                return new YoloResult<Classification>(classifications)
                {
                    ImageSize = new Size(image.Width, image.Height),
                    Speed = new SpeedResult(
                        TimeSpan.FromMilliseconds(preMs),
                        TimeSpan.FromMilliseconds(inferMs),
                        TimeSpan.FromMilliseconds(postMs)),
                };
            }
            finally
            {
                ArrayPool<float>.Shared.Return(output);
            }
        }
    }

    /// <summary>
    ///     Preprocessing (inline scaling + zeroed tensor writes) and inference; returns pooled output buffer, true element count, and tensor element information,
    ///     The caller is responsible for returning the buffer.
    /// </summary>
    private (float[] Buffer, int Count, NcnnTensorInfo? Info, double PreMs, double InferMs) InferPreprocessed(Image<Rgb24> image)
    {
        var preSw = Stopwatch.StartNew();
        using var resized = YoloBackendShared.ResizeLetterbox(image, _width, _height, out var padX, out var padY);
        byte[] pixels = [];
        if (_tuning.UsePixelInput)
        {
            pixels = BuildRgbCanvas(resized, padX, padY);
        }
        else
        {
            Array.Clear(_session.InputBuffer);
            YoloBackendShared.WriteToTensor(resized, _session.InputBuffer, _width, padX, padY);
        }

        var preMs = preSw.Elapsed.TotalMilliseconds;
        var inferSw = Stopwatch.StartNew();
        var input = pixels.Length > 0
            ? NcnnInput.FromPixels("in0", pixels, _width, _height, NcnnPixelFormat.Rgb888)
            : NcnnInput.FromFloat("in0", _session.InputBuffer, _width, _height, _channels);
        var output = _session.Infer(input);
        var inferMs = inferSw.Elapsed.TotalMilliseconds;

        var pooled = ArrayPool<float>.Shared.Rent(Math.Max(output.Data.Length, 1));
        output.Data.AsSpan(0, output.Data.Length).CopyTo(pooled);
        return (pooled, output.Data.Length, output.Info, preMs, inferMs);
    }

    /// <summary>Draw the letterboxed image to a model-sized black background canvas and return RGB888 pixels (for direct pixel input). </summary>
    private byte[] BuildRgbCanvas(Image<Rgb24> resized, int padX, int padY)
    {
        using var canvas = new Image<Rgb24>(_width, _height);
        canvas.Mutate(context => context.DrawImage(resized, new Point(padX, padY), 1f));
        var pixels = new byte[_width * _height * 3];
        canvas.CopyPixelDataTo(pixels);
        return pixels;
    }

    public void Dispose()
    {
        lock (_inferLock)
        {
            if (_disposed) return;
            _disposed = true;
            _session.Dispose();
        }
    }
}

