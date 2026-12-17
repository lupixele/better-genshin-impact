using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.ResinPlan;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Windows.Pulonia;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>The one-stop parameter panel shares the same parameters with the original task tree editor to parse and cancel contracts. </summary>
public partial class PuloniaTaskPlanDocumentViewModel
{
    /// <summary>Refresh the one-stop list summary, retaining node packaging and selection; normal plans do not need to send unused summary notifications. </summary>
    private void RefreshConfigurationSummaries()
    {
        if (Purpose != PuloniaTaskPlanPurpose.OneDragon) return;
        foreach (var node in EnumerateNodes()) node.NotifyConfigurationSummaryChanged();
    }

    /// <summary>Generate manifest configuration instructions; groupings and references that cannot be simplified retain the original structure. </summary>
    internal string GetOneDragonConfigurationSummary(PuloniaTaskNodeViewModel node)
    {
        if (!node.IsLeaf)
            return node.Model.Source?.Kind switch
            {
                "plan" => $"Reference plan · {node.Model.Source.PlanId} · Executed {node.RepeatCount} times",
                "directory" => $"{node.Model.Source.TaskType}Table of contents ·{node.Model.Source.Resource?.RelativePath ?? node.Model.Source.Path}· implement{node.RepeatCount}Second-rate",
                _ => $"{node.Children.Count} steps · Whole set executed {node.RepeatCount} times"
            };
        // The determination of missing solutions and run preparation share the same parser. The preview does not throw an exception and is only prompted in the summary.
        var resolution = ResolveParameters(node.Model, GetAncestorModels(node.Parent));
        var values = resolution.Parameters;
        var sharedSettings = DescribeSharedSettingsSummary(node, resolution);
        if (node.Model.TaskType == ResinPlanTaskType)
        {
            // The physical plan only lists usage and participating tasks; detailed settings of subtasks can be viewed in the settings area
            var parts = new List<string> { DescribeResinPlan(values) };
            if (node.IsEffectivelyEnabled && HasEnabledResinTask(node))
                parts.Add("⚠ There are other resin-consuming tasks in the plan, which will share resin with the physical plan.");
            if (sharedSettings is not null) parts.Add(sharedSettings);
            return string.Join(" · ", parts);
        }
        var keys = new[] { "party_name", "team_name", "team", "fight_team_name", "domain_name", "boss_name", "boss_num", "strategy_name", "combat_script", "country" };
        var capability = node.Model.TaskType switch
        {
            "solo.auto_domain" => ResinCapabilities.Domain,
            "solo.auto_stygian_onslaught" => ResinCapabilities.StygianOnslaught,
            "solo.auto_boss" => ResinCapabilities.Boss,
            "solo.auto_ley_line_outcrop" => ResinCapabilities.LeyLineOutcrop,
            _ => null
        };
        var summary = keys.Where(values.ContainsKey).Select(key =>
            $"{PuloniaTaskFieldNames.GetDisplayName(key)}：{DisplayValue(key)}").ToList();
        if (capability is not null)
        {
            // Summary and card share capability verification; if missing or null, the task default value will be used, and format errors will only be prompted in the preview.
            try
            {
                var usage = values["resin_usage"] is { Type: not JTokenType.Null } resin
                    ? SoloTaskJson.Deserialize<ResinUsage>(resin.ToString()) : capability.Defaults;
                summary.Add("Resin usage:" + ResinUsageText.Summary(usage, capability));
            }
            catch (System.Text.Json.JsonException)
            {
                summary.Add("Resin Usage: Invalid parameter format");
            }
        }
        if ((capability is not null || node.Model.TaskType == CraftTaskType) && node.IsEffectivelyEnabled
            && EnumerateNodes().Any(other => other.IsLeaf && other.IsEffectivelyEnabled && other.Model.TaskType == ResinPlanTaskType))
            summary.Add("⚠ Share resin with physical plan");
        if (values["fight_config"] is JObject fight && !string.IsNullOrWhiteSpace(fight.Value<string>("StrategyName")))
            summary.Add("Battle strategy:" + fight.Value<string>("StrategyName"));
        if (!string.IsNullOrWhiteSpace(node.Path)) summary.Add("resource:" + node.Path);
        if (sharedSettings is not null) summary.Add(sharedSettings);
        return string.Join(" · ", summary);

        // The number of resin times and methods are explained by the public summary, and the remaining fields retain their original display values; when the secret realm is an upgrade guide option value, "Follow the training plan" is displayed according to the source of the secret realm.
        string DisplayValue(string key)
        {
            if (values[key]?.Type == JTokenType.Null) return "Default";
            var text = values[key]!.ToString();
            return key == "domain_name" && text == AutoDomainTask.TrainingGuideOption
                ? TrainingGuideDomainOptions.FollowTrainingPlanOption : text;
        }
    }

