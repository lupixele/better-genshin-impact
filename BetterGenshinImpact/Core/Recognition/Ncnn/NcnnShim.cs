using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>Input for single inference; choose one of float CHW and 8bit pixels. </summary>
public sealed record NcnnInput
{
    public required string Name { get; init; }
    public float[]? FloatData { get; init; }
    public byte[]? PixelData { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int Channels { get; init; } = 3;
    public NcnnPixelFormat PixelFormat { get; init; } = NcnnPixelFormat.FloatChw;
    public int Stride { get; init; }

    public static NcnnInput FromFloat(string name, float[] data, int width, int height, int channels) =>
        new() { Name = name, FloatData = data, Width = width, Height = height, Channels = channels };

    public static NcnnInput FromPixels(string name, byte[] pixels, int width, int height,
        NcnnPixelFormat format, int stride = 0) =>
        new()
        {
            Name = name, PixelData = pixels, Width = width, Height = height,
            Channels = 3, PixelFormat = format, Stride = stride
        };
}

/// <summary>The output of one inference: meta information + compact fp32 data. </summary>
public sealed record NcnnOutput(NcnnTensorInfo Info, float[] Data);

/// <summary>
///     Dynamic loading package of ncnn_shim.dll (NativeLibrary naked name resolution: common build detection deps.json
///     runtimes/win-x64/native/, next to single-file release detection exe, both layouts are handled automatically by .NET standard mechanisms).
///     The old interface is always available; the new interface (versioning options, rich metadata, pointer direct input, device details) is detected as exported and downgraded when missing.
///     Session-level interop via the <see cref="INcnnShim" /> abstraction, which facilitates inference layer single-test injection of managed doubles.
/// </summary>
public sealed class NcnnShim : INcnnShim
{
    /// <summary>
    ///     A unified prompt text for missing or out-of-date runtime libraries (missing two key exports of shim_create_ex / shim_infer_ex);
    ///     The OCR / YOLO assembly is shared with the startup verification, and the caller then splices the respective processing suggestions.
    /// </summary>
    public const string ShimMissingOrOutdatedText =
        "ncnn_shim.dll 缺失或版本过旧（缺少 shim_create_ex / shim_infer_ex）";

