using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Compunet.YoloSharp;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using SixLabors.ImageSharp.PixelFormats;
using Image = SixLabors.ImageSharp.Image;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public sealed record InferenceBenchmarkProgress(string Scene, int Completed, int Total);
public sealed record InferenceBenchmarkResult(string Scene, string Execution, IReadOnlyList<double> Milliseconds)
{
    public double Average => Milliseconds.Average();
    public double Minimum => Milliseconds.Min();
    public double Maximum => Milliseconds.Max();
    public string SamplesText => "Time taken each time (ms):" + string.Join(" / ", Milliseconds.Select(t => t.ToString("F1")));
}

/// <summary>Separate user-facing reasons for failure from raw technical information for log troubleshooting. </summary>
internal sealed class InferenceValidationException(
    string scene, string userReason, string technicalDetails, Exception? innerException = null)
    : InvalidOperationException(technicalDetails, innerException)
{
    public string Scene { get; } = scene;
    public string UserReason { get; } = userReason;
}

public interface IInferenceModelDiagnostics
{
    bool HasDomainTreeImage { get; }
    Task ValidateTreeAsync(BgiOnnxSessionFactory factory, CancellationToken token);
    Task ValidateOcrAsync(BgiOnnxSessionFactory factory, CancellationToken token);
    Task PreheatOcrAsync();
    Task<InferenceBenchmarkResult> BenchmarkAsync(InferenceBenchmarkScene scene, BgiOnnxSessionFactory factory,
        IProgress<InferenceBenchmarkProgress>? progress, CancellationToken token);
}

