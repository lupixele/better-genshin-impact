using System;
using System.Linq;
using System.Text.Json.Serialization.Metadata;
using BetterGenshinImpact.GameTask.SoloTask;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Generate a subset of the JSON Schema supported by task schedules for independent task parameters by <see cref="SoloTaskJson"/>'s serialization contract.
/// Attribute names, fields, and enumerations are all consistent with parameter JSON, ensuring that default parameters and node parameters can pass verification.
/// </summary>
public static class PuloniaSoloTaskSchema
{
    /// <summary>
    /// The maximum expansion depth of nested objects; deeper objects no longer constrain the structure.
    /// </summary>
    private const int MaxDepth = 8;

    /// <summary>
    /// Generate top-level schemas for parameter types.
    /// </summary>
    /// <param name="paramType">Parameter type. </param>
    /// Schema of <returns>object type. </returns>
    public static JObject Create(Type paramType)
    {
        var schema = CreateValueSchema(paramType, 0);
        // Top-level parameters are always objects and are not allowed to be null
        schema["type"] = "object";
        return schema;
    }

    /// <summary>
    /// Generate Schema for a value type; reference types uniformly allow null to avoid inconsistency with runtime null values.
    /// </summary>
    /// The declared type of the <param name="type"> value. </param>
    /// <param name="depth">Current nesting depth. </param>
    /// Schema for the <returns> value; returns an empty schema without constraints when the structure cannot be determined. </returns>
    private static JObject CreateValueSchema(Type type, int depth)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        var nullable = underlying is not null || !type.IsValueType;
        var valueType = underlying ?? type;
        var schema = new JObject();
        string jsonType;

        // 1. Scalar: Boolean, string, enumeration, number
        if (valueType == typeof(bool))
        {
            jsonType = "boolean";
        }
        else if (valueType == typeof(string) || valueType == typeof(char) || valueType == typeof(Guid)
                 || valueType == typeof(DateTime) || valueType == typeof(DateTimeOffset) || valueType == typeof(TimeSpan))
        {
            jsonType = "string";
        }
        else if (valueType.IsEnum)
        {
            jsonType = "string";
            // Bit flag enums are serialized into combined strings and cannot be constrained with fixed options
            if (!valueType.IsDefined(typeof(FlagsAttribute), false))
            {
                var choices = new JArray(Enum.GetNames(valueType).Cast<object>().ToArray());
                if (nullable)
                {
                    choices.Add(JValue.CreateNull());
                }

                schema["enum"] = choices;
            }
        }
        else if (IsInteger(valueType))
        {
            jsonType = "integer";
        }
        else if (valueType == typeof(float) || valueType == typeof(double) || valueType == typeof(decimal))
        {
            jsonType = "number";
        }
        else if (depth >= MaxDepth || valueType == typeof(object) || typeof(JToken).IsAssignableFrom(valueType)
                 || typeof(System.Text.Json.Nodes.JsonNode).IsAssignableFrom(valueType))
        {
            return schema;
        }
        else
        {
            // 2. Composite type: generated according to the type metadata of System.Text.Json
            var info = SoloTaskJson.Options.GetTypeInfo(valueType);
            switch (info.Kind)
            {
                case JsonTypeInfoKind.Enumerable:
                    jsonType = "array";
                    if (info.ElementType is { } elementType)
                    {
                        schema["items"] = CreateValueSchema(elementType, depth + 1);
                    }

                    break;
                case JsonTypeInfoKind.Dictionary:
                    jsonType = "object";
                    break;
                case JsonTypeInfoKind.Object:
                    jsonType = "object";
                    schema["properties"] = new JObject(info.Properties
                        .Where(p => p.Get is not null)
                        .Select(p => new JProperty(p.Name, p.CustomConverter is not null
                            ? new JObject()
                            : CreateValueSchema(p.PropertyType, depth + 1))));
                    schema["additionalProperties"] = false;
                    break;
                default:
                    // Use the type of custom converter. The structure is determined by the converter and has no constraints.
                    return schema;
            }
        }

        schema["type"] = nullable ? new JArray(jsonType, "null") : new JValue(jsonType);
        return schema;
    }

    /// <summary>
    /// Determine whether it is an integer type.
    /// </summary>
    private static bool IsInteger(Type type)
        => type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
           || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte);
}
