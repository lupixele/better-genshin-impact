namespace BetterGenshinImpact.Core.Recognition.OCR.Engine.data;

/// <summary>
///     Three parameters of standard normalization
/// </summary>
public record OcrNormalizeImage(float Scale, float[] Mean, float[] Std);