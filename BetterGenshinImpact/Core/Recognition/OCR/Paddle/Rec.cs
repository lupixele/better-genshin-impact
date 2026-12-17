using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterGenshinImpact.Core.Recognition.OCR.Engine;
using BetterGenshinImpact.Core.Recognition.OCR.Engine.data;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OCR.Paddle;

public class Rec : IOcrRecognizer
{
    public Rec(
        BgiOnnxModel model,
        IReadOnlyList<string> labels,
        OcrVersionConfig config,
        BgiOnnxSessionFactory bgiOnnxFactory)
        : this(labels, config, new OrtOcrInferenceSession(bgiOnnxFactory.CreateInferenceSession(model, true)))
    {
        // Enable DirectML batch according to the input and output contracts of the actual model, without relying on model versions or registered objects.
        // Fixed batch, non-compatible tensor layout and CPU (including forcing OCR to use CPU) still infer line by line.
        EnableBatchInference = bgiOnnxFactory.Runtime.Engine == InferenceDeviceType.DirectML
            && !bgiOnnxFactory.CpuOcr
            && _session is OrtOcrInferenceSession onnx && onnx.SupportsBatch(Config.Shape.Height);
    }

    /// <summary>Inject the construction entry of any inference session (any backend), and the preprocessing and decoding are completely shared. </summary>
    internal Rec(
        IReadOnlyList<string> labels,
        OcrVersionConfig config,
        IOcrInferenceSession session)
    {
        _labels = labels;
        Config = config;
        _session = session;
    }

    private readonly IOcrInferenceSession _session;
    private readonly IReadOnlyList<string> _labels;
    private readonly OcrVersionConfig Config;

    /// <summary>Allows the same batch of text lines to be merged and inferred. Whether to complete the width is determined by the version configuration; when it is turned off, it is inferred line by line. </summary>
    internal bool EnableBatchInference { get; set; }

    private readonly object _sessionLock = new();
    private bool _disposed;

    // _labels = File.ReadAllLines(labelFilePath);

    public void Dispose()
    {
        lock (_sessionLock)
        {
            if (_disposed) return;
            _disposed = true;
            _session.Dispose();
        }
    }

    /// <summary>
    ///     Run OCR recognition on multiple images in batches.
    /// </summary>
    /// <param name="srcs">Array of images for OCR recognition.</param>
    /// <param name="batchSize">Size of the batch to run OCR recognition on.</param>
    /// <returns>Array of <see cref="OcrRecognizerResult" /> instances corresponding to OCR recognition results of the images.</returns>
    public OcrRecognizerResult[] Run(Mat[] srcs, int batchSize = 0)
    {
        if (srcs.Length == 0) return [];

        // DirectML combines multiple rows and submits them to the GPU. The default group size is not limited by the number of logical processors available on the CPU.
        // By default, each group has a maximum of 8 rows to control the size of a single input; when batch inference is not enabled, the original grouping strategy is used.
        // Explicitly passed batchSize takes precedence over the above default value, 0 means using the default value.
        var defaultBatchSize = EnableBatchInference ? 8 : Math.Min(8, Environment.ProcessorCount);
        var chooseBatchSize = batchSize != 0 ? batchSize : defaultBatchSize;

        return srcs
            .Select((x, i) => (mat: x, i))
            .OrderBy(x => x.mat.Width)
            .Chunk(chooseBatchSize)
            .Select(x => (result: RunMulti(x.Select(x1 => x1.mat).ToArray()), ids: x.Select(x1 => x1.i).ToArray()))
            .SelectMany(x => x.result.Zip(x.ids, (result, i) => (result, i)))
            .OrderBy(x => x.i)
            .Select(x => x.result)
            .ToArray();
    }

    public OcrRecognizerResult Run(Mat src)
    {
        return RunMulti([src]).Single();
    }

