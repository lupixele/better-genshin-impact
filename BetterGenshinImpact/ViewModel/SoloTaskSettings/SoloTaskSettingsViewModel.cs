using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// The public base class of the independent task-specific settings view: loads the current valid parameter snapshot, and only submits the truly changed fields when applying.
/// Does not rely on any host (task schedule node, independent task page), the host is responsible for providing snapshots and committing changes.
/// </summary>
public abstract class SoloTaskSettingsViewModel : ObservableObject
{
    /// <summary>The parameters already provided by the exclusive interface; the remaining parameters are supplemented by the host as setting cards to prevent the exclusive interface from blocking available functions. </summary>
    public abstract string[] EditedParameterNames { get; }

    /// <summary>Snapshot of valid parameters at load time; change collection and source change detection rely on this. </summary>
    protected JObject Original { get; }

    /// <summary>
    /// Triggered when any input (including resin entry, product check and other sub-rows) changes; the host with immediate effect is submitted immediately accordingly,
    /// Hosts that confirm first and then submit can be ignored.
    /// </summary>
    public event EventHandler? Edited;

    /// <summary>Save the current valid parameter snapshot, and the specific fields are filled in by the derived class. </summary>
    /// <param name="original">Current valid parameters; an independent copy is saved internally, and subsequent modifications by the caller will not affect the snapshot. </param>
    protected SoloTaskSettingsViewModel(JObject original)
    {
        Original = (JObject)original.DeepClone();
        PropertyChanged += (_, _) => Edited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary> also forwards the attribute changes of the sub-row to <see cref="Edited"/>, and the derived class calls it once after filling the sub-row. </summary>
    /// <param name="items">Editable subrows. </param>
    protected void TrackEdits(IEnumerable<INotifyPropertyChanged> items)
    {
        foreach (var item in items)
            item.PropertyChanged += (_, _) => Edited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Write the actual changes of the input relative to the snapshot into changes; the host's "Application Settings" will uniformly verify the submission. </summary>
    /// <param name="changes">An object that receives the changed field, with the key being the snake_case name of the parameter class. </param>
    public abstract void CollectChanges(JObject changes);

    /// <summary>Returns the original parameters in the snapshot by name for source change detection. </summary>
    /// <param name="name">Parameter name. </param>
    /// <returns>The value in the snapshot; null if not present. </returns>
    public JToken? GetOriginalValue(string name) => Original[name];

    /// <summary>Read string parameters; missing or null values ​​return an empty string, consistent with the old one-stop "leave blank" semantics. </summary>
    /// <param name="values">Parameter object. </param>
    /// <param name="name">Parameter name. </param>
    /// <returns>String value. </returns>
    protected static string ReadString(JObject values, string name) => values[name] switch
    {
        JValue value when value.Value is string text => text,
        JValue value when value.Value is not null => value.Value.ToString() ?? string.Empty,
        _ => string.Empty
    };

    /// <summary>Read Boolean parameters; if missing or the type does not match, a fallback value is returned. </summary>
    /// <param name="values">Parameter object. </param>
    /// <param name="name">Parameter name. </param>
    /// <param name="fallback">Fallback value. </param>
    /// <returns>Boolean value. </returns>
    protected static bool ReadBool(JObject values, string name, bool fallback = false)
    {
        var token = values[name];
        return token is { Type: JTokenType.Boolean } ? token.Value<bool>() : fallback;
    }

    /// <summary>Read the integer parameter; if it is missing or the type does not match, the fallback value is returned. </summary>
    /// <param name="values">Parameter object. </param>
    /// <param name="name">Parameter name. </param>
    /// <param name="fallback">Fallback value. </param>
    /// <returns>Integer value. </returns>
    protected static int ReadInt(JObject values, string name, int fallback = 0)
    {
        var token = values[name];
        return token is { Type: JTokenType.Integer } ? token.Value<int>() : fallback;
    }

    /// <summary>The change is written only if the string input is different from the snapshot. </summary>
    /// <param name="changes">Receive the changed object. </param>
    /// <param name="name">Parameter name. </param>
    /// <param name="original">Snapshot value. </param>
    /// <param name="current">Current input. </param>
    protected static void WriteString(JObject changes, string name, string original, string current)
    {
        if (!string.Equals(original, current, StringComparison.Ordinal)) changes[name] = current;
    }

    /// <summary>The Boolean input is different from the snapshot before the change is written. </summary>
    /// <param name="changes">Receive the changed object. </param>
    /// <param name="name">Parameter name. </param>
    /// <param name="original">Snapshot value. </param>
    /// <param name="current">Current input. </param>
    protected static void WriteBool(JObject changes, string name, bool original, bool current)
    {
        if (original != current) changes[name] = current;
    }

    /// <summary>The integer input is different from the snapshot before writing the change. </summary>
    /// <param name="changes">Receive the changed object. </param>
    /// <param name="name">Parameter name. </param>
    /// <param name="original">Snapshot value. </param>
    /// <param name="current">Current input. </param>
    protected static void WriteInt(JObject changes, string name, int original, int current)
    {
        if (original != current) changes[name] = current;
    }

    /// <summary>
    /// Convert the combat strategy name or path in the parameter to the canonical value used by the selector:
    /// The automatic battle root directory is changed to "automatically selected according to the team", and the subdirectory is changed to auto: range;
    /// File extensions are omitted according to unified rules, and extensions are retained when there is ambiguity. Paths outside the root directory remain absolute paths.
    /// </summary>
    /// <param name="nameOrPath">The policy name or path in the parameter; when empty, it is regarded as automatically selected, consistent with the parsing rules of the task. </param>
    /// <returns>Policy specification value. </returns>
    protected static string ToStrategyName(string? nameOrPath)
    {
        // Policy names and fixed items with non-absolute paths also go through the same rules to avoid confusion with txt/json names of the same name.
        return CombatStrategyResolver.Parse(nameOrPath).Value;
    }

    /// <summary>When the current value is not among the options, it is appended to the end. The temporarily unavailable options imported from outside can still be displayed, and the user can actively change the selection. </summary>
    /// <param name="choices">Basic options. </param>
    /// <param name="current">Current value. </param>
    /// <returns>The option containing the current value. </returns>
    protected static string[] WithCurrentChoice(string[] choices, string current)
        => string.IsNullOrEmpty(current) || choices.Contains(current, StringComparer.Ordinal) ? choices : [.. choices, current];
}
