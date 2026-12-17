using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.View;

public sealed record InferenceThreadChoice(int Count, string Name);
public sealed record PaddleOcrCpuModeChoice(PaddleOcrCpuMode Mode, string Name, string Description);

public partial class HardwareAccelerationViewModel : ObservableObject, IViewModel, IInferencePageContext, IDisposable
{
    private readonly InferenceRuntimeService _runtime;
    private readonly IOnnxRuntimeInstaller _installer;
    private readonly IInferenceDeviceDiscovery _devices;
    private readonly IInferenceModelDiagnostics _diagnostics;
    private readonly BgiOnnxFactory _factory;
    private readonly IConfigService _configService;
    private readonly IInferenceBenchmarkLeaseProvider _leases;
    private readonly IInferenceSettingsInteraction _interaction;
    private readonly DispatcherTimer _taskStatusTimer;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _operationCancellation;
    private Task _operation = Task.CompletedTask;
    private bool _disposed;

    public ObservableCollection<InferenceEngineCardViewModel> Engines { get; } = [];
    public ObservableCollection<InferenceBenchmarkResult> Results { get; } = [];
    public InferenceThreadChoice[] CpuThreadChoices { get; }
    public int MaxCpuThreads => Environment.ProcessorCount;

    // ---------------- Inference backend (ONNX Runtime / ncnn; per-purpose switch overridden in ncnn settings area) ----------------
    public ObservableCollection<InferenceBackendOptionViewModel> BackendOptions { get; } = [];

    /// <summary>Global backend intent draft; switch between draft only and switch default values ​​for each purpose, and write to PreferredBackend after application. </summary>
    [ObservableProperty] private InferenceBackend _selectedBackendDraft = InferenceBackend.Onnx;

    public bool IsOnnxBackend => SelectedBackendDraft == InferenceBackend.Onnx;
    public bool IsNcnnBackend => SelectedBackendDraft == InferenceBackend.Ncnn;

    /// <summary>ncnn settings (engine switch, calculation mode, three sets of tuning and product self-test). </summary>
    public NcnnSettingsViewModel NcnnSettings { get; }

    /// <summary>ncnn Whether the runtime library is ready: Determines whether "Apply and Restart" is available. </summary>
    private bool NcnnShimReady => NcnnSettings.NcnnShimReady;

