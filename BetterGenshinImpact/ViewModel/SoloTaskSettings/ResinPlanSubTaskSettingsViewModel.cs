using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// Draft of the physical plan subtask settings pop-up window: Generate settings cards based on the subtask parameter schema and hide the fields determined by the physical plan.
/// Combat strategies are linked to the hidden fields read first by the mission, maintaining the same writing method as the mission-specific settings page.
/// </summary>
public sealed partial class ResinPlanSubTaskSettingsViewModel : ObservableObject
{
    /// <summary>Complete parameters when opening the pop-up window; hidden fields remain intact. </summary>
    private readonly JObject _original;

    /// <summary>The complete parameter schema of the subtask, used for verification when confirming. </summary>
    private readonly JObject _schema;

    /// <summary>Subtask setting instructions. </summary>
    private readonly ResinPlanSubTaskSpec _spec;

    /// <summary>Window title. </summary>
    public string Title { get; }

    /// <summary>Instructions at the top of the pop-up window. </summary>
    public string Description { get; }

    /// <summary>Editable settings card. </summary>
    public IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> Fields { get; }

    /// <summary> Reason for confirmation failure; null if there is no problem. </summary>
    [ObservableProperty] private string? _validationMessage;

    /// <summary>Create a draft of subtask settings. </summary>
    /// <param name="spec">Subtask setting instructions. </param>
    /// <param name="schema"> Complete Schema of subtask parameters. </param>
    /// <param name="parameters">The current parameters of the subtask. </param>
    /// <param name="resinDialogs"> Optional resin settings popup for use with nested resin fields. </param>
    public ResinPlanSubTaskSettingsViewModel(ResinPlanSubTaskSpec spec, JObject schema, JObject parameters,
        IResinSettingsDialogs? resinDialogs = null)
    {
        _spec = spec;
        _schema = schema;
        _original = (JObject)parameters.DeepClone();
        Title = $"Physical Plan · {spec.DisplayName}Settings";
        Description = spec.ResinCapability is null
            ? "Resin usage, secret realm selection and reward identification are determined by the physical plan and are not shown here; unmodified settings remain at their original values."
            : "The number of crusades depends on the resin usage settings below (specify the number of times or brush until exhausted), and is limited by the amount of stamina used; the stamina plan only uses original resin. Unmodified settings retain their original values.";

        // 1. Only display fields that users can decide
        var visible = (JObject)schema.DeepClone();
        if (visible["properties"] is JObject properties)
        {
            foreach (var hidden in spec.HiddenFields)
            {
                properties.Remove(hidden);
            }
        }

        // 2. The resin usage only displays the parts that will be used in the physical plan (for example, the leader removes the beard and the vulnerable supplement); if not modified, the original value is retained.
        var values = (JObject)_original.DeepClone();
        if (spec.ReadResinUsage(values) is { } resin)
        {
            values["resin_usage"] = JObject.Parse(SoloTaskJson.Serialize(resin));
        }

        // 3. When the task reads the linkage field first, the policy card displays the actually effective policy.
        if (spec is { StrategyField: { } strategyField, StrategyMirrorField: { } mirrorField }
            && values[mirrorField] is JValue { Value: string mirror } && !string.IsNullOrWhiteSpace(mirror))
        {
            values[strategyField] = CombatStrategyResolver.Parse(mirror).Value;
        }

        var definition = new PuloniaTaskDefinition
        {
            TaskType = spec.FieldTaskType ?? PuloniaSoloTaskExecutor.ToTaskType(spec.TaskId),
            DisplayName = spec.DisplayName,
            ParameterSchema = visible
        };
        Fields = PuloniaTaskSettingsEditorViewModel.CreateFields(definition, values, resinDialogs);
    }

    /// <summary>
    /// Press input to generate new complete parameters and verify them; when modifying the combat strategy, the linkage fields are updated at the same time.
    /// </summary>
    /// <returns>New complete parameter; returns null if input is invalid, and explains the reason in <see cref="ValidationMessage"/>. </returns>
    public JObject? TryBuild()
    {
        try
        {
            var result = (JObject)_original.DeepClone();
            foreach (var field in Fields.Where(field => field.HasChanges()))
            {
                if (field.BuildValue() is not { } value)
                {
                    continue;
                }

                result[field.Name] = value;
                if (field.Name == _spec.StrategyField && _spec.StrategyMirrorField is { } mirror)
                {
                    // Consistent with the exclusive settings page: the leader writes the strategy path at the same time, and the world clears the script package path and resolves it according to the strategy name.
                    result[mirror] = _spec.ClearMirror ? string.Empty : value.DeepClone();
                }
            }

            PuloniaTaskValidator.ValidateParameters(result, _schema, Title);
            ValidationMessage = null;
            return result;
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or Newtonsoft.Json.JsonException
                                      or PuloniaTaskValidationException)
        {
            ValidationMessage = e.Message;
            return null;
        }
    }
}
