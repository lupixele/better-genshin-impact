using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public enum InferenceValidationState { None, PendingRestart, Validating }
public enum InferenceInstallationState { Missing, MissingDependencies, Installed }
public enum InferenceBenchmarkScene { Ocr, DomainTree }

public sealed record InferenceDeviceInfo(string Id, string Name, int Index, string ProviderDevice);

/// <summary>The immutable runtime of the device and runtime has been resolved. Each session is bound to an instance when it is created, and subsequent settings changes will not affect existing sessions. </summary>
public sealed record ResolvedInferenceRuntime(
    InferenceDeviceType Engine, InferenceDeviceInfo Device, bool CpuOcr,
    int CpuThreads, bool EnableModelCache, string RuntimeDirectory)
{
    public PaddleOcrCpuOptions PaddleOcrCpu { get; init; } = new();
    public static InferenceDeviceInfo CpuDevice { get; } = new("CPU", "processor", 0, "CPU");
    /// <summary>
    /// The root directory of the TensorRT and OpenVINO compilation cache, which is stored separately from the general file cache.
    /// </summary>
    public static string ModelCacheDirectory => AppPaths.InferenceCache;
    public string Description => $"{(Engine == InferenceDeviceType.Cpu ? "CPU" : Engine.ToString())} · {Device.Name}";
    public string OcrDescription => (CpuOcr ? "CPU (force OCR to use CPU)" : Description)
        + (CpuOcr || Engine == InferenceDeviceType.Cpu ? " · " + PaddleOcrCpu.Describe(CpuThreads) : "");
    public string Fingerprint => InferenceRuntimeFingerprint.Compute(Engine, Device.Id, CpuOcr, CpuThreads,
        EnableModelCache, PaddleOcrCpu);

    private string CacheFingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"engine-cache-v1|{Engine}|{Device.Id}|{OnnxRuntimeLoader.RequiredVersion}|CUDA12.8|cuDNN9.8|TensorRT10.8")));

    public string GetCachePath(BgiOnnxModel model)
        => GetCachePathForModel(model.ModalPath, ModelCacheDirectory);

    public string GetCachePathForModel(string modelPath, string cacheDirectory)
    {
        // The normal engine/timing cache no longer references _ctx.onnx; model changes or device changes cannot reuse the old cache.
        using var stream = File.OpenRead(modelPath);
        var modelHash = Convert.ToHexString(SHA256.HashData(stream));
        // Merge and shorten directory fingerprints to prevent the engine's own long file names from superimposing super long paths under Windows.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CacheFingerprint + modelHash)))[..16];
        return Path.Combine(cacheDirectory, Engine.ToString(), key);
    }

    public static ResolvedInferenceRuntime Resolve(HardwareAccelerationConfig config,
        InferenceDeviceInfo device, string runtimeDirectory)
    {
        var engine = config.InferenceDevice;
        return new(engine, device, config.CpuOcr, config.Cpu.CpuThreads,
            engine is InferenceDeviceType.OpenVINO or InferenceDeviceType.TensorRT
            && config.GetEngineSettings(engine).EnableModelCache,
            runtimeDirectory) { PaddleOcrCpu = config.PaddleOcrCpu.ToOptions() };
    }

    public static ResolvedInferenceRuntime Cpu(int threads = 0, PaddleOcrCpuOptions? paddleOcrCpu = null,
        string runtimeDirectory = "") => new(InferenceDeviceType.Cpu, CpuDevice, true, threads, false,
        runtimeDirectory) { PaddleOcrCpu = paddleOcrCpu ?? new() };
}

/// <summary>Only describes configuration fingerprints that affect verification results and does not require the construction of a complete, parsed runtime. </summary>
public static class InferenceRuntimeFingerprint
{
    public static string Compute(HardwareAccelerationConfig config, InferenceDeviceType engine)
    {
        var settings = config.GetEngineSettings(engine);
        var enableModelCache = engine is InferenceDeviceType.OpenVINO or InferenceDeviceType.TensorRT
                               && settings.EnableModelCache;
        return Compute(engine, settings.DeviceId, config.CpuOcr, config.Cpu.CpuThreads, enableModelCache,
            config.PaddleOcrCpu.ToOptions());
    }

    public static string Compute(InferenceDeviceType engine, string deviceId, bool cpuOcr, int cpuThreads,
        bool enableModelCache, PaddleOcrCpuOptions paddleOcrCpu)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{engine}|{deviceId}|{cpuOcr}|{cpuThreads}|{enableModelCache}|{OnnxRuntimeLoader.RequiredVersion}{paddleOcrCpu.SignatureSuffix}")));
}

public static class InferenceTestImages
{
    // Use actual machine screenshots of petrified ancient trees in the secret realm for common use in runtime verification and settings page speed testing.
    public const string DomainTreeRelativePath = @"Assets\Model\Domain\test_petrified_trees.jpg";
    public static string DomainTreePath => Global.Absolute(DomainTreeRelativePath);
    public static bool HasDomainTreeImage => File.Exists(DomainTreePath);
}
