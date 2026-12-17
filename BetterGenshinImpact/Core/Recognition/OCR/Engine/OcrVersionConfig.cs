using BetterGenshinImpact.Core.Recognition.OCR.Engine.data;

namespace BetterGenshinImpact.Core.Recognition.OCR.Engine;

/// <summary>
///     ppocr version configuration
/// </summary>
public readonly record struct OcrVersionConfig(
    string Name,
    OcrImgMode Mode,
    bool ChannelFirst,
    OcrNormalizeImage NormalizeImage,
    OcrShape Shape)
{
    /// The <summary> recognition model has been verified to be compatible with multi-line right-side zero padding; only equal-width input will be merged when not declared. </summary>
    public bool AllowBatchPadding { get; init; }

    // Parameters from https://github.com/PaddlePaddle/PaddleOCR/tree/main/configs/det/PP-OCRv3
    // The parameters of PP-OCRv3, V4, and V5 are the same as V6. The corresponding models are moved into the plug-in and the plug-in defines itself.

    public static OcrVersionConfig PpOcrV6 = new(
        "PP-OCRv6",
        OcrImgMode.BGR,
        false,
        new OcrNormalizeImage(
            1.0f / 255.0f,
            [0.485f, 0.456f, 0.406f],
            [0.229f, 0.224f, 0.225f]
        ), new OcrShape(3, 320, 48)) { AllowBatchPadding = true };
}
