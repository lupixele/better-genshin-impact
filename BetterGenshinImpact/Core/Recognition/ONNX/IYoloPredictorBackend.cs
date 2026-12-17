using System;
using Compunet.YoloSharp.Data;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
///     Image predictor backend abstraction that replaces the YoloSharp (ORT) direct push path, currently implemented as ncnn (NcnnYoloPredictor).
///     Implementers must serialize Detect / Classify themselves (callers may come in from multiple threads).
///     Consistent with OCR side IOcrDetector / IOcrRecognizer internal: backend selection is an assembly detail and does not enter the public API.
/// </summary>
internal interface IYoloPredictorBackend : IDisposable
{
    /// <summary> Whether it is a classification model (output category score); otherwise, it is a detection model (output bounding box). </summary>
    bool IsClassifier { get; }

    /// <summary>The descriptive name of the backend and model (for log and diagnostic display). </summary>
    string ConfigName { get; }

    YoloResult<Detection> Detect(Image<Rgb24> image);

    YoloResult<Classification> Classify(Image<Rgb24> image);
}
