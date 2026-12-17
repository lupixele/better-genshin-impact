// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

/// <summary>OcrRegionKind: Genshin Impact automatic dubbing business type. </summary>
public enum OcrRegionKind { Speaker, Dialogue }
/// <summary>OcrRejectionReason: Genshin Impact automatic dubbing business type. </summary>
public enum OcrRejectionReason { None, Empty, LowConfidence }
/// <summary>OcrErrorCode: Genshin Impact automatic dubbing business type. </summary>
public enum OcrErrorCode { Configuration, Image, Template, ModelMissing, ModelInitialization, Inference, NoDialogue, Cancelled }
/// <summary>OcrException: Genshin Impact automatic dubbing business type. </summary>
public sealed class OcrException(OcrErrorCode code, string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Code: Configuration, identity or status value of the current business object. </summary>
    public OcrErrorCode Code { get; } = code;
}
/// <summary>PixelRect: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record PixelRect(int Left, int Top, int Right, int Bottom)
{
    /// <summary>Width: Configuration, identity or status value of the current business object. </summary>
    public int Width => Right - Left;
    /// <summary>Height: The configuration, identity, or status value of the current business object. </summary>
    public int Height => Bottom - Top;
}
/// <summary>The identity and size of the encoded data of the same frame for cross-checking of scene inspection and OCR results. </summary>
public sealed record ImageSourceSnapshot(string Sha256, int Width, int Height);
/// <summary>LayoutRegion: Genshin Impact automatic dubbing business type. </summary>
public sealed record LayoutRegion(string Label, OcrRegionKind Kind, int Order, PixelRect Bounds);
/// <summary>SceneProfile: Genshin Impact automatic dubbing business type. </summary>
public sealed record SceneProfile(int Width, int Height, IReadOnlyList<LayoutRegion> Regions);
/// <summary>OcrText: Genshin Impact automatic dubbing business type. </summary>
public sealed record OcrText(string Text, double Confidence);
/// <summary>OcrRegionResult: Genshin Impact automatic dubbing business type. </summary>
public sealed record OcrRegionResult(LayoutRegion Region, PixelRect ImageBounds, string RawText,
    string AcceptedText, double Confidence, OcrRejectionReason RejectionReason);
/// <summary>The actual OCR model and inference device used, for diagnostic display only. </summary>
public sealed record OcrModelInfo(string Model, string Device);
/// <summary>ImageOcrResult: Genshin Impact automatic dubbing business type. </summary>
public sealed record ImageOcrResult(int ImageWidth, int ImageHeight, SceneProfile Layout,
    IReadOnlyList<OcrRegionResult> Regions, string? Speaker, string Dialogue, OcrModelInfo Model,
    DateTimeOffset StartedAt, DateTimeOffset CompletedAt);

/// <summary>Recognize the OCR boundary of the cropped image line by line; the production implementation directly calls BetterGI global OCR, and the test can be replaced. </summary>
public interface IOcrEngine
{
    /// <summary>Recognize each row of images in the order they were entered; the caller retains ownership of the images. </summary>
    Task<(IReadOnlyList<OcrText> Texts, OcrModelInfo Model)> RecognizeAsync(
        IReadOnlyList<Mat> lines, CancellationToken cancellationToken);
}
