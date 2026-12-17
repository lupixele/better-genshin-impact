using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Service.Model.OverlayMetric;

/// <summary>
/// The alarm level of the indicator value determines the color of the value on the mask.
/// </summary>
public enum OverlayMetricLevel
{
    /// <summary>Normal</summary>
    Normal,

    /// <summary>Need to pay attention</summary>
    Warning,

    /// <summary>Exception </summary>
    Critical
}

/// <summary>
/// Mask individual indicators in the indicator bar.
/// </summary>
/// <param name="Name">The short name </param> shown in the indicator bar
/// <param name="Value">Formatted numerical text</param>
/// Alarm level of <param name="Level"> value</param>
public sealed record OverlayMetricDisplayItem(string Name, string Value, OverlayMetricLevel Level = OverlayMetricLevel.Normal)
{
    public string DisplayText => $"{Name} {Value}";
}

/// <summary>
/// Mask a group of indicators in the indicator column, and separate the groups with separators.
/// </summary>
/// <param name="Name">Group name</param>
/// <param name="Items">Indicators within the group, arranged in order on the setting page</param>
/// <param name="HasSeparator"> Whether to display the separator line before the group (the first group is not displayed) </param>
public sealed record OverlayMetricDisplayGroup(string Name, IReadOnlyList<OverlayMetricDisplayItem> Items, bool HasSeparator);

public sealed record OverlayMetricsSnapshot(IReadOnlyList<OverlayMetricDisplayGroup> Groups)
{
    public static OverlayMetricsSnapshot Empty { get; } = new([]);

    public string CombinedText => string.Join("   ", Groups.SelectMany(group => group.Items).Select(item => item.DisplayText));
}
