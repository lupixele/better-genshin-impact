using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Valid parameter analysis common to run preparation and task planning interface preview, pure function, no read storage.
/// Hierarchical order: capability default value → shared setting (directory default value, stacked from outside to inside along the setting chain, each layer first plans and then the node itself, and writes the parameter path according to the binding)
/// → Task parameters (top-level overall replacement) → Overridden by this call; explicit null, false, 0 and sets are retained.
/// The setting chain is assembled by the caller: in normal cases, it is plan root to leaf; when the plan is referenced, it is external ancestor → referenced plan root → referenced node → internal node of the referenced plan.
/// </summary>
public static class PuloniaParameterResolver
{
    /// <summary>
    /// Search capabilities by resource-specific description first, type general description second; return null if not registered.
    /// </summary>
    /// <param name="definitions">Description of available abilities. </param>
    /// <param name="task">The specific task to parse. </param>
    public static PuloniaTaskDefinition? FindDefinition(IReadOnlyCollection<PuloniaTaskDefinition> definitions, PuloniaTask task)
        => definitions.FirstOrDefault(d => d.TaskType == task.TaskType && d.ResourceId == task.ResourceKey)
           ?? definitions.FirstOrDefault(d => d.TaskType == task.TaskType && d.ResourceId is null);

    /// <summary>
    /// Analyze the valid values ​​​​and sources of all shared settings in a setting chain; the same item takes effect after the writer, and each layer first plans the plan and then the node itself.
    /// </summary>
    /// <param name="chain">Setting chain from outside to inside. </param>
    public static PuloniaSettingsResolution ResolveSettings(IReadOnlyList<PuloniaSettingLevel> chain)
    {
        var values = new Dictionary<string, JToken>(StringComparer.Ordinal);
        var sources = new Dictionary<string, PuloniaSettingSource>(StringComparer.Ordinal);
        var missing = new List<PuloniaSettingLevel>();

        // 1. Directory default value
        foreach (var definition in PuloniaSettingCatalog.Definitions)
        {
            values[definition.Key] = definition.DefaultValue.DeepClone();
            sources[definition.Key] = new PuloniaSettingSource(PuloniaSettingSourceKind.Default);
        }

        // 2. Overlay layer by layer from outside to inside: the scheme precedes the node itself; keys that do not exist in the directory are rejected by the verification when saving and are ignored here.
        foreach (var level in chain)
        {
            if (level.Node.ProfileId is not null)
            {
                if (level.Profile is null)
                    missing.Add(level);
                else
                    Apply(level.Profile.Settings, new PuloniaSettingSource(PuloniaSettingSourceKind.Profile, level));
            }
            Apply(level.Node.Settings, new PuloniaSettingSource(PuloniaSettingSourceKind.Node, level));
        }
        return new PuloniaSettingsResolution(values, sources, missing);

        void Apply(JObject settings, PuloniaSettingSource source)
        {
            foreach (var field in settings.Properties())
            {
                if (!values.ContainsKey(field.Name))
                    continue;
                values[field.Name] = field.Value.DeepClone();
                sources[field.Name] = source;
            }
        }
    }

    /// <summary>
    /// Analyze the effective parameters and sources of specific tasks at a fixed level.
    /// </summary>
    /// <param name="task">The specific task to parse. </param>
    /// <param name="definition">Capability description used by node; skip default value and shared settings when empty. </param>
    /// <param name="chain">The setting chain from outside to inside, the last level is usually the task itself. </param>
    /// <param name="callOverride">This call covers the node address; if not, it is null. </param>
    public static PuloniaParameterResolution Resolve(PuloniaTask task, PuloniaTaskDefinition? definition,
        IReadOnlyList<PuloniaSettingLevel> chain, JObject? callOverride = null)
    {
        var parameters = new JObject();
        var sources = new Dictionary<string, PuloniaParameterLayer>(StringComparer.Ordinal);
        var bindings = definition?.SettingBindings ?? new Dictionary<string, string>();
        var boundRoots = new HashSet<string>(bindings.Values.Select(path => path.Split('.')[0]), StringComparer.Ordinal);

        // 1. Capability default value
        if (definition is not null)
            ApplyTopLevel(parameters, sources, definition.DefaultParameters, PuloniaParameterLayer.Default, null);

        // 2. Shared settings: only write the end of the path, different sub-items of the same object parameter can come from different layers
        var settings = ResolveSettings(chain);
        foreach (var (key, path) in bindings)
        {
            SetPath(parameters, path, settings.Values[key]);
            sources[path.Split('.')[0]] = PuloniaParameterLayer.Settings;
        }

        // 3. Task parameters: Top-level parameters covered by shared settings cannot be written directly.
        var conflicts = ApplyTopLevel(parameters, sources, task.Parameters, PuloniaParameterLayer.Node, boundRoots);

        // 4. This call will take effect last and the shared settings cannot be directly overwritten.
        var callConflicts = callOverride is null
            ? []
            : ApplyTopLevel(parameters, sources, callOverride, PuloniaParameterLayer.Call, boundRoots);

        var unused = task.TaskType == "group"
            ? []
            : task.Settings.Properties().Select(property => property.Name).Where(name => !bindings.ContainsKey(name)).ToList();
        return new PuloniaParameterResolution(parameters, sources, settings, bindings.Keys.ToList(), conflicts, callConflicts, unused);
    }

    /// <summary>
    /// Write values ​​in dotted paths, created if intermediate objects are missing; write a copy.
    /// </summary>
    internal static void SetPath(JObject root, string path, JToken value)
    {
        var segments = path.Split('.');
        var current = root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (current[segments[i]] is not JObject next)
            {
                next = new JObject();
                current[segments[i]] = next;
            }
            current = next;
        }
        current[segments[^1]] = value.DeepClone();
    }

    /// <summary>
    /// Top-level fields are replaced in their entirety and sourced; fields that are rejected because they belong to a shared setting are returned.
    /// </summary>
    private static List<string> ApplyTopLevel(JObject result, Dictionary<string, PuloniaParameterLayer> sources, JObject values,
        PuloniaParameterLayer layer, HashSet<string>? rejected)
    {
        var conflicts = new List<string>();
        foreach (var field in values.Properties())
        {
            if (rejected?.Contains(field.Name) == true)
            {
                conflicts.Add(field.Name);
                continue;
            }
            result[field.Name] = field.Value.DeepClone();
            sources[field.Name] = layer;
        }
        return conflicts;
    }
}
