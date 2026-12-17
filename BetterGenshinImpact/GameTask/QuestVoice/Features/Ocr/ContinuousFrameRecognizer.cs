using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>Bind the OCR threshold of this round to the recognition boundary of the frame session; preprocessing, reasoning and acceptance are still completed by ImageOcrService. </summary>
public sealed class ContinuousFrameRecognizer(ImageOcrService images, AppSettings settings) : IContinuousFrameRecognizer
{
    /// <summary>Perform recognition under unchecked and configured constraints. </summary>
    public Task<ImageOcrResult> RecognizeAsync(ContinuousFrameSnapshot frame, ContinuousFrameInspection inspection,
        CancellationToken cancellationToken) => images.RecognizeFrameAsync(frame, inspection,
            settings.Ocr ?? new OcrSettings(), cancellationToken);
}
