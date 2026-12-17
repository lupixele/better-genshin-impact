using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// Storage space window: displays the occupancy of each storage area by group, and provides item-by-item cleaning and one-click cleaning
/// </summary>
public partial class StorageManagementViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Groups not included in the "Occupancy overview": User data are not managed by the program
    /// </summary>
    private static readonly StorageGroup[] ExcludedFromOverview = [StorageGroup.UserData];

    /// <summary>
    /// Statistics and cleaning of storage areas
    /// </summary>
    private readonly IStorageService _storageService;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<StorageManagementViewModel> _logger;

    /// <summary>
    /// Cancel statistics in progress; cancel when recalculating or closing window
    /// </summary>
    private CancellationTokenSource _measureCts = new();

    public StorageManagementViewModel(IStorageService storageService, IConfigService configService,
        ILogger<StorageManagementViewModel> logger)
    {
        _storageService = storageService;
        _logger = logger;
        StorageConfig = configService.Get().StorageConfig;

        // When the configuration contains values ​​other than options (the configuration file has been manually modified), the list is added to prevent the drop-down box from being empty.
        var limit = StorageConfig.FileCacheLimitMb;
        CacheLimitOptions = CacheLimitPresets.Any(option => option.Key == limit)
            ? CacheLimitPresets
            : [.. CacheLimitPresets, new KeyValuePair<int, string>(limit, ByteSizeFormatter.Format(limit * 1024L * 1024))];
    }

    /// <summary>
    /// Default option for file cache limit (MB)
    /// </summary>
    private static readonly IReadOnlyList<KeyValuePair<int, string>> CacheLimitPresets =
    [
        new(256, "256 MB"),
        new(512, "512 MB"),
        new(1024, "1 GB"),
        new(2048, "2 GB"),
        new(5120, "5 GB"),
    ];

    /// <summary>
    /// Storage space settings, the drop-down box is directly bound to the file cache limit, and is automatically saved after modification.
    /// </summary>
    public StorageConfig StorageConfig { get; }

    /// <summary>
    /// File cache limit drop-down option
    /// </summary>
    public IReadOnlyList<KeyValuePair<int, string>> CacheLimitOptions { get; }

    /// <summary>
    /// Request to close window
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Directory of program-generated data
    /// </summary>
    public string DataDirectory => AppPaths.Root;

    /// <summary>
    /// grouped list
    /// </summary>
    public ObservableCollection<StorageGroupViewModel> Groups { get; } = [];

    /// <summary>
    /// Occupy the segments of the scale bar
    /// </summary>
    public ObservableCollection<StorageOverviewSegment> OverviewSegments { get; } = [];

    /// <summary>
    /// Total size occupied by overview
    /// </summary>
    [ObservableProperty]
    private string _totalSizeText = "Calculating…";

    /// <summary>
    /// Instructions for one-click cleaning
    /// </summary>
    [ObservableProperty]
    private string _quickCleanupText = "Counting content that can be cleaned...";

    /// <summary>
    /// Is counting
    /// </summary>
    [ObservableProperty]
    private bool _isMeasuring;

    /// <summary>
    /// The number of bytes that can be released with one click
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickCleanupCommand))]
    private long _quickCleanupBytes;

    /// <summary>
    /// All rows
    /// </summary>
    private IEnumerable<StorageAreaItemViewModel> AllItems => Groups.SelectMany(group => group.Items);

    /// <summary>
    /// Reread the storage area and count the occupancy. Executed when the window loads and when "Recalculate" is clicked
    /// </summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        await _measureCts.CancelAsync();
        _measureCts.Dispose();
        _measureCts = new CancellationTokenSource();
        var ct = _measureCts.Token;

        BuildGroups();
        IsMeasuring = true;
        TotalSizeText = "Calculating…";
        try
        {
            // Each row is counted in parallel, and one row is displayed after each row is completed.
            await Task.WhenAll(AllItems.Select(item => MeasureAsync(item, ct)));
        }
        catch (OperationCanceledException)
        {
            return;
        }

        IsMeasuring = false;
        foreach (var group in Groups)
        {
            group.SortBySize();
        }

        UpdateOverview();
    }

    /// <summary>
    /// Clear a row. Confirm the areas where user data will be lost first
    /// </summary>
    [RelayCommand]
    private async Task CleanupAsync(StorageAreaItemViewModel? item)
    {
        if (item is not { CanClean: true })
        {
            return;
        }

        if (item.Area.RequiresConfirmation)
        {
            var confirm = await ThemedMessageBox.WarningAsync(
                $"Are you sure you want to clear '{item.DisplayName}' ({item.SizeText})? \n{item.Area.CleanupEffect}",
                "clear confirmation", MessageBoxButton.OKCancel);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }
        }

        var result = await CleanupItemAsync(item);
        if (result != null)
        {
            Toast.Success(Describe(result));
        }

        UpdateOverview();
    }

    /// <summary>
    /// One-click cleaning: List the contents to be cleaned and confirm them in order.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanQuickCleanup))]
    private async Task QuickCleanupAsync()
    {
        var items = AllItems.Where(item => item.IsQuickCleanable && item.CanClean).ToList();
        if (items.Count == 0)
        {
            return;
        }

        var list = string.Join("\n", items.Select(item => $"· {item.DisplayName}（{item.SizeText}）"));
        var confirm = await ThemedMessageBox.QuestionAsync(
            $"The following content will be cleaned up, about {ByteSizeFormatter.Format(QuickCleanupBytes)} in total: \n{list}\n\nScripts, configurations, screenshots and login status will not be deleted.",
            "One-click cleanup", MessageBoxButton.OKCancel);
        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        var total = StorageCleanupResult.Empty;
        foreach (var item in items)
        {
            total = total.Add(await CleanupItemAsync(item) ?? StorageCleanupResult.Empty);
        }

        Toast.Success(Describe(total));
        UpdateOverview();
    }

    /// <summary>
    /// Is one-click cleaning available?
    /// </summary>
    private bool CanQuickCleanup() => QuickCleanupBytes > 0;

    /// <summary>
    /// Open the directory where the area is located
    /// </summary>
    [RelayCommand]
    private void OpenFolder(StorageAreaItemViewModel? item)
    {
        if (item?.FolderPath is { } folder)
        {
            OpenInExplorer(folder);
        }
    }

    /// <summary>
    /// Open data directory
    /// </summary>
    [RelayCommand]
    private void OpenDataFolder()
    {
        Directory.CreateDirectory(DataDirectory);
        OpenInExplorer(DataDirectory);
    }

    /// <summary>
    /// close window
    /// </summary>
    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Cancel ongoing statistics when closing window
    /// </summary>
    public void Dispose()
    {
        _measureCts.Cancel();
        _measureCts.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Rebuild list in grouped fixed order
    /// </summary>
    private void BuildGroups()
    {
        Groups.Clear();
        foreach (var areas in _storageService.GetAreas().GroupBy(area => area.Group).OrderBy(group => group.Key))
        {
            var group = StorageGroupViewModel.Create(areas.Key);
            foreach (var area in areas)
            {
                group.Items.Add(new StorageAreaItemViewModel(area, _storageService.IsCleanupPending(area))
                {
                    IsFirst = group.Items.Count == 0,
                });
            }

            Groups.Add(group);
        }
    }

    /// <summary>
    /// Count the occupancy of a row; if the statistics fails, it will be displayed as unknown
    /// </summary>
    private async Task MeasureAsync(StorageAreaItemViewModel item, CancellationToken ct)
    {
        item.IsMeasuring = true;
        try
        {
            item.SizeBytes = await _storageService.MeasureAsync(item.Area, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Statistics storage area {Area} failed", item.Area.Id);
        }
        finally
        {
            item.IsMeasuring = false;
        }
    }

    /// <summary>
    /// Clean a row and re-count; if cleaning cannot be performed or cleaning fails, the reason is prompted and null is returned.
    /// </summary>
    private async Task<StorageCleanupResult?> CleanupItemAsync(StorageAreaItemViewModel item)
    {
        item.IsCleaning = true;
        try
        {
            var result = await _storageService.CleanupAsync(item.Area, CancellationToken.None);
            if (result.Deferred)
            {
                item.IsPending = true;
            }
            else
            {
                item.SizeBytes = await _storageService.MeasureAsync(item.Area, CancellationToken.None);
            }

            return result;
        }
        catch (InvalidOperationException e)
        {
            Toast.Warning(e.Message);
            return null;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Cleaning storage area {Area} failed", item.Area.Id);
            Toast.Error($"Cleanup '{item.DisplayName}' failed: {e.Message}");
            return null;
        }
        finally
        {
            item.IsCleaning = false;
        }
    }

    /// <summary>
    /// Updated occupancy overview and one-click cleanup instructions
    /// </summary>
    private void UpdateOverview()
    {
        var overviewGroups = Groups.Where(group => !ExcludedFromOverview.Contains(group.Group)).ToList();
        TotalSizeText = $"Total {ByteSizeFormatter.Format(overviewGroups.Sum(group => group.SizeBytes))}";

        OverviewSegments.Clear();
        foreach (var group in overviewGroups.Where(group => group.SizeBytes > 0))
        {
            OverviewSegments.Add(StorageOverviewSegment.From(group));
        }

        QuickCleanupBytes = AllItems.Where(item => item.IsQuickCleanable && item.CanClean).Sum(item => item.SizeBytes ?? 0);
        QuickCleanupText = QuickCleanupBytes > 0
            ? $"Safe to clean {ByteSizeFormatter.Format(QuickCleanupBytes)} without deleting scripts, configurations, screenshots, and login status"
            : "Nothing safe to clean";
    }

    /// <summary>
    /// Describe the cleaning results in one sentence
    /// </summary>
    private static string Describe(StorageCleanupResult result)
    {
        var text = result.FreedBytes > 0 || !result.Deferred
            ? $"Released {ByteSizeFormatter.Format(result.FreedBytes)}"
            : "";
        if (result.Deferred)
        {
            text += text.Length > 0 ? ", some content will be cleaned up at next startup" : "Will clean up on next boot";
        }

        if (result.SkippedFiles > 0)
        {
            text += $", {result.SkippedFiles} files in use, skipped";
        }

        return text;
    }

    /// <summary>
    /// Open directory in explorer
    /// </summary>
    private void OpenInExplorer(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to open directory: {Folder}", folder);
        }
    }
}
