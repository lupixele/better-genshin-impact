using System;

namespace BetterGenshinImpact.Core.Config;

/// <summary>The global inference backend selected by the user on the settings page; the actual effect is determined by the per-purpose switch of each backend in order to retain the single coverage capability. </summary>
public enum InferenceBackend
{
    Onnx = 0,
    Ncnn = 1
}

/// <summary>ncnn’s computing backend: Vulkan graphics acceleration or ncnn native CPU inference. </summary>
public enum NcnnComputeMode
{
    Vulkan = 0,
    Cpu = 1
}

/// <summary>
///     A snapshot of the effective parameters of the ncnn backend for transparent transmission during draft comparison and assembly of the setting page.
///     <see cref="UseOcr" /> / <see cref="UseYolo" /> is a per-purpose switch,
///     <see cref="Det" /> / <see cref="Rec" /> / <see cref="Yolo" /> are three completely independent sets of tuning parameters.
///     The global backend intent is carried by <see cref="HardwareAccelerationConfig.PreferredBackend" /> and is no longer carried with the ncnn parameter.
/// </summary>
public sealed record NcnnBackendSettings(
    bool UseOcr, bool UseYolo,
    NcnnComputeMode ComputeMode, int GpuIndex,
    NcnnTuningSettings Det, NcnnTuningSettings Rec, NcnnTuningSettings Yolo)
{
    public const int MaxGpuIndex = 7;

    public bool IsValid => GpuIndex is >= 0 and <= MaxGpuIndex
        && Det.IsThreadsValid() && Det.IsGpuThreadsValid()
        && Rec.IsThreadsValid() && Rec.IsGpuThreadsValid()
        && Yolo.IsThreadsValid() && Yolo.IsGpuThreadsValid();

    /// <summary>The gpuIndex passed to the shim in CPU mode: shim turns off Vulkan calculations with a negative value. </summary>
    public int EffectiveGpuIndex => ComputeMode == NcnnComputeMode.Cpu ? -1 : GpuIndex;

    /// <summary>Only compares stable signatures for changes and does not participate in fingerprint verification. </summary>
    public string SignatureSuffix =>
        $"|ncnn|{UseOcr}|{UseYolo}|{ComputeMode}|{GpuIndex}|det{Det.SignatureSuffix}|rec{Rec.SignatureSuffix}|yolo{Yolo.SignatureSuffix}";

    /// <summary>Return to deep copy and correct out-of-bounds values ​​to prevent draft objects from sharing references with saved configurations. </summary>
    public NcnnBackendSettings Normalize() => new(UseOcr, UseYolo, ComputeMode,
        Math.Clamp(GpuIndex, 0, MaxGpuIndex),
        Det.NormalizedCopy(), Rec.NormalizedCopy(), Yolo.NormalizedCopy());

    public static NcnnBackendSettings FromConfig(NcnnConfig config) => new NcnnBackendSettings(
        config.UseOcr, config.UseYolo,
        config.ComputeMode, config.GpuIndex,
        config.DetTuning ?? NcnnTuningSettings.CreateDefault(),
        config.RecTuning ?? NcnnTuningSettings.CreateDefault(),
        config.YoloTuning ?? NcnnTuningSettings.CreateDefault()).Normalize();

    public bool Equals(NcnnBackendSettings? other) => other != null && SignatureSuffix == other.SignatureSuffix;

    public override int GetHashCode() => SignatureSuffix.GetHashCode(StringComparison.Ordinal);
}

internal static class NcnnTuningValidationExtensions
{
    public static bool IsThreadsValid(this NcnnTuningSettings tuning)
        => tuning.Threads is >= 1 and <= NcnnTuningSettings.MaxThreads;

    public static bool IsGpuThreadsValid(this NcnnTuningSettings tuning)
        => tuning.GpuThreads is >= 1 and <= NcnnTuningSettings.MaxThreads;
}
