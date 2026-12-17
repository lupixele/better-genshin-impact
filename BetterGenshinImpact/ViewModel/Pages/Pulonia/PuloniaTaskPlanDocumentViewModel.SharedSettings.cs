using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The required usage of a node's settings page: which setting items affect the tasks in the subtree, and the number of tasks each category affects.
/// </summary>
/// <param name="Keys">Setting items used by tasks in the subtree; if null means it cannot be determined (including plan references), all setting items will be processed. </param>
/// <param name="CategoryCounts">Category ID → Task type name → Number of affected tasks; plan references and catalog references count as one each. </param>
internal sealed record PuloniaSharedSettingUsage(IReadOnlySet<string>? Keys,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> CategoryCounts);

/// <summary>
/// One layer in the settings item "Origin of Value".
/// </summary>
/// <param name="Location">Level description, such as "Plan", "Group "Mondstadt"", "Plan "Team Abyss" (Group "Mondstadt")". </param>
/// <param name="Value">The value provided by this layer. </param>
/// Whether <param name="IsEffective"> is the final effective layer. </param>
internal sealed record PuloniaSharedSettingHistoryEntry(string Location, JToken Value, bool IsEffective);

/// <summary>
/// The shared setting changes caused by a cross-parent node move are used for "preserve original values" to write the outer settings before the move back to the subtree root.
/// </summary>
/// <param name="Node">The moved subtree root. </param>
/// <param name="OuterSettingsBefore">The effective shared settings for the outer layer of the subtree before moving. </param>
/// <param name="ChangedKeys">The setting items whose effective value has changed for at least one task, arranged in directory order. </param>
/// <param name="ChangedTaskCount">The number of tasks that are effectively set to change; plan references and directory references each count as one. </param>
/// <param name="Details">Change details, each line is "Task "Name": Setting item old value → new value". </param>
/// <param name="UndoMergeKey">The undo merge flag used for this move; keep the original value and use it, and undo it in one step with the move. </param>
internal sealed record PuloniaMovedSettingsChange(PuloniaTaskNodeViewModel Node, JObject OuterSettingsBefore,
    IReadOnlyList<string> ChangedKeys, int ChangedTaskCount, IReadOnlyList<string> Details, string UndoMergeKey);

/// <summary>
/// Reading and modification of shared settings: node setting chain analysis, single-item override and recovery inheritance, and plan selection. All modifications go through the same undo and auto-save entrance.
/// </summary>
public partial class PuloniaTaskPlanDocumentViewModel
{
    /// <summary>
    /// Parse the effective shared settings at the node (including the node's own scheme and its own settings).
    /// </summary>
    internal PuloniaSettingsResolution ResolveNodeSettings(PuloniaTaskNodeViewModel node)
        => PuloniaParameterResolver.ResolveSettings(CreateNodeChain(node, includeOwnSettings: true));

    /// <summary>
    /// Parse and restore the effective shared settings after inheritance: retain the node's linked scheme and remove the node's own setting override.
    /// </summary>
    internal PuloniaSettingsResolution ResolveInheritedSettings(PuloniaTaskNodeViewModel node)
        => PuloniaParameterResolver.ResolveSettings(CreateNodeChain(node, includeOwnSettings: false));

    /// <summary>
    /// Calculate the usage of the node settings page: leaves are bound to their capabilities; groups are the union of all tasks in the subtree.
    /// </summary>
    internal PuloniaSharedSettingUsage GetSharedSettingUsage(PuloniaTaskNodeViewModel node)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var unknown = false;
        var counts = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        Visit(node.Model);
        return new PuloniaSharedSettingUsage(unknown ? null : keys,
            counts.ToDictionary(item => item.Key, item => (IReadOnlyDictionary<string, int>)item.Value, StringComparer.Ordinal));

        void Visit(PuloniaTask task)
        {
            if (task.Source is { Kind: "plan" })
            {
                // The content of the referenced plan is not included in this document and is included in all setting items.
                unknown = true;
                foreach (var category in PuloniaSettingCatalog.Categories)
                    Count(category.Id, "Plan reference");
                return;
            }
            if (task.Source is { Kind: "directory", TaskType: { } directoryType })
            {
                Add(PuloniaParameterResolver.FindDefinition(_definitions, new PuloniaTask { TaskType = directoryType }), "directory reference");
                return;
            }
            if (task.TaskType == "group")
            {
                foreach (var child in task.Children)
                    Visit(child);
                return;
            }
            var definition = GetDefinition(task);
            Add(definition, definition?.DisplayName ?? task.TaskType);
        }

