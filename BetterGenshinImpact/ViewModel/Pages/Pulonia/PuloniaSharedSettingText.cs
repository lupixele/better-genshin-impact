using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Convert shared setting values ​​into interface short text: option display name, switch display on or off, value with unit.
/// </summary>
internal static class PuloniaSharedSettingText
{
    /// <summary>Format setting value; unknown setting items are displayed as compact JSON. </summary>
    /// <param name="key">Set item ID. </param>
    /// <param name="value">Set value. </param>
    public static string Format(string key, JToken? value)
    {
        if (value is null || value.Type == JTokenType.Null)
            return "not set";
        if (!PuloniaSettingCatalog.TryGet(key, out var definition))
            return value.ToString(Formatting.None);
        if (definition.Choices.FirstOrDefault(choice => JToken.DeepEquals(choice.Value, value)) is { } choice)
            return choice.Label;
        return definition.Editor switch
        {
            PuloniaSettingEditorKind.Boolean => value.Value<bool>() ? "open" : "close",
            PuloniaSettingEditorKind.RouteCooldown => PuloniaRouteCooldown.DescribeSettings(value),
            _ when value.Type == JTokenType.String && string.IsNullOrEmpty(value.Value<string>()) => "null",
            _ when value.Type == JTokenType.String => value.Value<string>()!,
            _ => value.ToString(Formatting.None) + (definition.Unit is { } unit ? " " + unit : string.Empty)
        };
    }
}