    /// <summary>Enabling ncnn for any purpose requires the runtime library to be ready before it can be applied. </summary>
    private bool UsesNcnn => NcnnSettings.UsesNcnn;
    public PaddleOcrCpuModeChoice[] OcrCpuModeChoices { get; } =
    [
        new(PaddleOcrCpuMode.FollowGlobal, "Follow global settings", "Use the global number of threads in the CPU card."),
        new(PaddleOcrCpuMode.RuntimeAuto, "Runtime automatic scheduling", "Thread parameters are not specified and are determined by the ONNX Runtime."),
        new(PaddleOcrCpuMode.GameplayPriority, "Game smoothness priority", "Limit OCR parallel threads to reduce game frame drops."),
        new(PaddleOcrCpuMode.Custom, "Custom settings", "Specify the number of threads for text detection, text recognition and model nodes respectively.")
    ];
    public PaddleOcrCpuConfig PaddleOcrCpu { get; }
    public bool IsOcrCpuCustom => PaddleOcrCpu.Mode == PaddleOcrCpuMode.Custom;
    public bool IsOcrCpuConfigured => PaddleOcrCpu.Mode is PaddleOcrCpuMode.GameplayPriority or PaddleOcrCpuMode.Custom;
    public string OcrCpuPreview => PaddleOcrCpu.ToOptions().Describe(CpuThreads);
    public string OcrCpuApplicability => NcnnSettings.UseNcnnOcr
        ? "OCR currently uses an independent backend (ncnn), and the following CPU thread policy of ONNX Runtime does not take effect; it will take effect after turning off the 'OCR Use' switch in the ncnn settings area."
        : ForceCpuOcr || SelectedEngine?.IsCpu == true
            ? "CPU detection and identification session for PPOCR after application and restart."
            : "The current selection is to have OCR follow other engines; the following parameters are saved and take effect when PPOCR uses pure CPU.";
    public string OcrCpuModeHint => $"Current number of available logical processors: {Environment.ProcessorCount}." + (PaddleOcrCpu.Mode switch
    {
        PaddleOcrCpuMode.GameplayPriority => "Text detection uses half the number of logical processors; text recognition uses a quarter and is limited to 2 to 4 threads. Both models execute nodes sequentially, reducing OCR CPU spikes while retaining necessary performance.",
        PaddleOcrCpuMode.Custom => "The calculation threads for text detection and text recognition can be configured separately. 0 means automatically selected by ONNX Runtime; the number of model node threads only takes effect when node parallelism is enabled.",
        PaddleOcrCpuMode.RuntimeAuto => "The number of threads, execution mode and thread waiting strategy for OCR are not specified and are completely left to ONNX Runtime scheduling; the global number of threads in the CPU card will not be used for OCR.",
        _ => "OCR uses the same global thread count as other CPU models; a global thread count of 0 is automatically selected by the ONNX Runtime."
    });
    public string CurrentRuntimeText => _runtime.Current.Description;
    public string CurrentEngineName => _runtime.Current.Engine == InferenceDeviceType.Cpu ? "CPU" : _runtime.Current.Engine.ToString();
    /// <summary>Home page summary: The actual effective backend of OCR (ask the router directly, and resolve it in the same way as the business path). </summary>
    public string CurrentOcrText => InferenceBackendRouter.ResolveOcr(PaddleOcrService.PaddleOcrModelType.V6) switch
    {
        InferenceBackendRouter.OcrBackend.Ncnn => $"ncnn · {NcnnSettingsViewModel.SavedNcnnDeviceText(Config.Ncnn)} · PP-OCRv6 (fixed model)",
        _ => _runtime.Current.OcrDescription,
    };
    public string CurrentValidationText => _runtime.Current.Engine == InferenceDeviceType.Cpu
        ? "Built-in CPU · No additional verification required"
        : _runtime.IsCurrentValidated ? "Model compatibility check passed" : "Effective · Model compatibility check has not been completed yet";
    internal HardwareAccelerationConfig Config => _configService.Get().HardwareAccelerationConfig;
    public bool HasPendingChanges => _runtime.HasPendingRestart;
    public string PendingText
    {
        get
        {
            if (!HasPendingChanges) return "";
            var card = Engines.FirstOrDefault(c => c.Engine == Config.InferenceDevice) ?? Engines.First(c => c.IsCpu);
            var savedId = Config.GetEngineSettings(Config.InferenceDevice).DeviceId;
            var device = card.Devices.FirstOrDefault(d => d.Id == savedId)?.Name ?? savedId;
            var onnx = $"{card.Name} · {device}";
            return Config.PreferredBackend switch
            {
                InferenceBackend.Ncnn => $"ncnn · {NcnnSettingsViewModel.SavedNcnnDeviceText(Config.Ncnn)} · ONNX Runtime side {onnx}",
                _ => Config.Ncnn.UseOcr || Config.Ncnn.UseYolo
                    ? $"{onnx} · OCR {(Config.Ncnn.UseOcr ? "ncnn" : "ONNX Runtime")} / YOLO {(Config.Ncnn.UseYolo ? "ncnn" : "ONNX Runtime")}"
                    : onnx
            };
        }
    }
    public bool HasTreeImage => _diagnostics.HasDomainTreeImage;
    public string TreeImageText => HasTreeImage ? "Complete ancient tree Detect · Preheating 1 time, measuring 10 times" : "Test pictures to be provided";
    public string TreeBenchmarkEmptyText => HasTreeImage ? "No speed test results yet" : "After accessing the test image, the complete Detect time can be measured.";
    public string ValidationHint => HasTreeImage
        ? "After restarting, an ancient tree detection will be run to confirm that the selected runtime library and device can complete real reasoning; in case of failure, the CPU will be automatically rolled back. This check does not determine the actual execution device of each operator."
        : "After restarting, the OCR model will be run once to confirm that the selected runtime library and device can complete real reasoning; if it fails, the CPU will be automatically rolled back. This check does not determine the actual execution device of each operator.";
    public bool CanApply => !IsBusy && SelectedEngine is { SelectedDevice: not null, IsInstalled: true }
        && !(UsesNcnn && !NcnnShimReady)
        && (HasDraftChanges || HasPendingChanges);
    public string ApplyButtonText => HasPendingChanges && !HasDraftChanges ? "Restart now" : "Apply and restart";
    public string SelectionText => SelectedEngine == null ? "Please select an inference engine" : $"{SelectedEngine.Name} · {SelectedEngine.SelectedDevice?.Name ?? "No devices available yet"}";
    public string ApplyHint => IsBusy ? "Please wait for the current operation to end"
        : SelectedEngine == null ? "Click card selection engine"
        : !SelectedEngine.IsInstalled || SelectedEngine.SelectedDevice == null ? SelectedEngine.ApplyBlockReason
        : UsesNcnn && !NcnnShimReady ? "The ncnn runtime library is missing and cannot be applied; please complete ncnn_shim.dll or turn off the ncnn switch for the corresponding purpose."
        : HasDraftChanges ? "Not applied yet · Save and restart immediately or later"
        : HasPendingChanges ? "Settings saved · Waiting for reboot to take effect"
        : "Same as currently in effect";
    public string BenchmarkHint => !_leases.IsAvailable ? "The performance test will not be executed automatically; while the task is running, you can manually measure the speed after completing the task."
        : "性能测试不会自动执行；按当前生效配置（OCR / YOLO 的后端开关生效时走对应后端）预热 1 次并连续测量 10 次。";
    public InferenceBenchmarkResult? OcrResult => Results.FirstOrDefault(r => r.Scene == "OCR");
    public InferenceBenchmarkResult? TreeResult => Results.FirstOrDefault(r => r.Scene == "Ancient tree detection");
    public bool HasOcrResult => OcrResult != null;
    public bool HasTreeResult => TreeResult != null;
    private bool HasDraftChanges
    {
        get
        {
            if (SelectedEngine?.SelectedDevice == null) return false;
            // Draft changes to backend intents and configurations of each backend are counted as "not yet applied".
            if (SelectedBackendDraft != Config.PreferredBackend || NcnnSettings.HasDraftChanges)
                return true;
            if (HasPendingChanges)
            {
                var saved = Config.GetEngineSettings(Config.InferenceDevice);
                return SelectedEngine.Engine != Config.InferenceDevice || SelectedEngine.SelectedDevice.Id != saved.DeviceId
                    || ForceCpuOcr != Config.CpuOcr || CpuThreads != Config.Cpu.CpuThreads
                    || PaddleOcrCpu.ToOptions() != Config.PaddleOcrCpu.ToOptions()
                    || (SelectedEngine.SupportsCache && SelectedEngine.Settings.EnableModelCache != saved.EnableModelCache);
            }
            var current = _runtime.Current;
            return SelectedEngine.Engine != current.Engine || SelectedEngine.SelectedDevice.Id != current.Device.Id
                || ForceCpuOcr != current.CpuOcr || CpuThreads != current.CpuThreads
                || PaddleOcrCpu.ToOptions() != current.PaddleOcrCpu
                || (SelectedEngine.SupportsCache && SelectedEngine.Settings.EnableModelCache != current.EnableModelCache)
                || (!SelectedEngine.IsCpu && !string.Equals(SelectedEngine.RuntimeDirectory, current.RuntimeDirectory, StringComparison.OrdinalIgnoreCase));
        }
    }
    public bool CanBenchmark => !IsBusy && _leases.IsAvailable;
    public bool CanBenchmarkTree => CanBenchmark && HasTreeImage;
    public bool CanInteract => !IsBusy;
    /// <summary>When OCR uses an independent backend, "OCR uses CPU" and its thread policy do not participate in the effective path. </summary>
    public bool IsOcrCpuSwitchEnabled => CanInteract && !NcnnSettings.UseNcnnOcr;

