using System;
using System.Linq;
using System.Text.Json.Serialization;
using BetterGenshinImpact.Core.Recognition.ONNX;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
[JsonConverter(typeof(HardwareAccelerationConfigJsonConverter))]
public partial class HardwareAccelerationConfig : ObservableObject
{
    // In the absence of a new structure identifier, old parameters are not migrated and the CPU default settings are used by the startup preparation process.
    [ObservableProperty] private int _formatVersion;
    [ObservableProperty] private InferenceEngineSettings _cpu = new() { DeviceId = "CPU" };
    [ObservableProperty] private PaddleOcrCpuConfig _paddleOcrCpu = new();
    [ObservableProperty] private InferenceEngineSettings _directML = new();
    [ObservableProperty] private InferenceEngineSettings _openVINO = new();
    [ObservableProperty] private InferenceEngineSettings _cuda = new();
    [ObservableProperty] private InferenceEngineSettings _tensorRT = new();
    [ObservableProperty] private InferenceValidationState _validationState;
    [ObservableProperty] private string _verifiedSignature = "";
    // Historical success records are only used for setting page display and cannot replace the verification signature of the current device and parameters.
    [ObservableProperty] private InferenceDeviceType[] _validatedEngines = [];
    [ObservableProperty] private InferenceDeviceType? _lastFailedEngine;
    [ObservableProperty] private string _lastValidationError = "";

    public InferenceEngineSettings GetEngineSettings(InferenceDeviceType engine) => engine switch
    {
        InferenceDeviceType.Cpu => Cpu,
        InferenceDeviceType.DirectML => DirectML,
        InferenceDeviceType.OpenVINO => OpenVINO,
        InferenceDeviceType.CUDA => Cuda,
        InferenceDeviceType.TensorRT => TensorRT,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };

    public void RecordValidatedEngine(InferenceDeviceType engine)
    {
        if (engine != InferenceDeviceType.Cpu && !ValidatedEngines.Contains(engine))
            ValidatedEngines = [.. ValidatedEngines, engine];
    }

    [JsonIgnore]
    public bool IsExpectedConfiguration => FormatVersion == 1 && Enum.IsDefined(InferenceDevice)
        && Enum.IsDefined(ValidationState) && Cpu != null && DirectML != null && OpenVINO != null
        && Cuda != null && TensorRT != null && Cpu.CpuThreads >= 0
        && Cpu.CpuThreads <= Environment.ProcessorCount
        && !string.IsNullOrWhiteSpace(GetEngineSettings(InferenceDevice).DeviceId);

    /// <summary>Restore full default values ​​when the configuration structure is damaged. Runtime fallback must not call this method. </summary>
    public void ResetToDefaults()
    {
        FormatVersion = 1;
        Cpu = new() { DeviceId = "CPU" };
        PaddleOcrCpu = new();
        DirectML = new(); OpenVINO = new(); Cuda = new(); TensorRT = new();
        InferenceDevice = InferenceDeviceType.Cpu;
        CpuOcr = true;
        ValidationState = InferenceValidationState.None;
        VerifiedSignature = "";
    }

    /// <summary>Only switches the current effective selection to CPU, retaining other engine, OCR and thread settings. </summary>
    public void SwitchToCpu()
    {
        FormatVersion = 1;
        InferenceDevice = InferenceDeviceType.Cpu;
        Cpu.DeviceId = "CPU";
        ValidationState = InferenceValidationState.None;
        VerifiedSignature = "";
    }
    /// <summary>
    /// Reasoning about the equipment used. Default CPU
    /// </summary>
    [ObservableProperty]
    private InferenceDeviceType _inferenceDevice = InferenceDeviceType.Cpu;

    partial void OnInferenceDeviceChanged(InferenceDeviceType value)
    {
        // When scripts or other callers write historical numbers and unknown values, they are also consistent with configuration reading.
        if (!Enum.IsDefined(value)) InferenceDevice = InferenceDeviceType.Cpu;
    }

    /// <summary>
    ///     Whether to force OCR to use CPU inference. Using GPUs for OCR inference can lead to performance degradation in some environments (such as many cases where DirectML inference is used). Enabled by default.
    /// </summary>
    [ObservableProperty]
    private bool _cpuOcr = true;

    /// <summary>
    ///     Global inference backend intent (ONNX Runtime/ncnn). The actual effect is determined by the per-purpose switch of each backend.
    ///     Convenient for single coverage such as "global ONNX + YOLO using ncnn"; see <c>InferenceBackendRouter</c>.
    ///     OpenVINO is the execution provider for ONNX Runtime and is an engine option for <see cref="InferenceDevice" /> and is not included here.
    /// </summary>
    [ObservableProperty]
    private InferenceBackend _preferredBackend = InferenceBackend.Onnx;

    /// <summary>
    ///     Independent configuration of ncnn backend (purpose switch, calculation mode and three sets of tuning).
    ///     Neither structure verification nor overall reset affects this sub-object: the ncnn parameters remain unchanged when the ONNX side configuration is damaged or rolled back.
    /// </summary>
    [ObservableProperty]
    private NcnnConfig _ncnn = new();

    partial void OnPreferredBackendChanged(InferenceBackend value)
    {
        // Fallback to ONNX when scripts or other callers write unknown values, consistent with configuration reads.
        if (!Enum.IsDefined(value)) PreferredBackend = InferenceBackend.Onnx;
    }

    #region 已移除参数的源注释（不读取、不保存，也不参与新推理设置）
    // Force the gpu device to be specified, the default is 0 (use the default device)
    // Append paths, separated by ;. Default is empty.
    // Whether to output the optimized model file to the cache. NOTE: Use on unsupported executors will cause exceptions. Off by default.
    // Forcibly specify the cuda device, the default is 0 (use the default device)
    // Automatically append the cuda path. Under normal circumstances, this is enough. Off by default.
    // Enable TensorRT caching. Enabled by default. If it is not turned on, it will freeze every time you load the model using TensorRT.
    // Embedded engine cache. Embed the engine cache into the model. Enabled by default. Turning it off may improve performance (if not explode).
    // OpenVino device parameters.
    // Enable OpenVINO cache. Off by default.
    #endregion
}
