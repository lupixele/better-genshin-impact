using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The read-only refresh rule for a single map tracking route; the snapshot is fixed during preparation (field <c>refresh_rule</c>) and does not change with the settings during queuing.
/// </summary>
public sealed class PuloniaRouteRefreshRule
{
    /// <summary>The display name of the week, the subscript 0 is Monday. </summary>
    private static readonly string[] WeekdayNames = ["one", "two", "three", "Four", "five", "six", "day"];

    /// <summary>
    /// Route identity: Original file location without resource version, plan and node identity (starting with <c>repository:</c> or <c>local:</c>).
    /// The JSON field name follows <c>file_identity</c>. For fixed snapshots, you only need to change the outer field name.
    /// </summary>
    public string FileIdentity { get; init; } = string.Empty;

    /// <summary>The name of the material or category directory recognized from the original resource directory; empty if not recognized. </summary>
    public string? MaterialName { get; init; }

    /// <summary>Actual effective mode: It will not be <see cref="PuloniaRouteRefreshMode.Auto"/>. </summary>
    [JsonConverter(typeof(StringEnumConverter), typeof(SnakeCaseNamingStrategy))]
    public PuloniaRouteRefreshMode Mode { get; init; } = PuloniaRouteRefreshMode.Disabled;

    /// <summary>The relative timing of hours. </summary>
    public double Hours { get; init; }

    /// <summary>The number of days between midnight date estimates. </summary>
    public int Days { get; init; }

    /// <summary>Server reset hour. </summary>
    public int ResetHour { get; init; } = 4;

    /// <summary>The day of the week reset every week, 1 is Monday, 7 is Sunday. </summary>
    public int ResetWeekday { get; init; } = 1;

    /// <summary>Whether to use the uncertain reference value indicated in the document. </summary>
    public bool IsReference { get; init; }

    /// <summary>Rules come from directory auto-recognition, mixed categories, unmatched or manually set. </summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public PuloniaRouteRefreshRuleSource Source { get; init; } = PuloniaRouteRefreshRuleSource.Unmatched;

    /// <summary> Whether to check CD; if not checked, the time will still be recorded after success. </summary>
    [JsonIgnore]
    public bool IsChecked => Mode != PuloniaRouteRefreshMode.Disabled;

    /// <summary>Readable rule description, used to set preview, skip reason and running history; the interface text of the rule is only generated here. </summary>
    [JsonIgnore]
    public string Description => (Mode switch
    {
        PuloniaRouteRefreshMode.Rolling => $"{Hours:g} hours after success",
        PuloniaRouteRefreshMode.Daily => $"Server resets daily at {ResetHour:00}:00",
        PuloniaRouteRefreshMode.CalendarDays => $"00:00 on the {Days} day after the success date (conservative midnight estimate)",
        PuloniaRouteRefreshMode.Weekly => $"server weekly{WeekdayNames[ResetWeekday - 1]} {ResetHour:00}:00 reset",
        PuloniaRouteRefreshMode.Once => "One-time: no longer automatically executed after success",
        _ => Source switch
        {
            PuloniaRouteRefreshRuleSource.Unmatched => "Refresh rule not recognized: CD is not checked, time is still recorded after success, can be set manually",
            PuloniaRouteRefreshRuleSource.Mixed => "Mixed category: CD is not checked",
            _ => "Don't check CD"
        }
    }) + (IsReference ? "(Reference rules)" : string.Empty);
}
