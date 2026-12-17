using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// One-stop setting area on the right side: Every input of the exclusive view and general card is immediately written to the plan node, and the document is responsible for undoing and automatic saving.
/// Continuous modification of the same group of fields only takes up one undo; invalid input will not take effect, and the last effective value will be retained and prompted in the setting area.
/// </summary>
public partial class PuloniaOneDragonViewModel
{
    /// <summary>The old style setting card of the current task on the right. </summary>
    [ObservableProperty] private IReadOnlyList<PuloniaOneDragonParameterFieldViewModel> _settingsFields = [];
    /// <summary>The exclusive settings view for the current task on the right; when empty, use the general parameter card. </summary>
    [ObservableProperty] private SoloTaskSettingsViewModel? _fixedSettings;
    /// <summary>The last question prompt submitted immediately; empty when all are in effect. </summary>
    [ObservableProperty] private string _settingsMessage = "";

    /// <summary>The inventory node to which the current setting area belongs. </summary>
    private PuloniaTaskNodeViewModel? _settingsNode;
    /// <summary>Explicit parameters of the node when creating the settings area; unmodified fields are restored to their original explicit values ​​or inherited states accordingly. </summary>
    private JObject? _settingsBaseline;
    /// <summary>Establish the setting area or the parameter signature (explicit parameters and valid parameters) after the latest submission, which is used to identify parameters that have been rewritten by other entries. </summary>
    private string? _settingsSignature;
    /// <summary> Set area version; late events for the old view model after rebuilding can no longer be submitted to the current node. </summary>
    private int _settingsGeneration;
    /// <summary>Submitting settings; during this period, document content change events do not trigger reconstruction to avoid interrupting input focus. </summary>
    private bool _isApplyingSettings;

    /// <summary>Rebuild the setting area according to the current effective parameters of the node: fixed tasks use exclusive views, and other parameters use general cards. </summary>
    /// <param name="node">The manifest node to display the settings. </param>
    private void RefreshSettingsSurfaces(PuloniaTaskNodeViewModel node)
    {
        // 1. Invalidate the old view model first, and then create a new input based on the latest valid parameters.
        var generation = ++_settingsGeneration;
        var values = node.Document.GetOneDragonParameters(node);
        var fixedSettings = SoloTaskSettingsFactory.Create(_registry, PuloniaSoloTaskExecutor.ToTaskId(node.TaskType), values);
        var definition = _service.Definitions.FirstOrDefault(d => d.TaskType == node.TaskType && d.ResourceId == node.Path)
                         ?? _service.Definitions.FirstOrDefault(d => d.TaskType == node.TaskType && d.ResourceId is null);
        var fields = PuloniaTaskSettingsEditorViewModel.CreateFields(definition, values);
        if (fixedSettings is not null)
        {
            // Parameters already provided by the exclusive interface will no longer be repeatedly displayed as cards.
            var edited = fixedSettings.EditedParameterNames.ToHashSet(StringComparer.Ordinal);
            fields = fields.Where(field => !edited.Contains(field.Name)).ToArray();
        }

        // 2. Record the baseline and then switch the view. Use this to determine whether the field has been modified when submitting.
        _settingsNode = node;
        _settingsBaseline = (JObject)node.Model.Parameters.DeepClone();
        _settingsSignature = BuildSettingsSignature(node);
        FixedSettings = fixedSettings;
        SettingsFields = fields;

        // 3. Subscribe to input changes; the event carries the version when it was created, and the write-back of the expired view is directly ignored.
        if (fixedSettings is not null)
            fixedSettings.Edited += (_, _) => OnSettingsEdited(generation);
        foreach (var field in fields)
            TrackSettingsField(field, generation);
        // The accumulated times are mainly based on the accounts selected according to 5.6; there is no "CD by account" selector on this page, so the temporary selection on the task planning page is not considered
        if (fixedSettings is AutoBossSettingsViewModel boss)
            _ = boss.SetProgressScopeAsync(node.Document.Id, node.Id, Session.GetDefaultCooldownAccount(node.Document)?.Id);
    }

    /// <summary>Clear the setting area and do not retain any input when no task is selected. </summary>
    private void ClearSettingsSurfaces()
    {
        _settingsGeneration++;
        _settingsNode = null;
        _settingsBaseline = null;
        _settingsSignature = null;
        FixedSettings = null;
        SettingsFields = [];
    }

