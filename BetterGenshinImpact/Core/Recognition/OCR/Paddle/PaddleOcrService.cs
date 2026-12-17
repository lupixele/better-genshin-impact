using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR.Engine;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using Size = OpenCvSharp.Size;

namespace BetterGenshinImpact.Core.Recognition.OCR.Paddle;

public class PaddleOcrService : IOcrService, IDisposable
{
    /// <summary>
    ///     Usage:
    ///     https://github.com/sdcb/PaddleSharp/blob/master/docs/ocr.md
    ///     Model list:
    ///     https://github.com/PaddlePaddle/PaddleOCR/blob/release/2.5/doc/doc_ch/models_list.md
    /// </summary>
    private readonly IOcrDetector _localDetModel;

    private readonly IOcrRecognizer _localRecModel;
    private readonly object _inferenceLock = new();
    private bool _disposed;

    /// <summary>The inference backend name of this instance (ONNX Runtime / ncnn) is determined by the routing result; used for diagnosis and speed measurement description. </summary>
    public string BackendName { get; }

    /// <summary>Gets or sets the official recognition score threshold used to discard low-confidence results.</summary>
    public float DropScore { get; set; } = 0.5f;

    public record PaddleOcrModelType(
        BgiOnnxModel DetectionModel,
        OcrVersionConfig DetectionVersion,
        BgiOnnxModel RecognitionModel,
        OcrVersionConfig RecognitionVersion,
        Func<IReadOnlyList<string>> RecLabel,
        String PreHeatImagePath
    )
    {
        /// <summary>
        /// The default warm-up map is also used for inference verification and speed testing. Models from other versions such as V4, V5, etc. have been moved into the plugin (see Section 17 of Docs/design/plugin-system.md).
        /// </summary>
        public static string TestImagePath = Global.Absolute(@"Assets\Model\PaddleOCR\test_pp_ocr.png");

        private static readonly Func<BgiOnnxModel, IReadOnlyList<string>> DefaultRecLabelFunc =
            recModel =>
            {
                const string modelConfigFileName = "inference.yml";
                var configFilePath = Path.Combine(
                    Path.GetDirectoryName(recModel.ModalPath) ??
                    throw new InvalidOperationException("Cannot get model directory"),
                    modelConfigFileName);

                if (!File.Exists(configFilePath))
                    throw new FileNotFoundException(
                        $"PaddleOCR config file {modelConfigFileName} not found: {configFilePath}");

                using var reader = new StreamReader(configFilePath);
                var parser = new Parser(reader);

                // Traverse YAML to find PostProcess:character_dict
                while (parser.MoveNext())
                {
                    if (parser.Current is not YamlDotNet.Core.Events.Scalar { Value: "PostProcess" }) continue;
                    parser.MoveNext(); // Should be MappingStart
                    while (parser.MoveNext())
                    {
                        if (parser.Current is not YamlDotNet.Core.Events.Scalar { Value: "character_dict" }) continue;
                        parser.MoveNext(); // Should be SequenceStart
                        var result = new List<string>();
                        while (parser.MoveNext())
                        {
                            switch (parser.Current)
                            {
                                case SequenceEnd:
                                    return result;
                                case YamlDotNet.Core.Events.Scalar charScalar:
                                    result.Add(charScalar.Value);
                                    break;
                            }
                        }
                    }
                }

                throw new InvalidOperationException("character_dict not found in PostProcess section of YAML.");
            };


        /// <summary>
        /// Combined detection and recognition models. The dictionary reads inference.yml in the same directory as the recognition model by default, and the preheating map defaults to <see cref="TestImagePath"/>.
        /// Plugins use it to combine models from their own directories.
        /// </summary>
        public static PaddleOcrModelType Create(
            BgiOnnxModel detectionModel,
            OcrVersionConfig detectionVersion,
            BgiOnnxModel recognitionModel,
            OcrVersionConfig recognitionVersion,
            String? preHeatImagePath = null,
            Func<IReadOnlyList<string>>? recLabel = null
        )
        {
            return new PaddleOcrModelType(
                detectionModel,
                detectionVersion,
                recognitionModel,
                recognitionVersion,
                recLabel ?? (() => DefaultRecLabelFunc(recognitionModel)),
                preHeatImagePath ?? TestImagePath);
        }

        internal (IOcrDetector Det, IOcrRecognizer Rec) Build(BgiOnnxSessionFactory onnxFactory)
        {
            var detection = new Det(DetectionModel, DetectionVersion, onnxFactory);
            try { return (detection, new Rec(RecognitionModel, RecLabel(), RecognitionVersion, onnxFactory)); }
            catch { detection.Dispose(); throw; }
        }

        /// <summary>
        /// PP-OCRv6 model combination built into the main program.
        /// </summary>
        public static readonly PaddleOcrModelType V6 = Create(
            BgiOnnxModel.PaddleOcrDetV6,
            OcrVersionConfig.PpOcrV6,
            BgiOnnxModel.PaddleOcrRecV6,
            OcrVersionConfig.PpOcrV6);

    }

