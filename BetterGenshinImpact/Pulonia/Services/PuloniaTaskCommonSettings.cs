using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Interchange between map tracking, JS and Shell host parameters and the old configuration group model, retaining the serialization convention of the original configuration model.
/// Which parameters can be overridden by shared settings is determined by <see cref="PuloniaSettingCatalog"/> binding with the capability.
/// </summary>
public static class PuloniaTaskCommonSettings
{
    /// <summary>
    /// Conditional team selection parameter name: fixed. Use the team and character positions in the parameters. condition is configured and selected according to the map tracking conditions.
    /// </summary>
    public const string PartySourceParameter = "party_source";

    /// <summary>
    /// Legacy fields not used as Pulonia parameters: legacy scheduling fields are the responsibility of Pulonia's own scheduling and routing CD;
    /// The "Enable configuration of this group" master switch has no meaning in the model of "Inherited if not set", and is always turned on during execution; the two switch fields have no readers.
    /// </summary>
    private static readonly HashSet<string> ExcludedProperties =
    [
        nameof(PathingPartyConfig.SkipDuring), nameof(PathingPartyConfig.HideOnRepeat),
        nameof(PathingPartyConfig.TaskCycleConfig), nameof(PathingPartyConfig.OnlyInTeleportRecover),
        nameof(PathingPartyConfig.Enabled), nameof(PathingPartyConfig.AutoFightEnabled),
        nameof(PathingPartyConfig.JsScriptUseEnabled), nameof(PathingPartyConfig.SoloTaskUseFightEnabled)
    ];

