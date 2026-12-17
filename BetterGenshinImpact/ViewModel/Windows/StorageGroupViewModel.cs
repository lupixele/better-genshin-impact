using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// A group in the storage window, such as "Cache" "Download"
/// </summary>
public sealed class StorageGroupViewModel
{
    /// <param name="group">Group</param>
    /// <param name="name">Group name</param>
    /// <param name="description">Group description</param>
    /// <param name="color">Scale bar color</param>
    private StorageGroupViewModel(StorageGroup group, string name, string description, string color)
    {
        Group = group;
        Name = name;
        Description = description;
        Color = color;
    }

    /// <summary>
    /// Group
    /// </summary>
    public StorageGroup Group { get; }

    /// <summary>
    /// Group name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Group description, tell users what will happen after this group of content is cleaned
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Color of grouping in occupancy bar (#RRGGBB)
    /// </summary>
    public string Color { get; }

    /// <summary>
    /// area within group
    /// </summary>
    public ObservableCollection<StorageAreaItemViewModel> Items { get; } = [];

    /// <summary>
    /// The total occupancy statistics of the group
    /// </summary>
    public long SizeBytes => Items.Sum(item => item.SizeBytes ?? 0);

    /// <summary>
    /// Sort by occupancy from largest to smallest and update the separator line
    /// </summary>
    public void SortBySize()
    {
        var sorted = Items.OrderByDescending(item => item.SizeBytes ?? 0).ToList();
        for (var index = 0; index < sorted.Count; index++)
        {
            var current = Items.IndexOf(sorted[index]);
            if (current != index)
            {
                Items.Move(current, index);
            }

            sorted[index].IsFirst = index == 0;
        }
    }

    /// <summary>
    /// Create groups; names, descriptions and colors are defined here
    /// </summary>
    public static StorageGroupViewModel Create(StorageGroup group) => group switch
    {
        StorageGroup.Cache => new(group, "cache", "After deletion, it will be re-downloaded or generated when needed.", "#4F7EDB"),
        StorageGroup.Download => new(group, "download", "Installation packages and incomplete downloads", "#E8A33D"),
        StorageGroup.WebData => new(group, "Web page data", "Data on the web pages within the software and the web version of Yuanshen", "#3BB273"),
        StorageGroup.Temp => new(group, "temporary files", "Generated while the program is running and automatically deleted when exiting", "#9B6BD6"),
        StorageGroup.Diagnostics => new(group, "Logging and Diagnostics", "Logs and screenshots for troubleshooting", "#8A8F98"),
        _ => new(group, "User data", "It will not be deleted by one-click cleanup", "#D9644A"),
    };
}

/// <summary>
/// Occupies a section of the scale bar
/// </summary>
/// <param name="Label">Legend text, such as “Cache 1.2 GB” </param>
/// <param name="Color">Color (#RRGGBB) </param>
/// <param name="Weight">occupies the number of bytes and determines the width ratio </param>
public sealed record StorageOverviewSegment(string Label, string Color, double Weight)
{
    /// <summary>
    /// Generate scale bar segments from groups
    /// </summary>
    public static StorageOverviewSegment From(StorageGroupViewModel group) =>
        new($"{group.Name} {ByteSizeFormatter.Format(group.SizeBytes)}", group.Color, group.SizeBytes);
}
