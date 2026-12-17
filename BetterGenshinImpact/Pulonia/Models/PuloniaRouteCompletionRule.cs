using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Summary of "refresh rules when recording" in the completion record: mode, duration or reset time of the mode, identified material and source of the rule.
/// Only the fields used in the current mode are output, such as <c>{ "mode": "rolling", "hours": 46, "material": "落落莓", "source": "目录自动识别" }</c>.
/// </summary>
public sealed class PuloniaRouteCompletionRule
{
    /// <summary>The mode in effect when recording will not be automatically recognized. </summary>
    [JsonProperty("mode", Required = Required.Always)]
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public PuloniaRouteRefreshMode Mode { get; init; } = PuloniaRouteRefreshMode.Disabled;

    /// <summary>Hours for rolling timing; only valid in rolling mode. </summary>
    [JsonProperty("hours", NullValueHandling = NullValueHandling.Ignore)]
    public double? Hours { get; init; }

    /// <summary>Number of days between dates; only valid in date interval mode. </summary>
    [JsonProperty("days", NullValueHandling = NullValueHandling.Ignore)]
    public int? Days { get; init; }

    /// <summary>Server reset hour; only has value in daily and weekly modes. </summary>
    [JsonProperty("reset_hour", NullValueHandling = NullValueHandling.Ignore)]
    public int? ResetHour { get; init; }

    /// <summary>The day of the week for weekly reset (1 is Monday); only has value in weekly mode. </summary>
    [JsonProperty("reset_weekday", NullValueHandling = NullValueHandling.Ignore)]
    public int? ResetWeekday { get; init; }

    /// <summary>Recognized material or category directory name; empty if not recognized. </summary>
    [JsonProperty("material", NullValueHandling = NullValueHandling.Ignore)]
    public string? Material { get; init; }

    /// <summary>Rule source, write Chinese value (directory automatic recognition, mixed category, unmatched rule, manual override). </summary>
    [JsonProperty("source", Required = Required.Always)]
    [JsonConverter(typeof(StringEnumConverter))]
    public PuloniaRouteRefreshRuleSource Source { get; init; } = PuloniaRouteRefreshRuleSource.Unmatched;

    /// <summary>Whether the document indicates the reference rule for uncertain data; if it is false, it will not be written. </summary>
    [JsonProperty("is_reference", DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool IsReference { get; init; }

    /// <summary>
    /// Generate a summary from a fixed refresh rule, retaining only the fields used by the current schema.
    /// </summary>
    /// <param name="rule">Node fixed refresh rules. </param>
    /// <returns> Summary of rules. </returns>
    public static PuloniaRouteCompletionRule From(PuloniaRouteRefreshRule rule) => new()
    {
        Mode = rule.Mode,
        Hours = rule.Mode == PuloniaRouteRefreshMode.Rolling ? rule.Hours : null,
        Days = rule.Mode == PuloniaRouteRefreshMode.CalendarDays ? rule.Days : null,
        ResetHour = rule.Mode is PuloniaRouteRefreshMode.Daily or PuloniaRouteRefreshMode.Weekly ? rule.ResetHour : null,
        ResetWeekday = rule.Mode == PuloniaRouteRefreshMode.Weekly ? rule.ResetWeekday : null,
        Material = rule.MaterialName,
        Source = rule.Source,
        IsReference = rule.IsReference
    };

    /// <summary>
    /// Revert to the refresh rule that can participate in the determination and generate explanatory text; click it in the overview to display the status of "recording rules" and inference based on recording rules.
    /// </summary>
    /// <param name="route">Complete recorded route identity. </param>
    /// <returns>Refresh rules when recording. </returns>
    public PuloniaRouteRefreshRule ToRefreshRule(string route) => new()
    {
        FileIdentity = route,
        MaterialName = Material,
        Mode = Mode,
        Hours = Hours ?? 0,
        Days = Days ?? 0,
        ResetHour = ResetHour ?? 4,
        ResetWeekday = ResetWeekday ?? 1,
        IsReference = IsReference,
        Source = Source
    };
}
