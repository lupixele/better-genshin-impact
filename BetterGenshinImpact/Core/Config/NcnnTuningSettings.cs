using System;
using System.Globalization;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     A single set of ncnn tuning parameters (one each for detection/recognition/YOLO, without affecting each other).
///     <para>
///         The default value is consistent with <see cref="NcnnNetOptions" /> (that is, the default constructed value of ncnn::Option);
///         During the startup preparation phase, an attempt will be made to use shim's <c>shim_get_default_options</c> correction, and the default value here will be used for older versions of DLL.
///     </para>
///     <para>
///         fp16 / int8 / winograd / packing must be written before <c>load_param</c> <c>net-&gt;opt</c>,
///         Therefore these fields are delivered once by <see cref="ToNetOptions" /> when creating a session.
///     </para>
/// </summary>
public partial class NcnnTuningSettings : ObservableObject
{
    public const int DefaultThreads = 4;
    /// <summary>Vulkan mode has a small proportion of auxiliary work on the CPU side. It is single-threaded by default and does not compete with the game for cores. </summary>
    public const int DefaultGpuThreads = 1;
    public const int MaxThreads = 16;
    public const int MaxParallelSessions = 4;

    /// <summary>Number of inference threads in CPU mode (ncnn main performance knob). </summary>
    [ObservableProperty] private int _threads = DefaultThreads;

    /// <summary>
    ///     Number of threads in Vulkan mode: GPU parallelism is determined by the shader workgroup and has nothing to do with it;
    ///     This value only affects the part of the inference pipeline that is still executed by the CPU - operators that fall back to the CPU,
    ///     fp16/bf16 outputs the cast conversion after downloading and the weight preprocessing when loading.
    ///     Default 1: The CPU side takes up a small proportion of work and can be single-threaded to avoid competing for cores with the game.
    /// </summary>
    [ObservableProperty] private int _gpuThreads = DefaultGpuThreads;

    // ---------------- Accuracy ----------------
    [ObservableProperty] private bool _useFp16Packed = true;
    [ObservableProperty] private bool _useFp16Storage = true;
    [ObservableProperty] private bool _useFp16Arithmetic = true;
    [ObservableProperty] private bool _useInt8Inference = true;
    [ObservableProperty] private bool _useInt8Packed = true;
    [ObservableProperty] private bool _useInt8Storage = true;
    [ObservableProperty] private bool _useInt8Arithmetic = true;
    [ObservableProperty] private bool _useBf16Storage;

    // ---------------- Convolution optimization ----------------
    [ObservableProperty] private bool _useWinogradConvolution = true;
    [ObservableProperty] private bool _useWinograd23 = true;
    [ObservableProperty] private bool _useWinograd43 = true;
    [ObservableProperty] private bool _useWinograd63 = true;
    [ObservableProperty] private bool _useSgemmConvolution = true;
    [ObservableProperty] private bool _usePackingLayout = true;

    // ---------------- Vulkan Details ----------------
    [ObservableProperty] private bool _useCooperativeMatrix = true;
    [ObservableProperty] private bool _useFp16Uniform = true;
    [ObservableProperty] private bool _useInt16Packed = true;
    [ObservableProperty] private bool _useShaderLocalMemory = true;
    [ObservableProperty] private bool _useA53A55OptimizedKernel;

    // ---------------- Parallel ----------------
    /// <summary>The number of parallel sessions for this purpose (1 = single-session sequential execution, maintaining historical behavior). </summary>
    [ObservableProperty] private int _parallelSessions = 1;

    /// <summary>
    ///     Direct pixel input: Directly transfer the 8-bit pixel buffer to ncnn’s <c>from_pixels</c>, eliminating a CHW floating point write.
    ///     It is only meaningful for models whose inputs accept 0-255 and have built-in normalization; it is turned off by default to avoid changing the existing numerical semantics.
    /// </summary>
    [ObservableProperty] private bool _usePixelInput;