        void Add(PuloniaTaskDefinition? definition, string typeName)
        {
            if (definition is null || definition.SettingBindings.Count == 0)
                return;
            keys.UnionWith(definition.SettingBindings.Keys);
            foreach (var category in definition.SettingBindings.Keys
                         .Select(key => PuloniaSettingCatalog.Get(key).Category).Distinct(StringComparer.Ordinal))
                Count(category, typeName);
        }

        void Count(string category, string typeName)
        {
            if (!counts.TryGetValue(category, out var byType))
                counts[category] = byType = new Dictionary<string, int>(StringComparer.Ordinal);
            byType[typeName] = byType.GetValueOrDefault(typeName) + 1;
        }
    }

    /// <summary>
    /// Overwrites a setting item on a node; consecutive inputs of the same item on the same node are combined into one undo, without changing the current selection.
    /// </summary>
    /// The <exception cref="PuloniaTaskValidationException"> value does not match the value type of the setting item. </exception>
    internal void SetSetting(PuloniaTaskNodeViewModel node, string key, JToken value)
    {
        EnsureEditableNode(node);
        var candidate = new JObject { [key] = value.DeepClone() };
        PuloniaTaskValidator.ValidateSettings(candidate, node.Name + "/settings");
        if (node.Model.Settings.TryGetValue(key, out var current) && JToken.DeepEquals(current, value))
            return;
        ApplyMutation(() =>
        {
            node.Model.Settings[key] = value.DeepClone();
            node.NotifySharedSettingsChanged();
        }, null, "shared-setting|" + node.Id + "|" + key);
    }

    /// <summary>Remove a setting item override on the node and restore inheritance. </summary>
    internal void ResetSetting(PuloniaTaskNodeViewModel node, string key)
    {
        EnsureEditableNode(node);
        if (!node.Model.Settings.ContainsKey(key))
            return;
        ApplyMutation(() =>
        {
            node.Model.Settings.Remove(key);
            node.NotifySharedSettingsChanged();
        }, null);
    }

    /// <summary>Remove all setting overrides on the node; the attached scheme remains. </summary>
    internal void ResetAllSettings(PuloniaTaskNodeViewModel node)
    {
        EnsureEditableNode(node);
        if (node.Model.Settings.Count == 0)
            return;
        ApplyMutation(() =>
        {
            node.Model.Settings = new JObject();
            node.NotifySharedSettingsChanged();
        }, null);
    }

    /// <summary>Removes overrides with the same inherited value as an undoable edit; returns the number of items removed. </summary>
    internal int RemoveRedundantSettings(PuloniaTaskNodeViewModel node)
    {
        EnsureEditableNode(node);
        var inherited = ResolveInheritedSettings(node).Values;
        var redundant = node.Model.Settings.Properties()
            .Where(property => inherited.TryGetValue(property.Name, out var value) && JToken.DeepEquals(value, property.Value))
            .Select(property => property.Name)
            .ToArray();
        if (redundant.Length == 0)
            return 0;
        ApplyMutation(() =>
        {
            foreach (var key in redundant)
                node.Model.Settings.Remove(key);
            node.NotifySharedSettingsChanged();
        }, null);
        return redundant.Length;
    }

    /// <summary>Select the setting scheme for the node; empty means not to use it. No editing occurs if the selection remains unchanged. </summary>
    internal void SelectProfile(PuloniaTaskNodeViewModel node, string? profileId)
    {
        EnsureEditableNode(node);
        if (node.Model.ProfileId == profileId)
            return;
        ApplyMutation(() =>
        {
            node.Model.ProfileId = profileId;
            node.NotifySharedSettingsChanged();
        }, null);
    }

    /// <summary>
    /// Let the node switch to the new scheme and remove its own override as an undoable edit; the scheme content already contains the original scheme and its own override, and the effective values ​​remain unchanged.
    /// </summary>
    internal void UseProfileInsteadOfSettings(PuloniaTaskNodeViewModel node, string profileId)
    {
        EnsureEditableNode(node);
        ApplyMutation(() =>
        {
            node.Model.ProfileId = profileId;
            node.Model.Settings = new JObject();
            node.NotifySharedSettingsChanged();
        }, null);
    }

    /// <summary>
    /// Convert the setting source into interface text; <paramref name="viewer"/> is the node being viewed, and its own layer is displayed as "this node".
    /// </summary>
    internal string DescribeSettingSource(PuloniaSettingSource source, PuloniaTaskNodeViewModel viewer) => source.Kind switch
    {
        PuloniaSettingSourceKind.Default => "Default",
        PuloniaSettingSourceKind.Node => DescribeLevel(source.Level!.Node, viewer),
            _ => $"plan '{source.Level!.Profile?.Name ?? source.Level.Node.ProfileId}' ({DescribeLevel(source.Level.Node, viewer)})"
    };

    /// <summary>
    /// List the values ​​of the setting items along each level of the setting chain, starting from the default value, and the last effective level is marked.
    /// </summary>
    internal IReadOnlyList<PuloniaSharedSettingHistoryEntry> GetSettingHistory(PuloniaTaskNodeViewModel node, string key)
    {
        var definition = PuloniaSettingCatalog.Get(key);
        var entries = new List<(string Location, JToken Value)> { ("Default", definition.DefaultValue) };
        foreach (var level in CreateNodeChain(node, includeOwnSettings: true))
        {
            if (level.Profile?.Settings.TryGetValue(key, out var profileValue) == true)
                entries.Add(($"Plan '{level.Profile.Name}' ({DescribeLevel(level.Node, node)})", profileValue));
            if (level.Node.Settings.TryGetValue(key, out var nodeValue))
                entries.Add((DescribeLevel(level.Node, node), nodeValue));
        }
        return entries.Select((entry, index) => new PuloniaSharedSettingHistoryEntry(entry.Location, entry.Value.DeepClone(),
            index == entries.Count - 1)).ToArray();
    }

    /// <summary>
    /// Move the node and compare the effective shared settings actually used by each task in the subtree before and after the move.
    /// Sorting within the same parent node does not change the settings chain; returns null if it has not been moved or if no effective settings of the task have changed.
    /// </summary>
    /// <param name="node">The node being moved. </param>
    /// <param name="targetParent">Target parent node. </param>
    /// <param name="targetIndex">The insertion position in the target parent node (index before move). </param>
    internal PuloniaMovedSettingsChange? MoveNodeTrackingSettings(PuloniaTaskNodeViewModel node,
        PuloniaTaskNodeViewModel targetParent, int targetIndex)
    {
        var sourceParent = node.Parent;
        if (sourceParent is null || ReferenceEquals(sourceParent, targetParent))
        {
            MoveNode(node, targetParent, targetIndex);
            return null;
        }

        // 1. Record the outer settings and the valid values ​​of each task in the subtree before moving
        var outerBefore = CaptureOuterSettings(sourceParent);
        var before = CaptureSubtreeSettings(node);
        // 2. Use a unique merge identifier to move, and subsequent "retain original values" can be merged and undoed in the same step.
        var undoMergeKey = "move|" + node.Id + "|" + Guid.NewGuid().ToString("N");
        if (!MoveNode(node, targetParent, targetIndex, undoMergeKey))
            return null;

        // 3. Compare the effective values ​​after the move and summarize the changed settings in directory order.
        var after = CaptureSubtreeSettings(node);
        var changedKeys = new HashSet<string>(StringComparer.Ordinal);
        var details = new List<string>();
        var changedTaskCount = 0;
        foreach (var (taskId, (name, beforeValues)) in before)
        {
            if (!after.TryGetValue(taskId, out var afterEntry))
                continue;
            var changed = false;
            foreach (var (key, oldValue) in beforeValues)
            {
                var newValue = afterEntry.Values.GetValueOrDefault(key);
                if (JToken.DeepEquals(oldValue, newValue))
                    continue;
                changed = true;
                changedKeys.Add(key);
                details.Add($"{name}：{PuloniaSettingCatalog.Get(key).DisplayName} "
                            + $"{PuloniaSharedSettingText.Format(key, oldValue)} → {PuloniaSharedSettingText.Format(key, newValue)}");
            }
            if (changed)
                changedTaskCount++;
        }
        if (changedTaskCount == 0)
            return null;
        var orderedKeys = PuloniaSettingCatalog.Definitions.Select(item => item.Key).Where(changedKeys.Contains).ToArray();
        return new PuloniaMovedSettingsChange(node, outerBefore, orderedKeys, changedTaskCount, details, undoMergeKey);
    }

    /// <summary>
    /// If there have been no other edits or undos since the move, and the subtree is still in the document, the settings before the move can be retained.
    /// </summary>
    internal bool CanKeepMovedSettings(PuloniaMovedSettingsChange change)
        => _lastUndoMergeKey == change.UndoMergeKey && change.Node.Parent is not null
           && EnumerateNodes().Contains(change.Node);

    /// <summary>
    /// Preserve the effective settings before the move: write the settings changed after the move to the root of the moved subtree according to the outer value before the move, and undo it in one step with the move.
    /// The subtree root itself or items whose scheme has been set are provided internally by the subtree and will not be changed by movement, not written.
    /// Not processed yet: When the subtree root is a plan reference and the referenced plan root itself has the same item set, writing on the reference node will overwrite the value of the referenced plan root.
    /// </summary>
    /// <returns>Whether the settings have been written; returns false if there are other edits after the move. </returns>
    internal bool KeepMovedSettings(PuloniaMovedSettingsChange change)
    {
        if (!CanKeepMovedSettings(change))
            return false;
        var node = change.Node;
        var profile = node.Model.ProfileId is { } profileId ? FindProfile(profileId) : null;
        var keys = change.ChangedKeys
            .Where(key => change.OuterSettingsBefore[key] is not null && !node.Model.Settings.ContainsKey(key)
                          && profile?.Settings.ContainsKey(key) != true)
            .ToArray();
        if (keys.Length == 0)
            return false;
        ApplyMutation(() =>
        {
            foreach (var key in keys)
                node.Model.Settings[key] = change.OuterSettingsBefore[key]!.DeepClone();
            node.NotifySharedSettingsChanged();
        }, node, change.UndoMergeKey);
        return true;
    }

    /// <summary>
    /// Get the effective value of the shared settings actually used by each task in the subtree: task ID → (display name, setting item → value).
    /// The content referenced by the plan is not in this document and is compared based on all setting items; the grouping itself does not use settings and is not included in the calculation.
    /// </summary>
    private Dictionary<string, (string Name, Dictionary<string, JToken> Values)> CaptureSubtreeSettings(
        PuloniaTaskNodeViewModel subtree)
    {
        var result = new Dictionary<string, (string Name, Dictionary<string, JToken> Values)>(StringComparer.Ordinal);
        foreach (var node in Flatten(subtree))
        {
            var task = node.Model;
            IEnumerable<string>? keys = task.Source switch
            {
                { Kind: "plan" } => PuloniaSettingCatalog.Definitions.Select(item => item.Key),
                { Kind: "directory", TaskType: { } directoryType } => PuloniaParameterResolver
                    .FindDefinition(_definitions, new PuloniaTask { TaskType = directoryType })?.SettingBindings.Keys,
                _ => task.TaskType == "group" ? null : GetDefinition(task)?.SettingBindings.Keys
            };
            if (keys is null)
                continue;
            var values = ResolveNodeSettings(node).Values;
            var used = keys.Where(values.ContainsKey).ToDictionary(key => key, key => values[key], StringComparer.Ordinal);
            if (used.Count > 0)
                result[node.Id] = ($"Mission「{node.Name}」", used);
        }
        return result;
    }

    /// <summary> Whether the node itself is the plan root. </summary>
    internal bool IsPlanRoot(PuloniaTaskNodeViewModel node) => node.Model.Id == _plan.RootTask.Id;

    /// <summary>
    /// Establish a setting chain from the plan root to the node (inclusive); if it does not contain its own settings, replace the node with a probe with only the plan.
    /// </summary>
    private IReadOnlyList<PuloniaSettingLevel> CreateNodeChain(PuloniaTaskNodeViewModel node, bool includeOwnSettings)
    {
        var models = GetAncestorModels(node).ToList();
        if (!includeOwnSettings)
            models[^1] = new PuloniaTask
            {
                Id = node.Model.Id, Name = node.Model.Name, TaskType = node.Model.TaskType, ProfileId = node.Model.ProfileId
            };
        return CreateChain(models);
    }

    /// <summary>Describes a node in the settings chain. </summary>
    private string DescribeLevel(PuloniaTask task, PuloniaTaskNodeViewModel viewer)
        => task.Id == viewer.Id ? "This node"
            : task.Id == _plan.RootTask.Id ? "plan"
            : task.Source?.Kind == "plan" ? $"Quote「{task.Name}」"
            : task.TaskType == "group" ? $"Group「{task.Name}」"
            : $"Mission「{task.Name}」";
}
