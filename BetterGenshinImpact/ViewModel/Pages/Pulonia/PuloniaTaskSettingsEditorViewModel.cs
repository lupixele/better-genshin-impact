using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.Resin;
using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Task settings editor: Prioritize the reuse of the exclusive settings interface declared by the independent task. Only when there is no exclusive interface, the general settings card is generated according to the parameter Schema.
/// It only maintains drafts and does not directly modify the task plan; the host (add or edit pop-up window) is responsible for submitting the results of <see cref="CollectChanges"/>.
/// </summary>
public sealed class PuloniaTaskSettingsEditorViewModel : ObservableObject
{
    /// <summary>Snapshot of valid parameters when opening the editor, used for merge checksum source change detection. </summary>
    private readonly JObject _original;

    /// <summary>Capability definition of the current task, providing parameter Schema. </summary>
    private readonly PuloniaTaskDefinition _definition;

    /// <summary>Exclusive settings view model for independent tasks; when empty, use <see cref="Fields"/>. </summary>
    public SoloTaskSettingsViewModel? DedicatedSettings { get; }

    /// <summary>General setting fields automatically generated according to Schema; when a dedicated interface exists, fill in the parameters that have not yet been provided. </summary>
    public IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> Fields { get; }

    /// <summary>Whether to use the exclusive setting interface for independent tasks. </summary>
    public bool HasDedicatedSettings => DedicatedSettings is not null;

    /// <summary>Whether to use the automatically generated general settings card. </summary>
    public bool HasFields => Fields.Count > 0;

    /// <summary>The task has neither a dedicated interface nor editable parameters. </summary>
    public bool IsEmpty => DedicatedSettings is null && Fields.Count == 0;

    /// <summary>
    /// Create an editor; please select a dedicated interface or a general card via <see cref="Create"/>.
    /// </summary>
    /// <param name="definition">Capability definition. </param>
    /// <param name="original">Snapshot of valid parameters. </param>
    /// <param name="dedicatedSettings">Exclusive settings view model. </param>
    /// <param name="fields">General settings field. </param>
    private PuloniaTaskSettingsEditorViewModel(PuloniaTaskDefinition definition, JObject original,
        SoloTaskSettingsViewModel? dedicatedSettings, IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> fields)
    {
        _definition = definition;
        _original = (JObject)original.DeepClone();
        DedicatedSettings = dedicatedSettings;
        Fields = fields;
    }

    /// <summary>
    /// Establish a settings editor for the task: When an independent task declares a dedicated settings interface, it is directly reused, otherwise it is automatically rendered according to the parameter Schema.
    /// </summary>
    /// <param name="registry">Independent task registry; when empty, only common cards are used. </param>
    /// <param name="definition">Capability definition. </param>
    /// <param name="effectiveParameters">Current effective parameters (the result of merging capability default values, shared settings and task parameters). </param>
    /// <param name="services"> Optional exclusive settings depend on the container. If omitted, the application service will be used. </param>
    /// <returns>Set up the editor. </returns>
    public static PuloniaTaskSettingsEditorViewModel Create(SoloTaskRegistry? registry,
        PuloniaTaskDefinition definition, JObject effectiveParameters, IServiceProvider? services = null)
    {
        // 1. Give priority to using the independent task’s own setting interface, which is consistent with the configuration seen on the independent task page and one-stop service.
        var dedicated = registry is null
            ? null
            : SoloTaskSettingsFactory.Create(registry, PuloniaSoloTaskExecutor.ToTaskId(definition.TaskType), effectiveParameters, services);
        if (dedicated is not null)
        {
            // The exclusive interface only takes over explicitly edited fields, and other business parameters can still be modified through the card.
            var edited = dedicated.EditedParameterNames.ToHashSet(StringComparer.Ordinal);
            return new PuloniaTaskSettingsEditorViewModel(definition, effectiveParameters, dedicated,
                CreateFields(definition, effectiveParameters, services?.GetService<IResinSettingsDialogs>()).Where(field => !edited.Contains(field.Name)).ToArray());
        }

        // 2. When there is no dedicated interface, generate a general setting card according to Schema
        return new PuloniaTaskSettingsEditorViewModel(definition, effectiveParameters, null,
            CreateFields(definition, effectiveParameters, services?.GetService<IResinSettingsDialogs>()));
    }

