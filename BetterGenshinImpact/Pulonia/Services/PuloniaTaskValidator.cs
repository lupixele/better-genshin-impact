using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Edit, read, copy and run to prepare shared model checks.
/// </summary>
public static class PuloniaTaskValidator
{
    /// <summary>
    /// The upper limit on the depth of the persistence tree; run preparation also checks the depth after the reference is expanded.
    /// </summary>
    public const int MaxTreeDepth = 64;

    /// <summary>
    /// The maximum number of nodes allowed for a single plan.
    /// </summary>
    public const int MaxTreeNodes = 10000;

    /// <summary>
    /// Verify stable IDs that can be safely used for Windows file names and run addresses.
    /// Upper limit of 32 bits: The generated ID can be up to 24 bits (running ID), tightening the upper limit to prevent the ID from becoming a long segment in the path.
    /// The reserved name check cannot be deleted: the plan ID passed in from the command line will be directly spelled into file paths such as plans/{id}.json.
    /// </summary>
    public static void ValidateId(string? id, string location)
    {
        if (id is null || !Regex.IsMatch(id, "^[a-z0-9][a-z0-9_-]{0,31}\\z")
            || Regex.IsMatch(id, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])\\z"))
        {
            throw new PuloniaTaskValidationException(location, "The ID must be 1 to 32 lowercase letters, numbers, underscores, or dashes, and cannot use Windows reserved names.");
        }
    }