    /// <summary>Create a new parameter that is consistent with the default of ncnn::Option. </summary>
    public static NcnnTuningSettings CreateDefault(int threads = DefaultThreads) => new()
    {
        Threads = Math.Clamp(threads, 1, MaxThreads)
    };

    /// <summary>Constructed from the real default value read from shim; <paramref name="options" /> falls back to the built-in default when it is null. </summary>
    public static NcnnTuningSettings FromNetOptions(NcnnNetOptions? options, int fallbackThreads = DefaultThreads)
    {
        if (options == null) return CreateDefault(fallbackThreads);
        return new NcnnTuningSettings
        {
            Threads = options.Threads > 0 ? Math.Clamp(options.Threads, 1, MaxThreads) : Math.Clamp(fallbackThreads, 1, MaxThreads),
            GpuThreads = DefaultGpuThreads,
            UseFp16Packed = options.UseFp16Packed,
            UseFp16Storage = options.UseFp16Storage,
            UseFp16Arithmetic = options.UseFp16Arithmetic,
            UseInt8Inference = options.UseInt8Inference,
            UseInt8Packed = options.UseInt8Packed,
            UseInt8Storage = options.UseInt8Storage,
            UseInt8Arithmetic = options.UseInt8Arithmetic,
            UseBf16Storage = options.UseBf16Storage,
            UseWinogradConvolution = options.UseWinogradConvolution,
            UseWinograd23 = options.UseWinograd23,
            UseWinograd43 = options.UseWinograd43,
            UseWinograd63 = options.UseWinograd63,
            UseSgemmConvolution = options.UseSgemmConvolution,
            UsePackingLayout = options.UsePackingLayout,
            UseCooperativeMatrix = options.UseCooperativeMatrix,
            UseFp16Uniform = options.UseFp16Uniform,
            UseInt16Packed = options.UseInt16Packed,
            UseShaderLocalMemory = options.UseShaderLocalMemory,
            UseA53A55OptimizedKernel = options.UseA53A55OptimizedKernel
        };
    }

    /// <summary>Deep copy (configuration object is mutable, draft and saved values ​​must be separated). </summary>
    public NcnnTuningSettings Clone()
    {
        var copy = new NcnnTuningSettings();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary> Writes all the fields of <paramref name="other" /> to the current instance (without replacing the reference, which facilitates WPF binding retention). </summary>
    public void CopyFrom(NcnnTuningSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Threads = other.Threads;
        GpuThreads = other.GpuThreads;
        UseFp16Packed = other.UseFp16Packed;
        UseFp16Storage = other.UseFp16Storage;
        UseFp16Arithmetic = other.UseFp16Arithmetic;
        UseInt8Inference = other.UseInt8Inference;
        UseInt8Packed = other.UseInt8Packed;
        UseInt8Storage = other.UseInt8Storage;
        UseInt8Arithmetic = other.UseInt8Arithmetic;
        UseBf16Storage = other.UseBf16Storage;
        UseWinogradConvolution = other.UseWinogradConvolution;
        UseWinograd23 = other.UseWinograd23;
        UseWinograd43 = other.UseWinograd43;
        UseWinograd63 = other.UseWinograd63;
        UseSgemmConvolution = other.UseSgemmConvolution;
        UsePackingLayout = other.UsePackingLayout;
        UseCooperativeMatrix = other.UseCooperativeMatrix;
        UseFp16Uniform = other.UseFp16Uniform;
        UseInt16Packed = other.UseInt16Packed;
        UseShaderLocalMemory = other.UseShaderLocalMemory;
        UseA53A55OptimizedKernel = other.UseA53A55OptimizedKernel;
        ParallelSessions = other.ParallelSessions;
        UsePixelInput = other.UsePixelInput;
    }

    /// <summary>Correction of out-of-bounds value (called after old configuration, manually modified JSON or core number change); returns itself for chaining use. </summary>
    public NcnnTuningSettings Normalize()
    {
        Threads = Math.Clamp(Threads, 1, MaxThreads);
        GpuThreads = Math.Clamp(GpuThreads, 1, MaxThreads);
        ParallelSessions = Math.Clamp(ParallelSessions, 1, MaxParallelSessions);
        return this;
    }

    public NcnnTuningSettings NormalizedCopy()
    {
        var copy = Clone();
        return copy.Normalize();
    }

    /// <summary>Only compares stable signatures for changes (not involved in fingerprint verification; derived attributes, not involved in JSON round-trip). </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string SignatureSuffix => string.Create(CultureInfo.InvariantCulture,
        $"|{Threads}|{GpuThreads}|{B(UseFp16Packed)}{B(UseFp16Storage)}{B(UseFp16Arithmetic)}|" +
        $"{B(UseInt8Inference)}{B(UseInt8Packed)}{B(UseInt8Storage)}{B(UseInt8Arithmetic)}|{B(UseBf16Storage)}|" +
        $"{B(UseWinogradConvolution)}{B(UseWinograd23)}{B(UseWinograd43)}{B(UseWinograd63)}{B(UseSgemmConvolution)}|" +
        $"{B(UsePackingLayout)}{B(UseCooperativeMatrix)}{B(UseFp16Uniform)}{B(UseInt16Packed)}" +
        $"{B(UseShaderLocalMemory)}{B(UseA53A55OptimizedKernel)}|{ParallelSessions}|{B(UsePixelInput)}");

