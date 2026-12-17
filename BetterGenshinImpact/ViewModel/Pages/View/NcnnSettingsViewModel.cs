using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>ncnn Compute mode option (Vulkan/CPU). </summary>
public sealed record NcnnComputeModeChoice(NcnnComputeMode Mode, string Name, string Description);

/// <summary>Device details key value row. </summary>
public sealed record NcnnDetailRow(string Label, string Value);

/// <summary>
///     All settings status of "Hardware Acceleration Settings → ncnn": global backend intent (<see cref="IInferencePageContext.SelectedBackendDraft" />),
///     Per-purpose switches, computing modes, real devices, three sets of tuning drafts, device details and video memory, and product self-test.
///     <para>
///         与宿主页面的关系：本类通过构造注入的 <see cref="IInferencePageContext" /> 只读访问页面级状态
///         (Selected ONNX engine, flag to be restarted, etc.) is used for copywriting; the ncnn draft is handed over to the page for unified Apply by <see cref="BuildDraft" />.
///     </para>
/// </summary>
public sealed partial class NcnnSettingsViewModel : ObservableObject
{
    private readonly IInferencePageContext? _owner;
    private NcnnBackendSettings _baseline;

    /// <summary>Expired tokens for device enumeration: Discard expired results when returned by slow queries to avoid old data overwriting new selections. </summary>
    private int _deviceQueryGate;

    /// <summary>Expired token for device details query, the semantics are the same as <see cref="_deviceQueryGate" />. </summary>
    private int _detailsQueryGate;

    private bool _canInteract = true;
    private bool _devicesLoaded;
    private bool _disposed;

    /// <summary>Device index for which details have been queried; -1 indicates that the device has not been queried or has expired (to avoid repeated P/Invoke during high-frequency refresh). </summary>
    private int _detailsIndex = -1;

    /// <param name="owner">The interactive interface of the host page; null can be passed in page-less scenarios such as unit testing, and the relevant copy will be automatically downgraded. </param>
    public NcnnSettingsViewModel(NcnnConfig saved, IInferencePageContext? owner = null)
    {
        ArgumentNullException.ThrowIfNull(saved);
        _owner = owner;
        _baseline = NcnnBackendSettings.FromConfig(saved);
        var normalized = _baseline;

        // The three sets of parameters are completely independent; when the old configuration is missing, FromConfig will fall back to the ncnn default value.
        // Titles use standard purpose names: Text Detection (Det) / Text Recognition (Rec) / YOLO.
        DetTuning = new NcnnTuningViewModel("Text detection (Det)",
            "Text Detection (DB) uses the det_dyn dynamic model, and tuning only affects sessions for that purpose.", normalized.Det);
        RecTuning = new NcnnTuningViewModel("Text Recognition (Rec)",
            "Text recognition (CTC) uses the rec_dyn dynamic width model, and threads and parallel sessions can be set independently.", normalized.Rec);
        YoloTuning = new NcnnTuningViewModel("YOLO",
            "All ncnn YOLO models share this set of parameters; direct pixel input requires the model's own normalization.", normalized.Yolo);
        NcnnTunings = [DetTuning, RecTuning, YoloTuning];
        foreach (var tuning in NcnnTunings) tuning.Changed += OnTuningChanged;

        _ncnnComputeMode = normalized.ComputeMode;
        _ncnnGpuIndex = normalized.GpuIndex;
        _useNcnnOcr = normalized.UseOcr;
        _useNcnnYolo = normalized.UseYolo;

        NcnnThreadChoices = Enumerable.Range(1, NcnnTuningSettings.MaxThreads)
            .Select(i => new InferenceThreadChoice(i,
                i == NcnnTuningSettings.DefaultThreads ? $"{i} (default)" : i.ToString())).ToArray();
        NcnnParallelChoices = Enumerable.Range(1, NcnnTuningSettings.MaxParallelSessions)
            .Select(i => new InferenceThreadChoice(i, i == 1 ? "1 (Sequential execution, recommended)" : $"{i} Road parallel")).ToArray();
        // In the construction phase, only file layer detection is performed (field initialization has been completed); device enumeration and Vulkan details are triggered by Activate / ReloadAssets.
        // Avoid initializing Vulkan just by opening the settings page or constructing tests.
    }

