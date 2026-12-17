using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Service.Interface;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>Each time you open the settings page, create an independent draft and cancel source. The dependencies are injected by the container and released after the window is closed. </summary>
public sealed class HardwareAccelerationViewModelFactory(
    InferenceRuntimeService runtime, IOnnxRuntimeInstaller installer, IInferenceDeviceDiscovery devices,
    IInferenceModelDiagnostics diagnostics, BgiOnnxFactory factory, IConfigService configService,
    IInferenceBenchmarkLeaseProvider leases, IInferenceSettingsInteraction interaction)
{
    public HardwareAccelerationViewModel Create() => new(runtime, installer, devices, diagnostics, factory, configService, leases,
        interaction);
}
