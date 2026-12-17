using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Data queries and changes used by the Advanced Settings window: original task parameters, sharing settings, policies, and source JSON.
/// Editor text and tooltips are held on-demand by the window view model, and the document is only verified and reversibly modified once.
/// </summary>
public partial class PuloniaTaskPlanDocumentViewModel
{
    /// <summary>
    /// Parses the parameter JSON and replaces the leaf's task parameters as a whole; grouping has no task parameters. The model is not modified when parsing fails.
    /// </summary>
    /// <param name="node">Target leaf node. </param>
    /// <param name="json">Parameter object JSON. </param>
    /// <exception cref="JsonException">JSON format error. </exception>
    /// The <exception cref="InvalidOperationException"> node is no longer in the current plan, or is in a group. </exception>
    internal void ApplyRawParameters(PuloniaTaskNodeViewModel node, string json)
    {
        EnsureEditableNode(node);
        if (!node.IsLeaf)
            throw new InvalidOperationException("Grouping has no task parameters, please use shared settings.");
        var parameters = PuloniaTaskJson.Read<JObject>(json);
        ApplyMutation(() => node.Model.Parameters = parameters, node);
    }

    /// <summary>
    /// Parse the shared settings JSON and replace the node's own shared settings as a whole; keys and values ​​are verified according to the settings directory, and the model is not modified if it fails.
    /// </summary>
    /// <param name="node">Target node. </param>
    /// <param name="json"> Set item ID to value object JSON. </param>
    /// <exception cref="JsonException">JSON format error. </exception>
    /// <exception cref="PuloniaTaskValidationException">The setting item does not exist or the value is invalid. </exception>
    internal void ApplyRawSettings(PuloniaTaskNodeViewModel node, string json)
    {
        EnsureEditableNode(node);
        var settings = PuloniaTaskJson.Read<JObject>(json);
        PuloniaTaskValidator.ValidateSettings(settings, node.Name + "/settings");
        ApplyMutation(() =>
        {
            node.Model.Settings = settings;
            node.NotifySharedSettingsChanged();
        }, node);
    }

    /// <summary>
    /// Parse and verify the execution policy JSON and then replace the node policy; if it fails, the original policy will not be modified.
    /// </summary>
    /// <param name="node">Target node. </param>
    /// <param name="json">Execution policy JSON. </param>
    /// <exception cref="JsonException">JSON format error. </exception>
    /// <exception cref="PuloniaTaskValidationException">The policy value is invalid. </exception>
    internal void ApplyRawPolicy(PuloniaTaskNodeViewModel node, string json)
    {
        EnsureEditableNode(node);
        var policy = PuloniaTaskJson.Read<PuloniaTaskPolicy>(json);
        PuloniaTaskValidator.ValidatePolicy(policy, node.Id + "/policy");
        ApplyMutation(() => node.Model.Policy = policy, node);
    }

    /// <summary>
    /// Parses and replaces plan or directory reference sources; empty text clears sources.
    /// </summary>
    /// <param name="node">Target node. </param>
    /// <param name="json">Source JSON; blank means clear. </param>
    /// <exception cref="JsonException">JSON format error. </exception>
    internal void ApplyRawSource(PuloniaTaskNodeViewModel node, string json)
    {
        EnsureEditableNode(node);
        var source = string.IsNullOrWhiteSpace(json)
            ? null
            : PuloniaTaskJson.Read<PuloniaTaskSource>(json);
        ApplyMutation(() =>
        {
            node.Model.Source = source;
            node.NotifySourceChanged();
        }, node);
    }

    /// <summary>
    /// Calculate the effective parameters of leaf nodes and the final source of each field, sorted by parameter name.
    /// </summary>
    /// <param name="node">Leaf node. </param>
    internal IReadOnlyList<PuloniaTaskEffectiveParameterViewModel> GetEffectiveParameterSources(PuloniaTaskNodeViewModel node)
    {
        if (!node.IsLeaf)
            return [];
        var effective = ResolveEffectiveParameters(node.Model, GetAncestorModels(node.Parent), out var sources);
        return effective.Properties().OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => new PuloniaTaskEffectiveParameterViewModel(property.Name,
                property.Value.ToString(Formatting.None), sources[property.Name]))
            .ToArray();
    }
}
