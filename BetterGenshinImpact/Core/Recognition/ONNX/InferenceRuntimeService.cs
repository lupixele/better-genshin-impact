using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.Ncnn;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary> is only a prompt for this startup and does not recover from persistent historical verification errors. </summary>
public sealed record InferenceStartupStatus(string FallbackMessage, bool IsMainInstance = true);

/// <summary>The device configuration is released first; friendly verification after the main window is loaded is not a prerequisite for service initialization. </summary>
public sealed class InferenceRuntimeService(
    IConfigService configService, IOnnxRuntimeSelection loader, IInferenceDeviceDiscovery devices,
    IInferenceModelDiagnostics diagnostics, ILogger<BgiOnnxFactory> logger, InferenceStartupStatus? startupStatus = null) : IDisposable
{
    private sealed record PublishedRuntime(ResolvedInferenceRuntime Runtime, bool IsValidated);

    private PublishedRuntime? _published;
    private readonly object _initializationLock = new();
    private readonly object _settingsLock = new();
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _initializationTask;
    private Task? _validationTask;
    private long _settingsRevision;
    private long _startupRevision;
    private PublishedRuntime Published => Volatile.Read(ref _published)
        ?? throw new InvalidOperationException("Inference initialization has not been completed.");
    public ResolvedInferenceRuntime Current => Published.Runtime;
    public bool IsReady => Volatile.Read(ref _published) != null;
    public bool IsStopping => _lifetime.IsCancellationRequested;
    public bool IsCurrentValidated => Volatile.Read(ref _published)?.IsValidated ?? false;
    public bool HasPendingRestart => Interlocked.Read(ref _settingsRevision) != Interlocked.Read(ref _startupRevision);
    public string StartupMessage { get; private set; } = startupStatus?.FallbackMessage ?? "";
    public event EventHandler? SettingsChanged;
    private bool IsMainInstance => startupStatus?.IsMainInstance ?? true;
    private HardwareAccelerationConfig Config => configService.Get().HardwareAccelerationConfig;

    public static InferenceStartupStatus PrepareStartup(HardwareAccelerationConfig config, bool isMainInstance = true)
    {
        var fallbackMessage = "";
        config.LastValidationError ??= "";
        config.VerifiedSignature ??= "";
        config.ValidatedEngines ??= [];
        // Added separate correction of OCR parameters to avoid invalid ratio or loss of other engine settings when switching to a processor with fewer cores.
        config.PaddleOcrCpu = PaddleOcrCpuConfig.FromOptions((config.PaddleOcrCpu ?? new()).ToOptions().Normalize());
        // The out-of-bounds correction, runtime verification and default value alignment of the ncnn back-terminal configuration are all completed in its Startup.
        var ncnnMessage = NcnnStartup.Prepare(config.Ncnn ??= new());
        fallbackMessage = JoinStartupMessages(fallbackMessage, ncnnMessage);
        if (config.IsExpectedConfiguration && !string.IsNullOrWhiteSpace(config.VerifiedSignature))
        {
            // Compatible with existing single verification signatures: only restore historical success records that match the saved parameters.
            foreach (var engine in Enum.GetValues<InferenceDeviceType>().Where(engine => engine != InferenceDeviceType.Cpu))
            {
                var settings = config.GetEngineSettings(engine);
                if (string.IsNullOrWhiteSpace(settings.DeviceId)) continue;
                if (InferenceRuntimeFingerprint.Compute(config, engine) == config.VerifiedSignature)
                    config.RecordValidatedEngine(engine);
            }
        }
        if (!config.IsExpectedConfiguration)
        {
            config.ResetToDefaults();
            config.LastFailedEngine = null;
            config.LastValidationError = "";
        }
        else if (!config.InferenceDevice.IsSelectable())
        {
            // TensorRT is offline: only the effective engine is changed back to CPU, and the saved device parameters of other engines remain unchanged.
            var retiredEngine = config.InferenceDevice;
            config.SwitchToCpu();
            config.LastFailedEngine = null;
            config.LastValidationError = "";
            fallbackMessage = $"{retiredEngine} The inference engine has stopped being provided (it took too long to build the engine for the first time), and the CPU has been used this time. \r\n\r\n" +
                              "Please select another engine in 'Hardware Acceleration Settings' on the homepage and try again.";
        }
        else if (isMainInstance && config.ValidationState == InferenceValidationState.Validating)
        {
            var failedEngine = config.InferenceDevice;
            config.SwitchToCpu();
            config.LastFailedEngine = failedEngine;
            config.LastValidationError = "The last inference verification was not completed normally and the CPU was rolled back.";
            fallbackMessage = $"{failedEngine} The last inference verification was not completed normally, and the CPU has been used this time.";
        }
        // PendingRestart remains as is before the window loads, and Validating is logged only when validation actually starts.
        return new(fallbackMessage, isMainInstance);
    }

    private static string JoinStartupMessages(string left, string right)
        => string.IsNullOrEmpty(left) ? right
            : string.IsNullOrEmpty(right) ? left
            : left + "\r\n\r\n" + right;

    /// <summary>Only prepares equipment and effective configurations, does not create models, run inference or pop up prompts. </summary>
    public Task InitializeAsync(CancellationToken token = default)
    {
        lock (_initializationLock) return _initializationTask ??= InitializeCoreAsync(token);
    }

    private async Task InitializeCoreAsync(CancellationToken token)
    {
        if (IsReady) return;
        var config = Config;
        // LastValidationError is only used to set the historical details of the page, and cannot pretend to be a pop-up window after the failure of this startup.
        if (loader.InferenceDevice != config.InferenceDevice)
        {
            FallBack(config.InferenceDevice, "Runtime library loading",
                string.IsNullOrWhiteSpace(loader.FailureReason)
                    ? "The selected runtime library cannot be loaded or the dependencies are incomplete. Please re-detect and complete the dependencies in the hardware acceleration settings."
                    : loader.FailureReason,
                loader.StatusText);
            return;
        }
        try
        {
            var selected = config.GetEngineSettings(config.InferenceDevice);
            var found = await Task.Run(() => devices.GetDevices(config.InferenceDevice, loader.RuntimeDirectory), token);
            var device = found.FirstOrDefault(d => d.Id == selected.DeviceId)
                ?? throw new InvalidOperationException("The saved inference device is unavailable, please select a device again.");
            var runtime = ResolvedInferenceRuntime.Resolve(config, device, loader.RuntimeDirectory);
            var isValidated = runtime.Engine == InferenceDeviceType.Cpu
                || (config.ValidationState == InferenceValidationState.None && config.VerifiedSignature == runtime.Fingerprint);
            _startupRevision = Interlocked.Read(ref _settingsRevision);
            Volatile.Write(ref _published, new(runtime, isValidated));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            logger.LogWarning(e, "[ONNX] Inference device initialization failed, falling back to CPU");
            var reason = e.Message.Contains("Device unavailable", StringComparison.Ordinal)
                ? e.Message
                : "Unable to initialize saved inference device, please reselect the device in hardware acceleration settings.";
            FallBack(config.InferenceDevice, "Device initialization", reason, e.Message);
        }
    }

    /// <summary> Called only by MainWindowViewModel.OnLoaded of the main instance; repeated calls share the same task. </summary>
    public Task ValidatePendingAsync(CancellationToken token = default)
    {
        if (!IsMainInstance) return Task.CompletedTask;
        lock (_initializationLock) return _validationTask ??= ValidatePendingCoreAsync(token);
    }

    private async Task ValidatePendingCoreAsync(CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        await InitializeAsync(linked.Token);
        var published = Published;
        if (published.IsValidated)
        {
            if (!HasPendingRestart && Config.ValidationState == InferenceValidationState.PendingRestart)
            {
                Config.ValidationState = InferenceValidationState.None;
                configService.Save();
                SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
            return;
        }
        var runtime = published.Runtime;
        bool ownsSavedSettings;
        lock (_settingsLock)
        {
            ownsSavedSettings = _settingsRevision == _startupRevision;
            if (ownsSavedSettings) Config.ValidationState = InferenceValidationState.Validating;
        }
        // The state under verification must be put to disk first. If the native call is abnormally interrupted, it can be safely rolled back at the next startup.
        if (ownsSavedSettings) configService.Save();
        try
        {
            // The missing image is not an engine failure: the ancient tree scene still needs to be accessed, and the engine must be verified through an independent OCR session first.
            var factory = new BgiOnnxSessionFactory(logger, runtime);
            if (diagnostics.HasDomainTreeImage)
                await diagnostics.ValidateTreeAsync(factory, linked.Token).ConfigureAwait(false);
            else
                await diagnostics.ValidateOcrAsync(factory, linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            lock (_settingsLock)
            {
                Volatile.Write(ref _published, published with { IsValidated = true });
                ownsSavedSettings = _settingsRevision == _startupRevision;
                // Even if other engines are saved during verification, this success record will be retained; new settings to be restarted will not be overwritten.
                Config.RecordValidatedEngine(runtime.Engine);
                if (ownsSavedSettings)
                {
                    Config.VerifiedSignature = runtime.Fingerprint;
                    Config.ValidationState = InferenceValidationState.None;
                    Config.LastFailedEngine = null;
                    Config.LastValidationError = "";
                }
            }
            configService.Save();
        }
        catch (OperationCanceledException)
        {
            // Normal exit to cancel friendly verification does not mean that the engine is unavailable, and the settings to be verified are retained for the next main instance to load.
            lock (_settingsLock)
            {
                ownsSavedSettings = _settingsRevision == _startupRevision;
                if (ownsSavedSettings) Config.ValidationState = InferenceValidationState.PendingRestart;
            }
            if (ownsSavedSettings) configService.Save();
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "[ONNX] The main window inference verification failed and the CPU was rolled back");
            var validationError = e as InferenceValidationException;
            FallBack(runtime.Engine,
                validationError?.Scene ?? "Model validation",
                validationError?.UserReason ?? "An error occurred while loading or running the validation model, detailed errors were logged to the hardware acceleration settings and logs.",
                e.ToString(),
                _startupRevision);
        }
        finally { SettingsChanged?.Invoke(this, EventArgs.Empty); }
    }

    private void FallBack(InferenceDeviceType engine, string stage, string userReason, string technicalDetails,
        long? validationRevision = null)
    {
        lock (_settingsLock)
        {
            // Non-primary instances can only roll back the runtime snapshot of the process and cannot overwrite the persistence settings shared by the primary instance.
            if (IsMainInstance)
            {
                // The user may have saved new settings during verification, and old verification results cannot overwrite the selection for the next launch.
                if (validationRevision == null || _settingsRevision == validationRevision)
                {
                    Config.SwitchToCpu();
                }
                Config.LastFailedEngine = engine;
            }
            if (IsMainInstance)
                Config.LastValidationError = $"Failure link: {stage}\r\n Reason for failure: {userReason}\r\n\r\nTechnical details: {technicalDetails}";
            StartupMessage = $"{engine} Acceleration verification failed and has been automatically switched to CPU. \r\n\r\n" +
                             $"Failure link: {stage}\r\n Reason for failure: {userReason}\r\n\r\n" +
                             "The software can still be used normally. You can continue to use the CPU, or select another device in 'Hardware Acceleration Settings' on the home page and try again.";
            var cpu = ResolvedInferenceRuntime.Cpu(Config.Cpu.CpuThreads, Config.PaddleOcrCpu.ToOptions(),
                loader.RuntimeDirectory);
            Volatile.Write(ref _published, new(cpu, true));
        }
        if (IsMainInstance) configService.Save();
    }

    public void Apply(InferenceDeviceType engine, InferenceEngineSettings settings, bool cpuOcr, int cpuThreads,
        PaddleOcrCpuOptions? paddleOcrCpu = null, NcnnBackendSettings? ncnn = null,
        InferenceBackend preferredBackend = InferenceBackend.Onnx)
    {
        if (!Enum.IsDefined(engine) || string.IsNullOrWhiteSpace(settings.DeviceId) || cpuThreads < 0 || cpuThreads > Environment.ProcessorCount)
            throw new ArgumentException("Inference settings are not as expected.");
        if (paddleOcrCpu is { IsValid: false }) throw new ArgumentException("OCR CPU thread policy parameters are not as expected.");
        if (ncnn is { IsValid: false }) throw new ArgumentException("ncnn backend parameters are not as expected.");
        // TensorRT is offline: no caller can switch the active engine back to this engine.
        if (!engine.IsSelectable()) throw new ArgumentException($"{engine} The inference engine has stopped being provided, please choose another engine.");
        lock (_settingsLock)
        {
            _settingsRevision++;
            var config = Config;
            var target = config.GetEngineSettings(engine);
            target.DeviceId = settings.DeviceId;
            target.EnableModelCache = settings.EnableModelCache;
            config.Cpu.CpuThreads = cpuThreads;
            if (paddleOcrCpu != null) config.PaddleOcrCpu = PaddleOcrCpuConfig.FromOptions(paddleOcrCpu);
            // Backend intents share one save and one revision with ncnn parameters and ONNX settings, making "apply and restart" consistent for all backends.
            // Writing a deep copy: Subsequent modifications to the draft object must not affect the saved configuration.
            config.PreferredBackend = Enum.IsDefined(preferredBackend) ? preferredBackend : InferenceBackend.Onnx;
            if (ncnn != null) config.Ncnn.ApplySettings(ncnn);
            config.CpuOcr = cpuOcr;
            config.InferenceDevice = engine;
            config.FormatVersion = 1;
            config.ValidationState = InferenceValidationState.PendingRestart;
        }
        configService.Save();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopAsync()
    {
        _lifetime.Cancel();
        Task? validation;
        lock (_initializationLock) validation = _validationTask;
        if (validation != null) await validation;
    }

    public void Dispose() => _lifetime.Dispose();
}
