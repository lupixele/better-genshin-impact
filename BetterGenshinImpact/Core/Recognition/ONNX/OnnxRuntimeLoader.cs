using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using BetterGenshinImpact.Core.Config;
using Microsoft.ML.OnnxRuntime;
using Serilog;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
/// The main program selects the native runtime library by inference type and creates it once before any ONNX native calls.
/// The running process does not switch or uninstall the selected runtime library.
/// </summary>
public interface IOnnxRuntimeSelection
{
    InferenceDeviceType InferenceDevice { get; }
    string RuntimeDirectory { get; }
    string StatusText { get; }
    string FailureReason { get; }
}

public sealed class OnnxRuntimeLoader : IOnnxRuntimeSelection
{
    // The native library must be consistent with the major and minor revisions of the managed ONNX Runtime referenced at compile time, and no additional version numbers are maintained.
    public static string RequiredVersion { get; } = GetRequiredVersion();
    private IntPtr _libraryHandle;
    private readonly Func<string, IntPtr> _loadLibrary;
    private readonly Func<IntPtr, string> _readRuntimeVersion;
    private readonly Action<IntPtr> _freeLibrary;

    public string PluginsDirectory { get; }
    public string RuntimeDirectory { get; private set; }
    public InferenceDeviceType InferenceDevice { get; private set; }
    public string StatusText { get; private set; } = "内置 DirectML / CPU";
    public string FailureReason { get; private set; } = "";

    public OnnxRuntimeLoader(HardwareAccelerationConfig config, string baseDirectory)
        : this(config, baseDirectory,
            path => LoadLibraryEx(path, IntPtr.Zero, 0x00000008), // LOAD_WITH_ALTERED_SEARCH_PATH
            ReadRuntimeVersion, NativeLibrary.Free)
    {
    }