    /// <summary>
    /// Verification plan format, tree ownership, stable identity, run account settings and type structure.
    /// </summary>
    public static void ValidatePlan(PuloniaTaskPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ValidateId(plan.Id, "plan.id");
        var location = $"plan/{plan.Id}";
        if (plan.SchemaVersion != PuloniaTaskPlan.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException(location, $"Format version {plan.SchemaVersion} is not supported.");
        if (plan.Revision < 0 || string.IsNullOrWhiteSpace(plan.Name))
            throw new PuloniaTaskValidationException(location, "The revision number cannot be negative and the name cannot be empty.");
        if (plan.RootTask is not { TaskType: "group", Source: null, RepeatCount: null })
            throw new PuloniaTaskValidationException(location, "The root node must be a group with no source reference and no duplicate configuration.");
        // Collections such as trigger configurations and shared settings are guaranteed to be non-null by the JSON contract (Required.DisallowNull) and model default values, and will not be checked repeatedly.

        // The same ID cannot appear in different locations; when the same object is hung under two parent nodes or forms a loop, the second occurrence will also be rejected due to duplicate IDs.
        var tasks = new Dictionary<string, PuloniaTask>(StringComparer.Ordinal);
        ValidateTask(plan.RootTask, location, tasks, 0);
        // Run account settings: If empty, it means following the current account; whether the specified account exists and the UID is filled in is checked by the run preparation to read the account directory.
        if (plan.AccountId is not null)
            ValidateId(plan.AccountId, location + "/account_id");
        var triggerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trigger in plan.Triggers)
        {
            if (trigger is null || !triggerIds.Add(trigger.Id))
                throw new PuloniaTaskValidationException(location, "Triggers cannot be empty or duplicate.");
            try { PuloniaTaskSchedule.Validate(trigger); }
            catch (Exception ex) { throw new PuloniaTaskValidationException(location + "/triggers", ex.Message); }
            if (trigger.TargetTaskId is { } target && !tasks.ContainsKey(target))
                throw new PuloniaTaskValidationException(location, "The trigger points to a non-existent node.");
            // Execution instance: only valid for timed triggers, hotkeys only valid in the main instance; the instance key format is valid and not repeated
            if (trigger.Instances is null)
                throw new PuloniaTaskValidationException(location + "/triggers", "The execution instance of a trigger cannot be a null reference.");
            if (trigger.Kind == PuloniaTaskTriggerKind.Hotkey && trigger.Instances.Count > 0)
                throw new PuloniaTaskValidationException(location + "/triggers", "Hotkey triggers cannot select execution instances, and scheduled hotkeys only take effect on the main instance.");
            var instanceKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var instanceKey in trigger.Instances)
            {
                PuloniaInstanceKey.Validate(instanceKey);
                if (!instanceKeys.Add(instanceKey))
                    throw new PuloniaTaskValidationException(location + "/triggers", "The execution instance of the trigger is repeated.");
            }
        }
    }

    /// <summary>
    /// Check all plan dependencies including disabled nodes, and return this fixed plan set.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, PuloniaTaskPlan>> ValidatePlanReferencesAsync(
        PuloniaTaskPlan plan, Func<string, CancellationToken, Task<PuloniaTaskPlan?>> loadPlan, CancellationToken ct)
    {
        ValidatePlan(plan);
        var plans = new Dictionary<string, PuloniaTaskPlan>(StringComparer.Ordinal) { [plan.Id] = plan };
        var stack = new HashSet<string>(StringComparer.Ordinal) { plan.Id };
        var nodeCount = 0;
        await VisitAsync(plan.RootTask, plan.Id, 0).ConfigureAwait(false);
        return plans;

        // All references use the same checksum when saving and preparing, avoiding cycles of bad references being saved first and discovered only after enabling them.
        async Task VisitAsync(PuloniaTask task, string parent, int depth)
        {
            ct.ThrowIfCancellationRequested();
            var address = parent + "/" + task.Id;
            if (depth > MaxTreeDepth || ++nodeCount > MaxTreeNodes)
                throw new PuloniaTaskValidationException(address, "Plan dependency exceeds depth or node limit.");
            if (task.Source is { Kind: "plan" })
            {
                var targetId = task.Source!.PlanId!;
                if (!stack.Add(targetId))
                    throw new PuloniaTaskValidationException(address, $"Plan reference forms cycle: {targetId}.");
                try
                {
                    if (!plans.TryGetValue(targetId, out var target))
                    {
                        target = await loadPlan(targetId, ct).ConfigureAwait(false)
                                 ?? throw new PuloniaTaskValidationException(address, $"The reference plan {targetId} does not exist.");
                        ValidatePlan(target);
                        plans.Add(targetId, target);
                    }
                    await VisitAsync(target.RootTask, address + "/@" + targetId, depth + 1).ConfigureAwait(false);
                }
                finally
                {
                    stack.Remove(targetId);
                }
            }
            foreach (var child in task.Children)
                await VisitAsync(child, address, depth + 1).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verify the identity of the provisioning scheme and the shared settings within it.
    /// </summary>
    public static void ValidateProfile(PuloniaSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateId(profile.Id, "profile.id");
        if (string.IsNullOrWhiteSpace(profile.Name) || profile.Revision < 0)
            throw new PuloniaTaskValidationException(profile.Id, "The scheme name cannot be empty and the revision number cannot be negative.");
        ValidateSettings(profile.Settings, "profile/" + profile.Id + "/settings");
    }

    /// <summary>
    /// Verify a set of shared settings: each key must be a setting in the directory and the value must match the setting's value type.
    /// </summary>
    /// <param name="settings">Shared settings in the node or scheme. </param>
    /// <param name="location">Error location. </param>
    public static void ValidateSettings(JObject settings, string location)
    {
        ValidateJsonValue(settings, location);
        foreach (var field in settings.Properties())
        {
            if (!PuloniaSettingCatalog.TryGet(field.Name, out var definition))
                throw new PuloniaTaskValidationException(location + "/" + field.Name, "Shared settings item does not exist.");
            ValidateParameters(field.Value, definition.ValueSchema, location + "/" + field.Name);
            if (definition.Key == PuloniaSettingCatalog.RouteCooldownKey)
                PuloniaRouteCooldown.ValidateSettings(field.Value, location + "/" + field.Name);
        }
    }

    /// <summary>
    /// Check the scope and default parameters of the executor type specification.
    /// </summary>
    public static void ValidateDefinitionScope(string type, string? resourceId, int version, JObject? values, string location)
    {
        if (!IsLeafType(type) || version <= 0 || values is null)
            throw new PuloniaTaskValidationException(location, "Capability descriptions must have specific task types, positive integer versions, and object parameters.");
        if (resourceId is not null && string.IsNullOrWhiteSpace(resourceId))
            throw new PuloniaTaskValidationException(location, "The resource identifier of the capability description cannot be an empty string.");
        ValidateJsonValue(values, location + "/values");
    }

    /// <summary>
    /// Check a set of capability descriptions at once: the fields are not empty, the scope is legal, the types and resources are not repeated, and the parameter schema only uses a supported subset.
    /// The capability description comes from the executor code and only needs to be verified during registration or unit testing. The preparation for running does not need to be repeated one after another.
    /// </summary>
    /// <param name="definitions">Description of all abilities to be registered. </param>
    public static void ValidateDefinitions(IEnumerable<PuloniaTaskDefinition> definitions)
    {
        var keys = new HashSet<(string, string?)>();
        foreach (var definition in definitions)
        {
            if (definition is null || definition.ParameterSchema is null || definition.SettingBindings is null)
                throw new PuloniaTaskValidationException("definition", "Type specification cannot be empty.");
            var location = "definition/" + definition.TaskType;
            ValidateDefinitionScope(definition.TaskType, definition.ResourceId, definition.SchemaVersion,
                definition.DefaultParameters, location);
            if (!keys.Add((definition.TaskType, definition.ResourceId)))
                throw new PuloniaTaskValidationException(location, "Type and resource description are registered repeatedly.");
            ValidateParameterSchema(definition.ParameterSchema, location);
            ValidateSettingBindings(definition, location);
        }
    }

    /// <summary>
    /// Check the shared setting binding of the capability: the setting item exists, the path exists in the default parameter, and the capability default value is equal to the setting item default value,
    /// Ensure that "not set" is consistent with the default behavior of the capability; setting items with different default values ​​cannot be bound.
    /// </summary>
    private static void ValidateSettingBindings(PuloniaTaskDefinition definition, string location)
    {
        foreach (var (key, path) in definition.SettingBindings)
        {
            if (!PuloniaSettingCatalog.TryGet(key, out var setting))
                throw new PuloniaTaskValidationException(location, $"The non-existent shared setting item {key} is bound.");
            JToken? current = definition.DefaultParameters;
            foreach (var segment in path.Split('.'))
                current = (current as JObject)?[segment];
            if (current is null)
                throw new PuloniaTaskValidationException(location, $"The parameter path {path} of the shared setting item {key} does not exist.");
            if (!JToken.DeepEquals(current, setting.DefaultValue))
                throw new PuloniaTaskValidationException(location, $"The default value of the shared setting item {key} is inconsistent with the default value of the capability.");
        }
    }

    /// <summary>
    /// Verify bounded timeouts, retries, and failure behavior.
    /// </summary>
    public static void ValidatePolicy(PuloniaTaskPolicy policy, string location)
    {
        // Policy is guaranteed to be non-null by JSON contract (Required.DisallowNull) and model defaults.
        if (policy.TimeoutSeconds is { } timeout && (!double.IsFinite(timeout) || timeout <= 0 || timeout > int.MaxValue / 1000d)
            || policy.RetryDelaySeconds is { } delay && (!double.IsFinite(delay) || delay < 0 || delay > int.MaxValue / 1000d)
            || policy.MaxRetries is < 0 or > 100
            || policy.FailureBehavior is not (null or "stop_plan" or "skip_group" or "continue"))
            throw new PuloniaTaskValidationException(location, "The execution policy is invalid; the timeout must be finite and greater than 0, the number of retries must be 0-100, and the failure behavior must be a known value.");
    }

    /// <summary>
    /// Check valid parameters against a supported Schema subset. The legality of Schema itself (keywords, type names and constraint formats) is determined only by
    /// <see cref="ValidateParameterSchema"/> Check: The capability description is verified during registration or in unit testing, and the rest of the Schema is constructed from code.
    /// </summary>
    public static void ValidateParameters(JToken value, JObject schema, string location, int depth = 0)
    {
        if (depth > MaxTreeDepth)
            throw new PuloniaTaskValidationException(location, "Parameters are nested too deeply.");

        // 1. Scalar constraints: types, allowed values ​​and lower numerical limits
        if (schema["type"] is { } type)
        {
            var types = type is JArray array ? array.Values<string>() : [type.Value<string>()];
            if (!types.Any(t => MatchesType(value, t!)))
                throw new PuloniaTaskValidationException(location, $"Parameter type should be {type.ToString(Newtonsoft.Json.Formatting.None)}, but is {value.Type}.");
        }
        if (schema["enum"] is JArray allowed && !allowed.Any(item => JToken.DeepEquals(item, value)))
            throw new PuloniaTaskValidationException(location, "Parameter is not in the list of allowed values.");
        if (schema["minimum"] is { } minimum && value.Type is JTokenType.Integer or JTokenType.Float
            && (double)value < (double)minimum)
            throw new PuloniaTaskValidationException(location, $"Parameter cannot be less than {minimum.ToString(Newtonsoft.Json.Formatting.None)}.");

        // 2. Object: required fields, recursive checking of declared fields, rejection of undeclared fields on demand
        if (value is JObject obj)
        {
            foreach (var required in (schema["required"] as JArray ?? new JArray()).Values<string>())
            {
                if (obj.Property(required!) is null)
                    throw new PuloniaTaskValidationException(location + "/" + required, "Required parameter is missing.");
            }
            var properties = schema["properties"] as JObject;
            foreach (var field in obj.Properties())
            {
                if (properties?[field.Name] is JObject fieldSchema)
                    ValidateParameters(field.Value, fieldSchema, location + "/" + field.Name, depth + 1);
                else if (schema["additionalProperties"]?.Value<bool>() == false)
                    throw new PuloniaTaskValidationException(location + "/" + field.Name, "Undeclared parameters are not allowed.");
            }
        }

        // 3. Array: Check item by item
        if (value is JArray items && schema["items"] is JObject itemSchema)
        {
            for (var i = 0; i < items.Count; i++)
                ValidateParameters(items[i], itemSchema, location + "/" + i, depth + 1);
        }
    }

    /// <summary>
    /// All Schema branches are checked in advance, and unprovided optional fields cannot hide unknown constraints; this is the only check entry for Schema legality.
    /// Supported keywords: type, properties, required, additionalProperties, items, enum, minimum.
    /// </summary>
    public static void ValidateParameterSchema(JObject schema, string location, int depth = 0)
    {
        if (depth > MaxTreeDepth)
            throw new PuloniaTaskValidationException(location, "Parameter Schema is nested too deeply.");
        foreach (var property in schema.Properties())
        {
            if (property.Name is not ("type" or "properties" or "required" or "additionalProperties" or "items" or "enum" or "minimum"))
                throw new PuloniaTaskValidationException(location, $"Schema keyword {property.Name} is not yet supported in prototypes.");
        }
        if (schema["type"] is { } type)
        {
            var types = type is JArray array ? array.ToArray() : [type];
            if (types.Length == 0 || types.Any(t => t.Type != JTokenType.String || !IsParameterType(t.Value<string>()!)))
                throw new PuloniaTaskValidationException(location, "Schema type is invalid.");
        }
        if (schema["enum"] is not null && (schema["enum"] is not JArray choices || choices.Count == 0)
            || schema["additionalProperties"] is { Type: not JTokenType.Boolean }
            || schema["required"] is { } required && (required is not JArray || required.Any(t => t.Type != JTokenType.String))
            || schema["minimum"] is { Type: not (JTokenType.Integer or JTokenType.Float) })
            throw new PuloniaTaskValidationException(location, "Schema constraint format is invalid.");
        if (schema["properties"] is { } properties)
        {
            if (properties is not JObject fields)
                throw new PuloniaTaskValidationException(location, "Schema properties must be objects.");
            foreach (var field in fields.Properties())
            {
                if (field.Value is not JObject child)
                    throw new PuloniaTaskValidationException(location + "/" + field.Name, "Field Schema must be an object.");
                ValidateParameterSchema(child, location + "/" + field.Name, depth + 1);
            }
        }
        if (schema["items"] is { } items)
        {
            if (items is not JObject child)
                throw new PuloniaTaskValidationException(location, "Schema items must be objects.");
            ValidateParameterSchema(child, location + "/items", depth + 1);
        }
    }

    /// <summary>
    /// Only standard JSON data is accepted; non-finite values ​​and extended values ​​such as Date/Undefined cannot change types silently.
    /// </summary>
    private static void ValidateJsonValue(JToken token, string location, int depth = 0)
    {
        if (depth > MaxTreeDepth)
            throw new PuloniaTaskValidationException(location, "The JSON data is nested too deeply.");
        if (token is JObject obj)
        {
            foreach (var field in obj.Properties())
                ValidateJsonValue(field.Value, location + "/" + field.Name, depth + 1);
        }
        else if (token is JArray array)
        {
            for (var i = 0; i < array.Count; i++)
                ValidateJsonValue(array[i], location + "/" + i, depth + 1);
        }
        else if (token.Type is not (JTokenType.String or JTokenType.Boolean or JTokenType.Integer or JTokenType.Float or JTokenType.Null)
                 || token is JValue { Value: double number } && !double.IsFinite(number)
                 || token is JValue { Value: float single } && !float.IsFinite(single))
            throw new PuloniaTaskValidationException(location, "Parameters must be standard JSON data and must be limited in value.");
    }

    /// <summary>
    /// Recursively check the edit tree; first register the node ID and then recurse. If the same object appears in multiple places or forms a loop, it will be rejected due to duplicate IDs and there will be no stack overflow.
    /// </summary>
    /// <param name="tasks">Checked nodes, indexed by ID, for trigger target lookup. </param>
    private static void ValidateTask(PuloniaTask task, string parent, Dictionary<string, PuloniaTask> tasks, int depth)
    {
        if (task is null || depth > MaxTreeDepth || tasks.Count >= MaxTreeNodes)
            throw new PuloniaTaskValidationException(parent, "树含空节点，或超过深度/数量上限。");
        ValidateId(task.Id, parent + "/id");
        var location = parent + "/" + task.Id;
        if (!tasks.TryAdd(task.Id, task) || string.IsNullOrWhiteSpace(task.Name) || !IsTaskType(task.TaskType))
            throw new PuloniaTaskValidationException(location, "节点 ID 重复（含同一节点挂在多处或形成循环），或名称/类型无效。");
        // Parameters, child nodes, and shared settings collections are guaranteed to be non-null by JSON contracts (Required.DisallowNull) and model default values, and are no longer checked repeatedly.
        ValidateJsonValue(task.Parameters, location + "/parameters");
        // Whether a leaf can use a certain setting item depends on the capability binding, which is checked during run preparation; here only the existence of the setting item and the legal value are checked.
        ValidateSettings(task.Settings, location + "/settings");
        ValidatePolicy(task.Policy, location);
        if (task.ProfileId is not null)
            ValidateId(task.ProfileId, location + "/profile_id");
        if (task.ResourceVersion is not null
            && (task.TaskType is not ("javascript" or "pathing" or "keymouse")
                || !Regex.IsMatch(task.ResourceVersion, "^[0-9a-f]{64}\\z")))
            throw new PuloniaTaskValidationException(location,
                "Only resource tasks can save 64-bit lowercase SHA-256 resource versions.");

        if (task.TaskType == "group"
            && (task.Parameters.Count != 0 || task.Path is not null || task.Resource is not null || task.ResourceVersion is not null))
            throw new PuloniaTaskValidationException(location,
                "Grouping propagates configuration down through shared settings without using task parameters, paths, or resource versions.");

        if (task.Source is { } source)
        {
            if (task.Children.Count != 0)
                throw new PuloniaTaskValidationException(location, "Reference sources and editable child nodes are mutually exclusive.");
            if (task.TaskType == "group" && source.Kind == "plan")
            {
                ValidateId(source.PlanId, location + "/source/plan_id");
                if (source.Path is not null || source.Resource is not null || source.TaskType is not null || source.Version is not null)
                    throw new PuloniaTaskValidationException(location, "Plan references cannot contain a catalog source field.");
            }
            else if (task.TaskType == "group" && source.Kind == "directory")
            {
                if ((string.IsNullOrWhiteSpace(source.Path) && source.Resource is null) || source.TaskType is not ("pathing" or "keymouse") || source.PlanId is not null)
                    throw new PuloniaTaskValidationException(location, "目录引用需指定 pathing/keymouse 类型和非空路径。");
                if (source.Version is not null && !Regex.IsMatch(source.Version, "^[0-9a-f]{64}\\z"))
                    throw new PuloniaTaskValidationException(location, "The directory reference version must be 64-bit lowercase SHA-256.");
            }
            else
                throw new PuloniaTaskValidationException(location, "Source kind does not match node type.");
        }

        if (task.TaskType == "group")
        {
            if (task.RepeatCount is < 1 or > MaxTreeNodes)
                throw new PuloniaTaskValidationException(location, "The number of group executions must be 1-10000.");
        }
        else if (task.RepeatCount is not null)
            throw new PuloniaTaskValidationException(location, "Only groups can configure the number of executions.");

        if (IsLeafType(task.TaskType) && (task.Children.Count != 0 || task.Source is not null))
            throw new PuloniaTaskValidationException(location, "Specific tasks cannot have child nodes or reference sources.");
        if (task.TaskType is "javascript" or "pathing" or "keymouse" && string.IsNullOrWhiteSpace(task.Path) && task.Resource is null)
            throw new PuloniaTaskValidationException(location, "Resource tasks must fill in path.");

        // New references must specify the repository and version; the old path model remains compatible, but the two positionings are prohibited from taking effect at the same time.
        if (task.Resource is { } resource)
        {
            if (task.Path is not null || task.TaskType is not ("javascript" or "pathing" or "keymouse"))
                throw new PuloniaTaskValidationException(location, "Warehouse resources cannot also be configured with legacy paths or bound to non-resource tasks.");
            ValidateRepositoryResourceType(resource, task.TaskType, false, location);
        }
        if (task.Source?.Resource is { } directoryResource)
        {
            if (task.Source.Path is not null)
                throw new PuloniaTaskValidationException(location, "The warehouse directory reference cannot be configured with the old path at the same time.");
            ValidateRepositoryResourceType(directoryResource, task.Source.TaskType!, true, location);
        }

        foreach (var child in task.Children)
            ValidateTask(child, location, tasks, depth + 1);
    }

    /// <summary>Verify the root path of the warehouse resource type to prevent files of other capabilities from being mistaken for routes or JS projects. </summary>
    private static void ValidateRepositoryResourceType(BetterGenshinImpact.Core.Script.Repositories.ScriptResourceReference resource,
        string taskType, bool directory, string location)
    {
        try { resource.Validate(); }
        catch (ArgumentException ex) { throw new PuloniaTaskValidationException(location, ex.Message, ex); }
        var prefix = taskType == "javascript" ? "js" : taskType;
        if (!(directory && resource.RelativePath == prefix)
            && !resource.RelativePath.StartsWith(prefix + "/", StringComparison.Ordinal))
            throw new PuloniaTaskValidationException(location, "Resource location does not match task type.");
        if (!directory && taskType != "javascript" && !resource.RelativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new PuloniaTaskValidationException(location, "Route and recording resources must reference JSON files.");
    }

    /// <summary>
    /// To determine the specific ability type, do not use the control node as the parameter scope.
    /// </summary>
    private static bool IsLeafType(string? type) => IsTaskType(type) && type != "group";

    /// <summary>
    /// Task types use stable lowercase machine identifiers; plan sources and grouped execution times are not part of task types.
    /// </summary>
    private static bool IsTaskType(string? type) => type is not null && type is not ("repeat" or "plan")
                                                                  && Regex.IsMatch(type, "^[a-z][a-z0-9_.-]{0,95}\\z");

    /// <summary>
    /// Determine the parameter type names supported by the prototype.
    /// </summary>
    private static bool IsParameterType(string type) => type is "object" or "array" or "string" or "boolean" or "integer" or "number" or "null";

    /// <summary>
    /// Judging by JSON type, strings are not converted to Boolean or numerical values.
    /// </summary>
    private static bool MatchesType(JToken value, string type) => type switch
    {
        "object" => value.Type == JTokenType.Object,
        "array" => value.Type == JTokenType.Array,
        "string" => value.Type == JTokenType.String,
        "boolean" => value.Type == JTokenType.Boolean,
        "integer" => value.Type == JTokenType.Integer,
        "number" => value.Type is JTokenType.Integer or JTokenType.Float,
        "null" => value.Type == JTokenType.Null,
        _ => false
    };
}
