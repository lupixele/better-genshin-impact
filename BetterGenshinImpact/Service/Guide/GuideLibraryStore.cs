using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// The collection, viewing history and last page of the floating window.
/// Saved under User/GuideWindow: Collections are only written when additions, deletions and modifications are made, and viewing records are written at a reduced rate (see section 10.2 of the design document).
/// All members can be called from any thread
/// </summary>
public sealed class GuideLibraryStore
{
    /// <summary>
    /// Viewing record upper limit, when exceeded, the ones that have not been updated for the longest time will be eliminated.
    /// </summary>
    private const int MaxHistory = 200;

    /// <summary>
    /// Viewing positions less than this number of seconds are not recorded
    /// </summary>
    private const double MinRecordPosition = 10;

    /// <summary>
    /// Less than this number of seconds until the end is considered finished
    /// </summary>
    private const double FinishedTailSeconds = 15;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<GuideLibraryStore> _logger;

    /// <summary>
    /// Protect all data
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// Serialized file writing
    /// </summary>
    private readonly object _saveLock = new();

    /// <summary>
    /// Collection file path
    /// </summary>
    private readonly string _favoritesPath;

    /// <summary>
    /// View record file path
    /// </summary>
    private readonly string _historyPath;

    /// <summary>
    /// Favorites, most recently added first
    /// </summary>
    private readonly List<GuideFavorite> _favorites;

    /// <summary>
    /// Viewing history, most recently updated first
    /// </summary>
    private readonly List<GuideWatchRecord> _history;

    /// <summary>
    /// Last opened page
    /// </summary>
    private string? _lastUrl;

    /// <summary>
    /// There are unwritten changes to the watch history
    /// </summary>
    private bool _historyDirty;

    /// <summary>
    /// When collection or viewing records change (may be triggered in any thread), the interface refreshes the list accordingly.
    /// </summary>
    public event EventHandler? Changed;

    /// <param name="logger">Log</param>
    public GuideLibraryStore(ILogger<GuideLibraryStore> logger)
    {
        _logger = logger;
        var directory = Global.Absolute(Path.Combine("User", "GuideWindow"));
        _favoritesPath = Path.Combine(directory, "favorites.json");
        _historyPath = Path.Combine(directory, "history.json");
        _favorites = Load<GuideFavoritesFile>(_favoritesPath)?.Items ?? [];
        var history = Load<GuideHistoryFile>(_historyPath);
        _history = history?.Items ?? [];
        _lastUrl = history?.LastUrl;
    }

    /// <summary>
    /// The last page opened, or null if there is none
    /// </summary>
    public string? LastUrl
    {
        get
        {
            lock (_lock)
            {
                return _lastUrl;
            }
        }
    }

    /// <summary>
    /// Record the last page opened; only update the memory and write it together with the viewing history
    /// </summary>
    public void SetLastUrl(string url)
    {
        lock (_lock)
        {
            if (string.Equals(_lastUrl, url, StringComparison.Ordinal))
            {
                return;
            }

            _lastUrl = url;
            _historyDirty = true;
        }
    }

    /// <summary>
    /// Snapshot of favorites list, most recently opened or added first
    /// </summary>
    public IReadOnlyList<GuideFavorite> GetFavorites()
    {
        lock (_lock)
        {
            return _favorites
                .OrderByDescending(item => item.LastOpenedAt ?? item.AddedAt)
                .Select(item => new GuideFavorite
                {
                    Id = item.Id, VideoKey = item.VideoKey, Title = item.Title, Url = item.Url,
                    AddedAt = item.AddedAt, LastOpenedAt = item.LastOpenedAt,
                })
                .ToList();
        }
    }

    /// <summary>
    /// View record snapshots, most recent first
    /// </summary>
    public IReadOnlyList<GuideWatchRecord> GetHistory()
    {
        lock (_lock)
        {
            return _history.Select(item => item.Clone()).ToList();
        }
    }

