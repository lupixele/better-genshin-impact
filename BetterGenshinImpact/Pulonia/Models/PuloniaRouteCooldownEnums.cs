using System.Runtime.Serialization;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Mode for route refresh rules. Parameters and rule objects are saved as snake-shaped lowercase strings (auto, calendar_days, etc.), and the values ​​are consistent with the original strings.
/// </summary>
public enum PuloniaRouteRefreshMode
{
    /// <summary>Automatically identify materials or categories by category; only appears in parameters, and will be replaced with the recognized pattern in the rule object. </summary>
    Auto,

    /// <summary>Does not check the CD; the completion record will still be written after the completion is successful, and can be used directly when changing to other rules later. </summary>
    Disabled,

    /// <summary>Add a fixed number of hours to the successful time. </summary>
    Rolling,

    /// <summary>When the next server game day starts. </summary>
    Daily,

    /// <summary>The server date on the day of success plus 00:00 for several days (a conservative estimate of midnight). </summary>
    CalendarDays,

    /// <summary>The next game day will be postponed to the specified week. </summary>
    Weekly,

    /// <summary>It will no longer be executed automatically after completion of the record. </summary>
    Once
}

/// <summary>
/// The source of refresh rules; JSON uses the original Chinese value, and fixed running snapshots do not need to be migrated.
/// </summary>
public enum PuloniaRouteRefreshRuleSource
{
    /// <summary>Automatically identify material or category directories with CD hits. </summary>
    [EnumMember(Value = "Automatic directory recognition")]
    Directory,

    /// <summary>Automatically identify hits of mixed categories (relics, wood, mora boxes, etc.) without checking CDs. </summary>
    [EnumMember(Value = "mixed category")]
    Mixed,

    /// <summary>Auto-recognition did not hit any material or category and did not check CDs. </summary>
    [EnumMember(Value = "Rule not matched")]
    Unmatched,

    /// <summary>The user has chosen not to check or customize the cycle. </summary>
    [EnumMember(Value = "Manual override")]
    Manual
}

/// <summary>
/// The route CD status of a route under a certain account; run judgment, run preview, task tree mark and CD overview use the same set of status.
/// </summary>
public enum PuloniaRouteCooldownState
{
    /// <summary>The record has not been completed, or the next execution time has passed; this execution. </summary>
    Ready,

    /// <summary>There is a completion record and the next execution time has not yet arrived; skip this time. </summary>
    CoolingDown,

    /// <summary>One-time rule and completed record; skipped this time. </summary>
    Completed,

    /// <summary>Automatically identify no match, no limit; executed this time. </summary>
    Unmatched,

    /// <summary>The user closes the restriction or identifies it as a mixed category, and does not check; this execution. </summary>
    NotChecked
}
