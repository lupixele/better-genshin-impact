using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Editing prompts for shared setting items; the service layer only gives prompts, and the specific controls are determined by the view layer.
/// </summary>
public enum PuloniaSettingEditorKind
{
    /// <summary> switch. </summary>
    Boolean,

    /// <summary>Single line of text. </summary>
    Text,

    /// <summary>Integer. </summary>
    Integer,

    /// <summary>Decimal. </summary>
    Number,

    /// <summary>Choose from fixed options. </summary>
    Choice,

    /// <summary>Battle strategy selector. </summary>
    CombatStrategy,

    /// <summary>Route CD dedicated editor. </summary>
    RouteCooldown
}

/// <summary>
/// A fixed option for the settings item.
/// </summary>
/// <param name="Value">Write the set value. </param>
/// <param name="Label">The interface displays text. </param>
public sealed record PuloniaSettingChoice(JToken Value, string Label);

/// <summary>
/// A display or enablement condition between settings that holds when another setting's valid value is (or is not) in the given set.
/// </summary>
/// <param name="Key">The dependent setting item ID. </param>
/// <param name="Values">The set of values ​​for comparison. </param>
/// When <param name="Negate"> is true, it means that the valid value is not in the set. </param>
public sealed record PuloniaSettingCondition(string Key, IReadOnlyList<JToken> Values, bool Negate = false);

/// <summary>
/// A category of shared settings that determines the grouping and order of editors.
/// </summary>
/// <param name="Id">Category ID, which is also the prefix of the setting item ID. </param>
/// <param name="DisplayName">Category name. </param>
/// <param name="Order">Sort, small first. </param>
public sealed record PuloniaSettingCategory(string Id, string DisplayName, int Order);

/// <summary>
/// A shared setting registered by the code; it is not persistent and the setting item ID will not change once it is published.
/// </summary>
public sealed class PuloniaSettingDefinition
{
    /// <summary>Stable ID, in the format of "category.name". </summary>
    public required string Key { get; init; }

    /// The category ID of <summary>. </summary>
    public required string Category { get; init; }

    /// <summary>Sort within categories. </summary>
    public int Order { get; init; }

    /// <summary>Chinese name. </summary>
    public required string DisplayName { get; init; }

    /// <summary>Chinese description; not displayed when empty. </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// The parameter path shared by host capabilities (map tracking, JS, Shell) is separated by dots, and each segment is consistent with the parameter JSON attribute name;
    /// Whether an ability uses this setting is determined by the binding in its description.
    /// </summary>
    public required string ParameterPath { get; init; }

    /// Schema with <summary> value, inherits the parameter Schema subset. </summary>
    public required JObject ValueSchema { get; init; }

    /// <summary>The value used when the entire setting chain is not set; a copy is returned when reading. </summary>
    public required JToken DefaultValue { get; init; }

    /// <summary>Whether it is hidden by default and will only appear when "Show advanced settings" is selected. </summary>
    public bool IsAdvanced { get; init; }

    /// <summary>Editing tips. </summary>
    public PuloniaSettingEditorKind Editor { get; init; }

    /// <summary>Fixed option; only used by <see cref="PuloniaSettingEditorKind.Choice"/>. </summary>
    public IReadOnlyList<PuloniaSettingChoice> Choices { get; init; } = [];

    /// <summary>Numeric unit, such as "seconds"; not displayed when empty. </summary>
    public string? Unit { get; init; }

    /// <summary> will be displayed only if all are true; if empty, it will always be displayed. </summary>
    public IReadOnlyList<PuloniaSettingCondition> VisibleWhen { get; init; } = [];

    /// <summary>It can only be edited when all are established; if it is empty, it means it can always be edited. </summary>
    public IReadOnlyList<PuloniaSettingCondition> EnabledWhen { get; init; } = [];

    /// <summary>Explanation when it cannot be edited. </summary>
    public string? DisabledReason { get; init; }
}
