// ReSharper disable InconsistentNaming
using System.Linq;
using System.Text.Json.Serialization;


namespace BetterGenshinImpact.Core.Recognition.ONNX;

[JsonConverter(typeof(InferenceDeviceTypeJsonConverter))]
public enum InferenceDeviceType
{
    // The configuration number of the existing backend is maintained. The number 2 of the old GPU is no longer reused, and the CPU is rolled back when reading.
    Cpu = 0,
    DirectML = 1,
    OpenVINO = 3,
    CUDA = 4,
    // The inference speed of TensorRT is extremely slow (the engine needs to be built for the first time, so the waiting time is longer), and it has been offline from the settings page and homepage:
    // This option is no longer provided on the interface, and the historical configuration automatically rolls back the CPU during the startup preparation phase. The enumeration number, runtime library and provider code are retained for easy recovery in the future.
    TensorRT = 5
}

/// <summary>
/// The scope of the inference engine available on the interface. It took too long to build the TensorRT engine for the first time, and it has been offline from the settings page and homepage;
/// The enumeration number, runtime library and provider code are retained for easy recovery in the future.
/// </summary>
public static class InferenceDeviceTypeExtensions
{
    /// <summary>The setting page and homepage allow users to select inference engines, and the order is the interface order. </summary>
    public static readonly InferenceDeviceType[] Selectable =
        [InferenceDeviceType.Cpu, InferenceDeviceType.DirectML, InferenceDeviceType.OpenVINO, InferenceDeviceType.CUDA];

    public static bool IsSelectable(this InferenceDeviceType engine) => Selectable.Contains(engine);
}
