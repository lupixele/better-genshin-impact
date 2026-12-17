using System;
using System.Collections.Generic;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// The source type of the valid value of the setting item, the editor displays the source icon accordingly; the complete source text is placed in the hover description.
/// </summary>
public enum PuloniaSharedSettingSourceKind
{
    /// <summary>The entire setting chain has not been modified, and the default value is used; the plan indicates that it is not set. </summary>
    Default,

    /// <summary>Modifications from the upper node (plan, group, reference) itself. </summary>
    Inherited,

    /// <summary>comes from the setting plan attached to a certain layer. </summary>
    Profile,

    /// <summary>Edit the modification of the object itself (this node, or already set in the plan). </summary>
    Own
}

/// <summary>
/// Valid values ​​and sources for setting items.
/// </summary>
/// <param name="Value">Valid value. </param>
/// <param name="Source">Source text, such as "Group "Mondstadt"" "Project "Team Abyss" (this node)". </param>
/// <param name="Kind">Source type. </param>
public sealed record PuloniaSharedSettingEffectiveValue(JToken Value, string Source, PuloniaSharedSettingSourceKind Kind);

/// <summary>
/// The shared settings editor is edited for: task tree nodes (shows inheritance) or settings scenario drafts (does not show inheritance).
/// The editor only reads valid values ​​and writes modifications here, and does not care where the values ​​are stored.
/// </summary>
public abstract class PuloniaSharedSettingsTarget : IDisposable
{
    /// <summary>Editor title, e.g. "Sharing Settings · Group "Mond"". </summary>
    public abstract string Title { get; }

    /// Description under the <summary> title. </summary>
    public abstract string Description { get; }

    /// <summary>Whether to display inheritance sources by setting chain; false for scheme draft. </summary>
    public abstract bool ShowsInheritance { get; }

    /// <summary>Whether it is possible to select a setting scheme for the editing object. </summary>
    public virtual bool SupportsProfile => false;

    /// <summary>Whether the editing object still exists; it is false after the node is deleted, and the editor becomes read-only. </summary>
    public virtual bool IsAvailable => true;

    /// <summary>
    /// Settings that can be used by the editing object; null means all (grouping, plan root, scheme). Leaves can only use the setting items bound to their abilities.
    /// </summary>
    public abstract IReadOnlySet<string>? AllowedKeys { get; }

    /// <summary>
    /// Description of the number of tasks affected by each category; empty means not displayed. If the category ID is not among them, it is deemed that there is no task to use.
    /// </summary>
    public abstract IReadOnlyDictionary<string, string>? CategoryUsage { get; }

    /// <summary>Edit the object's own settings override (node's own settings or scheme content). </summary>
    public abstract JObject OwnSettings { get; }

    /// <summary>Read the valid value, source text and source type of each setting item. </summary>
    public abstract IReadOnlyDictionary<string, PuloniaSharedSettingEffectiveValue> GetEffective();

    /// <summary>Read the value of each setting item after restoring inheritance. </summary>
    public abstract IReadOnlyDictionary<string, JToken> GetInherited();

    /// <summary>The value description of the setting item along the setting chain, used for hover viewing; empty when inheritance is not displayed. </summary>
    public abstract string GetHistoryText(string key);

    /// <summary>Override a setting item. </summary>
    public abstract void Set(string key, JToken value);

    /// <summary>Restore the inheritance of a setting item (remove the item in the plan). </summary>
    public abstract void Reset(string key);

    /// <summary>Restore inheritance of all setting items. </summary>
    public abstract void ResetAll();

    /// <summary>The content of the editing object changes externally (undo, other window modifications, scheme refresh). </summary>
    public event EventHandler? Changed;

    /// <summary>Notifies the editor to reread. </summary>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Unsubscribe from external events. </summary>
    public virtual void Dispose()
    {
    }
}