    // ----------------Three sets of tuning drafts----------------

    public NcnnTuningViewModel DetTuning { get; }
    public NcnnTuningViewModel RecTuning { get; }
    public NcnnTuningViewModel YoloTuning { get; }
    public NcnnTuningViewModel[] NcnnTunings { get; }
    public InferenceThreadChoice[] NcnnThreadChoices { get; }
    public InferenceThreadChoice[] NcnnParallelChoices { get; }

    /// <summary> Summary of draft changes for three sets of tuning, used for the subtitle at the head of the "Accuracy and Tuning" card. </summary>
    public string TuningChangeSummary
    {
        get
        {
            var changed = NcnnTunings.Count(t => t.HasChanges);
            return changed == 0 ? "The three sets of parameters are consistent with those saved" : $"{changed}/3 套已修改 · 应用并重启后生效";
        }
    }

    public NcnnComputeModeChoice[] NcnnComputeModeChoices { get; } =
    [
        new(NcnnComputeMode.Vulkan, "Vulkan", "Calls the Vulkan graphics card, which is the fastest; device names are enumerated by ncnn_shim."),
        new(NcnnComputeMode.Cpu, "CPU", "Does not rely on the Vulkan driver; infers on the processor using the thread count below.")
    ];

    /// <summary>Disable child controls uniformly when the page is busy (one-way synchronization by the main ViewModel). </summary>
    public bool CanInteract
    {
        get => _canInteract;
        set
        {
            if (SetProperty(ref _canInteract, value)) OnPropertyChanged(nameof(CanProbe));
        }
    }

    /// <summary>Whether it is currently active: the user has expanded the ncnn card or the backend has selected ncnn. Refreshing will only update the device details when true. </summary>
    public bool IsActive { get; set; }

    /// <summary>Any draft changes (engine allocation/tuning/computing mode/device), the page will refresh the bottom summary and "Not yet applied" accordingly. </summary>
    public event EventHandler? Changed;

    // ---------------- Purpose-specific switches ----------------

    /// <summary>OCR whether to use ncnn (draft; write NcnnConfig.UseOcr after application). Global backend intents are hosted by the page layer. </summary>
    [ObservableProperty] private bool _useNcnnOcr;

    /// <summary>YOLO Whether to use ncnn (draft; write NcnnConfig.UseYolo after application). </summary>
    [ObservableProperty] private bool _useNcnnYolo;

    public bool IsNcnnBackend => _owner?.SelectedBackendDraft == InferenceBackend.Ncnn;
    public bool UsesNcnn => UseNcnnOcr || UseNcnnYolo;

    private bool OwnerEngineIsCpu => _owner?.SelectedEngine?.IsCpu == true;

    /// <summary>The target name when switching a purpose back to ONNX alone. </summary>
    public string OnnxTargetName => _owner != null && _owner.ForceCpuOcr && !OwnerEngineIsCpu
        ? "CPU (forced OCR)"
        : _owner?.SelectedEngine?.Name ?? "ONNX Runtime";

