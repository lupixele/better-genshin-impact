using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OCR.Engine;
using BetterGenshinImpact.Core.Recognition.OCR.Engine.data;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Recognizers for ncnn Vulkan backend: single line recognition, dynamic width single model (rec_dyn),
///     Each row is reasoned to the exact scaled width, with zero padding.
///     Normalization reuses OcrUtils.ResizeNormImg (mathematically consistent with the DML route), and CTC decoding goes to NcnnRecDecoder.
///     The shim is injected by the assembly method and holds the life cycle. This class is only responsible for conversation and reasoning.
/// </summary>
internal sealed class NcnnRec : IOcrRecognizer
{
    private const int ModelHeight = 48;

    /// <summary>Input boundary of dynamic width; the lower limit guarantees at least 1 time step (downsampling 8), and the upper limit constrains the amount of buffering and single-line calculation. </summary>
    private const int MinDynamicWidth = 8;
    private const int MaxDynamicWidth = 2000;

    private const string DynamicParamName = "rec_dyn.param";
    private const string DynamicBinName = "rec_dyn.bin";

    private readonly INcnnShim _shim;
    private readonly string _modelDir;
    private readonly int _gpuIndex;
    private readonly NcnnTuningSettings _tuning;
    private readonly IReadOnlyList<string> _labels;
    private readonly NcnnSession _session;

    public NcnnRec(INcnnShim shim, string modelDir, IReadOnlyList<string> labels,
        NcnnTuningSettings tuning, int gpuIndex = 0)
    {
        _shim = shim;
        _modelDir = modelDir;
        _labels = labels;
        _gpuIndex = gpuIndex;
        _tuning = tuning.NormalizedCopy();
        // Dynamic width single model: Create session directly during construction (fail immediately if product is missing)
        _session = NcnnSession.Create(_shim, _modelDir, DynamicParamName, DynamicBinName, _tuning, _gpuIndex,
            3 * ModelHeight * MaxDynamicWidth, "ncnn rec 动态形状模型缺失（rec_dyn.param / rec_dyn.bin）");
    }

    public string GetConfigName => "PP-OCRv6 (ncnn)";

    public OcrRecognizerResult[] Run(Mat[] srcs, int batchSize = 0)
    {
        if (srcs.Length == 0) return [];
        var results = new OcrRecognizerResult[srcs.Length];
        // ncnn has no batch dimension: row-by-row reasoning; when the number of parallel sessions > 1, it is parallelized according to the pool size, and the default value is 1 to maintain historical sequential behavior.
        if (_tuning.ParallelSessions > 1 && srcs.Length > 1)
        {
            Parallel.For(0, srcs.Length, new ParallelOptions { MaxDegreeOfParallelism = _tuning.ParallelSessions },
                i => results[i] = Run(srcs[i]));
            return results;
        }

        for (var i = 0; i < srcs.Length; i++)
        {
            results[i] = Run(srcs[i]);
        }

        return results;
    }

    public OcrRecognizerResult Run(Mat src)
    {
        if (src.Empty()) throw new ArgumentException("src size should not be 0, wrong input picture provided?");
        var width = SelectInputWidth(src);
        var tensor = OcrUtils.ResizeNormImg(src, new OcrShape(3, width, ModelHeight), out var owner);
        try
        {
            if (tensor is not DenseTensor<float> dense)
                throw new InvalidOperationException("ResizeNormImg should return DenseTensor<float>");
            dense.Buffer.CopyTo(_session.InputBuffer);
            // ResizeNormImg returns the actual zoom width (≤ requested width): the insufficient part is cleared (neutral gray 0.0 after normalization),
            // Avoid reading the residual data of the last inference when the requested width is greater than the actual width; under normal circumstances, the two are equal and there is no tail.
            var copied = (int)dense.Buffer.Length;
            var total = width * ModelHeight * 3;
            if (copied < total) Array.Clear(_session.InputBuffer, copied, total - copied);
            var output = _session.Infer(NcnnInput.FromFloat("in0", _session.InputBuffer, width, ModelHeight, 3));
            var (charCount, labelCount) =
                NcnnRecDecoder.ResolveOutputShape(output.Info, output.Data.Length, width);
            return NcnnRecDecoder.Decode(output.Data, charCount, labelCount, _labels);
        }
        finally
        {
            owner.Dispose();
        }
    }

    /// <summary> Calculate the exact scale width according to the line image aspect ratio (limited to [MinDynamicWidth, MaxDynamicWidth]). </summary>
    private int SelectInputWidth(Mat src)
    {
        if (src.Height <= 0) return MinDynamicWidth;
        var desired = (int)Math.Ceiling(ModelHeight * src.Width / (double)src.Height);
        return Math.Clamp(desired, MinDynamicWidth, MaxDynamicWidth);
    }

    public void Dispose() => _session.Dispose();
}
