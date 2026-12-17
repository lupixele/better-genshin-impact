// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using OpenCvSharp;
using SkiaSharp;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>Crop the name and text lines according to the selected layout, and output the three-channel image to the global OCR. </summary>
public sealed class ImagePreprocessor
{
    /// <summary>Decode the same frame in the background and crop the layout area; the returned Mat is released by the caller. </summary>
    internal Task<(int Width, int Height, IReadOnlyList<PixelRect> Bounds, IReadOnlyList<Mat> Lines)> PrepareAsync(
        ReadOnlyMemory<byte> bytes, SceneProfile profile, CancellationToken cancellationToken, SpeakerInkPolicy? speakerInk = null) =>
        Task.Run(() => Prepare(bytes, profile, cancellationToken, speakerInk), cancellationToken);

    /// <summary>Crop the selected area; the background of the name area can be removed according to the golden ink strategy given in the scene. </summary>
    private static (int, int, IReadOnlyList<PixelRect>, IReadOnlyList<Mat>) Prepare(ReadOnlyMemory<byte> bytes,
        SceneProfile profile, CancellationToken token, SpeakerInkPolicy? speakerInk)
    {
        using var stream = SKData.CreateCopy(bytes.Span);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Bmp))
            throw new OcrException(OcrErrorCode.Image, "The image cannot be decoded or the format is not supported.");
        if (codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 80_000_000)
            throw new OcrException(OcrErrorCode.Image, "Image size is invalid or exceeds 80 million pixels.");
        using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new OcrException(OcrErrorCode.Image, "Image data is incomplete.");
        var bounds = profile.Regions.Select(r=>Scale(r.Bounds,profile.Width,profile.Height,bitmap.Width,bitmap.Height)).ToArray();
        var lines = new List<Mat>();
        try
        {
            for (var index = 0; index < bounds.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var rectangle = bounds[index];
                using var crop = new SKBitmap();
                if (!bitmap.ExtractSubset(crop,new SKRectI(rectangle.Left,rectangle.Top,rectangle.Right,rectangle.Bottom)))
                    throw new OcrException(OcrErrorCode.Image,"Unable to crop layout area.");
                using var foreground = speakerInk is not null && profile.Regions[index].Kind == OcrRegionKind.Speaker
                    ? IsolateSpeaker(crop, speakerInk, token) : null;
                lines.Add(ToMat(foreground ?? crop));
            }
            return (bitmap.Width,bitmap.Height,bounds,lines);
        }
        catch
        {
            foreach (var line in lines) line.Dispose();
            throw;
        }
    }

    /// <summary> Only the designated golden name ink is retained to reduce background interference on name recognition. </summary>
    private static SKBitmap IsolateSpeaker(SKBitmap crop, SpeakerInkPolicy policy, CancellationToken token)
    {
        var range = new SceneColorRange(policy.MinRed, policy.MinGreen, policy.MinBlue, policy.MaxBlue,
            policy.MinRedGreen, policy.MinGreenBlue, policy.MinRedBlue, policy.MaxSpread);
        var foreground = new SKBitmap(crop.Width, crop.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            for (var y = 0; y < crop.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (var x = 0; x < crop.Width; x++)
                    foreground.SetPixel(x, y, ScenePixelAnalysis.IsColor(crop.GetPixel(x, y), range) ? SKColors.Black : SKColors.White);
            }
            return foreground;
        }
        catch { foreground.Dispose(); throw; }
    }

    /// <summary> Scale the identified area to the reference resolution and check for legal boundaries. </summary>
    public static PixelRect Scale(PixelRect box,int referenceWidth,int referenceHeight,int width,int height)
    {
        if (referenceWidth <= 0 || referenceHeight <= 0 || width <= 0 || height <= 0 || box.Left < 0 || box.Top < 0
            || box.Right > referenceWidth || box.Bottom > referenceHeight || box.Left >= box.Right || box.Top >= box.Bottom)
            throw new OcrException(OcrErrorCode.Template,"Unable to scale illegal areas.");
        return new((int)Math.Floor((double)box.Left*width/referenceWidth),(int)Math.Floor((double)box.Top*height/referenceHeight),
            (int)Math.Ceiling((double)box.Right*width/referenceWidth),(int)Math.Ceiling((double)box.Bottom*height/referenceHeight));
    }

    /// <summary>Copy the BGRA bitmap (which can be a child area of ​​the parent image) into an independent BGR Mat. </summary>
    public static Mat ToMat(SKBitmap bitmap)
    {
        if (bitmap.Width <= 0 || bitmap.Height <= 0)
            throw new OcrException(OcrErrorCode.Image, "The area is empty.");
        using var bgra = Mat.FromPixelData(bitmap.Height, bitmap.Width, MatType.CV_8UC4, bitmap.GetPixels(), bitmap.RowBytes);
        return bgra.CvtColor(ColorConversionCodes.BGRA2BGR);
    }
}