    /// <summary>Recursively subscribe to input changes for a generic card and its subfields. </summary>
    /// <param name="field">Set fields. </param>
    /// <param name="generation">The version when the setting area was created. </param>
    private void TrackSettingsField(PuloniaOneDragonParameterFieldViewModel field, int generation)
    {
        field.PropertyChanged += (_, _) => OnSettingsEdited(generation);
        foreach (var child in field.Children)
            TrackSettingsField(child, generation);
    }

    /// <summary>Only inputs in the settings area of ​​the current version will be submitted; notifications caused by submission will not be entered repeatedly. </summary>
    /// <param name="generation">The version of the event source setting area. </param>
    private void OnSettingsEdited(int generation)
    {
        if (generation != _settingsGeneration || _isApplyingSettings) return;
        ApplySettingsEdits();
    }

    /// <summary>
    /// Convert settings area input to explicit parameters of the node and submit immediately.
    /// In controlled fields (exclusive view fields and general card fields): modified ones are written with new values, unmodified ones are restored to the explicit values ​​or inherited status when the setting area was created,
    /// An invalid input retains the last valid value; other explicit parameters remain unchanged.
    /// </summary>
    private void ApplySettingsEdits()
    {
        if (_settingsNode is not { } node || _settingsBaseline is not { } baseline) return;
        var changes = new JObject();
        var controlled = new HashSet<string>(StringComparer.Ordinal);
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<string>();

        // 1. Exclusive view collects real changes based on loading snapshots
        if (FixedSettings is { } fixedSettings)
        {
            controlled.UnionWith(fixedSettings.EditedParameterNames);
            var fixedChanges = new JObject();
            try
            {
                fixedSettings.CollectChanges(fixedChanges);
                foreach (var property in fixedChanges.Properties())
                {
                    controlled.Add(property.Name);
                    changes[property.Name] = property.Value;
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or JsonException)
            {
                errors.Add(ex.Message);
                skipped.UnionWith(fixedSettings.EditedParameterNames);
            }
        }

        // 2. The general card generates values ​​field by field. If a single field is invalid, only this field will be skipped.
        foreach (var field in SettingsFields)
        {
            controlled.Add(field.Name);
            try
            {
                if (field.HasChanges() && field.BuildValue() is { } value)
                    changes[field.Name] = value;
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or JsonException)
            {
                errors.Add(ex.Message);
                skipped.Add(field.Name);
            }
        }

        // 3. Based on the current explicit parameters of the node, only the controlled fields are rewritten.
        var target = (JObject)node.Model.Parameters.DeepClone();
        foreach (var name in controlled)
        {
            if (skipped.Contains(name)) continue;
            if (changes[name] is { } value) target[name] = value.DeepClone();
            else if (baseline[name] is { } original) target[name] = original.DeepClone();
            else target.Remove(name);
        }

        // 4. Submit and refresh the signature; if the Schema verification fails, it will not take effect.
        _isApplyingSettings = true;
        try
        {
            if (node.Document.ReplaceOneDragonParameters(node, target))
                _settingsSignature = BuildSettingsSignature(node);
            SettingsMessage = errors.Count == 0 ? "" : "The following input does not take effect and the last value is still used:" + string.Join("；", errors);
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or InvalidOperationException)
        {
            SettingsMessage = "Settings not taking effect:" + ex.Message;
        }
        finally { _isApplyingSettings = false; }
    }

    /// <summary>When the current node parameters are overwritten by advanced settings, public settings, presets or undo, the setting area will be rebuilt according to the latest values. </summary>
    private void OnConfigurationContentChanged(object? sender, EventArgs e)
    {
        if (_isApplyingSettings || _settingsNode is not { } node || !ReferenceEquals(sender, node.Document)
            || !TaskList.Contains(node)) return;
        // When a node wrapper is removed or replaced by a reload, the selection changes are responsible for rebuilding it.
        if (BuildSettingsSignature(node) == _settingsSignature) return;
        RefreshSettingsSurfaces(node);
        SettingsMessage = "";
    }

    /// <summary> Generate a combined signature of explicit parameters and valid parameters; any change indicates that the baseline of the settings area has expired. </summary>
    /// <param name="node">Manifest node. </param>
    /// <returns>Parameter signature. </returns>
    private static string BuildSettingsSignature(PuloniaTaskNodeViewModel node)
        => node.Model.Parameters.ToString(Formatting.None) + "\n"
           + node.Document.GetOneDragonParameters(node).ToString(Formatting.None);
}
