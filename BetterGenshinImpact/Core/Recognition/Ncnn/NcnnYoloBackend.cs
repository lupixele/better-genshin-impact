using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Compunet.YoloSharp.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     ncnn backend assembly entry for YOLO detection model (Vulkan graphics card or CPU inference).
///     Model product convention: The Ncnn subdirectory in the same directory as ONNX is placed with the same name .param/.bin (pnnx fixed shape conversion),
///     For example Assets\Model\World\Ncnn\bgi_world.param/bin.
///     After the switch is turned on, if the product is missing or fails to be created, <see cref="NcnnUnavailableException" /> will be thrown directly, and it will no longer silently fall back to YoloSharp.
/// </summary>
internal static class NcnnYoloBackend
{
    /// <summary>
    ///     Register support for ncnn's built-in models. After turning on "YOLO using ncnn", the missing products of these models are misconfigurations and must be reported explicitly;
    ///     Other models (script-customized onnx) are never promised to have ncnn products. When there is a lack of products, ONNX Runtime is the normal path.
    /// </summary>
    private static readonly HashSet<BgiOnnxModel> RegisteredModels =
    [
        BgiOnnxModel.BgiWorld,
        BgiOnnxModel.BgiFish,
        BgiOnnxModel.BgiMine,
        BgiOnnxModel.BgiTree,
        BgiOnnxModel.BgiQClassify,
        BgiOnnxModel.BgiAvatarSide,
        BgiOnnxModel.BgiEClassify
    ];

    /// <summary>Whether the model is a built-in model registered to support ncnn; unregistered models (script customization) always use ONNX. </summary>
    public static bool IsRegistered(BgiOnnxModel model) => RegisteredModels.Contains(model);

    /// <summary>Has been reported for ncnn-enabled models: the predictor is rebuilt for each battle, and the enabled log is only reported once for each model. </summary>
    private static readonly HashSet<string> LoggedActivations = new();

    public static IYoloPredictorBackend Create(BgiOnnxModel model, ILogger logger, NcnnBackendSettings settings)
    {
        var gpuIndex = settings.EffectiveGpuIndex;
        var numThreads = settings.Yolo.Threads;
        var stem = Path.GetFileNameWithoutExtension(model.ModalPath);
        var ncnnDir = NcnnModelPaths.YoloModelDirectory(model);
        var paramPath = Path.Combine(ncnnDir, stem + ".param");
        var modelPath = Path.Combine(ncnnDir, stem + ".bin");
        if (!File.Exists(paramPath) || !File.Exists(modelPath))
            throw new NcnnUnavailableException(
                $"[YOLO] {model.Name}There is no ncnn product:{paramPath} / {modelPath}；"
                + "Please turn off 'YOLO uses ncnn' in the settings page or complete the pnnx conversion product.");

        if (!NcnnShim.IsSupported())
            throw new NcnnUnavailableException("[YOLO] " + NcnnShim.ShimMissingOrOutdatedText + "。");

        try
        {
            var (names, width, height, isClassifier) = YoloOnnxMetadata.GetOrRead(model.ModalPath);
            IYoloPredictorBackend predictor =
                new NcnnYoloPredictor(new NcnnShim(), paramPath, modelPath, names, width, height,
                    tuning: settings.Yolo, gpuIndex: gpuIndex, isClassifier: isClassifier);
            var deviceText = gpuIndex >= 0 ? $"Vulkan Device #{gpuIndex}" : $"CPU ({numThreads} thread)";
            lock (LoggedActivations)
            {
                if (LoggedActivations.Add(model.Name))
                    logger.LogInformation("[YOLO] {Model} Using ncnn {Device} backend ({Config}), model directory {Dir}",
                        model.Name, deviceText, predictor.ConfigName, ncnnDir);
            }

            return predictor;
        }
        catch (Exception e)
        {
            logger.LogError(e, "[YOLO] ncnn backend creation failed, {Model}", model.Name);
            throw new NcnnUnavailableException($"[YOLO] {model.Name}The ncnn backend creation fails:{e.Message}");
        }
    }
}