    public PaddleOcrService(BgiOnnxFactory bgiOnnxFactory, PaddleOcrModelType modelType)
        : this(bgiOnnxFactory.ForCurrentRuntime(), modelType)
    {
    }

    /// <summary>
    /// Loads the model with the specified session factory and warms it up. Pluggable implementations (built-in PP-OCRv6 and models in plugins) are created through it.
    /// The inference backend switches routing (ONNX Runtime / ncnn) on a per-purpose basis on the settings page. For routing details, see <see cref="InferenceBackendRouter" />.
    /// </summary>
    /// <param name="bgiOnnxFactory">Bind the session factory for the inference runtime. </param>
    /// <param name="modelType">Detection and recognition model combination. </param>
    /// <param name="logger">Routing and backend assembly log; when DI is not ready, it is null, and the router returns NullLogger. </param>
    public PaddleOcrService(BgiOnnxSessionFactory bgiOnnxFactory, PaddleOcrModelType modelType, ILogger? logger = null)
    {
        var standalone = ResolveStandaloneBackends(modelType, logger);
        var (det, rec, backendName) = standalone ?? WithName(ModelBackends(bgiOnnxFactory, modelType));
        BackendName = backendName;
        _localDetModel = det;
        _localRecModel = rec;
        Warmup(modelType);
    }

    /// <summary>ONNX route: Det/Rec combination of the model itself. </summary>
    private static (IOcrDetector Det, IOcrRecognizer Rec) ModelBackends(BgiOnnxSessionFactory bgiOnnxFactory,
        PaddleOcrModelType modelType)
        => modelType.Build(bgiOnnxFactory);

    private static (IOcrDetector Det, IOcrRecognizer Rec, string BackendName) WithName(
        (IOcrDetector Det, IOcrRecognizer Rec) backends, string backendName = "ONNX Runtime")
        => (backends.Det, backends.Rec, backendName);

