using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

/// <summary>
/// Preserve existing numeric configuration formats; old GPUs, unknown enumeration values, and unrecognized settings only fall back on inference types,
/// Do not let compatibility issues with a single field cause the entire configuration to fail to be read.
/// </summary>
public sealed class InferenceDeviceTypeJsonConverter : JsonConverter<InferenceDeviceType>
{
    public override bool HandleNull => true;

    public override InferenceDeviceType Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
        {
            var value = (InferenceDeviceType)number;
            return Enum.IsDefined(value) ? value : InferenceDeviceType.Cpu;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var name = reader.GetString();
            // Enums without Flags can also parse comma combinations, inferred types only accept an explicit option.
            if (name is not null && !name.Contains(',') &&
                Enum.TryParse<InferenceDeviceType>(name, true, out var value) && Enum.IsDefined(value))
                return value;
        }

        // Consume the entire node on the wrong object or array value and continue reading other fields in the same configuration.
        reader.Skip();
        return InferenceDeviceType.Cpu;
    }

    public override void Write(Utf8JsonWriter writer, InferenceDeviceType value, JsonSerializerOptions options)
    {
        writer.WriteNumberValue(Enum.IsDefined(value) ? (int)value : (int)InferenceDeviceType.Cpu);
    }
}
