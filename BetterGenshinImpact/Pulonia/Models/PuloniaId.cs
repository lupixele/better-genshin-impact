using System;
using BetterGenshinImpact.Helpers;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Generate short, type-prefixed, stable IDs for Pulonia persistent entities; alphabet and encoding provided by <see cref="ShortId"/>.
/// </summary>
public static class PuloniaId
{
    /// <summary>
    /// The number of characters at the end of the random part of the run ID; it is also checked for plagiarism by the instance that generated it within the same second (this instance's run, loaded history, and shared history directories).
    /// </summary>
    private const int RunRandomLength = 4;

    /// <summary>
    /// Generate task schedule ID.
    /// </summary>
    public static string NewPlanId() => ShortId.Create("pln");

    /// <summary>
    /// Generate task node ID.
    /// </summary>
    public static string NewTaskId() => ShortId.Create("tsk");

    /// <summary>
    /// Generate shared settings scheme ID.
    /// </summary>
    public static string NewProfileId() => ShortId.Create("prf");

    /// <summary>
    /// Generate task trigger ID.
    /// </summary>
    public static string NewTriggerId() => ShortId.Create("trg");

    /// <summary>
    /// Generate game account profile ID.
    /// </summary>
    public static string NewAccountId() => ShortId.Create("acc");

    /// <summary>
    /// Generate run ID: <c>run_local time-4 random digits </c>, which makes it easy to identify the order by file name in the history directory; the sorting is still based on the submission time.
    /// </summary>
    /// <param name="localTime">Generation time, formatted according to local time </param>
    public static string NewRunId(DateTimeOffset localTime)
        => "run_" + localTime.ToLocalTime().ToString("yyyyMMdd-HHmmss") + "-" + ShortId.Create(null, RunRandomLength);

    /// <summary>
    /// The expansion node ID is derived from the normalized relative path within the directory; the same path always gets the same ID, regardless of content, order, and group name.
    /// </summary>
    /// <param name="relativePath">The resource path of the relative reference directory</param>
    public static string FromResourcePath(string relativePath)
        => ShortId.FromText("res", relativePath.ToLowerInvariant());
}