public sealed class InferenceModelDiagnostics(
    OcrFactory ocr, IInferenceBenchmarkLeaseProvider leases, ILogger<InferenceModelDiagnostics> logger)
    : IInferenceModelDiagnostics, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _warmupLock = new();
    private Task? _warmupTask;
    public bool HasDomainTreeImage => InferenceTestImages.HasDomainTreeImage;

    public Task PreheatOcrAsync()
    {
        lock (_warmupLock)
            return _warmupTask ??= Task.Run(async () =>
            {
                await _gate.WaitAsync(_lifetime.Token);
                try
                {
                    _lifetime.Token.ThrowIfCancellationRequested();
                    // When calling for the first time, create an instance according to the selected OCR model. The instance has been preheated once when it is created.
                    var service = ocr.PaddleOcr;
                    using var image = new Mat(PaddleOcrService.PaddleOcrModelType.TestImagePath);
                    if (image.Empty()) throw new InvalidDataException("The OCR warm-up image cannot be read.");
                    Debug.WriteLine("PaddleOcr warm-up results:" + service.Ocr(image));
                }
                finally { _gate.Release(); }
            }, _lifetime.Token);
    }

    public async Task ValidateTreeAsync(BgiOnnxSessionFactory factory, CancellationToken token)
    {
        if (!HasDomainTreeImage) throw new FileNotFoundException("Test pictures of ancient trees are to be provided.", InferenceTestImages.DomainTreePath);
        await ValidateAsync(factory, "Ancient tree detection", validationToken =>
        {
            using var image = Image.Load<Rgb24>(InferenceTestImages.DomainTreePath);
            using var predictor = factory.CreateYoloPredictor(BgiOnnxModel.BgiTree);
            _ = predictor.Predictor.Detect(image);
            logger.LogInformation("[ONNX] Complete reasoning for ancient tree detection has been performed");
        }, token);
    }

    public Task ValidateOcrAsync(BgiOnnxSessionFactory factory, CancellationToken token)
        => ValidateAsync(factory, "OCR", validationToken =>
        {
            using var image = new Mat(PaddleOcrService.PaddleOcrModelType.TestImagePath);
            if (image.Empty()) throw new InvalidDataException("OCR verification image cannot be read.");
            // Create an independent instance according to the currently selected OCR model without affecting the global OCR
            var service = ocr.CreateDetached(factory.ForOcrValidation());
            using var disposable = service as IDisposable;
            validationToken.ThrowIfCancellationRequested();
            _ = service.Ocr(image);
            logger.LogInformation("[ONNX]OCR verification complete inference performed");
        }, token);

    /// <summary>Verify that the selected provider can create a session and complete a real inference; no longer parse performance records to determine the execution position of a single operator. </summary>
    private async Task ValidateAsync(BgiOnnxSessionFactory factory, string scene,
        Action<CancellationToken> inference, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        await _gate.WaitAsync(linked.Token);
        try
        {
            await Task.Run(() =>
            {
                linked.Token.ThrowIfCancellationRequested();
                try
                {
                    inference(linked.Token);
                    linked.Token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException) { throw; }
                catch (InferenceValidationException) { throw; }
                catch (Exception e)
                {
                    throw CreateRuntimeFailure(scene, factory.Runtime, e);
                }
            }, linked.Token);
        }
        finally { _gate.Release(); }
    }

    internal static InferenceValidationException CreateRuntimeFailure(string scene, ResolvedInferenceRuntime runtime,
        Exception exception)
    {
        var cause = exception.GetBaseException();
        var message = cause.Message;
        var missingDependencies = OnnxRuntimePackageCatalog.MissingDependencyFiles(runtime.Engine, runtime.RuntimeDirectory);
        string reason;
        if (missingDependencies.Length > 0 &&
            (cause is DllNotFoundException || message.Contains("LoadLibrary", StringComparison.OrdinalIgnoreCase)
                                                || message.Contains("The specified module could not be found", StringComparison.OrdinalIgnoreCase)))
            reason = OnnxRuntimePackageCatalog.DescribeMissingDependencies(runtime.Engine, missingDependencies);
        else if (cause is DllNotFoundException || message.Contains("LoadLibrary", StringComparison.OrdinalIgnoreCase)
                                                    || message.Contains("The specified module could not be found", StringComparison.OrdinalIgnoreCase))
            reason = "The runtime library or supporting dependencies cannot be loaded. Please re-detect and complete the dependencies in the hardware acceleration settings.";
        else if (cause is BadImageFormatException)
            reason = "The runtime library file is incompatible with the current system. Please download the inference engine again.";
        else if (cause is FileNotFoundException fileNotFound)
            reason = $"Required verification file '{Path.GetFileName(fileNotFound.FileName) ?? "unknown file"}' does not exist.";
        else if (cause is OutOfMemoryException || message.Contains("out of memory", StringComparison.OrdinalIgnoreCase))
            reason = "There is insufficient memory or video memory while running the model.";
        else if (message.Contains("device", StringComparison.OrdinalIgnoreCase)
                 && (message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                     || message.Contains("unavailable", StringComparison.OrdinalIgnoreCase)))
            reason = "The saved inference device is currently unavailable, please select a device again.";
        else
            reason = $"An error occurred while loading or running the {scene} model, detailed errors have been logged to the hardware acceleration settings and logs.";

        var technicalDetails = $"{scene}Verification exception: {message}";
        if (missingDependencies.Length > 0)
            technicalDetails += $"\r\nRuntime library directory: {runtime.RuntimeDirectory}\r\nMissing dependencies: {string.Join('、', missingDependencies)}";
        return new InferenceValidationException(scene, reason, technicalDetails, exception);
    }

    public async Task<InferenceBenchmarkResult> BenchmarkAsync(InferenceBenchmarkScene scene, BgiOnnxSessionFactory factory,
        IProgress<InferenceBenchmarkProgress>? progress, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        if (scene == InferenceBenchmarkScene.DomainTree && !HasDomainTreeImage) throw new FileNotFoundException("Test pictures of ancient trees are to be provided.");
        using var lease = await Task.Run(leases.Acquire, linked.Token);
        await _gate.WaitAsync(linked.Token);
        try
        {
            // Measured in the background of the main program, the cancellation can be responded to and the session released only after a single native call is completed.
            return await Task.Run(() =>
            {
                if (scene == InferenceBenchmarkScene.Ocr)
                {
                    using var image = new Mat(PaddleOcrService.PaddleOcrModelType.TestImagePath);
                    if (image.Empty()) throw new InvalidDataException("OCR test image cannot be read.");
                    // Speed ​​measurement and business share the same link: the backend of the global singleton has been routed according to the current model when it was constructed.
                    // When the independent backend (ncnn) takes effect, the lazy-loaded global singleton must be reused - rebuilding ncnn means fully reprogramming the shader;
                    // You must not dispose this singleton: it belongs to the business path, and Dispose will also destroy the sessions used by all tasks.
                    // Create an independent instance when using ONNX and bind the inference runtime to be verified.
                    if (ocr.PaddleOcr is PaddleOcrService { BackendName: not "ONNX Runtime" } standalone)
                    {
                        var (detName, recName) = standalone.GetConfigName;
                        return Measure("OCR", $"{standalone.BackendName} · {detName}/{recName}(same session as business)",
                            () => _ = standalone.Ocr(image), progress, linked.Token);
                    }

                    var service = ocr.CreateDetached(factory);
                    using var disposable = service as IDisposable;
                    return Measure("OCR", $"{factory.Runtime.OcrDescription} · {ocr.ActiveModelName}",
                        () => _ = service.Ocr(image), progress, linked.Token);
                }
                using var treeImage = Image.Load<Rgb24>(InferenceTestImages.DomainTreePath);
                using var predictor = factory.CreateYoloPredictor(BgiOnnxModel.BgiTree);
                // The speed measurement should be consistent with the business: when the backend switch is in effect, Detect goes to the corresponding backend, otherwise the measured numbers are the ONNX engine numbers.
                var treeExecution = predictor.IsBackendDetection
                    ? predictor.BackendConfigName
                    : factory.Runtime.Description;
                return Measure("Ancient tree detection", treeExecution,
                    () => _ = predictor.Detect(treeImage), progress, linked.Token);
            }, linked.Token);
        }
        finally { _gate.Release(); }
    }

    public static InferenceBenchmarkResult Measure(string scene, string execution, Action inference,
        IProgress<InferenceBenchmarkProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        progress?.Report(new(scene + "preheat", 0, 10));
        inference();
        var times = new double[10];
        for (var i = 0; i < times.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var start = Stopwatch.GetTimestamp();
            inference();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            progress?.Report(new(scene, i + 1, times.Length));
        }
        token.ThrowIfCancellationRequested();
        return new(scene, execution, times);
    }

    public async Task StopAsync()
    {
        _lifetime.Cancel();
        Task? warmup;
        lock (_warmupLock) warmup = _warmupTask;
        if (warmup != null)
        {
            try { await warmup; }
            catch (OperationCanceledException) { }
            catch (Exception) { /* The warm-up error has been reported by the caller; exit must still wait for resources to be released. */ }
        }
        await _gate.WaitAsync();
        _gate.Release();
    }

    public void Dispose() { _lifetime.Dispose(); _gate.Dispose(); }
}
