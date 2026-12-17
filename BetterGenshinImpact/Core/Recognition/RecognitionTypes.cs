namespace BetterGenshinImpact.Core.Recognition;

public enum RecognitionTypes
{
    None,
    TemplateMatch, // template matching
    ColorMatch, // color matching
    OcrMatch, // Text recognition and matching
    Ocr, // text recognition only
    ColorRangeAndOcr, // Extract the specified color and perform text recognition
    Detect
}
