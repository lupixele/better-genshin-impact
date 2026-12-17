using System;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
///     Inference backend routing: Parse the "global backend intent + each backend per purpose switch" on the settings page into the actual backend of OCR / YOLO.
///     Parsing rules (deterministic, interpretable):
///     1. Per-use switch (<c>Ncnn.UseOcr</c> / <c>Ncnn.UseYolo</c>) is the only criterion - turning it off means falling back to ONNX Runtime;
///     2. ncnn also needs "registration model + product with the same name" to be available (OCR fixed PP-OCRv6 dynamic model);
///     3. Global intent (<see cref="HardwareAccelerationConfig.PreferredBackend" />) only describes the selection direction of the settings page.
///        Does not change the parsing results: global ONNX, but when the user individually turns on YOLO's ncnn switch, YOLO still uses ncnn.
///     OpenVINO is the execution provider for ONNX Runtime (<see cref="InferenceDeviceType.OpenVINO" />),
///     The engine selection takes effect at the session configuration layer and does not participate in this routing.
///     If the backend creation fails, it will be thrown (NcnnUnavailableException) according to the agreement of each backend, and will not fall back silently at this layer——
///     The startup verification has blocked the incomplete runtime library first.
/// </summary>
public static class InferenceBackendRouter
{
    /// <summary>The actual backend for OCR. </summary>
    public enum OcrBackend
    {
        Onnx,
        Ncnn
    }

    /// <summary>The actual effective backend of YOLO. </summary>
    public enum YoloBackend
    {
        Onnx,
        Ncnn
    }

    /// <summary>
    ///     Read the current hardware acceleration configuration (single reading entry for global configuration, ncnn's Startup also passes here);
    ///     Return null when the hosting environment (such as a unit test) has not initialized the global configuration and all routes are processed as ONNX, keeping ONNX-only paths available.
    /// </summary>
    public static HardwareAccelerationConfig? TryGetConfig()
    {
        try
        {
            return Service.ConfigService.Config?.HardwareAccelerationConfig;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Resolve the actual effective backend of OCR (no session is created, shared by diagnostic display and assembly). </summary>
    public static OcrBackend ResolveOcr(PaddleOcrService.PaddleOcrModelType modelType)
    {
        var config = TryGetConfig();
        return config != null && config.Ncnn.UseOcr && HasNcnnOcrArtifacts(modelType)
            ? OcrBackend.Ncnn
            : OcrBackend.Onnx;
    }

    /// <summary>Resolve the actual effective backend of YOLO (without creating any session). </summary>
    public static YoloBackend ResolveYolo(BgiOnnxModel model)
    {
        var config = TryGetConfig();
        return config != null && config.Ncnn.UseYolo && NcnnYoloBackend.IsRegistered(model)
            ? YoloBackend.Ncnn
            : YoloBackend.Onnx;
    }

    /// <summary>
    ///     Assemble the OCR backend combination (Det + Rec + backend name). Returns null when ONNX is used, and the caller will build the model itself.
    ///     If the backend creation fails, it will be thrown as agreed and will not be silently rolled back by this layer.
    /// </summary>
    internal static (IOcrDetector Det, IOcrRecognizer Rec, string BackendName)? CreateOcrBackends(
        PaddleOcrService.PaddleOcrModelType modelType, ILogger logger)
    {
        var config = TryGetConfig();
        if (config == null || ResolveOcr(modelType) != OcrBackend.Ncnn) return null;
        var (det, rec) = NcnnOcrBackend.Create(logger, modelType, NcnnBackendSettings.FromConfig(config.Ncnn));
        return (det, rec, "ncnn");
    }

    /// <summary>
    ///     Assemble the YOLO backend; when ONNX (or the model is not registered) returns null, the caller uses YoloSharp.
    ///     If the backend creation fails, it will be thrown as agreed and will not be silently rolled back by this layer.
    /// </summary>
    internal static IYoloPredictorBackend? CreateYoloBackend(BgiOnnxModel model, ILogger logger)
    {
        var config = TryGetConfig();
        if (config == null || ResolveYolo(model) != YoloBackend.Ncnn) return null;
        return NcnnYoloBackend.Create(model, logger, NcnnBackendSettings.FromConfig(config.Ncnn));
    }

    /// <summary>ncnn OCR only supports built-in PP-OCRv6 (det_dyn/rec_dyn is a V6 exclusive product); the plug-in model falls back to ONNX. </summary>
    private static bool HasNcnnOcrArtifacts(PaddleOcrService.PaddleOcrModelType modelType)
        => ReferenceEquals(modelType.DetectionModel, BgiOnnxModel.PaddleOcrDetV6)
           && ReferenceEquals(modelType.RecognitionModel, BgiOnnxModel.PaddleOcrRecV6);
}
