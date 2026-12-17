using System;
using System.Collections.Generic;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Saves the Pulonia subtree copied within the current process, the valid parameters at the time of copying, and the valid sharing settings for the subtree's outer layer, for cross-schedule pasting.
/// </summary>
public sealed class PuloniaTaskClipboardService
{
    /// <summary>
    /// Keeps a clipboard copy of the original node ID, only used to associate valid parameters when copying.
    /// </summary>
    private PuloniaTask? _sourceSubtree;

    /// <summary>
    /// A copy of the leaf's valid parameters keyed by the original node ID.
    /// </summary>
    private IReadOnlyDictionary<string, JObject> _effectiveParametersByTaskId =
        new Dictionary<string, JObject>(StringComparer.Ordinal);

    /// <summary>
    /// Effective shared settings for the subtree outer layer when copying: Set item ID to value.
    /// </summary>
    private JObject _outerSettings = new();

    /// <summary>
    /// The user-visible name of the plan to copy from.
    /// </summary>
    public string? SourcePlanName { get; private set; }

    /// <summary>
    /// Whether a pastable subtree currently exists.
    /// </summary>
    public bool HasContent => _sourceSubtree is not null;

    /// <summary>
    /// Replace the clipboard contents with an independent copy to prevent subsequent edits from contaminating the copied content.
    /// </summary>
    /// <param name="sourcePlanName">Source plan name. </param>
    /// <param name="subtree">The copied subtree. </param>
    /// <param name="effectiveParametersByTaskId">Valid parameters for each leaf when copying. </param>
    /// <param name="outerSettings">The effective sharing settings for the outer layer of the subtree when copying. </param>
    public void Set(string sourcePlanName, PuloniaTask subtree,
        IReadOnlyDictionary<string, JObject> effectiveParametersByTaskId, JObject outerSettings)
    {
        ArgumentNullException.ThrowIfNull(subtree);
        ArgumentNullException.ThrowIfNull(effectiveParametersByTaskId);
        ArgumentNullException.ThrowIfNull(outerSettings);

        _sourceSubtree = ClonePreservingIds(subtree);
        var parameterCopies = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var (taskId, parameters) in effectiveParametersByTaskId)
            parameterCopies[taskId] = (JObject)parameters.DeepClone();
        _effectiveParametersByTaskId = parameterCopies;
        _outerSettings = (JObject)outerSettings.DeepClone();
        SourcePlanName = sourcePlanName;
    }

    /// <summary>
    /// Create a copy of the original ID, a copy of the new ID, a copy of the valid parameters, and a copy of the outer shared settings required for a paste.
    /// </summary>
    public bool TryCreatePaste(out PuloniaTask? sourceSubtree, out PuloniaTask? pastedSubtree,
        out IReadOnlyDictionary<string, JObject> effectiveParametersByTaskId, out JObject outerSettings)
    {
        if (_sourceSubtree is null)
        {
            sourceSubtree = null;
            pastedSubtree = null;
            effectiveParametersByTaskId = new Dictionary<string, JObject>(StringComparer.Ordinal);
            outerSettings = new JObject();
            return false;
        }

        sourceSubtree = ClonePreservingIds(_sourceSubtree);
        pastedSubtree = PuloniaTaskJson.CopySubtree(_sourceSubtree);
        var parameterCopies = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var (taskId, parameters) in _effectiveParametersByTaskId)
            parameterCopies[taskId] = (JObject)parameters.DeepClone();
        effectiveParametersByTaskId = parameterCopies;
        outerSettings = (JObject)_outerSettings.DeepClone();
        return true;
    }

    /// <summary>
    /// Reuse formal JSON contracts via ad hoc plans, deep copying subtrees but retaining stable IDs.
    /// </summary>
    private static PuloniaTask ClonePreservingIds(PuloniaTask subtree)
    {
        var wrapper = new PuloniaTaskPlan();
        wrapper.RootTask.Children.Add(subtree);
        return PuloniaTaskJson.ClonePlan(wrapper).RootTask.Children[0];
    }
}
