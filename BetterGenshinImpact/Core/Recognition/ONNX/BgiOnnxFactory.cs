using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.ML.OnnxRuntime;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>Creates a session from the current parsed runtime. Current is only read once per call, and existing sessions will not be affected by subsequent rollbacks. </summary>
public sealed class BgiOnnxFactory(ILogger<BgiOnnxFactory> logger, InferenceRuntimeService runtime)
{
    internal BgiOnnxSessionFactory ForCurrentRuntime() => new(logger, runtime.Current);

    internal BgiOnnxSessionFactory ForRuntime(ResolvedInferenceRuntime resolvedRuntime) => new(logger, resolvedRuntime);

    public BgiYoloPredictor CreateYoloPredictor(BgiOnnxModel model)
        => ForCurrentRuntime().CreateYoloPredictor(model);

    public InferenceSession CreateInferenceSession(BgiOnnxModel model, bool ocr = false)
        => ForCurrentRuntime().CreateInferenceSession(model, ocr);

    /// <summary>Create a CPU-only session for a model that explicitly does not participate in hardware acceleration selection. </summary>
    public static InferenceSession CreateCpuOnlyInferenceSession(BgiOnnxModel model,
        Action<SessionOptions>? configure = null)
    {
        using var options = new SessionOptions();
        configure?.Invoke(options);
        options.AppendExecutionProvider_CPU();
        return new InferenceSession(model.ModalPath, options);
    }
}

/// <summary>Binds a session factory to a single resolved runtime. </summary>
public sealed class BgiOnnxSessionFactory
{
    private readonly ILogger<BgiOnnxFactory> _logger;
    private readonly ProviderType[] _providerTypes;
    private readonly ResolvedInferenceRuntime _runtime;

    /// <summary>
    ///     The directory corresponding to the cache model path; the session always loads the original model and no longer uses embedded cache files.
    ///     <br />
    ///     This avoids problems with concurrent loading of models. Common cache directories are segregated by model content, device, and settings.
    /// </summary>
    private readonly ConcurrentDictionary<BgiOnnxModel, string?> _cachedModelPaths = new();


    internal BgiOnnxSessionFactory(ILogger<BgiOnnxFactory> logger, ResolvedInferenceRuntime runtime)
    {
        _logger = logger;
        _runtime = runtime;
        _providerTypes = GetProviderType(runtime.Engine);
    }

    public ResolvedInferenceRuntime Runtime => _runtime;

    // OCR verification uses a separate session and must actually load the selected provider; does not change the CPU settings for business OCR.
    internal BgiOnnxSessionFactory ForOcrValidation()
        => new(_logger, Runtime with { CpuOcr = false });

    public ProviderType[] ProviderTypes => (ProviderType[])_providerTypes.Clone();
    public int DmlDeviceId => Runtime.Device.Index;
    public int CudaDeviceId => Runtime.Device.Index;
    public string OpenVinoDevice => Runtime.Device.ProviderDevice;
    public bool EnableCache => Runtime.EnableModelCache;
    public bool CpuOcr => Runtime.CpuOcr;
    public bool OpenVinoCache => Runtime.EnableModelCache;


    /// <summary>
    ///     Select Provider based on InferenceDeviceType
    /// </summary>
    /// <param name="inferenceDeviceType">InferenceDeviceType</param>
    /// <returns></returns>
    /// <remarks>The historical auto-GPU option has been removed, and unrecognized settings fall back to CPU. </remarks>
    private ProviderType[] GetProviderType(InferenceDeviceType inferenceDeviceType)
    {
        // Regardless the CPU is involved, some calculations are not supported or perform poorly on a pure GPU.
        switch (inferenceDeviceType)
        {
            case InferenceDeviceType.Cpu:
                return [ProviderType.Cpu];
            case InferenceDeviceType.DirectML:
                //If you only use DML without CPU, the performance will be very poor in many scenarios.
                // The performance and stability of DirectML depend on the model and device. It is now independently selected by the user and is not automatically compared with TensorRT and CUDA.
                return [ProviderType.Dml, ProviderType.Cpu];
            case InferenceDeviceType.OpenVINO:
                // OpenVino is Intel’s OpenVINO execution provider
                // At present, it is better than Dml
                // Provider registration is unified in CreateSessionOptions to avoid repeated creation of native option probes.
                return [ProviderType.OpenVino, ProviderType.Cpu];
            case InferenceDeviceType.CUDA:
                // CUDA's effects are model-specific and no longer limited by the low priority of the old automatic selection strategy.
                return [ProviderType.Cuda, ProviderType.Cpu];
            case InferenceDeviceType.TensorRT:
                // TensorRT uses configured device numbers, and performance benefits need to be judged by model and device.
                // TensorRT is registered independently, and the untaken operators are handled by the CPU.
                return [ProviderType.TensorRt, ProviderType.Cpu];
            default:
                _logger.LogWarning("[ONNX] Unable to recognize inference device setting {Device}, fallback to CPU", inferenceDeviceType);
                return [ProviderType.Cpu];
        }
    }