    /// <summary>
    /// Collection quantity
    /// </summary>
    public int FavoriteCount
    {
        get
        {
            lock (_lock)
            {
                return _favorites.Count;
            }
        }
    }

    /// <summary>
    /// Number of viewing records
    /// </summary>
    public int HistoryCount
    {
        get
        {
            lock (_lock)
            {
                return _history.Count;
            }
        }
    }

    /// <summary>
    /// Whether the video has been collected
    /// </summary>
    public bool IsFavorite(string? videoKey)
    {
        if (string.IsNullOrEmpty(videoKey))
        {
            return false;
        }

        lock (_lock)
        {
            return _favorites.Any(item => item.VideoKey == videoKey);
        }
    }

    /// <summary>
    /// Collect or cancel collection, write immediately in the background
    /// </summary>
    /// <returns>Whether it is in the collection status after the operation</returns>
    public bool ToggleFavorite(string videoKey, string title, string url)
    {
        bool favorite;
        lock (_lock)
        {
            var index = _favorites.FindIndex(item => item.VideoKey == videoKey);
            if (index >= 0)
            {
                _favorites.RemoveAt(index);
                favorite = false;
            }
            else
            {
                _favorites.Insert(0, new GuideFavorite
                {
                    VideoKey = videoKey,
                    Title = string.IsNullOrWhiteSpace(title) ? url : title.Trim(),
                    Url = url,
                });
                favorite = true;
            }
        }

        SaveFavoritesInBackground();
        return favorite;
    }

    /// <summary>
    /// Rename collection
    /// </summary>
    public void RenameFavorite(string id, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        lock (_lock)
        {
            var item = _favorites.FirstOrDefault(favorite => favorite.Id == id);
            if (item is null || item.Title == title.Trim())
            {
                return;
            }

            item.Title = title.Trim();
        }

        SaveFavoritesInBackground();
    }

    /// <summary>
    /// Delete favorite
    /// </summary>
    public void RemoveFavorite(string id)
    {
        lock (_lock)
        {
            if (_favorites.RemoveAll(favorite => favorite.Id == id) == 0)
            {
                return;
            }
        }

        SaveFavoritesInBackground();
    }

    /// <summary>
    /// Record the last time the collection was opened for sorting
    /// </summary>
    public void MarkFavoriteOpened(string id)
    {
        lock (_lock)
        {
            var item = _favorites.FirstOrDefault(favorite => favorite.Id == id);
            if (item is null)
            {
                return;
            }

            item.LastOpenedAt = DateTimeOffset.Now;
        }

        SaveFavoritesInBackground();
    }

    /// <summary>
    /// Find the video record and return a copy; return null if none
    /// </summary>
    public GuideWatchRecord? FindRecord(string? videoKey)
    {
        if (string.IsNullOrEmpty(videoKey))
        {
            return null;
        }

        lock (_lock)
        {
            return _history.FirstOrDefault(item => item.VideoKey == videoKey)?.Clone();
        }
    }

    /// <summary>
    /// Update viewing progress: if the position is too far forward, it will not be recorded; if it is near the end, it will be recorded as finished. Only update memory, written by <see cref="FlushInBackground"/>
    /// </summary>
    /// <param name="videoKey">Video Logo</param>
    /// <param name="title">Title</param>
    /// <param name="url">Website</param>
    /// <param name="position">Current location (seconds) </param>
    /// <param name="duration">Duration (seconds) </param>
    /// <param name="playbackRate">X speed (excluding temporary acceleration) </param>
    /// <param name="ended">Has the playback ended</param>
    public void UpdateProgress(string videoKey, string title, string url, double position, double duration,
        double playbackRate, bool ended = false)
    {
        if (string.IsNullOrEmpty(videoKey) || double.IsNaN(position))
        {
            return;
        }

        var finished = ended || duration > 0 && duration - position < FinishedTailSeconds;
        lock (_lock)
        {
            var index = _history.FindIndex(item => item.VideoKey == videoKey);
            var record = index >= 0 ? _history[index] : null;
            if (record is null && (position < MinRecordPosition || finished))
            {
                return;
            }

            if (record is null)
            {
                record = new GuideWatchRecord { VideoKey = videoKey };
            }
            else
            {
                _history.RemoveAt(index);
            }

            record.Title = string.IsNullOrWhiteSpace(title) ? record.Title : title.Trim();
            record.Url = url;
            record.Duration = duration > 0 ? duration : record.Duration;
            record.Finished = finished;
            record.Position = finished ? 0 : Math.Max(0, position);
            record.PlaybackRate = playbackRate > 0 ? playbackRate : 1;
            record.UpdatedAt = DateTimeOffset.Now;
            _history.Insert(0, record);
            if (_history.Count > MaxHistory)
            {
                _history.RemoveRange(MaxHistory, _history.Count - MaxHistory);
            }

            _historyDirty = true;
        }
    }

