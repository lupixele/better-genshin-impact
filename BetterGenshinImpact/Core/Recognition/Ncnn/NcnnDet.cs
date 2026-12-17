using System;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR.Engine;
using BetterGenshinImpact.Core.Recognition.OCR.Engine.data;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Detector for the ncnn Vulkan backend (experimental): dynamic square canvas single model (det_dyn),
///     Input pad to "the smallest square with content alignment 32", and ncnn outputs the [1,1,B,B] probability map
///     Give the same set of DbPostProcessor the text box.
///     The shim is injected by the assembly method and holds the life cycle. This class is only responsible for conversation and reasoning.
/// </summary>
internal sealed class NcnnDet : IOcrDetector
{
    private readonly INcnnShim _shim;
    private readonly OcrVersionConfig _config;
    private readonly NcnnTuningSettings _tuning;

    /// <summary>det The upper limit of content side length (consistent with the default value of Det.LimitSideLen). </summary>
    public int LimitSideLen { get; set; } = 960;

    public int MaxSideLimit { get; set; } = 4000;
    public string LimitType { get; set; } = "max";
    public bool UseDilation { get; set; }
    public float BoxScoreThreshold { get; set; } = 0.6f;
    public float BoxThreshold { get; set; } = 0.3f;
    public int MaxCandidates { get; set; } = 1000;
    public int MinSize { get; set; } = 3;
    public float UnclipRatio { get; set; } = 1.5f;

    private const int AlignStep = 32;

    private const string DynamicParamName = "det_dyn.param";
    private const string DynamicBinName = "det_dyn.bin";

    private readonly string _modelDir;
    private readonly int _gpuIndex;
    private readonly NcnnSession _session;

    /// <summary>Dynamic square canvas upper limit (constructed aligned to LimitSideLen 32); the input buffer is allocated according to this upper limit. </summary>
    private readonly int _maxCanvas;

    public NcnnDet(INcnnShim shim, string modelDir, OcrVersionConfig config,
        NcnnTuningSettings tuning, int gpuIndex = 0)
    {
        _shim = shim;
        _config = config;
        _tuning = tuning.NormalizedCopy();
        _modelDir = modelDir;
        _gpuIndex = gpuIndex;
        _maxCanvas = Math.Max(64, (int)Math.Ceiling(LimitSideLen / (double)AlignStep) * AlignStep);
        // The det canvas is always square: the dynamic square model passes the full-size comparison on Vulkan, and the session is created directly during construction (fails immediately if the product is missing)
        _session = NcnnSession.Create(_shim, _modelDir, DynamicParamName, DynamicBinName, _tuning, _gpuIndex,
            3 * _maxCanvas * _maxCanvas, "ncnn det 动态形状模型缺失（det_dyn.param / det_dyn.bin）");
    }

    public void Dispose() => _session.Dispose();

    public string GetConfigName => "PP-OCRv6 det (ncnn)";

    /// <summary>Detect text boxes (same semantics as Det.RunBoxes). </summary>
    public PaddleOcrDetectionBox[] RunBoxes(Mat src)
    {
        using var pred = RunRaw(src, out var contentSize);
        using var roi = pred[0, contentSize.Height, 0, contentSize.Width];
        var postProcessor = new DbPostProcessor(
            BoxThreshold, BoxScoreThreshold, MaxCandidates, UnclipRatio, MinSize, UseDilation);
        return postProcessor.Run(roi, src.Size());
    }

