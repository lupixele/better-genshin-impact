using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Unified JSON convention for independent task parameters and result data: snake_case, enumerations stored as strings, including public fields.
/// The parameter class will reuse the configuration class under AllConfig that has been serialized with System.Text.Json, so System.Text.Json is used.
/// </summary>
public static class SoloTaskJson
{
    /// <summary>
    /// Serialization options for independent task parameters and result data.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        IncludeFields = true,
        Converters = { new JsonStringEnumConverter() },
        // Explicitly specify the reflection parser for task scheduling to generate parameter schema by type metadata
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    /// <summary>
    /// Serializes objects by declared type.
    /// </summary>
    /// <param name="value">The object to be serialized. </param>
    /// <param name="type">The declared type of the object. </param>
    /// <returns>JSON text. </returns>
    public static string Serialize(object? value, Type type) => JsonSerializer.Serialize(value, type, Options);

    /// <summary>
    /// Deserialize objects by declared type.
    /// </summary>
    /// <param name="json">JSON text. </param>
    /// <param name="type">Target type. </param>
    /// <returns>The object obtained by deserialization. </returns>
    /// <exception cref="JsonException">JSON is null The literal or format is invalid. </exception>
    public static object Deserialize(string json, Type type)
        => JsonSerializer.Deserialize(json, type, Options) ?? throw new JsonException($"Unable to convert JSON to {type.Name}.");

    /// <summary>
    /// Serialize strongly typed objects.
    /// </summary>
    /// <param name="value">The object to be serialized. </param>
    /// <returns>JSON text. </returns>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>
    /// Deserialize strongly typed objects.
    /// </summary>
    /// <param name="json">JSON text. </param>
    /// <returns>The object obtained by deserialization. </returns>
    public static T Deserialize<T>(string json) => (T)Deserialize(json, typeof(T));
}
