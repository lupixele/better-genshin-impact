using System;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Startup preparation for ncnn backend: only correct out-of-bounds values ​​and align shim defaults as needed, without resetting user switches.
///     Independent from <see cref="ONNX.InferenceRuntimeService" />, ncnn's startup details no longer invade the ONNX runtime service.
/// </summary>
public static class NcnnStartup
{
    /// <summary>
    ///     Read the currently effective ncnn configuration; return null when the host environment (such as unit testing) has not initialized the global configuration.
    ///     The ncnn offload for OCR/YOLO is handled as closed, keeping ONNX-only paths available.
    /// </summary>
    public static NcnnConfig? TryGetActiveConfig()
        => ONNX.InferenceBackendRouter.TryGetConfig()?.Ncnn;

    /// <summary>
    ///     Standardize ncnn configuration (enum out-of-bounds fallback, tuning parameter null value filling and Normalize writeback).
    ///     Returns a user-readable problem prompt (an empty string indicates passing), which is merged and displayed by the startup process; only prompts and does not repair the switch.
    /// </summary>
    public static string Prepare(NcnnConfig config)
    {
        // When the tuning parameters are left empty by scripts and other paths, they will be filled with default values.
        config.DetTuning ??= NcnnTuningSettings.CreateDefault();
        config.RecTuning ??= NcnnTuningSettings.CreateDefault();
        config.YoloTuning ??= NcnnTuningSettings.CreateDefault();
        // Only verify the runtime and read the true default value of the shim if you actually use ncnn:
        // Built-in constants and ncnn version drift can change shader selection (bf16 packed directly causes Vulkan to crash on some devices).
        var fallbackMessage = "";
        if (config.UseOcr || config.UseYolo)
        {
            var problem = ValidateRuntime();
            if (problem.Length > 0)
            {
                // Only prompt, do not modify the user switch: let the user enter the settings page to modify it by themselves (turn off ncnn or complete the product).
                fallbackMessage = problem;
            }
            else
            {
                try
                {
                    var shimDefaults = NcnnTuningSettings.FromNetOptions(
                        NcnnShim.QueryDefaultOptions(), config.DetTuning.Threads);
                    config.DetTuning.AlignWithDefaults(shimDefaults);
                    config.RecTuning.AlignWithDefaults(shimDefaults);
                    config.YoloTuning.AlignWithDefaults(shimDefaults);
                }
                catch (Exception)
                {
                    // The failure of default value alignment only affects the correction of built-in constants, but does not affect the correctness of reasoning and can be ignored.
                }
            }
        }
        var normalized = NcnnBackendSettings.FromConfig(config);
        config.ComputeMode = normalized.ComputeMode;
        config.GpuIndex = normalized.GpuIndex;
        config.DetTuning = normalized.Det;
        config.RecTuning = normalized.Rec;
        config.YoloTuning = normalized.Yolo;
        return fallbackMessage;
    }

    /// <summary>
    ///     Verify whether the ncnn runtime library is available; if there is a problem, an error will be returned that can be directly displayed to the user. An empty string indicates passing.
    ///     Here we only check but not repair: ncnn switches and model products are determined by the user on the settings page.
    /// </summary>
    public static string ValidateRuntime()
    {
        if (!NcnnShim.IsSupported())
            return NcnnShim.ShimMissingOrOutdatedText + "。\r\n\r\n"
                   + "The runtime is deployed with the build by the NuGet package BetterGI.NcnnShim;"
                   + "请在“硬件加速设置的 ncnn 卡片中”关闭 OCR / YOLO 的 ncnn 开关，或更新该包。";
        return "";
    }
}