    /// <summary>Inference probability map: Return the float Mat of [1,B,B] (B is the side length of the square canvas). </summary>
    public Mat RunRaw(Mat src, out Size contentSize)
    {
        Mat? converted = null;
        var input = src.Channels() switch
        {
            4 => converted = src.CvtColor(ColorConversionCodes.BGRA2BGR),
            1 => converted = src.CvtColor(ColorConversionCodes.GRAY2BGR),
            3 => src,
            var x => throw new Exception($"Unexpect src channel: {x}, allow: (1/3/4)")
        };
        try
        {
            using var canvas = MatResizeForDetection(input, out contentSize);
            var side = canvas.Width;
            var tensor = OcrUtils.NormalizeToTensorDnn(canvas, _config.NormalizeImage.Scale,
                _config.NormalizeImage.Mean, _config.NormalizeImage.Std, out var owner);
            try
            {
                if (tensor is not DenseTensor<float> dense)
                    throw new InvalidOperationException("NormalizeToTensorDnn should return DenseTensor<float>");
                dense.Buffer.CopyTo(_session.InputBuffer);
                var output = _session.Infer(
                    NcnnInput.FromFloat("in0", _session.InputBuffer, side, side, 3));
                var (data, info) = (output.Data, output.Info);
                // Output [1,1,B,B]: ncnn Mat is (w,h,c), plane storage, directly copied to CV_32FC1 row by row
                var expected = side * side;
                if (data.Length < expected)
                    throw new InvalidOperationException(
                        $"ncnn det output dimension exception (canvas {side}): {info.Describe(data.Length)}, expecting at least {expected} elements");
                var mat = new Mat(side, side, MatType.CV_32FC1);
                data.AsSpan(0, expected).CopyTo(mat.AsSpan<float>());
                return mat;
            }
            finally
            {
                owner.Dispose();
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }

    /// <summary>Exactly the same as Det.MatResizeForDetection: scale by limit → align 32 → pad to square canvas. </summary>
    private Mat MatResizeForDetection(Mat src, out Size contentSize)
    {
        using var preprocessed = src.Width + src.Height >= 64 ? null : OcrUtils.PrepareTinyImage(src);
        var work = preprocessed ?? src;

        var size = work.Size();
        var height = size.Height;
        var width = size.Width;

        var ratio = OcrUtils.CalculateResizeRatio(width, height, LimitSideLen, LimitType);
        var resizeHeight = (int)(height * ratio);
        var resizeWidth = (int)(width * ratio);

        if (Math.Max(resizeHeight, resizeWidth) > MaxSideLimit)
        {
            var maxSideRatio = 1.0 * MaxSideLimit / Math.Max(resizeHeight, resizeWidth);
            resizeHeight = (int)(resizeHeight * maxSideRatio);
            resizeWidth = (int)(resizeWidth * maxSideRatio);
        }

        resizeHeight = Math.Max((int)Math.Round(resizeHeight / 32.0) * 32, 32);
        resizeWidth = Math.Max((int)Math.Round(resizeWidth / 32.0) * 32, 32);

        if (resizeWidth <= 0 || resizeHeight <= 0)
            throw new InvalidOperationException($"Invalid det resize target size: {resizeWidth}x{resizeHeight}");

        // Dynamic square canvas: minimum square with content alignment of 32 (upper limit _maxCanvas, proportional indentation beyond the limit)
        var side = Math.Max((Math.Max(resizeHeight, resizeWidth) + AlignStep - 1) / AlignStep * AlignStep, 64);
        if (side > _maxCanvas)
        {
            var fitRatio = 1.0 * _maxCanvas / side;
            resizeHeight = Math.Max((int)Math.Round(resizeHeight * fitRatio / (double)AlignStep) * AlignStep, AlignStep);
            resizeWidth = Math.Max((int)Math.Round(resizeWidth * fitRatio / (double)AlignStep) * AlignStep, AlignStep);
            side = _maxCanvas;
        }

        contentSize = new Size(resizeWidth, resizeHeight);
        var canvas = new Mat(new Size(side, side), work.Type(), Scalar.Black);
        using var resized = work.Resize(new Size(resizeWidth, resizeHeight));
        using (var roi = canvas[new Rect(0, 0, resizeWidth, resizeHeight)])
        {
            resized.CopyTo(roi);
        }

        return canvas;
    }
}
