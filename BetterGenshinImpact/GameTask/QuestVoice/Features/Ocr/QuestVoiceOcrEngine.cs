using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;

/// <summary>
/// OCR used by automatic dubbing: Directly call BetterGI global OCR service (<see cref="OcrFactory.PaddleOcr"/>) for non-detection line-by-line recognition.
/// The model follows "Settings → OCR Configuration → OCR Model", the inference device follows "Hardware Acceleration" and "OCR uses CPU";
/// Without creating another model instance, the new model will be used for the next recognition after the global settings are changed.
/// </summary>
public sealed class QuestVoiceOcrEngine : IOcrEngine, IDisposable
{
    /// <summary>Serialize this round of identification and let the release wait for the end of identification in transit. </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>Global OCR factory; the current instance is taken for each recognition, and the new instance is automatically used after switching models. </summary>
    private readonly OcrFactory _ocr;
    /// <summary>Global inference runtime is only used to diagnose the actual device. </summary>
    private readonly InferenceRuntimeService _runtime;
    /// <summary>The low-overhead phase count of this round. </summary>
    private readonly QuestVoiceMetrics _metrics;
    /// <summary> First mark it as closed and then empty it in transit. </summary>
    private int _disposed;

    /// <summary>Injects the global OCR factory and inference runtime; this class does not own their lifecycles. </summary>
    public QuestVoiceOcrEngine(OcrFactory ocr, InferenceRuntimeService runtime, QuestVoiceMetrics? metrics = null)
    {
        _ocr = ocr;
        _runtime = runtime;
        _metrics = metrics ?? new();
    }

    /// <summary>Batch identify all lines of the same frame in the input order, and the inference is completed at one time; the confidence is the average of the maximum probability of each output character. </summary>
    public async Task<(IReadOnlyList<OcrText> Texts, OcrModelInfo Model)> RecognizeAsync(
        IReadOnlyList<Mat> lines, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = Stopwatch.GetTimestamp();
                OcrText[] texts;
                try
                {
                    texts = Recognize(lines.ToArray()).Select(result => new OcrText(result.Text, result.Score)).ToArray();
                }
                catch (Exception exception) when (exception is not (OperationCanceledException or OcrException))
                {
                    throw new OcrException(OcrErrorCode.Inference, "Global OCR recognition failed:" + exception.Message, exception);
                }
                // Includes time waiting for global inference lock: Global OCR is shared by multiple functions.
                finally { _metrics.Record(QuestVoiceMetric.NativeRun, Stopwatch.GetTimestamp() - start); }
                cancellationToken.ThrowIfCancellationRequested();
                return ((IReadOnlyList<OcrText>)texts, Describe());
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { _metrics.Record(QuestVoiceMetric.Cancelled); throw; }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Use current global OCR recognition. Global OCR is now a pluggable proxy, and switching models will no longer throw ObjectDisposedException;
    /// Try again only as a guarantee.
    /// </summary>
    private OcrRecognizerResult[] Recognize(Mat[] lines)
    {
        try { return Service().OcrResultLinesWithoutDetector(lines); }
        catch (ObjectDisposedException) { return Service().OcrResultLinesWithoutDetector(lines); }
    }

    /// <summary>Get the global OCR instance; the model is loaded by the global factory when used for the first time, and when it fails, it is converted into a model initialization error. </summary>
    private IOcrService Service()
    {
        try { return _ocr.PaddleOcr; }
        catch (Exception exception)
        {
            throw new OcrException(OcrErrorCode.ModelInitialization, "Global OCR initialization failed:" + exception.Message, exception);
        }
    }

    /// <summary>Diagnostics displays the current global OCR recognition model and inference device. </summary>
    private OcrModelInfo Describe() => new(_ocr.ActiveModelName, _runtime.Current.OcrDescription);

    /// <summary>Repeated release has no side effects; it only waits for the end of this round of in-transit recognition and does not release global OCR. </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _gate.Wait();
        _gate.Release();
        // Purely managed SemaphoreSlim is not released: Queued WaitAsync must wake up and observe the close flag.
    }
}
