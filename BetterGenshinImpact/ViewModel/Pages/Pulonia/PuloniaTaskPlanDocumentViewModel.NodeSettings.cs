using System;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Added parameter preview and one-time submission entrance used in the edit task pop-up window. </summary>
public partial class PuloniaTaskPlanDocumentViewModel
{
    /// <summary>
    /// Preview the effective parameters of a new task that has not yet been inserted and put it under the specified parent node, and let the new pop-up window display inherited values ​​such as grouping overrides.
    /// </summary>
    /// <param name="task">Task model to be inserted. </param>
    /// <param name="parent">The parent node of the insertion position. </param>
    /// <returns>Valid parameter copy. </returns>
    internal JObject PreviewEffectiveParameters(PuloniaTask task, PuloniaTaskNodeViewModel parent)
        => ResolveEffectiveParameters(task, GetAncestorModels(parent), out _);

    /// <summary>
    /// Submit the name, enablement, number of executions, resource paths and parameter changes in the configuration pop-up window as a revocable edit.
    /// No fields will be modified when parameter verification fails.
    /// </summary>
    /// <param name="node">The node being edited. </param>
    /// <param name="name">New name. </param>
    /// <param name="isEnabled">The node itself is enabled. </param>
    /// <param name="repeatCount"> Number of group executions; non-group nodes are ignored. </param>
    /// <param name="path">Resource path; only leaf nodes that are not bound to warehouse resources take effect. </param>
    /// <param name="parameterChanges">Fields that have changed relative to the currently valid parameters. </param>
    /// <returns>Returns true if there are actual modifications and have been committed. </returns>
    /// The <exception cref="InvalidOperationException"> node is no longer in the current plan. </exception>
    /// <exception cref="PuloniaTaskValidationException">The merged parameters do not conform to the Schema. </exception>
    internal bool ApplyNodeSettings(PuloniaTaskNodeViewModel node, string name, bool isEnabled, int repeatCount,
        string? path, JObject parameterChanges)
    {
        EnsureEditableNode(node);
        var model = node.Model;

        // 1. Normalization: The number of executions only takes effect for groups and is not persisted once; the path only takes effect for leaves that are not bound to warehouse resources.
        var clampedRepeat = Math.Clamp(repeatCount, 1, PuloniaTaskValidator.MaxTreeNodes);
        int? storedRepeat = node.CanConfigureRepeat ? (clampedRepeat == 1 ? null : clampedRepeat) : model.RepeatCount;
        var storedPath = node.IsLeaf && model.Resource is null && path != model.Path
            ? (string.IsNullOrWhiteSpace(path) ? null : path.Trim())
            : model.Path;
        var pathChanged = storedPath != model.Path;
        if (model.Name == name && model.IsEnabled == isEnabled && model.RepeatCount == storedRepeat
            && !pathChanged && parameterChanges.Count == 0)
            return false;

        // 2. Verify the parameters completely first to avoid parameter failure after the name and other fields are written.
        if (parameterChanges.Count > 0)
            ValidateParameterChanges(node, parameterChanges);

        // 3. After the path is changed, the resource check results of the old path become invalid and need to be cleared before the content change notification.
        if (pathChanged)
            node.ResetResourceCheck();

        // 4. All fields are written in the same change and will be restored as a whole when undoing.
        ApplyMutation(() =>
        {
            model.Name = name;
            model.IsEnabled = isEnabled;
            model.RepeatCount = storedRepeat;
            model.Path = storedPath;
            foreach (var field in parameterChanges.Properties())
                model.Parameters[field.Name] = field.Value.DeepClone();
        }, node);
        node.NotifySettingsApplied();
        return true;
    }

    /// <summary> Obtain the resource root directory of the node capability, which is used to resolve the relative path of local resources; it shares the same capability search rule with the running build. </summary>
    /// <param name="node">Target node. </param>
    /// <returns>Resource root directory; empty when no capability is registered. </returns>
    internal string? GetResourceBaseDirectory(PuloniaTaskNodeViewModel node) => GetDefinition(node.Model)?.ResourceBaseDirectory;

    /// <summary>
    /// Replace the script custom settings of the JS leaf node with the complete settings object confirmed by the script settings pop-up window and submit it as an undoable edit.
    /// If the value is the same as the current valid value, it will not be written, maintaining the inheritance of the preset or group settings.
    /// </summary>
    /// <param name="node">JS leaf node. </param>
    /// <param name="settings">The complete script settings object. </param>
    /// <returns>Returns true when the settings have been changed and submitted. </returns>
    /// The <exception cref="InvalidOperationException"> node has been removed or is not a JS task. </exception>
    /// <exception cref="PuloniaTaskValidationException">The merged parameters do not conform to the Schema. </exception>
    internal bool ApplyJavaScriptSettings(PuloniaTaskNodeViewModel node, JObject settings)
    {
        EnsureEditableNode(node);
        if (!node.IsLeaf || node.TaskType != "javascript")
            throw new InvalidOperationException("Only JS Script tasks can edit script customizations.");
        if (JToken.DeepEquals(GetOneDragonParameters(node)["settings"], settings))
            return false;

        var changes = new JObject { ["settings"] = settings.DeepClone() };
        ValidateParameterChanges(node, changes);
        ApplyMutation(() => node.Model.Parameters["settings"] = settings.DeepClone(), node);
        return true;
    }

    /// <summary>Confirm that the node still belongs to the current undeleted plan. The node may be revoked or deleted while the pop-up window is open. </summary>
    /// <param name="node">Node to be edited. </param>
    /// <exception cref="InvalidOperationException">Node has been removed. </exception>
    private void EnsureEditableNode(PuloniaTaskNodeViewModel node)
    {
        if (IsDeleted || !EnumerateNodes().Contains(node))
            throw new InvalidOperationException("The current task has been removed, please select again.");
    }

    /// <summary>Merge the changed fields into the currently valid parameters and verify them according to the capability Schema. </summary>
    /// <param name="node">Target node. </param>
    /// <param name="changes">Change field. </param>
    /// <exception cref="PuloniaTaskValidationException">The merged parameters do not conform to the Schema. </exception>
    private void ValidateParameterChanges(PuloniaTaskNodeViewModel node, JObject changes)
    {
        var effective = GetOneDragonParameters(node);
        foreach (var field in changes.Properties())
            effective[field.Name] = field.Value.DeepClone();
        if (GetDefinition(node.Model) is { } definition)
            PuloniaTaskValidator.ValidateParameters(effective, definition.ParameterSchema, node.Name);
    }
}