    public string EffectiveCombinationText => $"OCR · {(UseNcnnOcr
        ? $"ncnn · {NcnnDeviceText}· PP-OCRv6 (fixed model)"
        : $"ONNX Runtime · {OnnxTargetName}")}　|　YOLO · {(UseNcnnYolo
        ? $"ncnn · {NcnnDeviceText}"
        : $"ONNX Runtime · {_owner?.SelectedEngine?.Name ?? "ONNX Runtime"} · {_owner?.SelectedEngine?.SelectedDevice?.Name ?? "No devices available yet"}")}";

    internal static string SavedNcnnDeviceText(NcnnConfig config) =>
        config.ComputeMode == NcnnComputeMode.Cpu
            ? $"CPU · {config.DetTuning.Threads} thread"
            : $"Vulkan Device #{config.GpuIndex} · {config.DetTuning.GpuThreads} Thread";

    public string OcrOverrideHint => IsNcnnBackend
        ? "The current global value is ncnn; after shutdown, OCR is assumed by ONNX Runtime."
        : "The current global value is not ncnn; after it is enabled, OCR will be overwritten to ncnn.";

    public string YoloOverrideHint => IsNcnnBackend
        ? "The current global situation is ncnn; after closing, YOLO will be taken over by ONNX Runtime."
        : "The current global value is not ncnn; after it is turned on, YOLO covers it as ncnn.";

    // ---------------- Computing modes and equipment ----------------

    /// <summary>ncnn compute mode: Vulkan graphics accelerated or ncnn native CPU inference. </summary>
    [ObservableProperty] private NcnnComputeMode _ncnnComputeMode = NcnnComputeMode.Vulkan;
    [ObservableProperty] private NcnnDeviceInfo? _selectedNcnnDevice;
    [ObservableProperty] private int _ncnnGpuIndex;

    public ObservableCollection<NcnnDeviceInfo> NcnnDevices { get; } = [];

    public bool IsNcnnVulkan => NcnnComputeMode == NcnnComputeMode.Vulkan;
    public bool IsNcnnCpu => !IsNcnnVulkan;
    public bool HasNcnnDevices => NcnnDevices.Count > 0;

    public string NcnnDeviceText => IsNcnnCpu
        ? $"CPU · {DetTuning.Settings.Threads} threads (detection baseline)"
        : SelectedNcnnDevice?.Name ?? $"Vulkan Device #{NcnnGpuIndex}";

    public string NcnnDeviceHint => IsNcnnCpu
        ? "ncnn's native CPU inference, the three sets of thread numbers are independent, and no Vulkan driver is required."
        : HasNcnnDevices
            ? "The device name comes from the Vulkan enumeration of ncnn_shim; index 0 is usually the single shim."
            : "Failed to enumerate the Vulkan device; please check the graphics card driver, or use CPU computing mode instead.";

    /// <summary>ncnn Brief status of the card (whether the product and runtime library are complete). </summary>
    public string CardStatus => !NcnnShimReady ? "Runtime library missing" : NcnnAssetsReady ? "Complete products" : "Part of the product is missing";

    /// <summary>Summary of card capabilities; returns to product status if no details are available. </summary>
    public string CardSummary => NcnnDeviceDetails is { } d
        ? $"{NcnnDeviceText} · FP16 {d.Fp16Text} · INT8 {d.Int8Text}" + (d.ResizableBarEnabled ? " · ReBAR" : "")
        : $"{NcnnDeviceText} · {CardStatus}";

    // ---------------- Runtime libraries and products ----------------

    /// <summary>ncnn Asset readiness (detected once when opening the settings page and manually re-detecting). </summary>
    [ObservableProperty] private NcnnAvailability _ncnnStatus = NcnnAvailability.Detect();

    public bool NcnnShimReady => NcnnStatus.ShimReady;
    public string NcnnSummary => NcnnStatus.Summary;
    public bool NcnnAssetsReady => NcnnStatus.IsReady;
    public IReadOnlyList<NcnnAssetGroup> NcnnAssetGroups => NcnnStatus.Groups;

    public string NcnnRuntimeText => NcnnShimReady
        ? "Ready (ncnn_shim)"
        : "Missing · Requires ncnn_shim.dll";

    public string NcnnApiText => NcnnShimReady
        ? "版本化接口（create_ex / infer_ex）：调优参数、张量元信息、设备详情可用"
        : "Missing runtime library · Unable to read shim capability";

    // ----------------Device Details and Video Memory----------------

    [ObservableProperty] private NcnnDeviceDetails? _ncnnDeviceDetails;
    [ObservableProperty] private uint _ncnnHeapBudgetMB;

    /// <summary>The reason why the device details query failed (does not affect device selection, only displayed in the diagnostic area). </summary>
    [ObservableProperty] private string _deviceDetailsErrorText = "";

    public bool HasDeviceDetailsError => DeviceDetailsErrorText.Length > 0;

    partial void OnDeviceDetailsErrorTextChanged(string value) => OnPropertyChanged(nameof(HasDeviceDetailsError));

    public bool HasNcnnDeviceDetails => NcnnDeviceDetails != null;

    public IReadOnlyList<NcnnDetailRow> NcnnDetailRows => NcnnDeviceDetails is { } d ? BuildDetailRows(d) : [];

    public string NcnnHeapBudgetText => NcnnHeapBudgetMB == 0 ? "Memory budget unknown" : $"{NcnnHeapBudgetMB} MB";

    public string NcnnCapabilityText => NcnnDeviceDetails is { } d
        ? $"FP16 {d.Fp16Text} · INT8 {d.Int8Text}" + (d.ResizableBarEnabled ? " · ReBAR" : "")
        : "";

    // ---------------- Model self-check ----------------

    [ObservableProperty] private string _ncnnBlobText = "It has not been detected yet; you can click 'Detect blob name' to read the actual input and output names and shapes.";
    [ObservableProperty] private bool _isProbing;

    /// <summary>Detection button availability: grayed out when the page is busy or detecting. </summary>
    public bool CanProbe => CanInteract && !IsProbing;

    partial void OnIsProbingChanged(bool value) => OnPropertyChanged(nameof(CanProbe));

    // ----------------External contracts----------------

    /// <summary>Synthesize the draft of this area (engine allocation + three sets of tuning + calculation mode) into a complete setting for use by the page Apply. </summary>
    public NcnnBackendSettings BuildDraft()
        => new(UseNcnnOcr, UseNcnnYolo, NcnnComputeMode, NcnnGpuIndex,
            DetTuning.Snapshot(), RecTuning.Snapshot(), YoloTuning.Snapshot());

    /// <summary> Whether there are differences between the draft and the saved baseline (ncnn part of the "Not yet applied" judgment on the page). </summary>
    public bool HasDraftChanges => !BuildDraft().Normalize().Equals(_baseline);

    /// <summary>After successful saving, the draft will be marked as baseline. If it fails, the "Not Applied" status will be retained for the user to try again. </summary>
    public void AcceptBaseline()
    {
        foreach (var tuning in NcnnTunings) tuning.AcceptBaseline();
        _baseline = BuildDraft().Normalize();
        OnPropertyChanged(nameof(TuningChangeSummary));
    }

    /// <summary> "Restore to Default" returns the engine allocation, calculation mode and three sets of tuning to factory values ​​(does not affect other page settings). </summary>
    public void ResetToDefault()
    {
        UseNcnnOcr = false;
        UseNcnnYolo = false;
        NcnnComputeMode = NcnnComputeMode.Vulkan;
        NcnnGpuIndex = 0;
        foreach (var tuning in NcnnTunings) tuning.Reload(NcnnTuningSettings.CreateDefault());
    }

    /// <summary>
    ///     User expands the ncnn card or switches to the ncnn backend: marks active and does a full probe (asset file + Vulkan device enumeration + details).
    ///     Configurability of ncnn settings is independent of global engine selection - configure first, enable later.
    /// </summary>
    [RelayCommand]
    public void Activate()
    {
        if (_disposed) return;
        IsActive = true;
        ReloadAssets();
    }

    /// <summary>
    ///     Re-detect asset files (called during initialization and manual detection).
    ///     When <paramref name="enumerateDevices" /> is false, device enumeration is skipped to avoid Vulkan initialization overhead for users who have never expanded the ncnn card.
    ///     Device enumeration and detail query execute native calls in the background thread, and the results are returned to the UI thread before updating the collection (the first enumeration will initialize the Vulkan instance, which can take up to seconds).
    /// </summary>
    public void ReloadAssets(bool enumerateDevices = true)
    {
        if (_disposed) return;
        NcnnStatus = NcnnAvailability.Detect();
        if (!enumerateDevices) return;
        EnsureDevices(force: true);
        RefreshDetails(NcnnGpuIndex, force: true);
    }

    /// <summary>
    ///     High-frequency refresh security entrance: only cache query of devices and details by index, no file detection, no repeated P/Invoke.
    /// </summary>
    public void Refresh()
    {
        if (_disposed) return;
        OnPropertyChanged(nameof(IsNcnnBackend));
        OnPropertyChanged(nameof(EffectiveCombinationText)); OnPropertyChanged(nameof(OnnxTargetName));
        OnPropertyChanged(nameof(OcrOverrideHint)); OnPropertyChanged(nameof(YoloOverrideHint));
        if (!IsActive || !NcnnShimReady || !IsNcnnVulkan || !HasNcnnDevices) return;
        RefreshDetails(NcnnGpuIndex);
    }

    // ---------------- Internal refresh ----------------

    /// <summary>
    ///     Enumerate Vulkan devices. Native calls (the Vulkan instance that initializes ncnn for the first time) are placed on the background thread;
    ///     The results are returned to the UI thread application, and expired results (new enumerations were initiated during the period) are directly discarded.
    /// </summary>
    private async void EnsureDevices(bool force)
    {
        if (_disposed || !IsNcnnVulkan || !NcnnShimReady) return;
        if (_devicesLoaded && !force) return;
        _devicesLoaded = true;
        if (force) NcnnShim.ResetDeviceCache();

        var ticket = Interlocked.Increment(ref _deviceQueryGate);
        NcnnDeviceInfo[] devices;
        var defaultIndex = -1;
        try
        {
            var query = await Task.Run(() => NcnnShim.QueryDevices()).ConfigureAwait(true);
            if (_disposed || ticket != Volatile.Read(ref _deviceQueryGate)) return;
            devices = [.. query.Devices];
            defaultIndex = query.DefaultIndex;
        }
        catch
        {
            // When the enumeration fails (driver exception/missing export), the device list is left blank and is prompted by NcnnDeviceHint to prevent exceptions from interrupting the configuration operation.
            if (_disposed || ticket != Volatile.Read(ref _deviceQueryGate)) return;
            devices = [];
        }

        // Compare it item by item with the existing list, and the collection will not change if there is no change: Clear/refill will flush the SelectedItem of the ComboBox and write back null.
        // When the event occurs within the same event cycle when the user clicks and selects, the behavior is "the device can see but cannot select".
        var changed = NcnnDevices.Count != devices.Length
                      || !devices.Zip(NcnnDevices).All(pair => pair.First.Index == pair.Second.Index
                                                               && pair.First.Name == pair.Second.Name);
        if (changed)
        {
            NcnnDevices.Clear();
            foreach (var device in devices) NcnnDevices.Add(device);
        }

        OnPropertyChanged(nameof(HasNcnnDevices));
        OnPropertyChanged(nameof(NcnnDeviceHint));
        SyncSelectedDevice(defaultIndex);
    }

    /// <summary>Align selected items by draft index; only write when the current selection is inconsistent with expectations to avoid overwriting the user's ongoing selection. </summary>
    private void SyncSelectedDevice(int defaultIndex)
    {
        if (NcnnDevices.Count == 0)
        {
            if (SelectedNcnnDevice != null) SelectedNcnnDevice = null;
            return;
        }

        // The saved/draft index takes priority; when the index does not exist, the ncnn default device is used (individual graphics priority), and the first item is returned at the end.
        var current = NcnnDevices.FirstOrDefault(device => device.Index == NcnnGpuIndex)
                      ?? NcnnDevices.FirstOrDefault(device => device.Index == defaultIndex)
                      ?? NcnnDevices[0];
        if (SelectedNcnnDevice?.Index != current.Index) SelectedNcnnDevice = current;
    }

    /// <summary>
    ///     Read the capabilities of a single device versus the memory budget. The native call is placed in the background thread, and the result is returned to the UI thread application;
    ///     Query failure is downgraded to no details. The reason is displayed in the diagnostic area and device selection is not blocked.
    /// </summary>
    private async void RefreshDetails(int gpuIndex, bool force = false)
    {
        if (_disposed) return;
        if (!IsNcnnVulkan || !NcnnShimReady)
        {
            Interlocked.Increment(ref _detailsQueryGate);
            _detailsIndex = -1;
            NcnnDeviceDetails = null;
            NcnnHeapBudgetMB = 0;
            DeviceDetailsErrorText = "";
            return;
        }

        if (!force && _detailsIndex == gpuIndex) return;
        _detailsIndex = gpuIndex;

        var ticket = Interlocked.Increment(ref _detailsQueryGate);
        try
        {
            var details = await Task.Run(() => NcnnShim.QueryDeviceDetails(gpuIndex)).ConfigureAwait(true);
            var budget = details?.HeapBudgetMB ?? 0;
            if (budget == 0)
                budget = await Task.Run(() => NcnnShim.QueryHeapBudget(gpuIndex)).ConfigureAwait(true);
            if (_disposed || ticket != Volatile.Read(ref _detailsQueryGate)) return;
            NcnnDeviceDetails = details;
            NcnnHeapBudgetMB = budget;
            DeviceDetailsErrorText = "";
        }
        catch (Exception e)
        {
            if (_disposed || ticket != Volatile.Read(ref _detailsQueryGate)) return;
            NcnnDeviceDetails = null;
            NcnnHeapBudgetMB = 0;
            DeviceDetailsErrorText = e.Message;
        }
    }

    private void OnTuningChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        OnPropertyChanged(nameof(NcnnDeviceText));
        OnPropertyChanged(nameof(TuningChangeSummary));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnUseNcnnOcrChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectiveCombinationText));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnUseNcnnYoloChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectiveCombinationText));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnNcnnComputeModeChanged(NcnnComputeMode value)
    {
        OnPropertyChanged(nameof(IsNcnnVulkan));
        OnPropertyChanged(nameof(NcnnDeviceText));
        OnPropertyChanged(nameof(NcnnDeviceHint));
        EnsureDevices(force: true);
        RefreshDetails(NcnnGpuIndex, force: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnNcnnGpuIndexChanged(int value)
    {
        if (SelectedNcnnDevice?.Index != value)
            SelectedNcnnDevice = NcnnDevices.FirstOrDefault(device => device.Index == value);
        RefreshDetails(value, force: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedNcnnDeviceChanged(NcnnDeviceInfo? value)
    {
        if (value != null && NcnnGpuIndex != value.Index) NcnnGpuIndex = value.Index;
        OnPropertyChanged(nameof(NcnnDeviceText));
        OnPropertyChanged(nameof(CardSummary));
    }

    partial void OnNcnnDeviceDetailsChanged(NcnnDeviceDetails? value)
    {
        OnPropertyChanged(nameof(HasNcnnDeviceDetails));
        OnPropertyChanged(nameof(NcnnDetailRows));
        OnPropertyChanged(nameof(NcnnCapabilityText));
        OnPropertyChanged(nameof(CardSummary));
    }

    partial void OnNcnnHeapBudgetMBChanged(uint value) => OnPropertyChanged(nameof(NcnnHeapBudgetText));

    partial void OnNcnnStatusChanged(NcnnAvailability value)
    {
        OnPropertyChanged(nameof(NcnnShimReady));
        OnPropertyChanged(nameof(NcnnSummary));
        OnPropertyChanged(nameof(NcnnAssetsReady));
        OnPropertyChanged(nameof(NcnnAssetGroups));
        OnPropertyChanged(nameof(NcnnRuntimeText));
        OnPropertyChanged(nameof(NcnnApiText));
        OnPropertyChanged(nameof(CardStatus));
        OnPropertyChanged(nameof(CardSummary));
    }

    /// <summary>Read-only detection: Load the OCR det/rec model of the smallest bucket and output the real blob name and shape without affecting the business session. </summary>
    [RelayCommand]
    private async Task ProbeNcnnBlobsAsync()
    {
        if (IsProbing) return;
        if (!NcnnShimReady)
        {
            NcnnBlobText = "ncnn_shim.dll is missing and cannot be detected; please complete the runtime library first.";
            return;
        }

        IsProbing = true;
        NcnnBlobText = "Reading blob name of ncnn model...";
        try
        {
            var gpuIndex = IsNcnnCpu ? -1 : NcnnGpuIndex;
            var det = DetTuning.Snapshot();
            var rec = RecTuning.Snapshot();
            NcnnBlobText = await Task.Run(() => NcnnBlobProbe.Describe(null,
                NcnnAvailability.OcrModelDirectory, det, rec, gpuIndex));
        }
        catch (Exception ex)
        {
            NcnnBlobText = "Detection failed:" + ex.Message;
        }
        finally
        {
            IsProbing = false;
        }
    }

    /// <summary>Equipment details key value row; unknown fields are displayed as "Unknown" instead of leaving them blank to avoid table misalignment. </summary>
    private static IReadOnlyList<NcnnDetailRow> BuildDetailRows(NcnnDeviceDetails d) =>
    [
        new("Device name", d.Name),
        new("Device type", d.TypeName),
        new("Vendor / Device ID", $"{d.VendorText} / {d.DeviceIdText}"),
        new("Vulkan API version", d.ApiVersionText),
        new("Driver version", d.DriverVersionText),
        new("Driver name", string.IsNullOrWhiteSpace(d.DriverName) ? "unknown" : d.DriverName),
        new("计算 / 传输队列", string.Create(CultureInfo.InvariantCulture,
            $"{d.ComputeQueueCount} / {d.TransferQueueCount}")),
        new("unified queue", d.UnifiedComputeTransferQueue ? "Yes" : "No"),
        new("ReBAR (Video Memory Pass-through)", d.ResizableBarEnabled ? "Enabled" : "Not enabled"),
        new("image storage", d.SupportImageStorage ? "support" : "Not supported"),
        new("shader local memory", d.PreferShaderLocalMemory ? "priority use" : "Not used"),
        new("FP16", d.Fp16Text),
        new("INT8", d.Int8Text),
        new("INT16", d.Int16Text),
        new("BF16", d.SupportBf16Storage ? "storage support" : "Not supported"),
        new("Subgroup", string.Create(CultureInfo.InvariantCulture,
            $"{d.SubgroupSize}（{d.MinSubgroupSize}–{d.MaxSubgroupSize}）")),
        new("Subgroup capabilities", DescribeSubgroup(d)),
        new("共享内存 / 工作组", string.Create(CultureInfo.InvariantCulture,
            $"{d.MaxSharedMemorySize / 1024} KB / {d.MaxWorkgroupInvocations}")),
        new("Performance score", string.Create(CultureInfo.InvariantCulture, $"{d.RoughScore}")),
        new("Video memory budget", d.HeapBudgetMB == 0
            ? "unknown"
            : string.Create(CultureInfo.InvariantCulture, $"{d.HeapBudgetMB} MB"))
    ];

    private static string DescribeSubgroup(NcnnDeviceDetails d)
    {
        var parts = new List<string>(3);
        if (d.SupportSubgroupSizeControl) parts.Add("size control");
        if (d.SupportComputeFullSubgroups) parts.Add("full subgroups");
        if (d.SupportFpFastMath) parts.Add("fast math");
        return parts.Count == 0 ? "No additional abilities" : string.Join(" / ", parts);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // The token is incremented so that the background query results that are still in transit are discarded when they are returned to the UI thread.
        Interlocked.Increment(ref _deviceQueryGate);
        Interlocked.Increment(ref _detailsQueryGate);
        foreach (var tuning in NcnnTunings) tuning.Changed -= OnTuningChanged;
        Changed = null;
    }
}
