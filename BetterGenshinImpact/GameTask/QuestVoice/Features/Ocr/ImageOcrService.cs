// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using SkiaSharp;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>Crop the same frame according to the layout selected by scene recognition, and hand it over to the OCR engine to recognize and accept the name and text with confidence. </summary>
public sealed class ImageOcrService(ImagePreprocessor images, IOcrEngine engine, QuestVoiceMetrics? metrics = null)
{
    /// <summary>Recognize dialogue using the submitted encoded frame and a layout selected from the same frame. </summary>
    public async Task<ImageOcrResult> RecognizeFrameAsync(ContinuousFrameSnapshot frame,
        ContinuousFrameInspection inspection, OcrSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var started = DateTimeOffset.UtcNow;
        if (inspection.Selection.Decision.Kind != SceneDecisionKind.Selected || inspection.Selection.Profile is not { } profile)
            throw new OcrException(OcrErrorCode.Configuration, "Continuous frames do not have a recognized layout selected.");
        if (!StringComparer.Ordinal.Equals(inspection.Source.Sha256, frame.Sha256))
            throw new OcrException(OcrErrorCode.Image, "The observation source of consecutive frames is inconsistent with the recognition snapshot.");
        var bytes = frame.Bytes;
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var data = SKData.CreateCopy(bytes.Span);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Bmp))
                throw new OcrException(OcrErrorCode.Image, "The image cannot be decoded or the format is not supported.");
            if (codec.Info.Width <= 0 || codec.Info.Height <= 0 || (long)codec.Info.Width * codec.Info.Height > 80_000_000
                || inspection.Source.Width != codec.Info.Width || inspection.Source.Height != codec.Info.Height)
                throw new OcrException(OcrErrorCode.Image, "The observed size of consecutive frames is inconsistent with the recognition snapshot or exceeds the upper limit.");
        }, cancellationToken).ConfigureAwait(false);

        // Preprocessing, inference and confidence acceptance are all based on the same frame data.
        var preprocessingStart = Stopwatch.GetTimestamp();
        var prepared = await images.PrepareAsync(bytes, profile, cancellationToken, inspection.Selection.SpeakerInk).ConfigureAwait(false);
        metrics?.Record(QuestVoiceMetric.Preprocess, Stopwatch.GetTimestamp() - preprocessingStart);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var recognized = await engine.RecognizeAsync(prepared.Lines, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var regions = OcrResultAssembler.Accept(profile.Regions.Select((region, index) =>
                new OcrRegionResult(region, prepared.Bounds[index], recognized.Texts[index].Text, "", recognized.Texts[index].Confidence, OcrRejectionReason.None)),
                settings.NameConfidence, settings.DialogueConfidence);
            return new(prepared.Width, prepared.Height, profile, regions, OcrResultAssembler.Speaker(regions),
                OcrResultAssembler.Dialogue(regions), recognized.Model, started, DateTimeOffset.UtcNow);
        }
        finally
        {
            foreach (var line in prepared.Lines) line.Dispose();
        }
    }
}