    /// <summary>
    /// Delete a viewing history
    /// </summary>
    public void RemoveRecord(string videoKey)
    {
        lock (_lock)
        {
            if (_history.RemoveAll(item => item.VideoKey == videoKey) == 0)
            {
                return;
            }

            _historyDirty = true;
        }

        FlushInBackground();
    }

    /// <summary>
    /// Clear viewing history
    /// </summary>
    public void ClearHistory()
    {
        lock (_lock)
        {
            if (_history.Count == 0)
            {
                return;
            }

            _history.Clear();
            _historyDirty = true;
        }

        FlushInBackground();
    }

    /// <summary>
    /// Write unsaved viewing history in thread pool
    /// </summary>
    public void FlushInBackground()
    {
        _ = Task.Run(Flush);
    }

    /// <summary>
    /// Write unsaved viewing history (synchronized), called when exiting
    /// </summary>
    public void Flush()
    {
        bool saved;
        // Snapshot taking and writing are completed within the same write lock. During concurrent saving, the updated snapshot is always written.
        lock (_saveLock)
        {
            GuideHistoryFile file;
            lock (_lock)
            {
                if (!_historyDirty)
                {
                    return;
                }

                _historyDirty = false;
                file = new GuideHistoryFile { LastUrl = _lastUrl, Items = _history.Select(item => item.Clone()).ToList() };
            }

            saved = Save(_historyPath, file);
            if (!saved)
            {
                lock (_lock)
                {
                    _historyDirty = true;
                }
            }
        }

        if (saved)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Notify the interface and write collections in the thread pool
    /// </summary>
    private void SaveFavoritesInBackground()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        _ = Task.Run(() =>
        {
            lock (_saveLock)
            {
                GuideFavoritesFile file;
                lock (_lock)
                {
                    file = new GuideFavoritesFile
                    {
                        Items = _favorites.Select(item => new GuideFavorite
                        {
                            Id = item.Id, VideoKey = item.VideoKey, Title = item.Title, Url = item.Url,
                            AddedAt = item.AddedAt, LastOpenedAt = item.LastOpenedAt,
                        }).ToList(),
                    };
                }

                Save(_favoritesPath, file);
            }
        });
    }

    /// <summary>
    /// Atomic writing to JSON, logging on failure. The caller holds the write lock
    /// </summary>
    /// <returns>returns true</returns> when writing is successful
    private bool Save<T>(string path, T content)
    {
        try
        {
            AtomicFile.WriteAllText(path, JsonConvert.SerializeObject(content, Formatting.Indented));
            return true;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to save floating window data: {Path}", path);
            return false;
        }
    }

    /// <summary>
    /// Read JSON. When the file is damaged, the name will be changed to .invalid-time, and null will be returned. Use empty data and do not overwrite the original content.
    /// </summary>
    private T? Load<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to read floating window data, the original file has been retained: {Path}", path);
            try
            {
                File.Move(path, $"{path}.invalid-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
            }
            catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(moveError, "Failed to retain damaged floating window data file");
            }

            return null;
        }
    }
}