    [ObservableProperty] private InferenceEngineCardViewModel? _selectedEngine;
    [ObservableProperty] private bool _forceCpuOcr;
    [ObservableProperty] private int _cpuThreads;
    [ObservableProperty] private bool _isOcrAdvancedExpanded;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOperationMessage))] private string _progressText = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _isProgressIndeterminate;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string _errorDetails = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorDetails);
    public bool HasOperationMessage => !string.IsNullOrWhiteSpace(ProgressText);

    public HardwareAccelerationViewModel(InferenceRuntimeService runtime, IOnnxRuntimeInstaller installer,
        IInferenceDeviceDiscovery devices, IInferenceModelDiagnostics diagnostics, BgiOnnxFactory factory, IConfigService configService,
        IInferenceBenchmarkLeaseProvider leases, IInferenceSettingsInteraction interaction)
    {
        _runtime = runtime;
        _installer = installer;
        _devices = devices;
        _diagnostics = diagnostics;
        _factory = factory;
        _configService = configService;
        _leases = leases;
        _interaction = interaction;
        _forceCpuOcr = Config.CpuOcr;
        _cpuThreads = Config.Cpu.CpuThreads;
        PaddleOcrCpu = PaddleOcrCpuConfig.FromOptions(Config.PaddleOcrCpu.ToOptions());
        _isOcrAdvancedExpanded = false;
        PaddleOcrCpu.PropertyChanged += OcrCpuSettingsChanged;
        CpuThreadChoices = Enumerable.Range(0, Environment.ProcessorCount + 1)
            .Select(i => new InferenceThreadChoice(i, i == 0 ? "Automatic (ORT default)" : i.ToString())).ToArray();
        foreach (var engine in Enum.GetValues<InferenceDeviceType>().Where(engine => engine.IsSelectable()))
        {
            var card = new InferenceEngineCardViewModel(engine, Config.GetEngineSettings(engine));
            card.PropertyChanged += CardChanged;
            card.Settings.PropertyChanged += CardSettingsChanged;
            Engines.Add(card);
        }
        // Backend card (ONNX Runtime / ncnn); ncnn sub-ViewModel hosts its settings area, and the draft is saved when Apply.
        foreach (var backend in Enum.GetValues<InferenceBackend>())
        {
            BackendOptions.Add(new InferenceBackendOptionViewModel(backend));
        }
        _selectedBackendDraft = Enum.IsDefined(Config.PreferredBackend) ? Config.PreferredBackend : InferenceBackend.Onnx;
        NcnnSettings = new NcnnSettingsViewModel(Config.Ncnn, this);
        NcnnSettings.Changed += NcnnSettingsChanged;
        // When the saved backend is ncnn, the corresponding detection is activated when the page is opened (device enumeration is executed asynchronously, without UI lag).
        if (SelectedBackendDraft != InferenceBackend.Onnx) ActivateSelectedBackend();
        // TensorRT is offline: the historical configuration may still be TRT before startup preparation, here fall back to the CPU card instead of throwing an exception directly.
        SelectedEngine = Engines.FirstOrDefault(card => card.Engine == Config.InferenceDevice)
            ?? Engines.First(card => card.IsCpu);
        _taskStatusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
            (_, _) => RefreshAvailability(), Dispatcher.CurrentDispatcher);
        _runtime.SettingsChanged += RuntimeSettingsChanged;
    }

    private void CardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InferenceEngineCardViewModel.SelectedDevice))
        {
            if (!IsBusy) SelectedEngine = (InferenceEngineCardViewModel)sender!;
            RefreshAvailability();
        }
    }
    private void CardSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsBusy && e.PropertyName == nameof(InferenceEngineSettings.EnableModelCache))
            SelectedEngine = Engines.First(card => ReferenceEquals(card.Settings, sender));
        RefreshAvailability();
    }
    partial void OnSelectedBackendDraftChanged(InferenceBackend value)
    {
        OnPropertyChanged(nameof(IsOnnxBackend)); OnPropertyChanged(nameof(IsNcnnBackend));
        // Global switching resets each purpose switch to the default value of the backend (enables the corresponding purpose, closes other backends), and each setting area can be overridden individually.
        if (value == InferenceBackend.Ncnn) { NcnnSettings.UseNcnnOcr = true; NcnnSettings.UseNcnnYolo = true; }
        else { NcnnSettings.UseNcnnOcr = false; NcnnSettings.UseNcnnYolo = false; }
        ActivateSelectedBackend();
        RefreshAvailability();
    }

    /// <summary>Activate corresponding asset and device detection when switching to the ncnn backend card (asynchronous, no UI stuck). </summary>
    private void ActivateSelectedBackend()
    {
        if (SelectedBackendDraft == InferenceBackend.Ncnn) NcnnSettings.Activate();
    }

    private void NcnnSettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        RefreshAvailability();
    }

    partial void OnForceCpuOcrChanged(bool value) => RefreshAvailability();
    partial void OnCpuThreadsChanged(int value) => RefreshAvailability();
    private void OcrCpuSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PaddleOcrCpuConfig.Mode) && PaddleOcrCpu.Mode == PaddleOcrCpuMode.Custom)
            IsOcrAdvancedExpanded = true;
        OnPropertyChanged(nameof(IsOcrCpuCustom));
        OnPropertyChanged(nameof(IsOcrCpuConfigured)); OnPropertyChanged(nameof(OcrCpuModeHint));
        RefreshAvailability();
    }
    private void RuntimeSettingsChanged(object? sender, EventArgs e)
    {
        if (!_taskStatusTimer.Dispatcher.CheckAccess())
        {
            _taskStatusTimer.Dispatcher.BeginInvoke(() => RuntimeSettingsChanged(sender, e));
            return;
        }
        if (_disposed) return;
        OnPropertyChanged(nameof(CurrentRuntimeText)); OnPropertyChanged(nameof(CurrentEngineName));
        OnPropertyChanged(nameof(CurrentOcrText));
        OnPropertyChanged(nameof(CurrentValidationText));
        OnPropertyChanged(nameof(HasPendingChanges)); OnPropertyChanged(nameof(PendingText));
        foreach (var card in Engines)
        {
            card.IsCurrent = card.Engine == _runtime.Current.Engine;
            card.HasFailure = Config.LastFailedEngine == card.Engine && !string.IsNullOrWhiteSpace(Config.LastValidationError)
                && !(card.IsCurrent && _runtime.IsCurrentValidated);
            if (card.IsCurrent && card.IsInstalled)
            {
                card.StatusText = card.IsCpu ? "Built-in · No installation required" : (_runtime.IsCurrentValidated ? "Model verification passed" : "Effective · Not verified");
                if (!card.HasFailure) card.Details = "The runtime library is ready. \n\nRuntime library directory: \n" + card.RuntimeDirectory;
            }
            else if (card.HasFailure)
            {
                card.StatusText = "Last verification failed";
                card.Details = Config.LastValidationError + "\n\nRuntime library directory: \n" + card.RuntimeDirectory;
            }
            else if (card.IsInstalled && string.IsNullOrWhiteSpace(card.ApplyBlockReason))
                card.StatusText = Config.ValidatedEngines.Contains(card.Engine) ? "Previously verified" : "Installed · Not yet verified";
        }
        RefreshBackendOptions();
        RefreshAvailability();
    }
    partial void OnSelectedEngineChanged(InferenceEngineCardViewModel? value)
    {
        foreach (var card in Engines) card.IsSelected = card == value;
        RefreshAvailability();
    }
    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInteract)); RefreshAvailability();
    }
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(CanBenchmark)); OnPropertyChanged(nameof(CanBenchmarkTree));
        OnPropertyChanged(nameof(ApplyHint)); OnPropertyChanged(nameof(ApplyButtonText)); OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(BenchmarkHint));
        OnPropertyChanged(nameof(OcrCpuPreview)); OnPropertyChanged(nameof(OcrCpuApplicability));
        OnPropertyChanged(nameof(CurrentOcrText)); OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(IsOcrCpuSwitchEnabled));
        // The child ViewModel refreshes the device and details by itself (with an internal index cache) and synchronizes the top backend card state.
        NcnnSettings.CanInteract = CanInteract;
        NcnnSettings.Refresh();
        RefreshBackendOptions();
    }

    /// <summary>The current/missing status of the backend card. </summary>
    private void RefreshBackendOptions()
    {
        var pending = HasPendingChanges;
        foreach (var option in BackendOptions)
        {
            option.IsCurrent = option.Backend == Config.PreferredBackend;
            option.IsBlocked = option.Backend == InferenceBackend.Ncnn && !NcnnSettings.NcnnShimReady;
            option.StatusText = option.Backend == InferenceBackend.Ncnn
                ? NcnnSettings.CardSummary + (option.IsCurrent && pending ? "· Pending restart" : "")
                : option.IsCurrent ? (pending ? $"{Config.InferenceDevice} · Pending restart" : "currently in use") : "";
        }
    }

    /// <summary>Operation shell for backend ViewModel reuse (IsBusy/Progress/Cancel semantics are consistent with the page). </summary>
    public Task RunOperationAsync(Func<CancellationToken, Task> action) => RunAsync(action);

    public async Task<bool> ConfirmDownloadAsync(IReadOnlyList<RuntimeDownloadPackage> packages)
        => await _interaction.ConfirmDownloadAsync(packages, false);

    public void ReportProgress(string message, double percentage, bool indeterminate)
    {
        ProgressText = message;
        ProgressValue = percentage;
        IsProgressIndeterminate = indeterminate;
    }

    [RelayCommand]
    private async Task ShowEngineDetailsAsync(InferenceEngineCardViewModel card)
        => await ThemedMessageBox.ShowAsync($"{card.StatusText}\n\n{card.Details}\n\n{card.DeviceMessage}",
            $"{card.Name} · Runtime information", MessageBoxButton.OK,
            card.HasFailure ? ThemedMessageBox.MessageBoxIcon.Warning : ThemedMessageBox.MessageBoxIcon.Information);

    [RelayCommand]
    private async Task ShowErrorAsync() => await ThemedMessageBox.ShowAsync(ErrorDetails, "Operation details", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error);

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(token => RefreshCoreAsync(token));

    private async Task RefreshCoreAsync(CancellationToken token, InferenceEngineCardViewModel? updatedCard = null)
    {
        ProgressText = "Detecting runtime libraries and devices...";
        // Backend asset detection is handed over to child ViewModels; devices are re-enumerated when ncnn configuration has been activated (ncnn Vulkan).
        NcnnSettings.ReloadAssets(NcnnSettings.IsActive || NcnnSettings.IsNcnnBackend);
        // After the download is completed, only the changed engine will be refreshed to avoid detection of other runtime libraries from holding up "Apply and Restart". Manual detection prioritizes selected cards.
        var cards = updatedCard != null ? new[] { updatedCard } : Engines.OrderByDescending(card => card == SelectedEngine).ToArray();
        foreach (var card in cards)
        {
            var installation = _installer.Inspect(card.Engine);
            card.RuntimeDirectory = installation.Directory;
            card.IsInstalled = installation.State == InferenceInstallationState.Installed;
            card.ApplyBlockReason = installation.State switch
            {
                InferenceInstallationState.Missing => "Please download the runtime library first and then apply the settings",
                InferenceInstallationState.MissingDependencies => "The runtime library has been installed, but you still need to click 'Complete supporting dependencies'",
                _ => "Identifying supported devices..."
            };
            card.CanDownload = installation.State == InferenceInstallationState.Missing && !card.IsCpu;
            card.CanCompleteDependencies = installation.State == InferenceInstallationState.MissingDependencies;
            card.IsCurrent = card.Engine == _runtime.Current.Engine;
            card.HasFailure = Config.LastFailedEngine == card.Engine && Config.LastValidationError.Length > 0
                && !(card.IsCurrent && _runtime.IsCurrentValidated);
            card.Details = installation.Description + "\n\nRuntime library directory: \n" + installation.Directory;
            card.StatusText = installation.State == InferenceInstallationState.Missing ? "DLL not installed" : "Incomplete supporting dependencies";
            if (card.HasFailure)
            {
                card.StatusText = "Last verification failed";
                card.Details += "\n\nLast verification result (history): \n" + Config.LastValidationError;
            }
            else if (card.IsCurrent && card.IsInstalled)
                card.StatusText = card.IsCpu ? "Built-in · No installation required" : (_runtime.IsCurrentValidated ? "Model verification passed" : "Effective · Not verified");
            else if (card.IsInstalled)
                card.StatusText = Config.ValidatedEngines.Contains(card.Engine) ? "Previously verified" : "Installed · Not yet verified";
            var preferred = card.SelectedDevice?.Id ?? card.Settings.DeviceId;
            try
            {
                var found = await Task.Run(() => _devices.GetDevices(card.Engine, installation.Directory), token);
                card.UpdateDevices(found, preferred);
                if (card.IsInstalled) card.ApplyBlockReason = found.Count == 0 ? "No supported device found, please check card details" : "";
                card.DeviceMessage = found.Count == 0 ? (card.IsInstalled ? "No supported device found, please check details." : "The device will be automatically recognized after installation is complete.") : $"{found.Count} supported devices found";
                if (card.IsInstalled && found.Count == 0) card.StatusText = "No supported device found";
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                card.UpdateDevices([], preferred);
                card.ApplyBlockReason = "Device detection failed, please check card details";
                card.HasFailure = true;
                card.StatusText = "Device detection failed";
                card.DeviceMessage = "Please view details and check device drivers and runtime libraries.";
                card.Details += "\n\nDevice detection error: \n" + e;
            }
        }
        OnPropertyChanged(nameof(HasTreeImage)); OnPropertyChanged(nameof(TreeImageText)); OnPropertyChanged(nameof(TreeBenchmarkEmptyText));
        OnPropertyChanged(nameof(ValidationHint)); OnPropertyChanged(nameof(PendingText));
        ProgressText = "Runtime and device information has been updated.";
        await Task.Run(() => _installer.CleanupInstalledDownloadsAsync(token), token);
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (!CanApply || SelectedEngine == null) return;
        await RunAsync(async token =>
        {
            ProgressText = "Saving inference settings...";
            // The backend intent and ncnn sub-configuration are included in the same Apply, making "not yet applied/to be restarted" consistent for all backends.
            if (HasDraftChanges)
            {
                _runtime.Apply(SelectedEngine.Engine, SelectedEngine.Settings, ForceCpuOcr, CpuThreads,
                    PaddleOcrCpu.ToOptions(), NcnnSettings.BuildDraft().Normalize(), SelectedBackendDraft);
                // The draft will be marked as a baseline only if the save is successful. If it fails, the "Not Applied" status will be retained for the user to try again.
                NcnnSettings.AcceptBaseline();
            }
            ProgressText = "The settings have been saved and are waiting for restart to take effect.";
            await OfferRestartAsync();
        });
    }

    [RelayCommand]
    private async Task UseCpuAsync()
    {
        if (IsBusy) return;
        SelectedEngine = Engines.First(card => card.IsCpu);
        ForceCpuOcr = true; CpuThreads = 0;
        // Restore the default and exit ncnn at the same time (the global intent and purpose switches are returned to the factory together) to prevent residual switches from continuing to route after restarting.
        SelectedBackendDraft = InferenceBackend.Onnx;
        NcnnSettings.ResetToDefault();
        var defaults = new PaddleOcrCpuOptions().Normalize();
        PaddleOcrCpu.Mode = defaults.Mode;
        PaddleOcrCpu.DetectionThreads = defaults.DetectionThreads;
        PaddleOcrCpu.RecognitionThreads = defaults.RecognitionThreads;
        PaddleOcrCpu.InterOpThreads = defaults.InterOpThreads;
        PaddleOcrCpu.ParallelExecution = defaults.ParallelExecution;
        PaddleOcrCpu.AllowSpinning = defaults.AllowSpinning;
        await ApplyAsync();
    }

    [RelayCommand]
    private async Task RestartAsync()
    {
        if (!IsBusy && HasPendingChanges) await RunAsync(_ => OfferRestartAsync());
    }

    private async Task OfferRestartAsync()
    {
        if (await _interaction.ConfirmRestartAsync(PendingText, ValidationHint, CurrentEngineName, !_leases.IsAvailable)
            && !_lifetime.IsCancellationRequested) _interaction.Restart();
    }

    [RelayCommand]
    private async Task DownloadRuntimeAsync(InferenceEngineCardViewModel card) => await DownloadAsync(card, false);
    [RelayCommand]
    private async Task CompleteDependenciesAsync(InferenceEngineCardViewModel card) => await DownloadAsync(card, true);

    private async Task DownloadAsync(InferenceEngineCardViewModel card, bool dependencies)
    {
        if (IsBusy) return;
        SelectedEngine = card;
        await RunAsync(async token =>
        {
            ProgressText = "Getting download list...";
            var packages = await _installer.GetDownloadPlanAsync(card.Engine, dependencies, token);
            if (packages.Count == 0) { await RefreshCoreAsync(token, card); ProgressText = "The required components have been installed and the device information has been updated."; return; }
            if (!await _interaction.ConfirmDownloadAsync(packages, dependencies)) return;
            token.ThrowIfCancellationRequested();
            var progress = new Progress<RuntimeDownloadProgress>(p =>
            {
                ProgressText = p.Message; ProgressValue = p.Percentage; IsProgressIndeterminate = p.Total <= 0;
            });
            await Task.Run(() => _installer.InstallAsync(card.Engine, packages, progress, token), token);
            // Installation, identification and button update belong to the same operation, and the refresh cannot be lost during the IsBusy switch.
            await RefreshCoreAsync(token, card);
            ProgressText = card.IsInstalled && card.SelectedDevice != null
                ? $"{card.Name} It is ready, click 'Apply and Restart' to use."
                : card.ApplyBlockReason;
        });
    }

    [RelayCommand] private async Task BenchmarkOcrAsync() => await BenchmarkAsync(InferenceBenchmarkScene.Ocr);
    [RelayCommand] private async Task BenchmarkTreeAsync() => await BenchmarkAsync(InferenceBenchmarkScene.DomainTree);
    private async Task BenchmarkAsync(InferenceBenchmarkScene scene)
    {
        if (!CanBenchmark || (scene == InferenceBenchmarkScene.DomainTree && !HasTreeImage)) return;
        await RunAsync(async token =>
        {
            var progress = new Progress<InferenceBenchmarkProgress>(p =>
            {
                ProgressText = $"{p.Scene} · {p.Completed}/{p.Total}";
                ProgressValue = 100d * p.Completed / p.Total;
                IsProgressIndeterminate = false;
            });
            var result = await _diagnostics.BenchmarkAsync(scene, _factory.ForCurrentRuntime(), progress, token);
            foreach (var previous in Results.Where(r => r.Scene == result.Scene).ToArray()) Results.Remove(previous);
            Results.Add(result);
            OnPropertyChanged(nameof(OcrResult)); OnPropertyChanged(nameof(TreeResult));
            OnPropertyChanged(nameof(HasOcrResult)); OnPropertyChanged(nameof(HasTreeResult));
            ProgressText = "The speed test is completed and the results are from the currently effective configuration.";
        });
    }

    private Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (IsBusy || _disposed) return Task.CompletedTask;
        IsBusy = true; ErrorDetails = ""; ProgressValue = 0; IsProgressIndeterminate = true;
        _operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        return _operation = ExecuteAsync(action, _operationCancellation);
    }
    private async Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationTokenSource cancellation)
    {
        try { await action(cancellation.Token); }
        catch (OperationCanceledException) { ProgressText = "The operation has been canceled and the test resources have been released; the download progress is retained for the next resumption."; }
        catch (Exception e) { ProgressText = "Operation failed:" + e.Message; ErrorDetails = e.ToString(); }
        finally
        {
            _operationCancellation = null; cancellation.Dispose(); IsBusy = false; IsProgressIndeterminate = false;
        }
    }
    [RelayCommand] private void Cancel() { _operationCancellation?.Cancel(); ProgressText = "Canceling, waiting for the current operation to end safely..."; }

    [RelayCommand]
    private void OpenRuntimeFolder()
    {
        try
        {
            Directory.CreateDirectory(_installer.PluginsDirectory);
            using var process = Process.Start("explorer.exe", _installer.PluginsDirectory);
        }
        catch (Exception e) { ThemedMessageBox.Show($"Unable to open runtime directory: {e.Message}", "Failed to open directory"); }
    }
    [RelayCommand]
    public void OnOpenCacheFolder()
    {
        Directory.CreateDirectory(ResolvedInferenceRuntime.ModelCacheDirectory);
        using var process = Process.Start("explorer.exe", ResolvedInferenceRuntime.ModelCacheDirectory);
    }

    public async Task StopAsync() { _lifetime.Cancel(); await _operation; }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _lifetime.Cancel(); _taskStatusTimer.Stop();
        _runtime.SettingsChanged -= RuntimeSettingsChanged;
        PaddleOcrCpu.PropertyChanged -= OcrCpuSettingsChanged;
        NcnnSettings.Changed -= NcnnSettingsChanged;
        NcnnSettings.Dispose();
        foreach (var card in Engines)
        {
            card.PropertyChanged -= CardChanged;
            card.Settings.PropertyChanged -= CardSettingsChanged;
        }
        _lifetime.Dispose();
    }
}
