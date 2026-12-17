using System.Text.Json;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     JSON reading of ncnn configuration: Fallback to default configuration when nested nodes are missing or damaged.
///     Independent from <see cref="HardwareAccelerationConfigJsonConverter" />, keeping ncnn serialization details decoupled from the main converter.
///     The write path is serialized by the main converter with <c>SerializeToElement</c> <see cref="NcnnConfig" />: its public property is the whitelist
///     (Backend intent, per-purpose switch, calculation mode, device index and three sets of tuning), no redundant fields, no circular references.
/// </summary>
internal static class NcnnConfigJson
{
    /// <summary>
    ///     Read ncnn configuration from hardwareAcceleration node: read nested <c>ncnn</c> node first;
    ///     Fall back to the default ncnn configuration when a node is missing or damaged (ncnn is an experimental backend introduced by an unreleased branch, and users without history need to be migrated).
    /// </summary>
    public static NcnnConfig Read(JsonElement hardwareRoot, JsonSerializerOptions options)
    {
        if (hardwareRoot.ValueKind == JsonValueKind.Object
            && (hardwareRoot.TryGetProperty("ncnn", out var nested) || hardwareRoot.TryGetProperty("Ncnn", out nested)))
        {
            try
            {
                // Direct deserialization of persistent objects: enumeration out of bounds by OnPreferredBackendChanged of NcnnConfig/
                // OnComputeModeChanged is dropped completely, and the missing fields remain the property initializer defaults.
                var config = nested.Deserialize<NcnnConfig>(options) ?? new NcnnConfig();
                // When the tuning parameter node is missing, the attribute is null, and the read path is uniformly filled in by default (the null protection on the FromConfig side continues to cover).
                config.DetTuning ??= NcnnTuningSettings.CreateDefault();
                config.RecTuning ??= NcnnTuningSettings.CreateDefault();
                config.YoloTuning ??= NcnnTuningSettings.CreateDefault();
                return config;
            }
            catch (JsonException)
            {
                // If the nested node is damaged, it will only fall back to the default ncnn configuration and will not affect the reading of other fields.
                return new NcnnConfig();
            }
        }

        // Nested nodes are missing/damaged: ncnn is an experimental backend introduced by the unreleased branch, and it directly falls back to the default configuration.
        return new NcnnConfig();
    }
}