    internal OnnxRuntimeLoader(HardwareAccelerationConfig config, string baseDirectory,
        Func<string, IntPtr> loadLibrary, Func<IntPtr, string> readRuntimeVersion, Action<IntPtr> freeLibrary)
    {
        _loadLibrary = loadLibrary;
        _readRuntimeVersion = readRuntimeVersion;
        _freeLibrary = freeLibrary;
        PluginsDirectory = Path.Combine(Path.GetFullPath(baseDirectory), "Plugins", "OnnxRuntime");
        RuntimeDirectory = Path.GetFullPath(baseDirectory);
        InferenceDevice = config.InferenceDevice;
        var directoryName = InferenceDevice switch
        {
            InferenceDeviceType.DirectML or
                InferenceDeviceType.OpenVINO or
                InferenceDeviceType.CUDA or InferenceDeviceType.TensorRT => InferenceDevice.ToString(),
            _ => null
        };
        if (directoryName is null)
        {
            InferenceDevice = InferenceDeviceType.Cpu;
            return;
        }

        var directory = OnnxRuntimePackageCatalog.RuntimeDirectory(PluginsDirectory, InferenceDevice);
        var libraryPath = Path.Combine(directory, "onnxruntime.dll");
        // DirectML is provided with the main program, the runtime library in the fixed directory is for optional replacement only.
        if (InferenceDevice == InferenceDeviceType.DirectML && !File.Exists(libraryPath)) return;

        var previousPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process);
        string version = "";
        var versionMismatch = false;
        var deleteInvalidPlugin = false;
        try
        {
            var missingRuntimeFiles = OnnxRuntimePackageCatalog.ProviderFiles(InferenceDevice)
                .Where(file => !File.Exists(Path.Combine(directory, file)))
                .ToArray();
            if (missingRuntimeFiles.Length > 0)
            {
                deleteInvalidPlugin = Directory.Exists(directory);
                FailureReason = $"{directoryName} The runtime library is incomplete and {string.Join('、', missingRuntimeFiles)} is missing. Please re-download the runtime library in the hardware acceleration settings.";
                throw new FileNotFoundException($"{string.Join('、', missingRuntimeFiles)} is missing from the runtime directory.",
                    Path.Combine(directory, missingRuntimeFiles[0]));
            }

            // Only add the directory of the selected runtime library, and do not scan and load DLLs in other directories. PATH only modifies the current process,
            // Also used by ONNX native code to subsequently load the provider's indirect dependencies.
            // Do not borrow dependencies with the same name from other engine installation directories. CUDA and TensorRT remain independent.
            var searchPaths = new[] { directory, previousPath ?? "" }
                .SelectMany(path => path.Split(Path.PathSeparator,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(path => !path.StartsWith(PluginsDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || path.Equals(directory, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, searchPaths),
                EnvironmentVariableTarget.Process);

            // It is consistent with the Windows provider loading method of ONNX Runtime, so that the main DLL's dependencies in the same directory are loaded first.
            deleteInvalidPlugin = true;
            _libraryHandle = _loadLibrary(libraryPath);
            if (_libraryHandle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Unable to load {libraryPath}, please check the architecture and supporting dependencies.");

            // First read the stable OrtApiBase version interface directly, without triggering the static initialization of managed NativeMethods;
            // When versions do not match, the failed module can still be released and fall back to the built-in runtime library.
            version = _readRuntimeVersion(_libraryHandle);
            if (version != RequiredVersion)
            {
                versionMismatch = true;
                throw new InvalidDataException($"The native runtime version is {version} and must be {RequiredVersion}.");
            }

            var missingDependencies = OnnxRuntimePackageCatalog.MissingDependencyFiles(InferenceDevice, directory);
            if (missingDependencies.Length > 0)
            {
                FailureReason = OnnxRuntimePackageCatalog.DescribeMissingDependencies(InferenceDevice, missingDependencies);
                throw new FileNotFoundException($"Incomplete dependency: missing {string.Join('、', missingDependencies)}.",
                    Path.Combine(directory, missingDependencies[0]));
            }

            NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly,
                (name, _, _) => name == "onnxruntime" ? _libraryHandle : IntPtr.Zero);
        }
        catch (Exception e)
        {
            if (_libraryHandle != IntPtr.Zero)
            {
                _freeLibrary(_libraryHandle);
                _libraryHandle = IntPtr.Zero;
            }

            Environment.SetEnvironmentVariable("PATH", previousPath, EnvironmentVariableTarget.Process);
            if (versionMismatch)
            {
                var deleted = TryDeletePlugin(directory);
                FailureReason = $"The runtime version of {directoryName} is {version}, which is inconsistent with the ONNX Runtime {RequiredVersion} used for compiling the current program." +
                                (deleted
                                    ? "The plug-in has been automatically deleted and the default CPU settings have been restored. If you want to continue using it, please download it again."
                                    : "The plug-in may be occupied by other processes and cannot be automatically deleted; the default CPU settings have been restored, please close other instances and delete them manually.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(FailureReason))
                    FailureReason = $"{directoryName} The runtime library cannot be loaded, please download it again in the hardware acceleration settings.";
                if (deleteInvalidPlugin)
                    FailureReason += TryDeletePlugin(directory)
                        ? "Incomplete or unusable plugins are automatically removed and default CPU settings restored."
                        : "The plug-in may be occupied by another process and cannot be automatically removed; default CPU settings have been restored.";
            }
            InferenceDevice = InferenceDeviceType.Cpu;
            StatusText = $"Built-in runtime library (CPU); {directoryName} Loading failed: {e.Message}";
            Log.Warning(e, "[ONNX] Runtime library {Library} failed to load, falling back to CPU", libraryPath);
            return;
        }

        // Once a resolver is registered, log or status update exceptions can no longer unload modules that have been exposed to managed bindings.
        RuntimeDirectory = directory;
        StatusText = $"{directoryName}（ONNX Runtime {version}）";
        Log.Information("[ONNX] Runtime library {Library} loaded, version {Version}", libraryPath, version);
        // The handle is held by this process until it exits. It may still be referenced by inference sessions, OrtEnv, and managed static function pointers,
        // It cannot be Free when the service Dispose or the settings page is closed, otherwise a dangling function pointer will be generated.
    }

    private static string ReadRuntimeVersion(IntPtr libraryHandle)
    {
        var getApiBase = Marshal.GetDelegateForFunctionPointer<OrtGetApiBase>(
            NativeLibrary.GetExport(libraryHandle, "OrtGetApiBase"));
        var apiBase = getApiBase();
        if (apiBase == IntPtr.Zero) throw new InvalidDataException("OrtApiBase is not provided by the native runtime.");

        // OrtApiBase contains two function pointers, GetApi and GetVersionString, in turn.
        var getVersion = Marshal.GetDelegateForFunctionPointer<OrtGetVersionString>(Marshal.ReadIntPtr(apiBase, IntPtr.Size));
        return Marshal.PtrToStringUTF8(getVersion()) ?? throw new InvalidDataException("Unable to read the native runtime version.");
    }

    private static string GetRequiredVersion()
    {
        var version = typeof(InferenceSession).Assembly.GetName().Version
                      ?? throw new InvalidOperationException("Unable to read compile-time ONNX Runtime version.");
        return version.ToString(3);
    }

    private bool TryDeletePlugin(string directory)
    {
        var expected = Path.GetFullPath(OnnxRuntimePackageCatalog.EngineDirectory(PluginsDirectory, InferenceDevice));
        if (!string.Equals(Path.GetFullPath(directory), expected, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            Directory.Delete(expected, true);
            return !Directory.Exists(expected);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr OrtGetApiBase();

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr OrtGetVersionString();

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string libraryPath, IntPtr file, uint flags);
}