    private readonly nint _library;
    private readonly DestroyDelegate _destroy;
    private readonly FreeBufferDelegate _freeBuffer;
    private readonly CreateExDelegate _createEx;
    private readonly InferExDelegate _inferEx;
    private readonly GetCountDelegate _getInputCount;
    private readonly GetCountDelegate _getOutputCount;
    private readonly GetNameDelegate _getInputName;
    private readonly GetNameDelegate _getOutputName;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyDelegate(nint handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeBufferDelegate(nint buffer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint CreateExDelegate(nint options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InferExDelegate(
        nint handle, nint inputs, int inputCount,
        nint outputNames, int outputCount,
        nint extractorOptions, nint outputs);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetCountDelegate(nint handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetNameDelegate(nint handle, int index, [Out] byte[] buffer, int bufferSize);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DefaultOptionsDelegate(nint options);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeviceInfoDelegate(int index, nint info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint HeapBudgetDelegate(int index);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeviceCountDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeviceNameDelegate(int index, [Out] byte[] buffer, int bufferSize);

    /// <summary>
    ///     Load the shim and bind all required exports; if any export is missing, an error will be thrown. Older DLLs are no longer supported.
    ///     When <paramref name="dllPath" /> is empty, naked name resolution is performed according to the standard mechanism (explicit paths can be used to inject surrogates for testing).
    /// </summary>
    public NcnnShim(string? dllPath = null)
    {
        _library = GetLibrary(dllPath);
        _createEx = GetExport<CreateExDelegate>(_library, "shim_create_ex");
        _inferEx = GetExport<InferExDelegate>(_library, "shim_infer_ex");
        _destroy = GetExport<DestroyDelegate>(_library, "shim_destroy");
        _freeBuffer = GetExport<FreeBufferDelegate>(_library, "shim_free_buffer");
        _getInputCount = GetExport<GetCountDelegate>(_library, "shim_get_input_count");
        _getOutputCount = GetExport<GetCountDelegate>(_library, "shim_get_output_count");
        _getInputName = GetExport<GetNameDelegate>(_library, "shim_get_input_name");
        _getOutputName = GetExport<GetNameDelegate>(_library, "shim_get_output_name");
    }

    /// <summary>Only detects the export table and does not construct a session: it is used for startup verification and setting pages to determine the runtime version, and never throws an exception. </summary>
    public static bool IsSupported()
    {
        try
        {
            var library = GetLibrary(null);
            return NativeLibrary.TryGetExport(library, "shim_create_ex", out _)
                && NativeLibrary.TryGetExport(library, "shim_infer_ex", out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Create session: All parameters are delivered through the versioned structure and written before load_param. </summary>
    public nint Create(NcnnNetOptions options)
    {
        // The native side reads the path string synchronously inside shim_create_ex and must wait for the call to return before it can be released.
        using var native = NativeOptions.Create(options);
        return _createEx(native.Pointer);
    }

    public void Destroy(nint handle) => _destroy(handle);

    /// <summary>
    ///     Multi-input multi-output inference: the output has dims/w/h/c/elembits/cstep, and the data has been copied to compact fp32 by shim.
    /// </summary>
    public IReadOnlyList<NcnnOutput> InferEx(nint handle,
        IReadOnlyList<NcnnInput> inputs, IReadOnlyList<string> outputNames,
        NcnnExtractorOptions? extractor = null)
    {
        if (inputs.Count == 0 || outputNames.Count == 0) return [];

        var pinned = new List<GCHandle>(inputs.Count);
        var nameHandles = new List<nint>(inputs.Count + outputNames.Count);
        nint inputsPtr = nint.Zero;
        nint namesPtr = nint.Zero;
        nint outputsPtr = nint.Zero;
        nint extractorPtr = nint.Zero;

        try
        {
            var inputSize = Marshal.SizeOf<ShimInput>();
            inputsPtr = Marshal.AllocHGlobal(inputSize * inputs.Count);
            for (var i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                nint dataPtr;
                if (input.PixelData != null)
                {
                    var pin = GCHandle.Alloc(input.PixelData, GCHandleType.Pinned);
                    pinned.Add(pin);
                    dataPtr = pin.AddrOfPinnedObject();
                }
                else if (input.FloatData != null)
                {
                    var pin = GCHandle.Alloc(input.FloatData, GCHandleType.Pinned);
                    pinned.Add(pin);
                    dataPtr = pin.AddrOfPinnedObject();
                }
                else
                {
                    throw new ArgumentException($"Input {input.Name} No data.");
                }

                var namePtr = Marshal.StringToHGlobalAnsi(input.Name);
                nameHandles.Add(namePtr);
                var native = new ShimInput
                {
                    Name = namePtr,
                    Data = dataPtr,
                    Width = input.Width,
                    Height = input.Height,
                    Channels = input.Channels,
                    PixelFormat = (int)input.PixelFormat,
                    Stride = input.Stride
                };
                Marshal.StructureToPtr(native, inputsPtr + i * inputSize, false);
            }

            namesPtr = Marshal.AllocHGlobal(IntPtr.Size * outputNames.Count);
            for (var i = 0; i < outputNames.Count; i++)
            {
                var namePtr = Marshal.StringToHGlobalAnsi(outputNames[i]);
                nameHandles.Add(namePtr);
                Marshal.WriteIntPtr(namesPtr, i * IntPtr.Size, namePtr);
            }

            if (extractor != null)
            {
                extractorPtr = Marshal.AllocHGlobal(Marshal.SizeOf<ShimExtractorOptions>());
                Marshal.StructureToPtr(new ShimExtractorOptions
                {
                    Size = Marshal.SizeOf<ShimExtractorOptions>(),
                    NumThreads = extractor.NumThreads,
                    LightMode = extractor.LightMode
                }, extractorPtr, false);
            }

            var tensorSize = Marshal.SizeOf<ShimTensor>();
            outputsPtr = Marshal.AllocHGlobal(tensorSize * outputNames.Count);
            var rc = _inferEx(handle, inputsPtr, inputs.Count, namesPtr, outputNames.Count, extractorPtr, outputsPtr);
            if (rc != 0) throw new InvalidOperationException($"ncnn infer_ex failed with error code {rc}.");

            var result = new List<NcnnOutput>(outputNames.Count);
            for (var i = 0; i < outputNames.Count; i++)
            {
                var tensor = Marshal.PtrToStructure<ShimTensor>(outputsPtr + i * tensorSize);
                var info = new NcnnTensorInfo(tensor.Dims, tensor.Width, tensor.Height, tensor.Depth,
                    tensor.Channels, tensor.ElementPack, tensor.ElementBits, tensor.ChannelStep, tensor.Count);
                var data = new float[tensor.Count];
                if (tensor.Count > 0 && tensor.Data != nint.Zero)
                {
                    Marshal.Copy(tensor.Data, data, 0, tensor.Count);
                    _freeBuffer(tensor.Data);
                }

                result.Add(new NcnnOutput(info, data));
            }

            return result;
        }
        finally
        {
            foreach (var pin in pinned) pin.Free();
            foreach (var ptr in nameHandles) Marshal.FreeHGlobal(ptr);
            if (inputsPtr != nint.Zero) Marshal.FreeHGlobal(inputsPtr);
            if (namesPtr != nint.Zero) Marshal.FreeHGlobal(namesPtr);
            if (extractorPtr != nint.Zero) Marshal.FreeHGlobal(extractorPtr);
            if (outputsPtr != nint.Zero) Marshal.FreeHGlobal(outputsPtr);
        }
    }

    public string[] QueryInputBlobs(nint handle) => QueryBlobNames(handle, _getInputCount, _getInputName);
    public string[] QueryOutputBlobs(nint handle) => QueryBlobNames(handle, _getOutputCount, _getOutputName);

    private static string[] QueryBlobNames(nint handle, GetCountDelegate countFn, GetNameDelegate nameFn)
    {
        var count = countFn(handle);
        if (count <= 0) return [];
        var names = new string[count];
        var buffer = new byte[256];
        for (var i = 0; i < count; i++)
        {
            if (nameFn(handle, i, buffer, buffer.Length) != 0) continue;
            var end = Array.IndexOf(buffer, (byte)0);
            names[i] = Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        }

        return names;
    }

    // ---------------- Static: device and default parameter query ----------------

    private static readonly object LibraryLock = new();
    private static readonly Dictionary<string, nint> Libraries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The naked name load name has the same name as the runtimes/win-x64/native/ product of the NuGet package BetterGI.NcnnShim. </summary>
    private const string ShimLibraryName = "ncnn_shim";
    private static readonly object DeviceLock = new();
    private static NcnnDeviceQuery? _devices;

    private static nint GetLibrary(string? dllPath)
    {
        // Cache key: Use fixed key for naked name mode (dllPath being null will break the dictionary lookup)
        var key = string.IsNullOrEmpty(dllPath) ? ShimLibraryName : dllPath;
        lock (LibraryLock)
        {
            if (Libraries.TryGetValue(key, out var library)) return library;
            if (string.IsNullOrEmpty(dllPath))
            {
                // Candidate sequential detection (all hits use absolute path Load, do not rely on deps.json detection——
                // Single file release embeds deps and Assembly.Location is empty, assembly overload resolution is unreliable):
                // 1) Standard mechanism: deps.json detection (normal build hits runtimes/win-x64/native/)
                if (NativeLibrary.TryLoad(ShimLibraryName, typeof(NcnnShim).Assembly, null, out library))
                {
                    Libraries[key] = library;
                    return library;
                }
                // 2) Single file publishing (PublishSingleFile): the native library is flattened next to the exe
                // 3) runtimes tree (BaseDirectory + runtimes/win-x64/native/)
                var baseDir = AppContext.BaseDirectory;
                foreach (var candidate in new[]
                         {
                             Path.Combine(baseDir, ShimLibraryName + ".dll"),
                             Path.Combine(baseDir, "runtimes", "win-x64", "native", ShimLibraryName + ".dll"),
                         })
                {
                    if (!File.Exists(candidate)) continue;
                    library = NativeLibrary.Load(candidate);
                    Libraries[key] = library;
                    return library;
                }
                throw new NcnnUnavailableException(
                    "ncnn_shim.dll 加载失败：exe 旁与 runtimes/win-x64/native/ 均未找到运行库"
                    + "（应由 NuGet 包 BetterGI.NcnnShim 随构建/发布部署）。");
            }
            else
            {
                library = NativeLibrary.Load(dllPath);
            }
            Libraries[key] = library;
            return library;
        }
    }

    /// <summary>
    ///     Enumerate Vulkan devices (the first call will initialize the Vulkan instance of ncnn, and then it will persist with the process).
    ///     If the runtime library is missing or the export is missing, an error will be thrown directly, and the startup verification will be converted into a readable prompt.
    /// </summary>
    public static NcnnDeviceQuery QueryDevices(string? dllPath = null)
    {
        lock (DeviceLock)
        {
            return _devices ??= QueryDevicesCore(dllPath);
        }
    }

    public static void ResetDeviceCache()
    {
        lock (DeviceLock)
        {
            _devices = null;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyGpuInstanceDelegate();

    /// <summary>
    ///     Destroy the ncnn Vulkan global instance before exiting: the shim side first closes the lazy creation gate and then destroys it, so that the disassembly period
    ///     Atexit's destroy_gpu_instance goes to created==0 and exits early, no longer entering Intel ICD (igvk64)
    ///     Teardown path - this path will fail-fast under loader lock (WinDbg evidence 0xc0000409/7).
    ///     It is only executed when the shim has been loaded in this process; missing exports are regarded as runtime library version mismatches and will be skipped after recording the debugging log.
    ///     Never throw an exception (exit path).
    /// </summary>
    public static bool TryDestroyGpuInstance()
    {
        try
        {
            lock (LibraryLock)
            {
                if (Libraries.Count == 0) return false; // This process has never used ncnn: not even the library is loaded.
                // Called one loaded module at a time: cache entries may exist for both explicit path loading and naked name loading.
                // As long as any module has this export, it means that it is the same ncnn global state (repeated Load with the same path will not generate a second copy).
                var destroyed = false;
                foreach (var library in Libraries.Values)
                {
                    if (!NativeLibrary.TryGetExport(library, "shim_destroy_gpu_instance", out var address)) continue;
                    Marshal.GetDelegateForFunctionPointer<DestroyGpuInstanceDelegate>(address)();
                    destroyed = true;
                }
                return destroyed;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
    }

    private static nint RequireLibrary(string? dllPath)
    {
        // In naked name mode, GetLibrary throws NcnnUnavailableException when it is not found; explicit paths still retain existence checks.
        if (!string.IsNullOrEmpty(dllPath) && !File.Exists(dllPath))
            throw new NcnnUnavailableException($"ncnn runtime library is missing: {dllPath}");
        return GetLibrary(dllPath);
    }

    private static NcnnDeviceQuery QueryDevicesCore(string dllPath)
    {
        var library = RequireLibrary(dllPath);
        if (!NativeLibrary.TryGetExport(library, "shim_get_device_count", out var countAddress)
            || !NativeLibrary.TryGetExport(library, "shim_get_device_name", out var nameAddress))
            throw new NotSupportedException(
                "ncnn_shim.dll 版本过旧：缺少 shim_get_device_count / shim_get_device_name，无法枚举 Vulkan 设备。");

        var getCount = Marshal.GetDelegateForFunctionPointer<DeviceCountDelegate>(countAddress);
        var getName = Marshal.GetDelegateForFunctionPointer<DeviceNameDelegate>(nameAddress);
        var defaultIndex = NativeLibrary.TryGetExport(library, "shim_get_default_device", out var defaultAddress)
            ? Marshal.GetDelegateForFunctionPointer<DeviceCountDelegate>(defaultAddress)()
            : -1;

        var count = getCount();
        var devices = new List<NcnnDeviceInfo>(count);
        var buffer = new byte[256];
        for (var i = 0; i < count; i++)
        {
            var typeCode = getName(i, buffer, buffer.Length);
            if (typeCode < 0) continue;
            var end = Array.IndexOf(buffer, (byte)0);
            var name = Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
            devices.Add(new NcnnDeviceInfo(i,
                string.IsNullOrWhiteSpace(name) ? $"Vulkan device {i}" : name, typeCode));
        }

        return new NcnnDeviceQuery(devices, defaultIndex);
    }

    /// <summary>Read the complete capabilities and memory budget of a single device; if the query fails, an error will be thrown, and half-remaining details will not be returned. </summary>
    public static NcnnDeviceDetails QueryDeviceDetails(int index, string? dllPath = null)
    {
        var library = RequireLibrary(dllPath);
        if (!NativeLibrary.TryGetExport(library, "shim_get_device_info", out var address))
            throw new NotSupportedException("The ncnn_shim.dll version is out of date: shim_get_device_info is missing and device details cannot be read.");

        var getInfo = Marshal.GetDelegateForFunctionPointer<DeviceInfoDelegate>(address);
        var size = Marshal.SizeOf<ShimDeviceInfo>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new ShimDeviceInfo { Size = size }, ptr, false);
            if (getInfo(index, ptr) != 0)
                throw new NcnnUnavailableException($"Failed to read details of Vulkan device {index}, please check the graphics driver or use CPU calculations instead.");
            var info = Marshal.PtrToStructure<ShimDeviceInfo>(ptr);
            return new NcnnDeviceDetails(index, info.Name ?? "", info.DriverName ?? "", info.Type,
                info.VendorId, info.DeviceId, info.ApiVersion, info.DriverVersion, info.DriverId,
                info.ComputeQueueCount, info.TransferQueueCount,
                info.UnifiedComputeTransferQueue != 0, info.ResizableBarEnabled != 0,
                info.SupportImageStorage != 0, info.PreferShaderLocalMemory != 0,
                info.SupportFp16Packed != 0, info.SupportFp16Storage != 0,
                info.SupportFp16Uniform != 0, info.SupportFp16Arithmetic != 0,
                info.SupportInt8Packed != 0, info.SupportInt8Storage != 0,
                info.SupportInt8Uniform != 0, info.SupportInt8Arithmetic != 0,
                info.SupportInt16Packed != 0, info.SupportInt16Storage != 0, info.SupportInt16Arithmetic != 0,
                info.SupportBf16Packed != 0, info.SupportBf16Storage != 0,
                info.SupportFp16Image != 0, info.SupportInt8Image != 0, info.SupportFpFfastMath != 0,
                info.SupportSubgroupSizeControl != 0, info.SupportComputeFullSubgroups != 0,
                info.SubgroupSize, info.MinSubgroupSize, info.MaxSubgroupSize,
                info.MaxSharedMemorySize, info.MaxWorkgroupInvocations, info.RoughScore, info.HeapBudgetMB);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>Video memory budget (MB); when the driver does not provide a budget, it returns 0 indicating unknown. </summary>
    public static uint QueryHeapBudget(int index, string? dllPath = null)
    {
        var library = RequireLibrary(dllPath);
        if (!NativeLibrary.TryGetExport(library, "shim_get_heap_budget", out var address))
            throw new NotSupportedException("ncnn_shim.dll is out of date: shim_get_heap_budget is missing.");
        return Marshal.GetDelegateForFunctionPointer<HeapBudgetDelegate>(address)(index);
    }

    /// <summary>
    ///     Read the true default value of ncnn::Option; missing export throws <see cref="NotSupportedException" />,
    ///     It is up to the caller whether to skip the default value alignment (failure to align does not affect inference correctness).
    /// </summary>
    public static NcnnNetOptions QueryDefaultOptions(string? dllPath = null)
    {
        var library = RequireLibrary(dllPath);
        if (!NativeLibrary.TryGetExport(library, "shim_get_default_options", out var address))
            throw new NotSupportedException("ncnn_shim.dll is out of date: shim_get_default_options is missing.");

        var getDefaults = Marshal.GetDelegateForFunctionPointer<DefaultOptionsDelegate>(address);
        var size = Marshal.SizeOf<ShimNetOptions>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new ShimNetOptions { Size = size }, ptr, false);
            getDefaults(ptr);
            var o = Marshal.PtrToStructure<ShimNetOptions>(ptr);
            return new NcnnNetOptions
            {
                Threads = o.NumThreads > 0 ? o.NumThreads : 4,
                OpenmpBlocktime = o.OpenmpBlocktime,
                UseWinogradConvolution = o.UseWinogradConvolution != 0,
                UseSgemmConvolution = o.UseSgemmConvolution != 0,
                UseInt8Inference = o.UseInt8Inference != 0,
                UseBf16Storage = o.UseBf16Storage != 0,
                UseFp16Packed = o.UseFp16Packed != 0,
                UseFp16Storage = o.UseFp16Storage != 0,
                UseFp16Arithmetic = o.UseFp16Arithmetic != 0,
                UseInt8Packed = o.UseInt8Packed != 0,
                UseInt8Storage = o.UseInt8Storage != 0,
                UseInt8Arithmetic = o.UseInt8Arithmetic != 0,
                UsePackingLayout = o.UsePackingLayout != 0,
                UseBf16Packed = o.UseBf16Packed != 0,
                UseShaderLocalMemory = o.UseShaderLocalMemory != 0,
                UseCooperativeMatrix = o.UseCooperativeMatrix != 0,
                UseWinograd23 = o.UseWinograd23 != 0,
                UseWinograd43 = o.UseWinograd43 != 0,
                UseWinograd63 = o.UseWinograd63 != 0,
                UseA53A55OptimizedKernel = o.UseA53A55OptimizedKernel != 0,
                UseFp16Uniform = o.UseFp16Uniform != 0,
                UseInt8Uniform = o.UseInt8Uniform != 0,
                UseInt16Packed = o.UseInt16Packed != 0,
                UseInt16Storage = o.UseInt16Storage != 0,
                UseLocalPoolAllocator = o.UseLocalPoolAllocator != 0,
                FlushDenormals = o.FlushDenormals
            };
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>
    ///     Native block and string lifecycle containers for versioning options: <see cref="Pointer" /> only in <c>shim_create_ex</c>
    ///     It is valid during the call and can be released as a whole after the call returns (ncnn reads the path synchronously in load_param/load_model).
    /// </summary>
    private sealed class NativeOptions : IDisposable
    {
        private readonly List<nint> _strings = new(3);

        public nint Pointer { get; private set; }

        public static NativeOptions Create(NcnnNetOptions options)
        {
            var holder = new NativeOptions { Pointer = Marshal.AllocHGlobal(Marshal.SizeOf<ShimNetOptions>()) };
            try
            {
                var paramPath = holder.AllocString(options.ParamPath);
                var modelPath = holder.AllocString(options.ModelPath);
                var paramMemory = options.ParamMemory == null ? nint.Zero : holder.AllocString(options.ParamMemory);
                var native = new ShimNetOptions
                {
                    Size = Marshal.SizeOf<ShimNetOptions>(),
                    ParamPath = paramPath,
                    ModelPath = modelPath,
                    ParamMemory = paramMemory,
                    GpuIndex = options.GpuIndex,
                    NumThreads = options.Threads,
                    OpenmpBlocktime = options.OpenmpBlocktime,
                    UseWinogradConvolution = options.UseWinogradConvolution ? 1 : 0,
                    UseSgemmConvolution = options.UseSgemmConvolution ? 1 : 0,
                    UseInt8Inference = options.UseInt8Inference ? 1 : 0,
                    UseBf16Storage = options.UseBf16Storage ? 1 : 0,
                    UseFp16Packed = options.UseFp16Packed ? 1 : 0,
                    UseFp16Storage = options.UseFp16Storage ? 1 : 0,
                    UseFp16Arithmetic = options.UseFp16Arithmetic ? 1 : 0,
                    UseInt8Packed = options.UseInt8Packed ? 1 : 0,
                    UseInt8Storage = options.UseInt8Storage ? 1 : 0,
                    UseInt8Arithmetic = options.UseInt8Arithmetic ? 1 : 0,
                    UsePackingLayout = options.UsePackingLayout ? 1 : 0,
                    UseBf16Packed = options.UseBf16Packed ? 1 : 0,
                    UseShaderLocalMemory = options.UseShaderLocalMemory ? 1 : 0,
                    UseCooperativeMatrix = options.UseCooperativeMatrix ? 1 : 0,
                    UseWinograd23 = options.UseWinograd23 ? 1 : 0,
                    UseWinograd43 = options.UseWinograd43 ? 1 : 0,
                    UseWinograd63 = options.UseWinograd63 ? 1 : 0,
                    UseA53A55OptimizedKernel = options.UseA53A55OptimizedKernel ? 1 : 0,
                    UseFp16Uniform = options.UseFp16Uniform ? 1 : 0,
                    UseInt8Uniform = options.UseInt8Uniform ? 1 : 0,
                    UseInt16Packed = options.UseInt16Packed ? 1 : 0,
                    UseInt16Storage = options.UseInt16Storage ? 1 : 0,
                    UseLocalPoolAllocator = options.UseLocalPoolAllocator ? 1 : 0,
                    FlushDenormals = options.FlushDenormals
                };
                Marshal.StructureToPtr(native, holder.Pointer, false);
                return holder;
            }
            catch
            {
                holder.Dispose();
                throw;
            }
        }

        private nint AllocString(string value)
        {
            var ptr = Marshal.StringToHGlobalAnsi(value);
            _strings.Add(ptr);
            return ptr;
        }

        public void Dispose()
        {
            if (Pointer != nint.Zero)
            {
                Marshal.FreeHGlobal(Pointer);
                Pointer = nint.Zero;
            }

            foreach (var ptr in _strings) Marshal.FreeHGlobal(ptr);
            _strings.Clear();
        }
    }

    private static T GetExport<T>(nint library, string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(library, name, out var address))
            throw new EntryPointNotFoundException($"ncnn_shim export not found: {name}");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    public void Dispose()
    {
        // NativeLibrary.Free is intentionally not called:
        // Uninstalling ncnn_shim will execute its CRT exit table (execute_onexit_table) and statically destroy the Vulkan global object.
        // The actual test shows that FAST_FAIL_FATAL_APP_EXIT (0xc0000409) is issued directly during the process exit phase, taking away the entire host.
        // Intentionally leaked library handles survive the process, and the net handle has been shim_destroyed by each holder.
    }
}

/// <summary>Extractor-level options for single-pass inference. </summary>
public sealed record NcnnExtractorOptions
{
    public int NumThreads { get; init; }
    public int LightMode { get; init; } = -1;
}