    /// <summary>
    /// Summary of shared settings: Missing solutions are given priority, followed by listed solutions and the number of coverage of this task; empty when the capability does not use shared settings or is not set.
    /// </summary>
    private string? DescribeSharedSettingsSummary(PuloniaTaskNodeViewModel node, PuloniaParameterResolution resolution)
    {
        if (resolution.Settings.MissingProfiles.Count > 0)
            return "⚠ The setting scheme is missing";
        if (resolution.BoundSettingKeys.Count == 0)
            return null;
        var parts = new List<string>();
        if (node.Model.ProfileId is { } profileId && FindProfile(profileId) is { } profile)
            parts.Add("plan:" + profile.Name);
        if (node.Model.Settings.Count > 0)
            parts.Add($"Sharing settings: This task covers {node.Model.Settings.Count} items");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>Task type of physical plan. </summary>
    private static readonly string ResinPlanTaskType = PuloniaSoloTaskExecutor.ToTaskType(ResinPlanTask.TaskId);

    /// <summary>The task type for synthesizing concentrated resin; it also changes the essence available for the physical plan. </summary>
    private static readonly string CraftTaskType = PuloniaSoloTaskExecutor.ToTaskType(GoToCraftingBenchTask.TaskId);

    /// <summary>The type of tasks scheduled by the physical plan; they will share resin when enabled individually in the same plan. </summary>
    private static readonly string[] ResinTaskTypes =
    [
        CraftTaskType,
        PuloniaSoloTaskExecutor.ToTaskType(AutoDomainTask.TaskId),
        PuloniaSoloTaskExecutor.ToTaskType(AutoBossTask.TaskId),
        PuloniaSoloTaskExecutor.ToTaskType(AutoStygianOnslaughtTask.TaskId),
        PuloniaSoloTaskExecutor.ToTaskType(AutoLeyLineOutcropTask.TaskId)
    ];

    /// <summary>Describe the dosage, priority synthesis and participating tasks of the physical plan. </summary>
    /// <param name="values">Effective parameters of physical strength plan. </param>
    /// <returns>Summary text. </returns>
    private static string DescribeResinPlan(JObject values)
    {
        var maxResin = values.Value<int?>("max_resin") ?? 0;
        var text = maxResin > 0 ? $"Stamina usage: Max {maxResin} points" : "Physical Usage: All";
        if (values.Value<bool?>("craft_condensed_first") == true) text += "· Prioritize synthesis and concentration";
        var enabled = new (string Key, string Name, bool Default)[]
            {
                ("boss", "leader", false), ("domain", "Secret realm cultivation", true), ("stygian", "Danger in the Underworld", true), ("ley_line", "Leyline flower", true)
            }
            .Where(item => values[item.Key] is JObject sub ? sub.Value<bool?>("enabled") ?? item.Default : item.Default)
            .Select(item => item.Name)
            .ToArray();
        return text + (enabled.Length == 0 ? "· No tasks opened" : "· Participate in:" + string.Join("、", enabled));
    }

    /// <summary>Determine whether resin-consuming tasks are enabled in the plan in addition to the physical plan. </summary>
    /// <param name="resinPlan">Physical plan node. </param>
    /// Returns true if <returns> exists. </returns>
    private bool HasEnabledResinTask(PuloniaTaskNodeViewModel resinPlan)
        => EnumerateNodes().Any(other => !ReferenceEquals(other, resinPlan) && other.IsLeaf && other.IsEffectivelyEnabled
                                         && ResinTaskTypes.Contains(other.Model.TaskType));

    /// <summary>Remove the task parameters of this task and make the default value of the capability re-valid; the sharing settings will not be affected. </summary>
    /// <param name="node">Leaf node; grouping is ignored. </param>
    internal void RestoreParameterInheritance(PuloniaTaskNodeViewModel node)
    {
        if (!node.IsLeaf) return;
        EnsureEditableNode(node);
        ApplyMutation(() => node.Model.Parameters = new JObject(), node);
    }

    /// <summary>Read an independent copy of the valid parameters of the current node, and the card draft will not be affected by switch refresh. </summary>
    internal JObject GetOneDragonParameters(PuloniaTaskNodeViewModel node)
        => ResolveEffectiveParameters(node.Model, GetAncestorModels(node.Parent), out _);

    /// <summary>
    /// The one-stop setting takes effect immediately: replace the node parameters with the explicit parameters converted from the current input of the card, and submit them only after passing the capability Schema verification.
    /// Continuous modifications to the same set of fields (such as word-for-word input) are combined into one undo and do not change the current selection.
    /// </summary>
    /// <param name="node">The node being edited. </param>
    /// <param name="parameters">Node’s new explicit parameters; fields that do not appear continue to be inherited. </param>
    /// <returns>Returns true when the parameters have changed and been submitted. </returns>
    /// The <exception cref="InvalidOperationException"> node is no longer in the current plan. </exception>
    /// <exception cref="PuloniaTaskValidationException">The merged valid parameters do not conform to the Schema. </exception>
    internal bool ReplaceOneDragonParameters(PuloniaTaskNodeViewModel node, JObject parameters)
    {
        EnsureEditableNode(node);
        var current = node.Model.Parameters;
        if (JToken.DeepEquals(current, parameters)) return false;

        // 1. Re-parse the valid values ​​according to the replaced explicit parameters and confirm that the results still comply with the capability Schema
        var probe = new PuloniaTask
        {
            Id = node.Model.Id, Name = node.Model.Name, TaskType = node.Model.TaskType, Path = node.Model.Path,
            Resource = node.Model.Resource, ProfileId = node.Model.ProfileId,
            Settings = (JObject)node.Model.Settings.DeepClone(), Parameters = parameters
        };
        if (GetDefinition(node.Model) is { } definition)
            PuloniaTaskValidator.ValidateParameters(PreviewEffectiveParameters(probe, node.Parent!),
                definition.ParameterSchema, node.Name);

        // 2. Use the changed field name as the merge identifier. Continuous input in the same field only takes up one undo.
        var changedNames = current.Properties().Select(property => property.Name)
            .Union(parameters.Properties().Select(property => property.Name), StringComparer.Ordinal)
            .Where(name => !JToken.DeepEquals(current[name], parameters[name]))
            .OrderBy(name => name, StringComparer.Ordinal);
        ApplyMutation(() => node.Model.Parameters = (JObject)parameters.DeepClone(), null,
            "one-dragon-settings|" + node.Id + "|" + string.Join(",", changedNames));
        return true;
    }
}
