using System;
using System.IO;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Assembly entry of ncnn OCR backend: load shim, dynamic shape model (det_dyn / rec_dyn) and homology dictionary from the asset directory.
///     When the switch is turned on, Det/Rec will all go to ncnn; if the product is missing or fails to be created, throw <see cref="NcnnUnavailableException" /> directly.
///     The startup process will prompt you uniformly, and you will no longer be able to switch to ONNX silently.
/// </summary>
internal static class NcnnOcrBackend
{
    public static (IOcrDetector Det, IOcrRecognizer Rec) Create(ILogger logger, PaddleOcrService.PaddleOcrModelType modelType,
        NcnnBackendSettings settings)
    {
        var modelDir = NcnnModelPaths.OcrModelDirectory;
        RequireShim();

        NcnnDet? det = null;
        NcnnRec? rec = null;
        try
        {
            // The ncnn product is fixed to PpOcrV6: the dictionary/normalization parameters must take the configuration of V6 itself,
            // The OCR model selection cannot follow the interface (the V4/V5 dictionary and V6 model class number are different and the overall misalignment will occur).
            // The routing layer has ensured that the plug-in model will not enter this path (see InferenceBackendRouter.HasNcnnOcrArtifacts).
            var v6 = modelType == PaddleOcrService.PaddleOcrModelType.V6
                ? modelType
                : PaddleOcrService.PaddleOcrModelType.V6;
            var labels = v6.RecLabel();
            var gpuIndex = settings.EffectiveGpuIndex;
            // det / rec share the same shim instance (library handle is cached in-process, export binding is only done once)
            INcnnShim shim = new NcnnShim();
            det = new NcnnDet(shim, modelDir, v6.DetectionVersion, settings.Det, gpuIndex);
            rec = new NcnnRec(shim, modelDir, labels, settings.Rec, gpuIndex);
            logger.LogInformation(
                "[OCR] ncnn 后端已启用（{Det} / {Rec}，固定 PpOcrV6，忽略界面的 OCR 模型选择），{Device}，检测 {DetThreads} 线程 / 识别 {RecThreads} 线程，输入模式：动态形状（det_dyn / rec_dyn），模型目录 {Dir}",
                det.GetConfigName, rec.GetConfigName,
                gpuIndex >= 0 ? $"Vulkan Device #{gpuIndex}" : "CPU inference", settings.Det.Threads, settings.Rec.Threads,
                modelDir);
            return (det, rec);
        }
        catch (Exception e)
        {
            det?.Dispose();
            rec?.Dispose();
            logger.LogError(e, "[OCR] ncnn backend creation failed");
            throw new NcnnUnavailableException(
                $"[OCR] ncnn backend creation failed (model directory{modelDir}）：{e.Message}");
        }
    }

    /// <summary>If the runtime library is missing or the version is too old, it must be stopped before creating a session (naked name loading, if missing, a readable error will be thrown here). </summary>
    private static void RequireShim()
    {
        if (!NcnnShim.IsSupported())
            throw new NcnnUnavailableException(
                NcnnShim.ShimMissingOrOutdatedText
                + ". The runtime library is deployed with the build by the NuGet package BetterGI.NcnnShim. Please update the package or temporarily turn off the ncnn switch.");
    }
}
