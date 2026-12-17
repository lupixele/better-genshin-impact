using BetterGenshinImpact.Core.Config;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>The "Inference Backend" card at the top: ONNX Runtime and ncnn are displayed at the same level. </summary>
public partial class InferenceBackendOptionViewModel(InferenceBackend backend) : ObservableObject
{
    public InferenceBackend Backend { get; } = backend;

    // The engine display names are unified as "ONNX Runtime", "OpenVINO" and "ncnn" (all lowercase);
    // Vulkan/CPU belongs to the computing mode of ncnn, and the device selection belongs to the respective setting area of ​​OpenVINO/ONNX without entering the engine name.
    public string Name => Backend == InferenceBackend.Ncnn ? "ncnn" : "ONNX Runtime";

    public string Description => Backend == InferenceBackend.Ncnn
        ? "The converted model can be executed with a Vulkan graphics card or native CPU with stable speed and is not affected by ONNX Runtime scheduling."
        : "Choose CPU, DirectML, OpenVINO or CUDA by device for best compatibility, adjustable threading and caching.";

    public string Tagline => Backend == InferenceBackend.Ncnn
        ? "计算模式：Vulkan 显卡 / CPU"
        : "按显卡/处理器挑选执行设备";

    [ObservableProperty] private bool _isCurrent;
    [ObservableProperty] private bool _isBlocked;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _statusText = "";
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusText);
}
