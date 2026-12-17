using System;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The setting verification, refresh rule analysis, time calculation and status determination of the map tracking route CD do not parse the route text.
/// Route CD is not stored separately: it is deduced from refresh rules (scheduled settings, fixed in snapshots) and completion records (progress of running accounts).
/// Run judgment, run preview, task tree mark and CD overview all get the same caliber status through <see cref="GetStatus"/>.
/// </summary>
public static class PuloniaRouteCooldown
{
    /// <summary>The overall inherited and overridden map tracking parameter name. </summary>
    public const string ParameterName = "route_cd";

    /// <summary>Reason code for skipped node results because the route is still in CD. </summary>
    public const string ReasonCooldownActive = "pathing.cooldown_active";

    /// <summary>Reason code for the node result that was skipped because the one-time route has been completed. </summary>
    public const string ReasonCooldownCompleted = "pathing.cooldown_completed";

    /// <summary>The basis for successful determination is explained, and the history is shared with the interface. </summary>
    public const string CompletionBasis = "Estimate collection completion based on successful execution of the entire file";

    /// <summary>The mode name in the parameter is compared with the enumeration. The order is the display order in the form. </summary>
    private static readonly (PuloniaRouteRefreshMode Mode, string Name)[] ModeNames =
    [
        (PuloniaRouteRefreshMode.Auto, "auto"), (PuloniaRouteRefreshMode.Disabled, "disabled"),
        (PuloniaRouteRefreshMode.Rolling, "rolling"), (PuloniaRouteRefreshMode.Daily, "daily"),
        (PuloniaRouteRefreshMode.CalendarDays, "calendar_days"), (PuloniaRouteRefreshMode.Weekly, "weekly"),
        (PuloniaRouteRefreshMode.Once, "once")
    ];

    /// <summary>The display name of the week, the subscript 0 is Monday. </summary>
    private static readonly string[] WeekdayNames = ["one", "two", "three", "Four", "five", "six", "day"];

    /// <summary>The unique Schema used for verification; only a copy is provided to the outside world to avoid being modified after being embedded in other objects. </summary>
    private static readonly JObject SchemaTemplate = new()
    {
        ["type"] = "object",
        ["properties"] = new JObject
        {
            ["mode"] = new JObject { ["type"] = "string", ["enum"] = new JArray(ModeNames.Select(item => item.Name)) },
            ["hours"] = new JObject { ["type"] = "number" },
            ["days"] = new JObject { ["type"] = "integer" },
            ["reset_hour"] = new JObject { ["type"] = "integer" },
            ["reset_weekday"] = new JObject { ["type"] = "integer" }
        },
        ["required"] = new JArray("mode"),
        ["additionalProperties"] = false
    };

    /// <summary>Create a default auto-recognition configuration. </summary>
    public static JObject CreateDefaults() => new() { ["mode"] = FormatMode(PuloniaRouteRefreshMode.Auto) };

    /// <summary> Provides a copy of the Schema embedded in the parameter Schema and settings directory. </summary>
    public static JObject CreateSchema() => (JObject)SchemaTemplate.DeepClone();

    /// The <summary> pattern is the string value in the parameter. </summary>
    public static string FormatMode(PuloniaRouteRefreshMode mode) => ModeNames.First(item => item.Mode == mode).Name;

    /// <summary>Parse the pattern string in the parameter. </summary>
    /// <param name="text"> parameter value, for example <c>calendar_days</c>. </param>
    /// The pattern parsed by <param name="mode">. </param>
    /// <returns>Whether it is a known pattern. </returns>
    public static bool TryParseMode(string? text, out PuloniaRouteRefreshMode mode)
    {
        foreach (var item in ModeNames)
        {
            if (!string.Equals(item.Name, text, StringComparison.Ordinal)) continue;
            mode = item.Mode;
            return true;
        }
        mode = PuloniaRouteRefreshMode.Auto;
        return false;
    }

