using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OCR;

/// <summary>
///     OCR service is also a pluggable "OCR model": the built-in implementation is PP-OCRv6, and plug-ins can provide other models.
///     The user switches in the "OCR Configuration" on the settings page (the "Function Selection" on the plug-in page displays the same selection).
///     Real-time triggers and tasks will be called at the same time, and the implementation must be thread-safe. The implemented constructor loads the model and the instance is released at the end of the ongoing call after being toggled.
/// </summary>
[Pluggable("ocr", "OCR model", Description = "Model used to identify game interface text.")]
public interface IOcrService
{
    public string Ocr(Mat mat);

    public string OcrWithoutDetector(Mat mat);

    /// <summary>
    ///     Without text detection, identify a cropped single-line text image and return the text and confidence.
    ///     The caller retains ownership of the image.
    /// </summary>
    public OcrRecognizerResult OcrResultWithoutDetector(Mat mat);

    /// <summary>
    ///     Without text detection, multiple cropped single-line text images are identified in batches in the order of input, and the text and confidence of each line are returned.
    ///     Inference is done once for the entire batch, and the caller retains ownership of the images.
    /// </summary>
    public OcrRecognizerResult[] OcrResultLinesWithoutDetector(Mat[] lines);

    public OcrResult OcrResult(Mat mat);
}
