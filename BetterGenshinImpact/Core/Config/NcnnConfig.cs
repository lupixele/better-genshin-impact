using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     Independent persistence configuration of ncnn backend: per-purpose switches, calculation mode and three sets of tuning parameters.
///     <para>
///         Independently held without tiling into <see cref="HardwareAccelerationConfig" />:
///         When the ONNX side configuration structure is damaged and is reset as a whole, or when a rollback is triggered by switching to a processor with a smaller number of logical cores, the parameters here are not affected.
///         Global backend intents are hosted by <see cref="HardwareAccelerationConfig.PreferredBackend" /> (shared with the ONNX Runtime).
///     </para>
/// </summary>
public partial class NcnnConfig : ObservableObject
{
    /// <summary>
    ///     Whether OCR uses ncnn backend. It is enabled by default when ncnn is selected globally, and can be overridden back to ONNX individually in the settings area.
    ///     After opening, all Det/Rec will go through ncnn, and the ncnn_shim.dll and det_dyn/rec_dyn dynamic models need to be provided in the asset directory;
    ///     When the runtime library or product is unavailable, an error will be reported directly and startup will be prevented, and the selected inference engine will no longer be silently rolled back.
    /// </summary>
    [ObservableProperty]
    private bool _useOcr;

    /// <summary>
    ///     YOLO detects whether to use ncnn backend. It is enabled by default when ncnn is selected globally, and can be overridden back to ONNX individually in the settings area.
    ///     After opening, all registered built-in models must have ncnn products with the same name; if it is missing or fails to be created, an error will be reported directly.
    ///     Please turn off this switch when you need to customize the model.
    /// </summary>
    [ObservableProperty]
    private bool _useYolo;

    /// <summary>ncnn’s computing backend: Vulkan graphics acceleration or ncnn native CPU inference. </summary>
    [ObservableProperty]
    private NcnnComputeMode _computeMode = NcnnComputeMode.Vulkan;

    /// <summary>The Vulkan device index used by ncnn. 0 represents the first Vulkan device (usually a discrete graphics card). </summary>
    [ObservableProperty]
    private int _gpuIndex;

    /// <summary>NCNN tuning parameters for OCR text detection. </summary>
    [ObservableProperty]
    private NcnnTuningSettings _detTuning = NcnnTuningSettings.CreateDefault();

    /// <summary>NCNN tuning parameters for OCR text recognition. </summary>
    [ObservableProperty]
    private NcnnTuningSettings _recTuning = NcnnTuningSettings.CreateDefault();

    /// <summary>ncnn tuning parameters for YOLO detection/classification. </summary>
    [ObservableProperty]
    private NcnnTuningSettings _yoloTuning = NcnnTuningSettings.CreateDefault();

    partial void OnComputeModeChanged(NcnnComputeMode value)
    {
        if (!Enum.IsDefined(value)) ComputeMode = NcnnComputeMode.Vulkan;
    }

    /// <summary>Put the draft of the settings page (Normalize into a deep copy when writing) to the persistent object; subsequent modifications to the draft will not affect the saved configuration. </summary>
    public void ApplySettings(NcnnBackendSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Normalize();
        UseOcr = normalized.UseOcr;
        UseYolo = normalized.UseYolo;
        ComputeMode = normalized.ComputeMode;
        GpuIndex = normalized.GpuIndex;
        DetTuning = normalized.Det;
        RecTuning = normalized.Rec;
        YoloTuning = normalized.Yolo;
    }
}