    /// <summary>
    /// Generate general settings cards by ability schema: enumerations, secret realms, and combat strategies are displayed as drop-down boxes.
    /// </summary>
    /// <param name="definition">Capability definition; when empty, there is no field. </param>
    /// <param name="values">Current valid parameters. </param>
    /// <returns>Set fields. </returns>
    internal static IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> CreateFields(
        PuloniaTaskDefinition? definition, JObject values, IResinSettingsDialogs? dialogs = null)
    {
        if (definition?.ParameterSchema["properties"] is not JObject properties)
            return [];
        var required = new HashSet<string>(
            (definition.ParameterSchema["required"] as JArray ?? new JArray()).Values<string>().OfType<string>(),
            StringComparer.Ordinal);
        // Top-level parameters covered by shared settings can only be modified in shared settings, and the task parameter form is not displayed.
        var sharedRoots = definition.SettingBindings.Values.Select(path => path.Split('.')[0]).ToHashSet(StringComparer.Ordinal);
        return properties.Properties()
            .Where(property => !sharedRoots.Contains(property.Name))
            .Select(property =>
            {
                var schema = PuloniaOneDragonSettingChoices.Decorate(property.Name, property.Value as JObject ?? new JObject(),
                    values[property.Name], definition.TaskType);
                return new PuloniaOneDragonParameterFieldViewModel(property.Name, schema, values[property.Name],
                    required.Contains(property.Name), dialogs);
            })
            .ToArray();
    }

    /// <summary>
    /// Collect parameters that actually changed compared to when the snapshot was opened.
    /// </summary>
    /// <returns>Change field, the key is the parameter name. </returns>
    /// <exception cref="FormatException">There is an unparsable input in the universal card. </exception>
    public JObject CollectChanges()
    {
        var changes = new JObject();
        if (DedicatedSettings is not null)
        {
            DedicatedSettings.CollectChanges(changes);
        }
        foreach (var field in Fields)
        {
            if (field.HasChanges() && field.BuildValue() is { } value)
                changes[field.Name] = value;
        }
        return changes;
    }

    /// <summary>
    /// Changes are collected and merged with the snapshot and then verified according to Schema, so that new tasks can confirm that the parameters are legal before writing to the plan.
    /// </summary>
    /// <returns>Change fields that pass validation. </returns>
    /// <exception cref="FormatException">The input cannot be parsed. </exception>
    /// <exception cref="PuloniaTaskValidationException">The merged parameters do not conform to the Schema. </exception>
    public JObject CollectValidatedChanges()
    {
        var changes = CollectChanges();
        var effective = (JObject)_original.DeepClone();
        foreach (var property in changes.Properties())
            effective[property.Name] = property.Value.DeepClone();
        PuloniaTaskValidator.ValidateParameters(effective, _definition.ParameterSchema, _definition.DisplayName);
        return changes;
    }

    /// <summary>
    /// Determine whether the draft has uncommitted modifications; input that cannot be parsed temporarily is considered modified to avoid discarding user input.
    /// </summary>
    /// <returns>Returns true if there are modifications. </returns>
    public bool HasPendingChanges()
    {
        try
        {
            return CollectChanges().Count > 0;
        }
        catch (Exception ex) when (ex is FormatException or Newtonsoft.Json.JsonException)
        {
            return true;
        }
    }

    /// <summary>
    /// Check that the fields to be submitted have not been overwritten by other entries (such as advanced settings) after opening the editor to avoid overwriting updated values.
    /// </summary>
    /// <param name="current">Current valid parameters. </param>
    /// <param name="changes">Change fields ready for submission. </param>
    /// <returns>Returns true if the source of all changed fields is still consistent with the snapshot. </returns>
    public bool IsSourceUnchanged(JObject current, JObject changes)
        => changes.Properties().All(property => JToken.DeepEquals(current[property.Name], _original[property.Name]));
}
