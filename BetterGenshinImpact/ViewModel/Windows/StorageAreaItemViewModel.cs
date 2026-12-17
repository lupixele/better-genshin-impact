using System.IO;
using System.Linq;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.Storage;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// A row in the Storage Spaces window: a storage area's occupancy, description, and available operations
/// </summary>
public partial class StorageAreaItemViewModel : ObservableObject
{
    /// The storage area corresponding to <param name="area"> is </param>
    /// <param name="isPending">Whether it has been registered and waiting for the next startup cleanup</param>
    public StorageAreaItemViewModel(StorageArea area, bool isPending)
    {
        Area = area;
        _isPending = isPending;
        BusyReason = area.GetBusyReason?.Invoke();
        FolderPath = FindFolder(area);
    }

    /// <summary>
    /// Corresponding storage area
    /// </summary>
    public StorageArea Area { get; }

    /// <summary>
    /// display name
    /// </summary>
    public string DisplayName => Area.DisplayName;

    /// <summary>
    /// The reason why the area cannot be cleaned when the window is opened; null means it can be cleaned
    /// </summary>
    public string? BusyReason { get; }

    /// <summary>
    /// Explanatory text: first explain the content, and then explain the impact of cleaning; if cleaning cannot be done, directly state the reason
    /// </summary>
    public string DetailText => string.Join(" · ", new[] { Area.Description, BusyReason ?? Area.CleanupEffect }
        .Where(text => !string.IsNullOrWhiteSpace(text)));

    /// <summary>
    /// The directory opened by the "Open" button; null if there is no existing directory in the area
    /// </summary>
    public string? FolderPath { get; }

    /// <summary>
    /// Whether to display the "Open" button
    /// </summary>
    public bool CanOpenFolder => FolderPath != null;

    /// <summary>
    /// Whether to provide cleaning operations; only display the occupied area without displaying the cleanup button
    /// </summary>
    public bool IsCleanable => Area.Timing != StorageCleanupTiming.None;

    /// <summary>
    /// Clean button text; operations that will lose user data have an ellipsis, indicating that they will be confirmed first.
    /// </summary>
    public string CleanButtonText => Area.RequiresConfirmation ? "Clear…" : "clean up";

    /// <summary>
    /// Whether to participate in one-click cleanup
    /// </summary>
    public bool IsQuickCleanable => IsCleanable && Area.IncludedInQuickCleanup && !Area.RequiresConfirmation;

    /// <summary>
    /// Number of bytes occupied; null if statistics are not completed yet
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(CanClean))]
    private long? _sizeBytes;

    /// <summary>
    /// Is counting
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(IsWorking))]
    private bool _isMeasuring;

    /// <summary>
    /// Is it being cleaned up?
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClean), nameof(IsWorking))]
    private bool _isCleaning;

    /// <summary>
    /// Whether it has been registered and waiting for the next startup of cleaning
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(CanClean))]
    private bool _isPending;

    /// <summary>
    /// Whether it is the first row in the group, no dividing line is drawn above the first row
    /// </summary>
    [ObservableProperty]
    private bool _isFirst;

    /// <summary>
    /// Whether to display a progress ring
    /// </summary>
    public bool IsWorking => IsMeasuring || IsCleaning;

    /// <summary>
    /// Whether the clean button is available: there is content, it is currently cleanable, and there are no ongoing operations
    /// </summary>
    public bool CanClean => IsCleanable && BusyReason == null && !IsCleaning && !IsPending && SizeBytes > 0;

    /// <summary>
    /// occupy text
    /// </summary>
    public string SizeText
    {
        get
        {
            if (SizeBytes is not { } bytes)
            {
                return IsMeasuring ? "Calculating…" : "—";
            }

            var text = ByteSizeFormatter.Format(bytes);
            return IsPending ? $"{text} · To be cleaned" : text;
        }
    }

    /// <summary>
    /// Find the first existing directory in the area; if there is only a file, get the directory where the file is located.
    /// </summary>
    private static string? FindFolder(StorageArea area)
    {
        foreach (var path in area.Paths)
        {
            if (Directory.Exists(path))
            {
                return path;
            }

            if (File.Exists(path))
            {
                return Path.GetDirectoryName(path);
            }
        }

        return null;
    }
}