    private static int B(bool value) => value ? 1 : 0;

    public bool Equals(NcnnTuningSettings? other) => other != null && SignatureSuffix == other.SignatureSuffix;

    public override bool Equals(object? obj) => obj is NcnnTuningSettings other && Equals(other);

    public override int GetHashCode() => SignatureSuffix.GetHashCode(StringComparison.Ordinal);

    /// <summary>Expand this set of parameters into shim's versioned option structure (the path and device are filled in by the caller). </summary>
    public NcnnNetOptions ToNetOptions(string paramPath, string modelPath, int gpuIndex, string? paramMemory = null) => new()
    {
        ParamPath = paramPath,
        ModelPath = modelPath,
        ParamMemory = paramMemory,
        GpuIndex = gpuIndex,
        // GPU / CPU mode thread count independent: CPU mode is the main inference knob; Vulkan mode only covers CPU side auxiliary work
        Threads = Math.Clamp(gpuIndex >= 0 ? GpuThreads : Threads, 1, MaxThreads),
        // ABI retains fields but no longer exposes configuration: openmp_blocktime only takes effect under clang/LLVM OpenMP runtime,
        // set_kmp_blocktime is a no-op in the MSVC build of this project. -1 causes the shim to skip assignment and use the ncnn default.
        OpenmpBlocktime = -1,
        UseWinogradConvolution = UseWinogradConvolution,
        UseSgemmConvolution = UseSgemmConvolution,
        UseInt8Inference = UseInt8Inference,
        UseBf16Storage = UseBf16Storage,
        UseFp16Packed = UseFp16Packed,
        UseFp16Storage = UseFp16Storage,
        UseFp16Arithmetic = UseFp16Arithmetic,
        UseInt8Packed = UseInt8Packed,
        UseInt8Storage = UseInt8Storage,
        UseInt8Arithmetic = UseInt8Arithmetic,
        UsePackingLayout = UsePackingLayout,
        UseCooperativeMatrix = UseCooperativeMatrix,
        UseWinograd23 = UseWinograd23,
        UseWinograd43 = UseWinograd43,
        UseWinograd63 = UseWinograd63,
        UseA53A55OptimizedKernel = UseA53A55OptimizedKernel,
        UseFp16Uniform = UseFp16Uniform,
        UseInt16Packed = UseInt16Packed,
        UseShaderLocalMemory = UseShaderLocalMemory,
        // Items not exposed with the UI are fixed to the default value of ncnn::Option: bf16 packed will cause
        // The cooperative matrix shader compilation fails (B580 + ncnn 20261020 measured crash) and must be turned off explicitly.
        UseBf16Packed = false,
        UseInt16Storage = true,
        UseInt8Uniform = true,
        UseLocalPoolAllocator = true,
        FlushDenormals = 3
    };

