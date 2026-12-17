using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Taking the setting plan draft as the editing object: inheritance is not displayed, modifications are only written to the draft, and are explicitly saved in the plan management window.
/// </summary>
public sealed class PuloniaProfileSharedSettingsTarget : PuloniaSharedSettingsTarget
{
    /// <summary>Edited draft plan (stand-alone copy). </summary>
    public PuloniaSettingsProfile Draft { get; }

    /// <summary>Draft has been modified. </summary>
    public bool IsDirty { get; private set; }

    /// <summary>The content of the draft changes and the save status is refreshed in the plan management window. </summary>
    public event EventHandler? DraftChanged;

    /// <summary>Create an editing object with a draft plan. </summary>
    public PuloniaProfileSharedSettingsTarget(PuloniaSettingsProfile draft) => Draft = draft;

    /// <inheritdoc />
    public override string Title => $"Setting plan「{Draft.Name}」";

    /// <inheritdoc />
    public override string Description => "The scheme only saves the set items; after being attached to a node, these items are propagated downward from the node, and items modified by the node itself take priority.";

    /// <inheritdoc />
    public override bool ShowsInheritance => false;

    /// <inheritdoc />
    public override IReadOnlySet<string>? AllowedKeys => null;

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, string>? CategoryUsage => null;

    /// <inheritdoc />
    public override JObject OwnSettings => Draft.Settings;

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, PuloniaSharedSettingEffectiveValue> GetEffective()
        => PuloniaSettingCatalog.Definitions.ToDictionary(definition => definition.Key, definition =>
            Draft.Settings.TryGetValue(definition.Key, out var value)
                ? new PuloniaSharedSettingEffectiveValue(value.DeepClone(), "Already set in the plan", PuloniaSharedSettingSourceKind.Own)
                : new PuloniaSharedSettingEffectiveValue(definition.DefaultValue.DeepClone(),
                    "Not set, the upper level settings will be used after hanging to the node.", PuloniaSharedSettingSourceKind.Default),
            StringComparer.Ordinal);

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, JToken> GetInherited()
        => PuloniaSettingCatalog.Definitions.ToDictionary(definition => definition.Key,
            definition => definition.DefaultValue.DeepClone(), StringComparer.Ordinal);

    /// <inheritdoc />
    public override string GetHistoryText(string key) => string.Empty;

    /// <inheritdoc />
    public override void Set(string key, JToken value)
    {
        PuloniaTaskValidator.ValidateSettings(new JObject { [key] = value.DeepClone() }, "profile/" + Draft.Id);
        if (Draft.Settings.TryGetValue(key, out var current) && JToken.DeepEquals(current, value))
            return;
        Draft.Settings[key] = value.DeepClone();
        MarkChanged();
    }

    /// <inheritdoc />
    public override void Reset(string key)
    {
        if (Draft.Settings.Remove(key))
            MarkChanged();
    }

    /// <inheritdoc />
    public override void ResetAll()
    {
        if (Draft.Settings.Count == 0)
            return;
        Draft.Settings = new JObject();
        MarkChanged();
    }

    /// <summary>Replace the draft content with the entire setting, such as "Create from global configuration". </summary>
    public void ReplaceAll(JObject settings)
    {
        PuloniaTaskValidator.ValidateSettings(settings, "profile/" + Draft.Id);
        Draft.Settings = (JObject)settings.DeepClone();
        MarkChanged();
    }

    /// <summary>Refresh the title after the draft name is changed. </summary>
    public void NotifyRenamed() => MarkChanged();

    /// <summary> Marks the draft as modified and notifies the editor and management window. </summary>
    private void MarkChanged()
    {
        IsDirty = true;
        RaiseChanged();
        DraftChanged?.Invoke(this, EventArgs.Empty);
    }
}