    /// <summary>Backend routing: independent backend (ncnn) assembly result; returns null when ONNX (takes the model's own Build). </summary>
    private static (IOcrDetector Det, IOcrRecognizer Rec, string BackendName)? ResolveStandaloneBackends(
        PaddleOcrModelType modelType, ILogger? logger)
    {
        return ONNX.InferenceBackendRouter.CreateOcrBackends(modelType,
            logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
    }

    /// <summary>Preheat once after loading (shared by all construction paths). </summary>
    private void Warmup(PaddleOcrModelType modelType)
    {
        try
        {
            using var preHeatImageMat = Bv.ImRead(modelType.PreHeatImagePath) ??
                                        throw new FileNotFoundException($"Preheating picture not found: {modelType.PreHeatImagePath}");
            var preHeatResult = RunAll(preHeatImageMat, 1);
            Debug.WriteLine(
                $"PaddleOcrService warm-up completed, using models: {modelType.DetectionModel.Name} and {modelType.RecognitionModel.Name}, result: {preHeatResult.Text}");
        }
        catch
        {
            _localDetModel.Dispose();
            _localRecModel.Dispose();
            throw;
        }
    }

    /// <summary>Inject any backend combination (ONNX Runtime or ncnn). The backend ownership is transferred to this instance and released together with Dispose. </summary>
    internal PaddleOcrService((IOcrDetector Det, IOcrRecognizer Rec) backends, PaddleOcrModelType modelType,
        string backendName = "ONNX Runtime")
    {
        BackendName = backendName;
        _localDetModel = backends.Det;
        _localRecModel = backends.Rec;
        Warmup(modelType);
    }

    /// <summary>
    ///     It is recommended to input three-channel BGR mat. Although four-channel and single-channel are also compatible, three-channel is the fastest.
    /// </summary>
    public string Ocr(Mat mat)
    {
        return OcrResult(mat).Text;
    }

    /// <summary>
    ///     It is recommended to input three-channel BGR mat. Although four-channel and single-channel are also compatible, three-channel is the fastest.
    /// </summary>
    public OcrResult OcrResult(Mat mat)
    {
        lock (_inferenceLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (mat.Channels() == 4)
            {
                using var mat3 = mat.CvtColor(ColorConversionCodes.BGRA2BGR);
                return _OcrResult(mat3);
        }

        return _OcrResult(mat);
        }
    }

    /// <summary>
    ///     It is recommended to input three-channel BGR mat. Although four-channel and single-channel are also compatible, three-channel is the fastest.
    /// </summary>
    public string OcrWithoutDetector(Mat mat)
    {
        var startTime = Stopwatch.GetTimestamp();
        var str = OcrResultWithoutDetector(mat).Text;
        var time = Stopwatch.GetElapsedTime(startTime);
        // Debug.WriteLine($"PaddleOcrWithoutDetector took {time.TotalMilliseconds}ms result: {str}");
        return str;
    }

    /// <summary>
    ///     Without going through the detection model, identify a cropped single-line text image and return the text and confidence.
    ///     It is recommended to input three-channel BGR mat. Although four-channel and single-channel are also compatible, three-channel is the fastest.
    /// </summary>
    public OcrRecognizerResult OcrResultWithoutDetector(Mat mat)
    {
        lock (_inferenceLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _localRecModel.Run(mat);
        }
    }

    /// <summary>
    ///     Without going through the detection model, the cropped single-line text images are recognized in batches according to the input order, and the confidence of each line is retained.
    ///     The entire batch is completed in the same lock and shares the same inference lock with other identifications.
    /// </summary>
    public OcrRecognizerResult[] OcrResultLinesWithoutDetector(Mat[] lines)
    {
        lock (_inferenceLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _localRecModel.Run(lines);
        }
    }

    private OcrResult _OcrResult(Mat mat)
    {
        var startTime = Stopwatch.GetTimestamp();
        var result = RunAll(mat);
        var time = Stopwatch.GetElapsedTime(startTime);
        // Debug.WriteLine($"PaddleOcr took {time.TotalMilliseconds}ms and resulted: {result.Text}");
        return result;
    }

    /// <summary>
    ///     It is recommended to input three-channel BGR mat. Although four-channel and single-channel are also compatible, three-channel is the fastest.
    /// </summary>
    private OcrResult RunAll(Mat src, int recognizeBatchSize = 0)
    {
        var boxes = SortBoxes(_localDetModel.RunBoxes(src));
        List<Mat> mats = new(boxes.Length);
        try
        {
            foreach (var box in boxes)
            {
                mats.Add(GetRotateCropImage(src, box.Points));
            }

            return new OcrResult(_localRecModel.Run(mats.ToArray(), recognizeBatchSize)
                .Select((result, i) => new OcrResultRegion(boxes[i].Rect, result.Text, result.Score))
                .Where(region => region.Score >= DropScore)
                .ToArray());
        }
        finally
        {
            foreach (var mat in mats) mat.Dispose();
        }
    }

    /// <summary>
    ///     Perform perspective cropping on the detection frame according to PaddleOCR's official get_rotate_crop_image method.
    /// </summary>
    /// <param name="src">Original image. </param>
    /// <param name="points">Arrange the four vertices according to the upper left, upper right, lower right, and lower left. </param>
    /// <returns>The text image after perspective transformation. </returns>
    private static Mat GetRotateCropImage(Mat src, Point2f[] points)
    {
        if (points.Length != 4)
        {
            throw new ArgumentException("OCR detection box must contain exactly four points.", nameof(points));
        }

        var cropWidth = (int)Math.Max(GetDistance(points[0], points[1]), GetDistance(points[2], points[3]));
        var cropHeight = (int)Math.Max(GetDistance(points[0], points[3]), GetDistance(points[1], points[2]));
        if (cropWidth <= 0 || cropHeight <= 0)
        {
            throw new InvalidOperationException($"Invalid OCR crop size: {cropWidth}x{cropHeight}");
        }

        Point2f[] destinationPoints =
        [
            new(0, 0),
            new(cropWidth, 0),
            new(cropWidth, cropHeight),
            new(0, cropHeight)
        ];
        using var transform = Cv2.GetPerspectiveTransform(points, destinationPoints);
        var cropped = new Mat();
        try
        {
            Cv2.WarpPerspective(src, cropped, transform, new Size(cropWidth, cropHeight),
                InterpolationFlags.Cubic, BorderTypes.Replicate);

            if (cropped.Height * 1.0 / cropped.Width >= 1.5)
            {
                Cv2.Rotate(cropped, cropped, RotateFlags.Rotate90Counterclockwise);
            }

            return cropped;
        }
        catch
        {
            cropped.Dispose();
            throw;
        }
    }

    private static double GetDistance(Point2f first, Point2f second)
    {
        var deltaX = first.X - second.X;
        var deltaY = first.Y - second.Y;
        return Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
    }

    private static PaddleOcrDetectionBox[] SortBoxes(PaddleOcrDetectionBox[] source)
    {
        var boxes = source
            .OrderBy(box => box.Points[0].Y)
            .ThenBy(box => box.Points[0].X)
            .ToArray();

        for (var i = 0; i < boxes.Length - 1; i++)
        {
            for (var j = i; j >= 0; j--)
            {
                if (Math.Abs(boxes[j + 1].Points[0].Y - boxes[j].Points[0].Y) < 10
                    && boxes[j + 1].Points[0].X < boxes[j].Points[0].X)
                {
                    (boxes[j], boxes[j + 1]) = (boxes[j + 1], boxes[j]);
                }
                else
                {
                    break;
                }
            }
        }

        return boxes;
    }

    public void Dispose()
    {
        lock (_inferenceLock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _localDetModel.Dispose(); }
            finally { _localRecModel.Dispose(); }
        }
    }

    /// <summary>
    /// Return(DetConfigName, RecConfigName)
    /// </summary>
    public (string, string) GetConfigName
    {
        get
        {
            return (this._localDetModel.GetConfigName, this._localRecModel.GetConfigName);
        }
    }
}