    /// <summary>
    ///     Correct fields that are "still built-in defaults" to the true ncnn default values ​​reported by shim, and fields that have been changed by the user remain unchanged.
    ///     Once the built-in constants drift from the library version, they will change the shader/operator selection (historically the drift of bf16 packed caused Vulkan to crash),
    ///     Therefore, the startup preparation phase uses <c>shim_get_default_options</c> for alignment; the number of threads is the product default and does not participate in alignment.
    /// </summary>
    public void AlignWithDefaults(NcnnTuningSettings shimDefaults)
    {
        ArgumentNullException.ThrowIfNull(shimDefaults);
        var builtIn = CreateDefault();
        if (UseFp16Packed == builtIn.UseFp16Packed) UseFp16Packed = shimDefaults.UseFp16Packed;
        if (UseFp16Storage == builtIn.UseFp16Storage) UseFp16Storage = shimDefaults.UseFp16Storage;
        if (UseFp16Arithmetic == builtIn.UseFp16Arithmetic) UseFp16Arithmetic = shimDefaults.UseFp16Arithmetic;
        if (UseInt8Inference == builtIn.UseInt8Inference) UseInt8Inference = shimDefaults.UseInt8Inference;
        if (UseInt8Packed == builtIn.UseInt8Packed) UseInt8Packed = shimDefaults.UseInt8Packed;
        if (UseInt8Storage == builtIn.UseInt8Storage) UseInt8Storage = shimDefaults.UseInt8Storage;
        if (UseInt8Arithmetic == builtIn.UseInt8Arithmetic) UseInt8Arithmetic = shimDefaults.UseInt8Arithmetic;
        if (UseBf16Storage == builtIn.UseBf16Storage) UseBf16Storage = shimDefaults.UseBf16Storage;
        if (UseWinogradConvolution == builtIn.UseWinogradConvolution)
            UseWinogradConvolution = shimDefaults.UseWinogradConvolution;
        if (UseWinograd23 == builtIn.UseWinograd23) UseWinograd23 = shimDefaults.UseWinograd23;
        if (UseWinograd43 == builtIn.UseWinograd43) UseWinograd43 = shimDefaults.UseWinograd43;
        if (UseWinograd63 == builtIn.UseWinograd63) UseWinograd63 = shimDefaults.UseWinograd63;
        if (UseSgemmConvolution == builtIn.UseSgemmConvolution) UseSgemmConvolution = shimDefaults.UseSgemmConvolution;
        if (UsePackingLayout == builtIn.UsePackingLayout) UsePackingLayout = shimDefaults.UsePackingLayout;
        if (UseCooperativeMatrix == builtIn.UseCooperativeMatrix)
            UseCooperativeMatrix = shimDefaults.UseCooperativeMatrix;
        if (UseFp16Uniform == builtIn.UseFp16Uniform) UseFp16Uniform = shimDefaults.UseFp16Uniform;
        if (UseInt16Packed == builtIn.UseInt16Packed) UseInt16Packed = shimDefaults.UseInt16Packed;
        if (UseShaderLocalMemory == builtIn.UseShaderLocalMemory)
            UseShaderLocalMemory = shimDefaults.UseShaderLocalMemory;
        if (UseA53A55OptimizedKernel == builtIn.UseA53A55OptimizedKernel)
            UseA53A55OptimizedKernel = shimDefaults.UseA53A55OptimizedKernel;
    }
}
