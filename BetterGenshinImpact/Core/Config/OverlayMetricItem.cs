using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Core.Config;

public enum OverlayMetricItem
{
    GameFps,
    ProcessingCost,
    CaptureCost,
    SkippedTicks,
    CpuUsage,
    GpuUsage,
    MemoryUsage,
    BgiMemoryUsage,
    BgiCpuUsage
}

/// <summary>
/// Grouping of indicators in masked indicator columns.
/// </summary>
public enum OverlayMetricGroup
{
    /// <summary>Indicators of the game itself</summary>
    Game,

    /// <summary>Indicators of BetterGI screenshot recognition process</summary>
    Recognition,

    /// <summary>System hardware occupied</summary>
    System,

    /// <summary>BetterGI process’s own resource usage</summary>
    Bgi
}

public static class OverlayMetricItemDefaults
{
    // The explicit order determines both the display order of the mask indicator bar and the order of the check boxes on the settings page; indicators in the same group need to be kept adjacent, and do not change them back to Enum.GetValues.
    public static IReadOnlyList<OverlayMetricItem> AllItems { get; } =
    [
        OverlayMetricItem.GameFps,
        OverlayMetricItem.ProcessingCost,
        OverlayMetricItem.CaptureCost,
        OverlayMetricItem.SkippedTicks,
        OverlayMetricItem.GpuUsage,
        OverlayMetricItem.CpuUsage,
        OverlayMetricItem.MemoryUsage,
        OverlayMetricItem.BgiMemoryUsage,
        OverlayMetricItem.BgiCpuUsage
    ];

    public static Dictionary<string, bool> CreateDefaultItems()
    {
        return AllItems.ToDictionary(item => item.ToString(), IsEnabledByDefault);
    }

    public static bool IsEnabledByDefault(OverlayMetricItem item)
    {
        // By default, only low-risk common real-time indicators are enabled; hardware sensor items are enabled by users on demand and will not be displayed when they cannot be read.
        return item is OverlayMetricItem.GameFps
            or OverlayMetricItem.ProcessingCost
            or OverlayMetricItem.CaptureCost
            or OverlayMetricItem.SkippedTicks
            or OverlayMetricItem.BgiMemoryUsage
            or OverlayMetricItem.MemoryUsage;
    }

    public static string GetDisplayName(OverlayMetricItem item)
    {
        return item switch
        {
            OverlayMetricItem.GameFps => "game frame rate",
            OverlayMetricItem.ProcessingCost => "Processing time",
            OverlayMetricItem.CaptureCost => "Taking screenshots takes time",
            OverlayMetricItem.SkippedTicks => "Skips",
            OverlayMetricItem.CpuUsage => "CPU usage",
            OverlayMetricItem.GpuUsage => "Graphics card usage",
            OverlayMetricItem.MemoryUsage => "Memory usage",
            OverlayMetricItem.BgiMemoryUsage => "BGI memory",
            OverlayMetricItem.BgiCpuUsage => "BGI CPU",
            _ => item.ToString()
        };
    }

    /// <summary>
    /// The group to which the indicator belongs.
    /// </summary>
    public static OverlayMetricGroup GetGroup(OverlayMetricItem item)
    {
        return item switch
        {
            OverlayMetricItem.GameFps => OverlayMetricGroup.Game,
            OverlayMetricItem.CpuUsage or OverlayMetricItem.GpuUsage or OverlayMetricItem.MemoryUsage => OverlayMetricGroup.System,
            OverlayMetricItem.BgiMemoryUsage or OverlayMetricItem.BgiCpuUsage => OverlayMetricGroup.Bgi,
            _ => OverlayMetricGroup.Recognition
        };
    }

    /// <summary>
    /// Groups the labels displayed in the indicator bar.
    /// </summary>
    public static string GetGroupName(OverlayMetricGroup group)
    {
        return group switch
        {
            OverlayMetricGroup.Game => "game",
            OverlayMetricGroup.Recognition => "identify",
            OverlayMetricGroup.System => "system",
            OverlayMetricGroup.Bgi => "BGI",
            _ => group.ToString()
        };
    }

    /// <summary>
    /// The short name of the indicator displayed in the masked indicator column; the grouping label has explained the attribution, and only the parts required to distinguish the indicators within the group are retained here.
    /// </summary>
    public static string GetOverlayName(OverlayMetricItem item)
    {
        return item switch
        {
            OverlayMetricItem.GameFps => "Frame rate",
            OverlayMetricItem.ProcessingCost => "deal with",
            OverlayMetricItem.CaptureCost => "screenshot",
            OverlayMetricItem.SkippedTicks => "jump over",
            OverlayMetricItem.CpuUsage or OverlayMetricItem.BgiCpuUsage => "CPU",
            OverlayMetricItem.GpuUsage => "GPU",
            OverlayMetricItem.MemoryUsage or OverlayMetricItem.BgiMemoryUsage => "Memory",
            _ => GetDisplayName(item)
        };
    }

    public static string GetToolTipText(OverlayMetricItem item)
    {
        return item switch
        {
            OverlayMetricItem.GameFps => "The game's current rendering frame rate.",
            OverlayMetricItem.ProcessingCost => "The total time taken for each round of screenshots, identification and trigger processing in BetterGI.",
            OverlayMetricItem.CaptureCost => "The time taken to obtain the game screen for a single time.",
            OverlayMetricItem.SkippedTicks => "The number of schedules skipped in the last 1 second because the previous round was not completed.",
            OverlayMetricItem.CpuUsage => "The total CPU usage is automatically hidden when it cannot be read.",
            OverlayMetricItem.GpuUsage => "The overall usage of the graphics card currently used by Genshin Impact, calculated based on the busiest GPU engine; automatically hidden when unavailable.",
            OverlayMetricItem.MemoryUsage => "System memory usage, automatically hidden when it cannot be read.",
            OverlayMetricItem.BgiMemoryUsage => "The BetterGI process's own dedicated working set, consistent with the Task Manager Memory column (excluding the WebView2 child process).",
            OverlayMetricItem.BgiCpuUsage => "The CPU usage occupied by the BetterGI process itself.",
            _ => string.Empty
        };
    }
}
