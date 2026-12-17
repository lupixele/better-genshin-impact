using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BetterGenshinImpact.GameTask.MapMask;

[Serializable]
public sealed class MapMaskDataSourceState
{
    /// <summary>
    /// The point label selected by the user under the current data source.
    /// </summary>
    public List<MapMaskSelectedLabelState> SelectedLabelItems { get; set; } = [];

    /// <summary>
    /// The unique identifier of the point hidden by the user under the current data source.
    /// </summary>
    public List<string> HiddenMapPointKeys { get; set; } = [];
}

[Serializable]
public sealed class MapMaskSelectedLabelState
{
    /// <summary>
    /// The main identifier of the label.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// All tag IDs contained in the tag merge item.
    /// </summary>
    public List<string> LabelIds { get; set; } = [];

    /// <summary>
    /// The category identifier to which the label belongs.
    /// </summary>
    public string ParentId { get; set; } = string.Empty;

    /// <summary>
    /// The label name displayed when restoring selected items offline.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Label icon address.
    /// </summary>
    public string IconUrl { get; set; } = string.Empty;

    /// <summary>
    /// The number of points provided by the data source is used for interface display.
    /// </summary>
    public int PointCount { get; set; }
}

/// <summary>
/// Local storage of map mask state.
/// Each point data source uses an independent JSON file to avoid overwriting each other when switching data sources.
/// </summary>
public static class MapMaskStateStorage
{
    /// <summary>
    /// Relative directory for all map mask state files.
    /// </summary>
    private const string StateDirectoryRelativePath = @"User/MapMask";

    /// <summary>
    /// Protect the memory cache and file reading and writing to ensure that there is only one status update operation at the same time.
    /// </summary>
    private static readonly object Locker = new();

    /// <summary>
    /// The read data source status cache, the key is consistent with the corresponding JSON file name.
    /// </summary>
    private static readonly Dictionary<string, MapMaskDataSourceState> StateByDataSource = new(StringComparer.Ordinal);

    /// <summary>
    /// Read the map mask status of the specified data source.
    /// </summary>
    /// <param name="dataSourceKey">Data source identifier and determines the status file name. </param>
    /// <returns>State copy; caller modifications to the copy will not directly affect the cache. </returns>
    public static MapMaskDataSourceState Read(string dataSourceKey)
    {
        lock (Locker)
        {
            if (!StateByDataSource.TryGetValue(dataSourceKey, out var state))
            {
                // The disk is read only when the data source is accessed for the first time, and subsequent read operations directly use the memory cache.
                state = ReadFromFile(dataSourceKey);
                StateByDataSource[dataSourceKey] = state;
            }

            // This prevents the caller from bypassing the Update modification cache, causing modifications not to be persisted to the file.
            return Clone(state);
        }
    }

    /// <summary>
    /// Atomically updates and saves the map mask state of the specified data source.
    /// </summary>
    /// <param name="dataSourceKey">Data source identifier and determines the status file name. </param>
    /// <param name="update">The update operation performed on the cache state. </param>
    public static void Update(string dataSourceKey, Action<MapMaskDataSourceState> update)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (Locker)
        {
            if (!StateByDataSource.TryGetValue(dataSourceKey, out var state))
            {
                // It also needs to be loaded before writing to prevent overwriting the existing data in another field when only one of the fields is updated.
                state = ReadFromFile(dataSourceKey);
                StateByDataSource[dataSourceKey] = state;
            }

            update(state);
            // Converg nulls and duplicates deserialized or written by the caller into a state that is safe to persist.
            Normalize(state);
            WriteToFile(dataSourceKey, state);
        }
    }

    /// <summary>
    /// Read status from the JSON file of the specified data source; returns an empty status if the file does not exist or the read fails.
    /// </summary>
    private static MapMaskDataSourceState ReadFromFile(string dataSourceKey)
    {
        try
        {
            var filePath = GetFilePath(dataSourceKey);
            if (!File.Exists(filePath))
            {
                return new MapMaskDataSourceState();
            }

            var json = File.ReadAllText(filePath);
            // Uniformly use the JSON options of project configuration and be compatible with existing serialization naming strategies.
            return Normalize(JsonSerializer.Deserialize<MapMaskDataSourceState>(json, ConfigService.JsonOptions));
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);
            return new MapMaskDataSourceState();
        }
    }

    /// <summary>
    /// Normalize state so that subsequent UI restoration and serialization do not need to deal with empty collections, empty fields, or duplicate hidden items.
    /// </summary>
    private static MapMaskDataSourceState Normalize(MapMaskDataSourceState? state)
    {
        state ??= new MapMaskDataSourceState();
        state.SelectedLabelItems ??= [];
        state.HiddenMapPointKeys ??= [];
        state.SelectedLabelItems = state.SelectedLabelItems.Where(x => x != null).ToList();
        state.HiddenMapPointKeys = state.HiddenMapPointKeys
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var item in state.SelectedLabelItems)
        {
            item.Id ??= string.Empty;
            item.LabelIds ??= [];
            item.ParentId ??= string.Empty;
            item.Name ??= string.Empty;
            item.IconUrl ??= string.Empty;
        }

        return state;
    }

    /// <summary>
    /// Create a deep copy of the state to isolate the storage cache from the data held by the caller.
    /// </summary>
    private static MapMaskDataSourceState Clone(MapMaskDataSourceState state)
    {
        return new MapMaskDataSourceState
        {
            SelectedLabelItems = state.SelectedLabelItems.Select(x => new MapMaskSelectedLabelState
            {
                Id = x.Id,
                LabelIds = x.LabelIds.ToList(),
                ParentId = x.ParentId,
                Name = x.Name,
                IconUrl = x.IconUrl,
                PointCount = x.PointCount
            }).ToList(),
            HiddenMapPointKeys = state.HiddenMapPointKeys.ToList()
        };
    }

    /// <summary>
    /// Writes the specified data source status to its standalone JSON file.
    /// </summary>
    private static void WriteToFile(string dataSourceKey, MapMaskDataSourceState state)
    {
        try
        {
            var filePath = GetFilePath(dataSourceKey);
            var directoryPath = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directoryPath) && !Directory.Exists(directoryPath))
            {
                // The User/MapMask directory is created on first save.
                Directory.CreateDirectory(directoryPath);
            }

            File.WriteAllText(filePath, JsonSerializer.Serialize(state, ConfigService.JsonOptions));
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);
        }
    }

    /// <summary>
    /// Generate the absolute path of the state file based on the data source identifier and prevent illegal file names from being written outside the directory.
    /// </summary>
    private static string GetFilePath(string dataSourceKey)
    {
        if (string.IsNullOrWhiteSpace(dataSourceKey) || dataSourceKey.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("The data source ID cannot be used as a file name.", nameof(dataSourceKey));
        }

        return Global.Absolute(Path.Combine(StateDirectoryRelativePath, $"{dataSourceKey}.json"));
    }
}