    private OcrRecognizerResult[] RunMulti(Mat[] srcs)
    {
        if (srcs.Length == 0) return [];

        for (var i = 0; i < srcs.Length; ++i)
        {
            var src = srcs[i];
            if (src.Empty())
                throw new ArgumentException($"src[{i}] size should not be 0, wrong input picture provided?");
        }

        var modelHeight = Config.Shape.Height;
        var maxWidth = (int)Math.Ceiling(srcs.Max(src =>
        {
            var size = src.Size();
            return 1.0 * size.Width / size.Height * modelHeight;
        }));
        List<IMemoryOwner<float>> owners = [];
        (int[], float[])[] resultTensors;
        try
        {
            var inputs = srcs
                // .AsParallel()
                .Select(src =>
                {
                    Mat? channel3 = default;
                    try
                    {
                        channel3 = src.Channels() switch
                        {
                            4 => src.CvtColor(ColorConversionCodes.BGRA2BGR),
                            1 => src.CvtColor(ColorConversionCodes.GRAY2BGR),
                            3 => src,
                            var x => throw new Exception($"Unexpect src channel: {x}, allow: (1/3/4)")
                        };
                        var result = OcrUtils.ResizeNormImg(channel3, new OcrShape(3, maxWidth, modelHeight),
                            out var owner);
                        lock (owners)
                        {
                            owners.Add(owner);
                        }

                        return result;
                    }
                    finally
                    {
                        // Only dispose Mats created in this scope
                        if (channel3 != null && !ReferenceEquals(channel3, src))
                        {
                            channel3.Dispose();
                        }
                    }
                });

            if (EnableBatchInference && srcs.Length > 1)
            {
                // Metadata only guarantees dynamic batches; zero padding may change the model results. When compatibility is not declared, only consecutive equal-width rows will be merged.
                var batchInputs = inputs.ToArray();
                var rows = 3 * modelHeight;
                var batches = new List<Tensor<float>>();
                for (var start = 0; start < batchInputs.Length;)
                {
                    var end = batchInputs.Length;
                    if (!Config.AllowBatchPadding)
                    {
                        end = start + 1;
                        while (end < batchInputs.Length && batchInputs[end].Dimensions[3] == batchInputs[start].Dimensions[3]) end++;
                    }
                    var count = end - start;
                    if (count == 1)
                    {
                        batches.Add(batchInputs[start]);
                        start = end;
                        continue;
                    }

                    // Keep the original scaling and row order, and run the same dynamic session at a time after synthesizing NCHW.
                    var batchWidth = Config.AllowBatchPadding
                        ? batchInputs.Max(input => input.Dimensions[3]) : batchInputs[start].Dimensions[3];
                    var imageLength = rows * batchWidth;
                    var batchOwner = MemoryPool<float>.Shared.Rent(count * imageLength);
                    owners.Add(batchOwner);
                    var batchMemory = batchOwner.Memory[..(count * imageLength)];
                    batchMemory.Span.Clear();
                    for (var i = 0; i < count; i++)
                    {
                        var width = batchInputs[start + i].Dimensions[3];
                        var source = ((DenseTensor<float>)batchInputs[start + i]).Buffer.Span;
                        for (var row = 0; row < rows; row++)
                            source.Slice(row * width, width).CopyTo(batchMemory.Span.Slice(i * imageLength + row * batchWidth, width));
                    }
                    batches.Add(new DenseTensor<float>(batchMemory, [count, 3, modelHeight, batchWidth]));
                    start = end;
                }
                inputs = batches;
            }

            resultTensors = inputs.Select(inputTensor =>
                    {
                        lock (_sessionLock)
                        {
                            ObjectDisposedException.ThrowIf(_disposed, this);
                            // There will be problems with multi-threaded reasoning, which can be solved by locking.
                            var output = _session.Run(inputTensor)[0];
                            // Because of a known bug, the output tensor memory under dml will be released after use, and the code outside the lock will report an error;
                            // OcrInferenceResult A copy of the data was copied into the lock.
                            return (output.Shape, output.Data);
                        }
                    }
                ).ToArray();
        }
        finally
        {
            owners.ForEach(x => { x.Dispose(); });
        }

        return resultTensors.SelectMany(resultTensor =>
        {
            var resultArray = resultTensor.Item2;
            var resultShape = resultTensor.Item1;
            var labelCount = resultShape[2];
            var charCount = resultShape[1];

            return Enumerable.Range(0, resultShape[0])
                .Select(i =>
                {
                    StringBuilder sb = new();
                    var lastIndex = 0;
                    float score = 0;
                    var batchOffset = i * charCount * labelCount;
                    for (var n = 0; n < charCount; ++n)
                    {
                        var rowOffset = batchOffset + n * labelCount;
                        // Vectorized scan probability lines; character mapping, whitespace deduplication, and confidence calculations remain unchanged.
                        var (maxVal, maxIndex) = OcrArgMax.Find(resultArray.AsSpan(rowOffset, labelCount));

                        if (maxIndex > 0 && !(n > 0 && maxIndex == lastIndex))
                        {
                            score += maxVal;
                            sb.Append(OcrUtils.GetLabelByIndex(maxIndex, _labels));
                        }

                        lastIndex = maxIndex;
                    }

                    var text = sb.ToString();
                    return new OcrRecognizerResult(text, text.Length > 0 ? score / text.Length : 0);
                })
                .ToArray();
        }).ToArray();
    }

    public string GetConfigName => Config.Name;
}
