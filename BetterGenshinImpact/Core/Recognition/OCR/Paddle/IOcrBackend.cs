using System;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OCR.Paddle;

/// <summary>Detection backend abstraction: ONNX (Det) and ncnn (NcnnDet) share the same set of post-processing and call points. </summary>
internal interface IOcrDetector : IDisposable
{
    /// <summary>Detect text box. </summary>
    PaddleOcrDetectionBox[] RunBoxes(Mat src);

    string GetConfigName { get; }
}

/// <summary>Identification backend abstraction: ONNX (Rec, batch) and ncnn (NcnnRec, row-by-row) share a call site. </summary>
internal interface IOcrRecognizer : IDisposable
{
    OcrRecognizerResult[] Run(Mat[] srcs, int batchSize = 0);

    OcrRecognizerResult Run(Mat src);

    string GetConfigName { get; }
}