    /// <summary>
    ///     Create a YoloPredictor based on the model
    /// </summary>
    /// <param name="model">Model</param>
    /// <returns>BgiYoloPredictor</returns>
    public BgiYoloPredictor CreateYoloPredictor(BgiOnnxModel model)
    {
        // The backend is routed according to the "per-purpose switch + registered built-in model": script custom models are never guaranteed to have conversion products.
        // Will not enter ncnn; when the global configuration is not initialized (such as unit testing), it will be processed by ONNX.
        // SessionOptions are still created and handed over, and the scripting API remains available.
        var backend = InferenceBackendRouter.CreateYoloBackend(model, _logger);
        var options = CreateSessionOptions(model, EnableCache);
        try
        {
            // The session is created lazily and ownership of the configuration is transferred to the predictor.
            return new BgiYoloPredictor(model, model.ModalPath, options, backend);
        }
        catch
        {
            backend?.Dispose();
            options.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Create an onnx runtime InferenceSession based on the model
    /// </summary>
    /// <param name="model">Model</param>
    /// <param name="ocr">Whether it is a model for OCR, the default is false</param>
    /// <returns>InferenceSession</returns>
    public InferenceSession CreateInferenceSession(BgiOnnxModel model, bool ocr = false)
    {
        _logger.LogDebug("[ONNX]Create inference session, model: {ModelName}", model.Name);
        ProviderType[]? providerTypes = null;
        if (CpuOcr && ocr) providerTypes = [ProviderType.Cpu];

        using var options = CreateSessionOptions(model, EnableCache, providerTypes);
        return new InferenceSession(model.ModalPath, options);
    }

    /// <summary>
    ///     Get normal cache directory (TensorRT/OpenVINO)
    /// </summary>
    /// <param name="model">Model</param>
    /// <param name="forcedProvider">Mandatory providerTypes</param>
    /// <returns>The absolute path of the cache directory, null means that the current provider does not need to be cached</returns>
    private string? GetCached(BgiOnnxModel model, ProviderType[]? forcedProvider = null)
    {
        var providers = forcedProvider ?? ProviderTypes;
        if (!providers.Contains(ProviderType.TensorRt) && !providers.Contains(ProviderType.OpenVino)) return null;
        // Determine whether the file exists: only the directory is cached here, the original model always remains unchanged, and the old _ctx.onnx is not loaded.
        return _cachedModelPaths.GetOrAdd(model, _ => Runtime.GetCachePath(model));
    }

    /// <summary>
    ///     Generate SessionOptions <br /> via model path
    ///     The session always loads the original model, and the cache is only used to speed up the initialization of the native provider.
    /// </summary>
    /// <param name="model">Model path</param>
    /// <param name="genCache">Whether to enable the normal cache of the current engine. </param>
    /// <param name="forcedProvider"> Provider that is forced to be used. If it is empty or null, it is not forced </param>
    /// <returns></returns>
    /// <exception cref="InvalidEnumArgumentException"></exception>
    private SessionOptions CreateSessionOptions(BgiOnnxModel model, bool genCache,
        ProviderType[]? forcedProvider = null)
    {
        var sessionOptions = new SessionOptions();
        try
        {
            var cache = genCache ? GetCached(model, forcedProvider) : null;
            var providers = forcedProvider is { Length: > 0 } ? forcedProvider : ProviderTypes;
            foreach (var type in providers)
            {
                switch (type)
                {
                    case ProviderType.Dml:
                        // The DirectML execution provider does not support using memory mode optimization or parallel execution in onnxruntime. When providing session options during creation of the InferenceSession, these options must be disabled or an error will be returned.
                        sessionOptions.EnableMemoryPattern = false;
                        sessionOptions.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
                        sessionOptions.AppendExecutionProvider_DML(DmlDeviceId);
                        break;
                    case ProviderType.Cpu:
                        ConfigureCpuSessionOptions(sessionOptions, model, providers.Length == 1);
                        sessionOptions.AppendExecutionProvider_CPU();
                        // if (model.Name.Contains("PpOcr") || model.Name.Contains("Yap"))
                        // {
                        //     sessionOptions.IntraOpNumThreads = 2; //Limit the number of parallel threads inside the operator
                        //     sessionOptions.InterOpNumThreads = 1; // Limit the number of parallel threads between operators (sequential execution)
                        // }
                        break;
                    case ProviderType.OpenVino:
                        sessionOptions.AppendExecutionProvider("OpenVINO", GetOpenVinoProviderConfig(cache));
                        sessionOptions.GraphOptimizationLevel = GraphOptimizationLevel.ORT_DISABLE_ALL;
                        break;
                    case ProviderType.TensorRt:
                        using (var options = new OrtTensorRTProviderOptions())
                        {
                            options.UpdateOptions(GetTrtProviderConfig(cache));
                            sessionOptions.AppendExecutionProvider_Tensorrt(options);
                        }
                        break;
                    case ProviderType.Cuda:
                        using (var options = new OrtCUDAProviderOptions())
                        {
                            options.UpdateOptions(GetCudaProviderConfig());
                            sessionOptions.AppendExecutionProvider_CUDA(options);
                        }
                        break;
                    default:
                        throw new InvalidEnumArgumentException("Invalid inference device");
                }
            }
            return sessionOptions;
        }
        catch
        {
            // Failure to initialize the target provider must be reported upward, and cannot be skipped and then used to pretend that the verification is successful using the CPU.
            sessionOptions.Dispose();
            throw;
        }
    }

    internal void ConfigureCpuSessionOptions(SessionOptions sessionOptions, BgiOnnxModel model, bool cpuOnly)
    {
        var isPaddleOcr = model.Name.StartsWith("PpOcrDet", StringComparison.Ordinal)
                          || model.Name.StartsWith("PpOcrRec", StringComparison.Ordinal);
        // "ONNX Runtime automatic scheduling" needs to skip the number of general CPU threads; 0 in the new SessionOptions is the ORT native default value.
        if (!cpuOnly || !isPaddleOcr || Runtime.PaddleOcrCpu.Mode != PaddleOcrCpuMode.RuntimeAuto)
            sessionOptions.IntraOpNumThreads = Runtime.CpuThreads;
        ConfigurePaddleOcrCpu(sessionOptions, model, cpuOnly);
    }

    /// <summary>Only covers PPOCR CPU-only sessions; GPU sessions still use global settings for CPU backing and other models. </summary>
    internal void ConfigurePaddleOcrCpu(SessionOptions sessionOptions, BgiOnnxModel model, bool cpuOnly)
    {
        if (!cpuOnly) return;
        var detection = model.Name.StartsWith("PpOcrDet", StringComparison.Ordinal);
        if (!detection && !model.Name.StartsWith("PpOcrRec", StringComparison.Ordinal)) return;
        if (Runtime.PaddleOcrCpu.Mode == PaddleOcrCpuMode.RuntimeAuto)
        {
            _logger.LogDebug("[ONNX]OCR CPU thread strategy, model {Model}, automatically scheduled using ONNX Runtime", model.Name);
            return;
        }
        var options = Runtime.PaddleOcrCpu.Resolve(detection);
        if (options == null) return;
        sessionOptions.IntraOpNumThreads = options.IntraOpThreads;
        sessionOptions.InterOpNumThreads = options.InterOpThreads;
        sessionOptions.ExecutionMode = options.ParallelExecution ? ExecutionMode.ORT_PARALLEL : ExecutionMode.ORT_SEQUENTIAL;
        sessionOptions.AddSessionConfigEntry("session.intra_op.allow_spinning", options.AllowSpinning ? "1" : "0");
        sessionOptions.AddSessionConfigEntry("session.inter_op.allow_spinning", options.AllowSpinning ? "1" : "0");
        _logger.LogDebug("[ONNX] OCR CPU thread strategy, model {Model}, intra-operator thread {IntraOp}, inter-operator thread {InterOp}, parallelism {Parallel}, spin {Spinning}",
            model.Name, options.IntraOpThreads, options.InterOpThreads, options.ParallelExecution, options.AllowSpinning);
    }

    /// <summary>
    ///     Get the configuration of TensorRT
    /// </summary>
    /// <param name="cacheFolder">Cache generated directory</param>
    /// <returns>trt configuration</returns>
    private Dictionary<string, string> GetTrtProviderConfig(string? cacheFolder)
    {
        var result = new Dictionary<string, string> { ["device_id"] = CudaDeviceId.ToString() };
        if (cacheFolder is null)
        {
            // Do not use cache directory
            return result;
        }
        // Create the directory if it does not exist. Use normal engine/timing caching and do not export or embed optimization models.
        var engine = Path.Combine(cacheFolder, "trt");
        var timing = Path.Combine(cacheFolder, "trt_timing");
        Directory.CreateDirectory(engine);
        Directory.CreateDirectory(timing);
        result["trt_engine_cache_enable"] = "1";
        result["trt_engine_cache_path"] = engine;
        result["trt_timing_cache_enable"] = "1";
        result["trt_timing_cache_path"] = timing;
        // ["trt_force_timing_cache"] = "1", // Do not force timing cache to be reused across devices.
        return result;
    }

    /// <summary>
    ///     Get the configuration of cuda provider
    /// </summary>
    /// <returns>cuda configuration</returns>
    private Dictionary<string, string> GetCudaProviderConfig()
    {
        var result = new Dictionary<string, string>
        {
            ["device_id"] = CudaDeviceId.ToString()
        };
        return result;
    }

    /// <summary>
    ///     Get the session configuration (device_type and compile cache directory) of the OpenVINO execution provider.
    /// </summary>
    /// <param name="cacheFolder">Cache root directory, null means the compilation cache is not used in this session</param>
    /// <returns>OpenVINO provider configuration</returns>
    private Dictionary<string, string> GetOpenVinoProviderConfig(string? cacheFolder)
    {
        var result = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(OpenVinoDevice))
        {
            result["device_type"] = OpenVinoDevice;
        }

        if (!string.IsNullOrWhiteSpace(cacheFolder))
        {
            // OpenVINO cache directory
            result["cache_dir"] = Path.Combine(cacheFolder, "openvino");
            if (!Directory.Exists(result["cache_dir"]))
            {
                try
                {
                    Directory.CreateDirectory(result["cache_dir"]);
                }
                catch (Exception e)
                {
                    _logger.LogError("Unable to create OpenVINO cache directory: {Path}, please check permissions. ({Err})", result["cache_dir"],
                        e.Message);
                    // If the directory cannot be created, the cache is not used
                    result.Remove("cache_dir");
                }
            }
        }

        return result;
    }

    #region 历史路径探测说明（仅保留注释，依赖由独立安装目录管理）
    // Get hardware acceleration configuration
    // for unit testing
    // Use configuration directly
    // If configuration acquisition fails, the default configuration is used
    //     Automatically sniff and modify path to load cuda
    // For example: CUDNN\v9.8\lib\12.8\x64
    // Get all environment variables that may contain CUDA/cuDNN paths
    // Environment variable lower folder
    // lib path
    // cuda version
    // Architecture
    //After constructing the path that needs to be searched, remove duplicates.
    //Determine if the path really exists
    //Determine whether the required files exist
    //Remove duplicates
    //     Apply additional paths
    // <param name="extraPath">Additional path string </param>
    #endregion
}