    /// <summary>Verify mode-related values, reject non-finite values ​​and unrepresentable dates. </summary>
    public static void ValidateSettings(JToken? value, string location)
    {
        if (value is null) return;
        PuloniaTaskValidator.ValidateParameters(value, SchemaTemplate, location);
        var settings = (JObject)value;
        TryParseMode(settings.Value<string>("mode"), out var mode);
        var hour = settings.Value<int?>("reset_hour") ?? PuloniaServerTime.DayResetHour;
        var weekday = settings.Value<int?>("reset_weekday") ?? 1;
        if (hour is < 0 or > 23 || weekday is < 1 or > 7)
            throw new PuloniaTaskValidationException(location, "The reset hour must be 0-23 and the day of the week must be 1 (Monday) - 7 (Sunday).");
        try
        {
            if (mode == PuloniaRouteRefreshMode.Rolling)
            {
                var hours = settings.Value<double?>("hours");
                if (hours is null or <= 0 || !double.IsFinite(hours.Value))
                    throw new PuloniaTaskValidationException(location, "Relative CD hours must be a finite positive number.");
                DateTimeOffset.UtcNow.AddHours(hours.Value);
            }
            if (mode == PuloniaRouteRefreshMode.CalendarDays)
            {
                var days = settings.Value<int?>("days");
                if (days is null or <= 0)
                    throw new PuloniaTaskValidationException(location, "The date interval must be a positive integer number of days.");
                DateTimeOffset.UtcNow.AddDays(days.Value);
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new PuloniaTaskValidationException(location, "CD duration exceeds representable date range.", ex);
        }
    }

    /// <summary> Generate immutable refresh rules from the original source directory and valid parameters. The cache path does not participate in the warehouse resource identity. </summary>
    public static PuloniaRouteRefreshRule Resolve(string? path, ScriptResourceReference? resource, JObject parameters)
        => CreateRule(GetFileIdentity(path, resource), resource?.RelativePath ?? path ?? string.Empty, parameters[ParameterName]);

    /// <summary>
    /// Generate refresh rules from the route identity in the completion record and a copy of the route CD settings for catalog references and CD overviews to determine when the catalog is not expanded.
    /// The path in the route identity has been converted to lowercase, and the Chinese directory name in the rule table is not affected.
    /// </summary>
    /// <param name="fileIdentity">Route identity original text. </param>
    /// <param name="settings">A valid route CD setting; press Auto Recognize when empty. </param>
    public static PuloniaRouteRefreshRule ResolveFromFileIdentity(string fileIdentity, JToken? settings)
        => CreateRule(fileIdentity, fileIdentity, settings);

    /// <summary>
    /// Route identity: The warehouse file is <c>repository:{仓库 ID}/{小写相对路径}</c>, and the local file is <c>local:{小写规范化绝对路径}</c>.
    /// Contains no plan, node, version, or content hash; completion records are routed directly by it.
    /// </summary>
    public static string GetFileIdentity(string? path, ScriptResourceReference? resource) => resource is null
        ? "local:" + (string.IsNullOrEmpty(path) ? "preview" : Path.GetFullPath(path).Replace('\\', '/').ToLowerInvariant())
        : "repository:" + resource.RepositoryId + "/" + resource.RelativePath.ToLowerInvariant();

    /// <summary> Calculates a calendar boundary strictly later than the successful moment in server time zone; returns null time in one shot and without checking. </summary>
    public static DateTimeOffset? GetNextEligibleAt(PuloniaRouteRefreshRule rule,
        DateTimeOffset succeededAt, int serverUtcOffsetMinutes)
    {
        if (rule.Mode == PuloniaRouteRefreshMode.Rolling) return succeededAt.AddHours(rule.Hours).ToUniversalTime();
        var offset = TimeSpan.FromMinutes(serverUtcOffsetMinutes);
        var local = succeededAt.ToOffset(offset);
        // Date intervals are conservatively estimated at midnight in the server time zone and are not switched by game day.
        if (rule.Mode == PuloniaRouteRefreshMode.CalendarDays)
            return new DateTimeOffset(local.Date.AddDays(rule.Days), offset).ToUniversalTime();
        if (rule.Mode is not (PuloniaRouteRefreshMode.Daily or PuloniaRouteRefreshMode.Weekly)) return null;
        // The moment the next game day starts is the daily boundary; when success is just on the boundary, it belongs to a new game day, and the next boundary is extended by one day.
        var next = PuloniaServerTime.GetGameDate(succeededAt, offset, rule.ResetHour).AddDays(1);
        // The weekly boundary is extended to the specified week (ResetWeekday: 1 is Monday, 7 is Sunday).
        if (rule.Mode == PuloniaRouteRefreshMode.Weekly)
            next = next.AddDays((rule.ResetWeekday % 7 - (int)next.DayOfWeek + 7) % 7);
        return new DateTimeOffset(next.AddHours(rule.ResetHour), offset).ToUniversalTime();
    }

    /// <summary>
    /// The only status determination: after the rule is modified, it is always recalculated from the original completion time according to the current rule, and the completion record does not save the next executable time.
    /// </summary>
    /// <param name="rule">Node fixed or currently valid refresh rule. </param>
    /// <param name="latest">The completion record of this route for this account; if there is none, it will be empty. </param>
    /// <param name="now">Judgment time. </param>
    /// <param name="serverUtcOffsetMinutes">The account server’s offset in minutes relative to UTC. </param>
    public static PuloniaRouteCooldownStatus GetStatus(PuloniaRouteRefreshRule rule,
        PuloniaRouteCompletion? latest, DateTimeOffset now, int serverUtcOffsetMinutes)
    {
        var next = latest is null ? null : GetNextEligibleAt(rule, latest.CompletedAt, serverUtcOffsetMinutes);
        var state = latest is not null && rule.Mode == PuloniaRouteRefreshMode.Once
            ? PuloniaRouteCooldownState.Completed
            : next > now ? PuloniaRouteCooldownState.CoolingDown
            : !rule.IsChecked
                ? rule.Source == PuloniaRouteRefreshRuleSource.Unmatched
                    ? PuloniaRouteCooldownState.Unmatched : PuloniaRouteCooldownState.NotChecked
                : PuloniaRouteCooldownState.Ready;
        return new PuloniaRouteCooldownStatus(state, latest?.CompletedAt, next, latest);
    }

    /// <summary>Reason code for skipping nodes; empty when not skipping. </summary>
    public static string? GetReasonCode(PuloniaRouteCooldownStatus status) => status.State switch
    {
        PuloniaRouteCooldownState.CoolingDown => ReasonCooldownActive,
        PuloniaRouteCooldownState.Completed => ReasonCooldownCompleted,
        _ => null
    };

    /// <summary> Whether the node result is skipped due to route CD (judged by reason code, message text is not parsed). </summary>
    public static bool IsCooldownSkip(PuloniaTaskNodeResult result)
        => result.ReasonCode is ReasonCooldownActive or ReasonCooldownCompleted;

    /// <summary>Explanation of the reason for skipping, the time is displayed according to the local time zone. </summary>
    public static string FormatSkipReason(PuloniaRouteRefreshRule rule, PuloniaRouteCooldownStatus status)
        => status.State == PuloniaRouteCooldownState.Completed
            ? $"The one-time route was successfully executed and is no longer automatically executed ({rule.MaterialName ?? "route"}）。"
            : $"Still on CD,{status.NextEligibleAt?.ToLocalTime():yyyy-MM-dd HH:mm}executable after ({rule.MaterialName ?? "route"} · {rule.Description}）。";

    /// <summary>
    /// The machine-readable description of the fixed rule and time is written into the <c>route_*</c> data of the map tracking node results; the time is a UTC ISO string, which is converted when the interface is displayed.
    /// </summary>
    public static JObject Describe(PuloniaRouteRefreshRule rule, DateTimeOffset? lastSuccess, DateTimeOffset? next)
        => new()
        {
            ["route_material"] = rule.MaterialName,
            ["route_rule"] = rule.Description,
            ["route_rule_source"] = rule.Source switch
            {
                PuloniaRouteRefreshRuleSource.Directory => "Automatic directory recognition",
                PuloniaRouteRefreshRuleSource.Mixed => "mixed category",
                PuloniaRouteRefreshRuleSource.Manual => "Configure Manually",
                _ => "Not recognized"
            },
            ["route_last_success_at"] = lastSuccess?.ToUniversalTime().ToString("O"),
            ["route_next_eligible_at"] = next?.ToUniversalTime().ToString("O"),
            ["route_basis"] = CompletionBasis
        };

    /// <summary>
    /// Summarizes a route CD settings into short text for sharing settings lines; consistent with the form's three choices.
    /// </summary>
    /// <param name="value">Set value; press automatic recognition when it is empty or cannot be parsed. </param>
    public static string DescribeSettings(JToken? value)
    {
        if (value is not JObject settings || !TryParseMode(settings.Value<string>("mode"), out var mode))
            return "automatic recognition";
        var hour = settings.Value<int?>("reset_hour") ?? PuloniaServerTime.DayResetHour;
        var weekday = Math.Clamp(settings.Value<int?>("reset_weekday") ?? 1, 1, 7);
        return mode switch
        {
            PuloniaRouteRefreshMode.Disabled => "Don't check",
            PuloniaRouteRefreshMode.Rolling => $"Every{settings.Value<double?>("hours") ?? 0:g}Hour",
            PuloniaRouteRefreshMode.Daily => $"Daily {hour:00}:00",
            PuloniaRouteRefreshMode.Weekly => $"weekly{WeekdayNames[weekday - 1]} {hour:00}:00",
            PuloniaRouteRefreshMode.CalendarDays => $"No. after success date{settings.Value<int?>("days") ?? 0}Day 00:00",
            PuloniaRouteRefreshMode.Once => "Execute only once",
            _ => "automatic recognition"
        };
    }

    /// <summary>Establish refresh rules based on valid settings and recognition results; automatic recognition ignores other fields in the settings. </summary>
    /// <param name="identity">Route Identity. </param>
    /// <param name="materialPath"> Used to identify the original path or route identity of the material. </param>
    /// <param name="settingsToken">A valid route CD setting; press Auto Recognize when empty. </param>
    private static PuloniaRouteRefreshRule CreateRule(string identity, string materialPath, JToken? settingsToken)
    {
        ValidateSettings(settingsToken, ParameterName);
        var settings = settingsToken as JObject ?? CreateDefaults();
        TryParseMode(settings.Value<string>("mode"), out var mode);
        var matched = PuloniaRouteRefreshRuleCatalog.TryMatch(materialPath, out var material, out var rule);
        if (mode == PuloniaRouteRefreshMode.Auto)
            return new PuloniaRouteRefreshRule
            {
                FileIdentity = identity,
                MaterialName = matched ? material : null,
                Mode = matched ? rule.Mode : PuloniaRouteRefreshMode.Disabled,
                Hours = rule.Hours,
                Days = rule.Days,
                ResetHour = PuloniaServerTime.DayResetHour,
                IsReference = matched && rule.IsReference,
                Source = !matched ? PuloniaRouteRefreshRuleSource.Unmatched
                    : rule.Mode == PuloniaRouteRefreshMode.Disabled ? PuloniaRouteRefreshRuleSource.Mixed
                    : PuloniaRouteRefreshRuleSource.Directory
            };
        return new PuloniaRouteRefreshRule
        {
            FileIdentity = identity,
            MaterialName = matched ? material : null,
            Mode = mode,
            Hours = settings.Value<double?>("hours") ?? 0,
            Days = settings.Value<int?>("days") ?? 0,
            ResetHour = settings.Value<int?>("reset_hour") ?? PuloniaServerTime.DayResetHour,
            ResetWeekday = settings.Value<int?>("reset_weekday") ?? 1,
            Source = PuloniaRouteRefreshRuleSource.Manual
        };
    }
}
