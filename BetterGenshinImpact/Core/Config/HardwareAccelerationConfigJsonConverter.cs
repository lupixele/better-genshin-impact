using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterGenshinImpact.Core.Recognition.ONNX;

namespace BetterGenshinImpact.Core.Config;

/// <summary>Isolate invalid inference fields within hardware settings, and cannot reset the entire user configuration due to a single field error. </summary>
public sealed class HardwareAccelerationConfigJsonConverter : JsonConverter<HardwareAccelerationConfig>
{
    public override HardwareAccelerationConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        try
        {
            var data = document.RootElement.Deserialize<SerializedConfiguration>(options);
            if (data == null) return new();
            return new()
            {
                FormatVersion = data.FormatVersion, InferenceDevice = data.InferenceDevice, CpuOcr = data.CpuOcr,
                // Global backend intent: The out-of-bounds value is returned to Onnx by the properties of PreferredBackend (the object initializer generates properties).
                PreferredBackend = data.PreferredBackend,
                // Backend sub-configuration is read independently: root deserialization does not parse the ncnn subtree (see SerializedConfiguration.Ncnn),
                // Prioritize nested nodes, and fall back to the default when missing or damaged (see NcnnConfigJson for details).
                Ncnn = NcnnConfigJson.Read(document.RootElement, options),
                Cpu = data.Cpu!, DirectML = data.DirectML!, OpenVINO = data.OpenVINO!, Cuda = data.Cuda!, TensorRT = data.TensorRT!,
                PaddleOcrCpu = data.PaddleOcrCpu ?? new(),
                ValidationState = data.ValidationState, VerifiedSignature = data.VerifiedSignature ?? "",
                ValidatedEngines = data.ValidatedEngines ?? [],
                LastFailedEngine = data.LastFailedEngine, LastValidationError = data.LastValidationError ?? ""
            };
        }
        catch (JsonException) { return new(); }
    }

    public override void Write(Utf8JsonWriter writer, HardwareAccelerationConfig value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(writer, new SerializedConfiguration
        {
            FormatVersion = value.FormatVersion, InferenceDevice = value.InferenceDevice, CpuOcr = value.CpuOcr,
            // The backend sub-configuration pre-generates JsonElement nodes (corresponding to delayed parsing on the read side): the public attribute is the nested node whitelist (no loops, the derived attribute is [JsonIgnore]).
            PreferredBackend = value.PreferredBackend,
            Ncnn = JsonSerializer.SerializeToElement(value.Ncnn, options),
            Cpu = value.Cpu, DirectML = value.DirectML, OpenVINO = value.OpenVINO, Cuda = value.Cuda, TensorRT = value.TensorRT,
            PaddleOcrCpu = value.PaddleOcrCpu,
            ValidationState = value.ValidationState, VerifiedSignature = value.VerifiedSignature,
            ValidatedEngines = value.ValidatedEngines,
            LastFailedEngine = value.LastFailedEngine, LastValidationError = value.LastValidationError
        }, options);

    private sealed class SerializedConfiguration
    {
        public SerializedConfiguration() { }
        public int FormatVersion { get; set; }
        public InferenceDeviceType InferenceDevice { get; set; }
        public bool CpuOcr { get; set; } = true;
        public InferenceBackend PreferredBackend { get; set; }
        // JsonElement? Delayed parsing: Root deserialization only captures ncnn original token and does not map entities.
        // Subtree damage will not cause the root read exception to be completely reset, and NcnnConfigJson.Read will partially fall back to the default.
        public JsonElement? Ncnn { get; set; }
        public InferenceEngineSettings? Cpu { get; set; }
        public PaddleOcrCpuConfig? PaddleOcrCpu { get; set; }
        public InferenceEngineSettings? DirectML { get; set; }
        public InferenceEngineSettings? OpenVINO { get; set; }
        public InferenceEngineSettings? Cuda { get; set; }
        public InferenceEngineSettings? TensorRT { get; set; }
        public InferenceValidationState ValidationState { get; set; }
        public string? VerifiedSignature { get; set; }
        public InferenceDeviceType[]? ValidatedEngines { get; set; }
        public InferenceDeviceType? LastFailedEngine { get; set; }
        public string? LastValidationError { get; set; }
    }
}
