using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public sealed record RuntimeInstallation(InferenceInstallationState State, string Directory, string Description);
public sealed record RuntimeDownloadPackage(string Name, Uri Url, long DownloadBytes, long InstalledBytes,
    string? Hash, string HashAlgorithm, string? NugetId = null);
public sealed record RuntimeDownloadProgress(string Message, long Received, long Total)
{
    public double Percentage => Total > 0 ? Math.Clamp(100d * Received / Total, 0, 100) : 0;
}

/// <summary>Fixed runtime library dependency list, CUDA/TRT directory, installation status and search path are completely independent. </summary>
public static class OnnxRuntimePackageCatalog
{
    public const string TensorRtUrl = "https://developer.download.nvidia.com/compute/machine-learning/tensorrt/10.8.0/zip/TensorRT-10.8.0.43.Windows.win10.cuda-12.8.zip";

    public static string EngineDirectory(string pluginsDirectory, InferenceDeviceType engine) => Path.Combine(pluginsDirectory, engine.ToString());

    // Each engine uses only one fixed directory, and the DLL can be directly identified after the user manually copies it.
    public static string RuntimeDirectory(string pluginsDirectory, InferenceDeviceType engine)
        => EngineDirectory(pluginsDirectory, engine);

    public static string[] ProviderFiles(InferenceDeviceType engine) => engine switch
    {
        InferenceDeviceType.CUDA => ["onnxruntime.dll", "onnxruntime_providers_shared.dll", "onnxruntime_providers_cuda.dll"],
        // ORT's TensorRT provider obtains GPU infrastructure through the CUDA provider bridge; only the DLL is deployed here and CUDA EP is not added to the session.
        InferenceDeviceType.TensorRT => ["onnxruntime.dll", "onnxruntime_providers_shared.dll", "onnxruntime_providers_cuda.dll", "onnxruntime_providers_tensorrt.dll"],
        InferenceDeviceType.OpenVINO => ["onnxruntime.dll", "onnxruntime_providers_shared.dll", "onnxruntime_providers_openvino.dll", "openvino.dll", "openvino_c.dll", "tbb12.dll", "openvino_intel_cpu_plugin.dll"],
        InferenceDeviceType.DirectML => ["onnxruntime.dll", "DirectML.dll"],
        _ => []
    };

    public static string[] DependencyFiles(InferenceDeviceType engine) => engine switch
    {
        InferenceDeviceType.CUDA => ["cudart64_12.dll", "cublas64_12.dll", "cublasLt64_12.dll", "cufft64_11.dll", "curand64_10.dll", "cudnn64_9.dll", "cudnn_ops64_9.dll", "cudnn_cnn64_9.dll", "cudnn_adv64_9.dll", "cudnn_graph64_9.dll", "cudnn_heuristic64_9.dll", "cudnn_engines_precompiled64_9.dll", "cudnn_engines_runtime_compiled64_9.dll", "nvrtc64_120_0.dll", "nvrtc-builtins64_128.dll"],
        // The TensorRT directory independently carries all native dependencies of the CUDA provider bridge; the execution provider chain is still only TensorRT + CPU.
        InferenceDeviceType.TensorRT => ["cudart64_12.dll", "cublas64_12.dll", "cublasLt64_12.dll", "cufft64_11.dll", "curand64_10.dll", "cudnn64_9.dll", "cudnn_ops64_9.dll", "cudnn_cnn64_9.dll", "cudnn_adv64_9.dll", "cudnn_graph64_9.dll", "cudnn_heuristic64_9.dll", "cudnn_engines_precompiled64_9.dll", "cudnn_engines_runtime_compiled64_9.dll", "nvrtc64_120_0.dll", "nvrtc-builtins64_128.dll", "nvinfer_10.dll", "nvinfer_plugin_10.dll", "nvonnxparser_10.dll", "nvinfer_builder_resource_10.dll"],
        _ => []
    };

    public static string[] MissingDependencyFiles(InferenceDeviceType engine, string directory)
        => Array.FindAll(DependencyFiles(engine), file => !File.Exists(Path.Combine(directory, file)));

    public static string DescribeMissingDependencies(InferenceDeviceType engine, IReadOnlyCollection<string> missing)
    {
        var components = new List<string>();
        if (missing.Any(file => file.StartsWith("cudart", StringComparison.OrdinalIgnoreCase))) components.Add("CUDA Runtime");
        if (missing.Any(file => file.StartsWith("cublas", StringComparison.OrdinalIgnoreCase))) components.Add("cuBLAS");
        if (missing.Any(file => file.StartsWith("cudnn", StringComparison.OrdinalIgnoreCase))) components.Add("cuDNN");
        if (missing.Any(file => file.StartsWith("nvrtc", StringComparison.OrdinalIgnoreCase))) components.Add("CUDA NVRTC");
        if (missing.Any(file => file.StartsWith("cufft", StringComparison.OrdinalIgnoreCase))) components.Add("cuFFT");
        if (missing.Any(file => file.StartsWith("curand", StringComparison.OrdinalIgnoreCase))) components.Add("cuRAND");
        if (missing.Any(file => file.StartsWith("nvinfer", StringComparison.OrdinalIgnoreCase)
                                || file.StartsWith("nvonnxparser", StringComparison.OrdinalIgnoreCase))) components.Add("TensorRT");
        if (components.Count == 0) components.AddRange(missing);
        return $"{engine} is missing the {string.Join('、', components.Distinct(StringComparer.OrdinalIgnoreCase))} required to run. Please click 'Complete Dependencies' in the hardware acceleration settings and reapply.";
    }

    public static RuntimeInstallation Inspect(string baseDirectory, InferenceDeviceType engine)
    {
        if (engine == InferenceDeviceType.Cpu) return new(InferenceInstallationState.Installed, baseDirectory, "Built-in, no download required");
        var plugins = Path.Combine(baseDirectory, "Plugins", "OnnxRuntime");
        var directory = RuntimeDirectory(plugins, engine);
        if (engine == InferenceDeviceType.DirectML && !File.Exists(Path.Combine(directory, "onnxruntime.dll"))) directory = baseDirectory;
        foreach (var file in ProviderFiles(engine))
            if (!File.Exists(Path.Combine(directory, file))) return new(InferenceInstallationState.Missing, directory, $"DLL not installed: missing {file}");
        var missing = MissingDependencyFiles(engine, directory);
        return missing.Length == 0
            ? new(InferenceInstallationState.Installed, directory, "The DLL has been installed and needs to be confirmed through model verification to be available.")
            : new(InferenceInstallationState.MissingDependencies, directory, $"Incomplete dependencies: {string.Join('、', missing)}");
    }
}