    /// <summary>
    /// Persistible walking, fighting and food settings; ignores run flags, read-only options, master switches and old scheduling fields.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, PropertyInfo> PathingProperties =
        GetSerializableProperties(typeof(PathingPartyConfig))
            .Where(property => !ExcludedProperties.Contains(property.Name))
            .ToDictionary(property => JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name), StringComparer.Ordinal);

    /// <summary>
    /// Shell host parameter names, separate from command content.
    /// </summary>
    private static readonly string[] ShellParameterNames =
        ["shell_disabled", "shell_timeout_seconds", "shell_no_window", "shell_output"];

    /// <summary>
    /// Create capability defaults; return independent objects to avoid definitions, editors, and execution instances sharing mutable configuration.
    /// </summary>
    public static JObject CreateDefaults(string taskType)
    {
        if (taskType == "shell")
        {
            // The default value is consistent with the actual behavior when "Shell configuration is not enabled" before the transformation: no additional time limit, hidden window, no real-time log writing, and no skipping.
            return new JObject
            {
                ["shell_disabled"] = false,
                ["shell_timeout_seconds"] = 0,
                ["shell_no_window"] = true,
                ["shell_output"] = false
            };
        }
        var defaults = ToParameters(taskType, new ScriptGroupConfig());
        // Route CD only belongs to Pulonia map tracking and is not passed to old configurations or JS walking settings.
        if (taskType == "pathing") defaults[PuloniaRouteCooldown.ParameterName] = PuloniaRouteCooldown.CreateDefaults();
        return defaults;
    }

    /// <summary>
    /// Convert strongly typed settings to top-level fields for reuse by import and default value generation.
    /// </summary>
    public static JObject ToParameters(string taskType, ScriptGroupConfig config)
    {
        if (taskType == "shell")
            return new JObject
            {
                ["shell_disabled"] = config.ShellConfig.Disable,
                ["shell_timeout_seconds"] = config.ShellConfig.Timeout,
                ["shell_no_window"] = config.ShellConfig.NoWindow,
                ["shell_output"] = config.ShellConfig.Output
            };

        // The old configuration uses System.Text.Json; its JsonIgnore or enumeration convention cannot be ignored via Newtonsoft.
        var serialized = PuloniaTaskJson.Read<JObject>(JsonSerializer.Serialize(config.PathingConfig));
        var result = new JObject();
        foreach (var (name, property) in PathingProperties)
            result[name] = serialized[property.Name]!.DeepClone();
        result["skip_party_switch"] = config.PathingConfig.SkipPartySwitch;
        result[PartySourceParameter] = config.PathingConfig.PartyByCondition ? "condition" : "fixed";
        return result;
    }

    /// <summary>
    /// Restores the independent configuration used by the actuator from valid parameters, unprovided fields retain type default values; the master switch is always on.
    /// </summary>
    public static ScriptGroupConfig FromParameters(string taskType, JObject parameters)
    {
        if (taskType == "shell")
            return new ScriptGroupConfig
            {
                EnableShellConfig = true,
                ShellConfig = new ShellConfig
                {
                    Disable = parameters.Value<bool?>("shell_disabled") ?? false,
                    Timeout = parameters.Value<int?>("shell_timeout_seconds") ?? 0,
                    NoWindow = parameters.Value<bool?>("shell_no_window") ?? true,
                    Output = parameters.Value<bool?>("shell_output") ?? false
                }
            };

        var serialized = new JObject();
        foreach (var (name, property) in PathingProperties)
        {
            if (parameters.TryGetValue(name, out var value))
                serialized[property.Name] = value.DeepClone();
        }
        var pathing = JsonSerializer.Deserialize<PathingPartyConfig>(serialized.ToString())!;
        // Combat and walking configurations all come from parameters and no longer fall back to global configurations due to the master switch; conditional team selection only determines the team and character positions.
        pathing.Enabled = true;
        pathing.AutoFightEnabled = true;
        pathing.SkipPartySwitch = parameters.Value<bool?>("skip_party_switch") ?? false;
        pathing.PartyByCondition = parameters.Value<string>(PartySourceParameter) == "condition";
        return new ScriptGroupConfig { PathingConfig = pathing };
    }

    /// <summary>
    /// Schemas are generated for host parameters that are consistent with existing strongly typed models, and nested combat settings are also type checked.
    /// </summary>
    public static JObject CreateSchemaProperties(string taskType)
    {
        if (taskType == "shell")
            return new JObject(ShellParameterNames.Select(name => new JProperty(name, name == "shell_timeout_seconds"
                ? new JObject { ["type"] = "integer", ["minimum"] = 0 }
                : new JObject { ["type"] = "boolean" })));

        var properties = new JObject();
        foreach (var (name, property) in PathingProperties)
            properties[name] = CreatePropertySchema(property);
        properties["skip_party_switch"] = new JObject { ["type"] = "boolean" };
        properties[PartySourceParameter] = new JObject { ["type"] = "string", ["enum"] = new JArray("fixed", "condition") };
        return properties;
    }

    /// <summary>
    /// Enumerate only public properties that JSON will persist and can be restored.
    /// </summary>
    private static IEnumerable<PropertyInfo> GetSerializableProperties(Type type)
        => type.GetProperties().Where(property => property.CanRead && property.CanWrite
            && property.GetCustomAttribute<JsonIgnoreAttribute>() is null);

    /// <summary>
    /// Generate validation constraints based on attribute types and nullable declarations, without converting explicit nulls to default values.
    /// </summary>
    internal static JObject CreatePropertySchema(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var nullable = new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;
        var valueType = type == typeof(bool) ? "boolean"
            : type == typeof(string) ? "string"
            : type.IsArray || typeof(System.Collections.IList).IsAssignableFrom(type) ? "array"
            : type == typeof(double) || type == typeof(float) || type == typeof(decimal) ? "number"
            : type.IsEnum || type.IsPrimitive ? "integer" : "object";
        var schema = new JObject { ["type"] = nullable ? new JArray(valueType, "null") : new JValue(valueType) };
        if (valueType == "array")
            schema["items"] = new JObject { ["type"] = "string" };
        if (type.IsEnum)
        {
            var choices = new JArray(Enum.GetValues(type).Cast<object>().Select(Convert.ToInt32));
            if (nullable)
                choices.Add(JValue.CreateNull());
            schema["enum"] = choices;
        }
        if (valueType == "object")
        {
            schema["properties"] = new JObject(GetSerializableProperties(type)
                .Select(child => new JProperty(child.Name, CreatePropertySchema(child))));
            schema["additionalProperties"] = false;
        }
        return schema;
    }
}
