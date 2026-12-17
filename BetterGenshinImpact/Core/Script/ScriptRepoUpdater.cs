using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Core.Script.WebView;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Http;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Helpers.Win32;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Infrastructure.Temp;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.View.Windows;
using LibGit2Sharp;
using BetterGenshinImpact.Core.Script.Repositories;
using LibGit2Sharp.Handlers;
using Vanara.PInvoke;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Core.Script;

public partial class ScriptRepoUpdater : Singleton<ScriptRepoUpdater>
{
    /// <summary>
    /// Configure root. Singletons without a creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private readonly ILogger<ScriptRepoUpdater> _logger = App.GetLogger<ScriptRepoUpdater>();

    /// <summary>
    /// Program proxy is used to decide whether to use the proxy according to the network settings when pulling Git. The singleton is created without DI and obtained from the container.
    /// </summary>
    private static AppWebProxy? AppProxy => App.GetService<AppWebProxy>();

    /// <summary>
    /// Temporary file service, used for re-cloning when importing and decompressing the warehouse ZIP and changing the warehouse address. The singleton is created without DI and obtained from the container.
    /// </summary>
    private static ITempFileService TempFiles => App.GetService<ITempFileService>()
                                                 ?? throw new InvalidOperationException("The temporary file service has not been registered yet");

    /// <summary>
    /// Global mutex, serializes all write operations to the warehouse directory and user script directory,
    /// Prevent concurrency conflicts such as automatic updates, manual updates, ZIP imports, etc.
    /// </summary>
    private readonly SemaphoreSlim _repoWriteLock = new(1, 1);

    /// <summary>
    /// Indicates whether automatic background updates are in progress.
    /// Dialog can disable manual operation buttons and display progress prompts accordingly.
    /// </summary>
    private volatile bool _isAutoUpdating;
    public bool IsAutoUpdating => _isAutoUpdating;

    /// <summary>
    /// Automatically update status change events (start/end) in the background,
    /// Note: It may be triggered in a non-UI thread, and subscribers need to Dispatch themselves.
    /// </summary>
    public event EventHandler? AutoUpdateStateChanged;

    /// <summary>
    /// The maximum time to wait for the subscription script to automatically update before starting the task.
    /// Both git pull and cross-process lock waiting do not support cancellation. After the timeout, the current round of tasks will fail to avoid being stuck when unattended.
    /// </summary>
    private static readonly TimeSpan AutoUpdateWaitTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The most recently started subscription script is automatically updated.
    /// Automatic updates will first delete the user script directory and then check it out from the warehouse. Wait for it to end before starting the task to avoid reading a half-updated directory when executing the script.
    /// Start process writing and task thread reading, so use volatile; initially it is a completed Task, no need to check for null
    /// </summary>
    private volatile Task _autoUpdateTask = Task.CompletedTask;

    // Warehousing location
    public static readonly string ReposPath = Global.Absolute("Repos");

    /// <summary>
    /// The user file backup directory before the subscription script is updated. The backup belongs to user data: delete it after all restoration;
    /// Retain when updates are interrupted or fail to resume, and prompt the user on next startup
    /// </summary>
    public static readonly string ScriptUpdateBackupPath = Global.Absolute(Path.Combine("User", "Backup", "ScriptUpdate"));

    // // Central warehouse information address
    // public static readonly List<string> CenterRepoInfoUrls =
    // [
    //     "https://raw.githubusercontent.com/babalae/bettergi-scripts-list/refs/heads/main/repo.json",
    //     "https://r2-script.bettergi.com/github_mirror/repo.json",
    // ];

    // Central warehouse default folder name
    public static readonly string CenterRepoFolderName = "bettergi-scripts-list";

    /// <summary>
    /// The fixed directory of the official central warehouse. Switching the update channel will not change the location of the local copy.
    /// </summary>
    public static string CenterRepoPath
    {
        get
        {
            return Path.Combine(ReposPath, CenterRepoFolderName);
        }
    }

    public static readonly string CenterRepoPathOld = Path.Combine(ReposPath, "bettergi-scripts-list-main");

    public static readonly Dictionary<string, string> PathMapper = new Dictionary<string, string>
    {
        { "pathing", Global.Absolute("User\\AutoPathing") },
        { "js", Global.Absolute("User\\JsScript") },
        { "combat", Global.Absolute("User\\AutoFight") },
        { "tcg", Global.Absolute("User\\AutoGeniusInvokation") },
    };

    private WebpageWindow? _webWindow;

    // [Obsolete]
    // public void AutoUpdate()
    // {
    //     var scriptConfig = Config.ScriptConfig;
    //
    //     if (!Directory.Exists(ReposPath))
    //     {
    //         Directory.CreateDirectory(ReposPath);
    //     }
    //
    //     // Determine whether the update period has arrived
    //     if (DateTime.Now - scriptConfig.LastUpdateScriptRepoTime >=
    //         TimeSpan.FromDays(scriptConfig.AutoUpdateScriptRepoPeriod))
    //     {
    //         //Update warehouse
    //         Task.Run(async () =>
    //         {
    //             try
    //             {
    //                 var (repoPath, updated) = await UpdateCenterRepo();
    //                 Debug.WriteLine($"Script warehouse update completed, path: {repoPath}");
    //                 scriptConfig.LastUpdateScriptRepoTime = DateTime.Now;
    //                 if (updated)
    //                 {
    //                     scriptConfig.ScriptRepoHintDotVisible = true;
    //                 }
    //             }
    //             catch (Exception e)
    //             {
    //                 _logger.LogDebug(e, $"Script warehouse update failed: {e.Message}");
    //             }
    //         });
    //     }
    // }

    /// <summary>
    /// Start an automatic update of the subscription script in the thread pool and record it as an ongoing update. Normal startup and command line startup share this entry.
    /// Pass <see cref="WaitForAutoUpdateAsync"/> before task starts and wait for it to finish
    /// </summary>
    public void StartAutoUpdate()
    {
        // Use Task.Run to ensure that the entire process is executed in the thread pool and avoid WPF SynchronizationContext
        // Subsequent scheduling of await back to the UI thread causes a large number of IO/Git operations to block the interface
        _autoUpdateTask = Task.Run(async () =>
        {
            try
            {
                await AutoUpdateSubscribedScripts();
            }
            catch (Exception e)
            {
                // The update subject has caught the exception by itself. Here we cover the pre-steps such as subscription path migration to ensure that the recorded Task will not end in failure.
                _logger.LogWarning(e, "Auto-renew subscription script failed: {Message}", e.Message);
            }
        });
    }

    /// <summary>
    /// Wait for the automatic update of the ongoing subscription script to end; return immediately if there is no update in progress
    /// </summary>
    /// <param name="ct">Cancellation token of current task</param>
    /// <exception cref="TimeoutException">Waiting for more than <see cref="AutoUpdateWaitTimeout"/></exception>
    public async Task WaitForAutoUpdateAsync(CancellationToken ct)
    {
        var pending = _autoUpdateTask;
        if (pending.IsCompleted)
        {
            return;
        }

        _logger.LogInformation("Waiting for subscription script update to complete...");
        try
        {
            await pending.WaitAsync(AutoUpdateWaitTimeout, ct);
        }
        catch (TimeoutException)
        {
            // The update is still continuing in the background, and the next round of tasks will wait again.
            throw new TimeoutException($"Timeout waiting for subscription script update ({AutoUpdateWaitTimeout.TotalMinutes:0} minutes), this task will no longer be executed.");
        }

        _logger.LogInformation("The subscription script update is completed and the task continues.");
    }

    /// <summary>
    /// Automatically update subscribed scripts
    /// First pull the latest repository at startup, and then check whether the subscribed scripts have been updated.
    /// If there is, the latest version will be automatically checked out from the warehouse to the user directory.
    /// Similar to the "one-click update" function on the Web
    /// </summary>
    private async Task AutoUpdateSubscribedScripts()
    {
        // Migrate the subscription path in the old config.json to a separate file
        MigrateSubscribedPathsFromConfig();

        try
        {
            var scriptConfig = Config.ScriptConfig;

            // Check if automatic updates are enabled
            if (!scriptConfig.AutoUpdateSubscribedScripts)
            {
                _logger.LogDebug("Auto-renew subscription script disabled");
                return;
            }

            _isAutoUpdating = true;
            AutoUpdateStateChanged?.Invoke(this, EventArgs.Empty);

            await _repoWriteLock.WaitAsync();
            try
            {
                // Keep cross-process locks sharing the same directory with the warehouse version to avoid reading mixed sources during the update process; only lock the official warehouse directory.
                using var resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(CenterRepoPath);
                var subscribedPaths = GetSubscribedPathsForCurrentRepo();
                if (subscribedPaths.Count == 0)
                {
                    _logger.LogDebug("No scripts subscribed, auto-update skipped");
                    return;
                }

                var (successCount, failCount) = await UpdateAllSubscribedScriptsCore(scriptConfig);

                if (successCount > 0)
                {
                    _logger.LogInformation("Automatic renewal subscription script completed: {Success} successful, {Fail} failed", successCount, failCount);
                    UIDispatcherHelper.Invoke(() => Toast.Success($"{successCount} subscription scripts automatically updated"));
                }
            }
            finally
            {
                _repoWriteLock.Release();
            }
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Auto-renew subscription script failed");
        }
        finally
        {
            _isAutoUpdating = false;
            AutoUpdateStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Manually update subscribed scripts with one click (without checking the AutoUpdateSubscribedScripts configuration switch).
    /// Update all subscription scripts.
    /// </summary>
    public async Task ManualUpdateSubscribedScripts()
    {
        try
        {
            var scriptConfig = Config.ScriptConfig;

            var subscribedPaths = GetSubscribedPathsForCurrentRepo();
            if (subscribedPaths.Count == 0)
            {
                _logger.LogInformation("No scripts subscribed");
                UIDispatcherHelper.Invoke(() => Toast.Information("There is no subscribed script, please subscribe to the script in the warehouse first"));
                return;
            }

            await _repoWriteLock.WaitAsync();
            try
            {
                // Keep cross-process locks sharing the same directory with the warehouse version to avoid reading mixed sources during the update process; only lock the official warehouse directory.
                using var resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(CenterRepoPath);
                var (successCount, failCount) = await UpdateAllSubscribedScriptsCore(scriptConfig);
                _logger.LogInformation("One-click update subscription script completed: {Success} successful, {Fail} failed", successCount, failCount);
                UIDispatcherHelper.Invoke(() =>
                {
                    if (failCount == 0)
                        Toast.Success($"{successCount} subscription scripts updated");
                    else
                        Toast.Warning($"{successCount} subscription scripts updated, {failCount} failed");
                });
            }
            finally
            {
                _repoWriteLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "One-click update subscription script failed");
            UIDispatcherHelper.Invoke(() => Toast.Error($"The update subscription script failed. It is recommended to reset the warehouse and try again \n Reason: {ex.Message}"));
        }
    }

    /// <summary>
    /// Common core logic for automatic/manual updates of all subscription scripts.
    /// Update all subscription scripts without checking the hasUpdate flag.
    /// </summary>
    private async Task<(int successCount, int failCount)> UpdateAllSubscribedScriptsCore(ScriptConfig scriptConfig)
    {
        // Step 1: Pull the latest warehouse
        await UpdateCenterRepoSilently(scriptConfig);

        // Check if the warehouse exists
        if (!Directory.Exists(CenterRepoPath))
        {
            _logger.LogWarning("The warehouse folder does not exist, please update the warehouse first");
            UIDispatcherHelper.Invoke(() => Toast.Warning("The warehouse folder does not exist, please update the warehouse first"));
            return (0, 0);
        }

        // Reload subscription path
        var subscribedPaths = GetSubscribedPathsForCurrentRepo();
        if (subscribedPaths.Count == 0)
        {
            return (0, 0);
        }

        // Find warehouse path
        string repoPath;
        try
        {
            repoPath = FindCenterRepoPath();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to find central repository path");
            UIDispatcherHelper.Invoke(() => Toast.Warning("Failed to find the warehouse path, please update the warehouse first"));
            return (0, 0);
        }

        // Expand all subscription paths
        var expandedPaths = ExpandTopLevelPaths(subscribedPaths, repoPath);

        // Filter out paths that no longer exist in the warehouse (ghost subscriptions) to avoid checking out empty content after deleting user files
        var validPaths = FilterExistingPaths(expandedPaths, repoPath);

        // Clean up ghost items in subscription files: directly filter the original subscription path
        if (validPaths.Count < expandedPaths.Count)
        {
            var cleaned = FilterExistingPaths(subscribedPaths, repoPath);
            if (cleaned.Count < subscribedPaths.Count)
            {
                SetSubscribedPathsForCurrentRepo(cleaned);
            }
        }

        int successCount = 0;
        int failCount = 0;

        foreach (var path in validPaths)
        {
            try
            {
                // The subscription path comes from a subscription link or subscription file. Absolute paths and .. are rejected to prevent deletion or overwriting of files outside the script directory.
                if (!SafePath.IsSafeRelativePath(path))
                {
                    failCount++;
                    _logger.LogWarning("Skip unsafe subscription path: {Path}", path);
                    continue;
                }

                var (first, remainingPath) = GetFirstFolderAndRemainingPath(path);
                if (!PathMapper.TryGetValue(first, out var userPath))
                {
                    _logger.LogDebug("Unknown script path type: {Path}", path);
                    continue;
                }

                var destPath = Path.Combine(userPath, remainingPath);

                // Back up files that need to be saved (JS script only)
                ScriptFileBackup? backup = null;
                if (first == "js")
                {
                    backup = BackupScriptFiles(path, repoPath);
                }

                // Delete old files/directories
                if (Directory.Exists(destPath))
                {
                    DirectoryHelper.DeleteDirectoryWithReadOnlyCheck(destPath);
                }
                else if (File.Exists(destPath))
                {
                    File.Delete(destPath);
                }

                // Check out the latest files from the warehouse
                CheckoutPath(repoPath, path, destPath);

                // Icon handling (directories only)
                if (Directory.Exists(destPath))
                {
                    DealWithIconFolder(destPath);
                }

                // Restore backed up files
                if (backup != null)
                {
                    RestoreScriptFiles(backup, path, repoPath);
                }

                // Parse JS script dependencies
                if (first == "js")
                {
                    ResolveScriptDependencies(repoPath, destPath);
                }

                successCount++;
                _logger.LogInformation("Update script successful: {Path}", path);
            }
            catch (Exception ex)
            {
                failCount++;
                _logger.LogWarning(ex, "Update script failed: {Path}", path);
            }
        }

        if (successCount > 0)
        {
            UpdateSubscribedScriptPaths();
        }

        return (successCount, failCount);
    }

    /// <summary>
    /// Expand the bare top-level path into its subdirectories (such as "pathing" -> "pathing/xxx", "pathing/yyy"; "js" -> "js/aaa", "js/bbb").
    /// This can avoid accidentally deleting all user scripts when destPath is equal to the entire user directory during subsequent checkouts.
    /// Entries that are not PathMapper top-level keys or that already contain subpaths are left intact.
    /// </summary>
    private List<string> ExpandTopLevelPaths(List<string> paths, string repoPath)
    {
        var topLevelKeys = PathMapper.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var path in paths)
        {
            // Expand only if path happens to be a bare top-level key (e.g. "pathing", "js", "combat")
            if (!topLevelKeys.Contains(path))
            {
                result.Add(path);
                continue;
            }

            bool isGitRepo = IsGitRepository(repoPath);
            if (isGitRepo)
            {
                using var repo = new Repository(repoPath);
                var commit = repo.Head.Tip;
                if (commit != null)
                {
                    var repoTree = GetRepoSubdirectoryTree(repo);
                    var entry = repoTree[path];
                    if (entry?.TargetType == TreeEntryTargetType.Tree)
                    {
                        var subTree = (Tree)entry.Target;
                        foreach (var child in subTree)
                        {
                            if (child.TargetType == TreeEntryTargetType.Tree)
                            {
                                result.Add(path + "/" + child.Name);
                            }
                        }
                    }
                }
            }
            else
            {
                var dir = Path.Combine(repoPath, path);
                if (Directory.Exists(dir))
                {
                    foreach (var subDir in Directory.GetDirectories(dir, "*", SearchOption.TopDirectoryOnly))
                    {
                        result.Add(path + "/" + Path.GetFileName(subDir));
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Filter out paths that no longer exist in the warehouse to prevent ghost subscriptions from accidentally deleting user files.
    /// </summary>
    private List<string> FilterExistingPaths(List<string> paths, string repoPath)
    {
        bool isGitRepo = IsGitRepository(repoPath);

        if (isGitRepo)
        {
            using var repo = new Repository(repoPath);
            if (repo.Head.Tip == null) return paths;
            var repoTree = GetRepoSubdirectoryTree(repo);

            return paths.Where(path =>
            {
                var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                var currentTree = repoTree;
                foreach (var part in parts)
                {
                    var entry = currentTree[part];
                    if (entry == null) return false;
                    if (entry.TargetType == TreeEntryTargetType.Tree)
                        currentTree = (Tree)entry.Target;
                }
                return true;
            }).ToList();
        }
        else
        {
            return paths.Where(path =>
            {
                var fullPath = Path.Combine(repoPath, path);
                return Directory.Exists(fullPath) || File.Exists(fullPath);
            }).ToList();
        }
    }

    /// <summary>
    /// Silently update the central repository (used to synchronize the latest repository content before automatically updating the subscription script).
    /// NOTE: This method is designed to be called while _repoWriteLock is held,
    /// UpdateCenterRepoByGitCore is called internally instead of UpdateCenterRepoByGit wrapped with a lock to avoid deadlocks.
    /// </summary>
    private async Task UpdateCenterRepoSilently(ScriptConfig scriptConfig)
    {
        try
        {
            // Get warehouse URL
            var repoUrl = ResolveRepoUrl(scriptConfig);
            if (string.IsNullOrEmpty(repoUrl))
            {
                _logger.LogDebug("Unable to determine warehouse URL, skipping warehouse update");
                return;
            }

            _logger.LogInformation("Automatically update subscription script: Start silently updating the script repository...");

            var (_, updated) = await UpdateCenterRepoByGitCore(repoUrl, null);

            if (updated)
            {
                _logger.LogInformation("Automatically update subscription script: there is new content in the warehouse");
                scriptConfig.ScriptRepoHintDotVisible = true;
            }
            else
            {
                _logger.LogDebug("Automatically update subscription script: the warehouse is up to date");
            }

            scriptConfig.LastUpdateScriptRepoTime = DateTime.Now;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Silently updating the warehouse failed, and will continue to check for subscription updates based on the local warehouse.");
        }
    }

    /// <summary>
    /// Channel name to URL mapping
    /// </summary>
    public static readonly Dictionary<string, string> RepoChannels = new()
    {
        { "CNB", "https://cnb.cool/bettergi/bettergi-scripts-list" },
        // { "GitCode", "https://gitcode.com/huiyadanli/bettergi-scripts-list" }, // Due to 10MB limit, downloaded
        { "GitHub", "https://github.com/babalae/bettergi-scripts-list" },
    };

    /// <summary>
    /// Resolve warehouse URL based on channel name in user configuration
    /// </summary>
    private static string? ResolveRepoUrl(ScriptConfig scriptConfig)
    {
        var channelName = scriptConfig.SelectedChannelName;

        if (string.IsNullOrEmpty(channelName))
        {
            // Use CNB by default
            return RepoChannels["CNB"];
        }

        if (channelName == "Custom")
        {
            var customUrl = scriptConfig.CustomRepoUrl;
            if (!string.IsNullOrWhiteSpace(customUrl) && customUrl != "https://example.com/custom-repo")
            {
                return customUrl;
            }

            return null;
        }

        return RepoChannels.TryGetValue(channelName, out var url) ? url : RepoChannels["CNB"];
    }

    /// <summary>
    /// Extract folder names from repository URL (for separate storage by repository)
    /// First look for the persistent URL→folder name mapping. If there is no mapping, it will be deduced based on the URL structure.
    /// </summary>
    internal static string GetRepoFolderName(string? repoUrl)
    {
        if (string.IsNullOrEmpty(repoUrl))
            return CenterRepoFolderName;

        var trimmedUrl = repoUrl.TrimEnd('/');

        // Prioritize the search for saved mappings (folder names determined based on directory structure overlap)
        var mapping = LoadFolderMapping();
        if (mapping.TryGetValue(trimmedUrl, out var savedName) && !string.IsNullOrEmpty(savedName))
            return savedName;

        // No mapping, default name is deduced from URL
        return DeriveBaseFolderName(trimmedUrl);
    }

    /// <summary>
    /// Deducing the base folder name from the URL (using only the repository name, not the owner)
    /// </summary>
    private static string DeriveBaseFolderName(string trimmedUrl)
    {
        try
        {
            var uri = new Uri(trimmedUrl);

            var segments = uri.Segments
                .Select(s => s.TrimEnd('/'))
                .Where(s => !string.IsNullOrEmpty(s))
                .ToArray();

            if (segments.Length == 0)
                return CenterRepoFolderName;

            var repoName = segments.Last();

            // Remove the .git suffix
            if (repoName.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                repoName = repoName[..^4];

            return SanitizeFolderName(repoName);
        }
        catch
        {
            return CenterRepoFolderName;
        }
    }

    /// <summary>
    /// Purify folder names and remove illegal characters
    /// </summary>
    private static string SanitizeFolderName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrEmpty(sanitized) ? CenterRepoFolderName : sanitized;
    }

    /// <summary>
    /// Get the repo_updated.json path corresponding to the currently active warehouse (located inside the warehouse folder)
    /// </summary>
    public static string RepoUpdatedJsonPath => Path.Combine(CenterRepoPath, "repo_updated.json");

    /// <summary>
    /// Get the corresponding repo_updated.json path based on the warehouse folder name (located inside the warehouse folder)
    /// </summary>
    internal static string GetRepoUpdatedJsonPathForFolder(string repoFolderName)
    {
        return Path.Combine(ReposPath, repoFolderName, "repo_updated.json");
    }

    // URL → folder name mapping file path
    private static readonly string FolderMappingPath = Path.Combine(ReposPath, "repo_folder_mapping.json");

    /// <summary>
    /// Cached URL → folder name mapping to avoid reading the disk every time CenterRepoPath is accessed
    /// </summary>
    private static Dictionary<string, string>? _folderMappingCache;
    private static readonly object _cacheLock = new();

    /// <summary>
    /// Read the mapped file from the disk (no locking, the caller is responsible for locking)
    /// </summary>
    private static Dictionary<string, string>? ReadFolderMappingFromDisk()
    {
        try
        {
            if (File.Exists(FolderMappingPath))
            {
                var json = File.ReadAllText(FolderMappingPath);
                return Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ScriptRepoUpdater] Failed to read mapping file:{ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Load URL→folder name mapping (with memory cache, thread-safe)
    /// </summary>
    private static Dictionary<string, string> LoadFolderMapping()
    {
        lock (_cacheLock)
        {
            if (_folderMappingCache != null)
                return new Dictionary<string, string>(_folderMappingCache);

            _folderMappingCache = ReadFolderMappingFromDisk() ?? new();
            return new Dictionary<string, string>(_folderMappingCache);
        }
    }

    /// <summary>
    /// Save URL→folder name mapping (refresh memory cache at the same time, thread-safe)
    /// </summary>
    private static void SaveFolderMapping(string url, string folderName)
    {
        try
        {
            if (!Directory.Exists(ReposPath)) Directory.CreateDirectory(ReposPath);
            lock (_cacheLock)
            {
                var mapping = ReadFolderMappingFromDisk()
                    ?? (_folderMappingCache != null ? new Dictionary<string, string>(_folderMappingCache) : new());

                mapping[url.TrimEnd('/')] = folderName;
                // Write to the disk first, and then update the cache after success to ensure consistency.
                var jsonOut = Newtonsoft.Json.JsonConvert.SerializeObject(mapping, Newtonsoft.Json.Formatting.Indented);
                File.WriteAllText(FolderMappingPath, jsonOut);
                _folderMappingCache = mapping;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to save repository folder mapping: {ex.Message}");
        }
    }

    /// <summary>
    /// Generate unique folder names (use numeric suffixes _1, _2, ...)
    /// </summary>
    private static string GenerateUniqueFolderName(string baseName)
    {
        for (int i = 1; i < 100; i++)
        {
            var candidate = $"{baseName}_{i}";
            var candidatePath = Path.Combine(ReposPath, candidate);
            if (!Directory.Exists(candidatePath))
                return candidate;
        }
        // Extreme case: 100 folders with the same name are all occupied, use a larger number
        return $"{baseName}_{DateTime.Now.Ticks}";
    }

    /// <summary>
    /// Removes the entry for the specified URL from the map (thread-safe)
    /// </summary>
    private static void RemoveFolderMapping(string url)
    {
        try
        {
            lock (_cacheLock)
            {
                var mapping = ReadFolderMappingFromDisk();
                if (mapping == null) return;

                var trimmed = url.TrimEnd('/');
                if (!mapping.Remove(trimmed)) return;

                var jsonOut = Newtonsoft.Json.JsonConvert.SerializeObject(mapping, Newtonsoft.Json.Formatting.Indented);
                File.WriteAllText(FolderMappingPath, jsonOut);
                _folderMappingCache = mapping;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to remove warehouse mapping: {ex.Message}");
        }
    }

    /// <summary>
    /// Reset the currently active warehouse (with write lock and clear mapping entries)
    /// </summary>
    public async Task ResetCurrentRepoAsync()
    {
        await _repoWriteLock.WaitAsync();
        try
        {
            // Keep cross-process locks sharing the same directory with the warehouse version to avoid reading mixed sources during the update process; only lock the official warehouse directory.
            using var resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(CenterRepoPath);
            var config = Config.ScriptConfig;
            var repoUrl = ResolveRepoUrl(config);
            var repoPath = CenterRepoPath;
            ValidateManagedRepositoryDirectory(repoPath);

            if (Directory.Exists(repoPath))
            {
                DirectoryHelper.DeleteReadOnlyDirectory(repoPath);
            }

            // Cleanup URL → folder name mapping
            if (!string.IsNullOrEmpty(repoUrl))
            {
                RemoveFolderMapping(repoUrl);
            }
        }
        finally
        {
            _repoWriteLock.Release();
        }
    }

    public async Task<(string, bool)> UpdateCenterRepoByGit(string repoUrl, CheckoutProgressHandler? onCheckoutProgress)
    {
        await _repoWriteLock.WaitAsync();
        try
        {
            // Keep cross-process locks sharing the same directory with the warehouse version to avoid reading mixed sources during the update process; only lock the official warehouse directory.
            using var resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(CenterRepoPath);
            return await UpdateCenterRepoByGitCore(repoUrl, onCheckoutProgress);
        }
        finally
        {
            _repoWriteLock.Release();
        }
    }

    /// <summary>Retain the original URL mapping implementation and stage annotations; the official and Pulonia updates use clear fixed directory entries instead. </summary>
    private async Task<(string, bool)> UpdateMappedRepositoryByGitCore(string repoUrl, CheckoutProgressHandler? onCheckoutProgress)
    {
        if (string.IsNullOrEmpty(repoUrl))
        {
            throw new ArgumentException("Warehouse URL cannot be empty", nameof(repoUrl));
        }

        var repoPath = Path.Combine(ReposPath, GetRepoFolderName(repoUrl));
        var updated = false;

        // Backup related variables
        string? oldRepoJsonContent = null;

        await Task.Run(() =>
        {
            Repository? repo = null;
            try
            {
                GlobalSettings.SetOwnerValidation(false);
                if (!Directory.Exists(repoPath))
                {
                    // If the repository does not exist, perform a shallow clone operation
                    _logger.LogInformation($"Shallow clone repository: {repoUrl} to {repoPath}");

                    CloneRepository(repoUrl, repoPath, "release", onCheckoutProgress);
                    SaveFolderMapping(repoUrl.TrimEnd('/'), Path.GetFileName(repoPath));
                    updated = true;
                }
                else
                {
                    try
                    {
                        // Check whether repo.json exists and back it up if it exists.
                        var oldRepoJsonPath = Path.Combine(repoPath, "repo.json");
                        if (File.Exists(oldRepoJsonPath))
                        {
                            oldRepoJsonContent = File.ReadAllText(oldRepoJsonPath);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to back up repo.json, continue to update the warehouse");
                    }

                    // Check if it is a valid Git repository
                    if (!Repository.IsValid(repoPath))
                    {
                        Toast.Error($"Not a valid Git repository, will be re-cloned");
                        UIDispatcherHelper.Invoke(() => Toast.Error("Not a valid Git repository, will be re-cloned"));
                        CloneRepository(repoUrl, repoPath, "release", onCheckoutProgress);
                        updated = true;
                        return;
                    }

                    repo = new Repository(repoPath);

                    // Check if the remote URL needs to be updated
                    var origin = repo.Network.Remotes["origin"];
                    if (origin.Url != repoUrl)
                    {
                        // The remote URL has changed. After cloning to the temporary folder, the storage location is determined based on the overlap of the directory structure.
                        _logger.LogInformation($"Remote URL changed: from {origin.Url} to {repoUrl}");
                        repo?.Dispose();
                        repo = null;

                        // Clone to an exclusive temporary directory and delete the residue when the scope ends; Data/Temp and Repos are in the same program directory and can be moved directly
                        using var cloneTemp = TempFiles.CreateScope(TempCategories.ScriptRepository);
                        var tempPath = cloneTemp.GetPath("repo");
                        // Step 1: Clone to temporary folder
                        bool cloneSucceeded = false;
                        try
                        {
                            CloneRepository(repoUrl, tempPath, "release", onCheckoutProgress);
                            cloneSucceeded = true;
                        }
                        catch (Exception cloneEx)
                        {
                            _logger.LogError(cloneEx, "Cloning to the temporary folder failed and the original repository was retained.");
                            if (Directory.Exists(tempPath))
                                DirectoryHelper.DeleteReadOnlyDirectory(tempPath);
                        }

                        // Step 2: Determine storage location based on directory structure overlap
                        if (cloneSucceeded)
                        {
                            try
                            {
                                var newTempRepoJson = Directory.GetFiles(tempPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
                                var newContent = newTempRepoJson != null ? File.ReadAllText(newTempRepoJson) : null;

                                double overlapRatio = 0;
                                if (!string.IsNullOrEmpty(oldRepoJsonContent) && !string.IsNullOrEmpty(newContent))
                                {
                                    overlapRatio = CalculateRepoOverlapRatio(oldRepoJsonContent, newContent);
                                }

                                if (overlapRatio >= 0.5)
                                {
                                    // High degree of overlap in directory structure → Different images of the same warehouse, replacing the original folder
                                    _logger.LogInformation("If the directory structure overlap is {Ratio:P0}, it is determined to be the same warehouse image and the original folder is replaced.", overlapRatio);
                                    DirectoryHelper.DeleteReadOnlyDirectory(repoPath);
                                    Directory.Move(tempPath, repoPath);
                                    SaveFolderMapping(repoUrl.TrimEnd('/'), Path.GetFileName(repoPath));
                                }
                                else
                                {
                                    // Directory structure overlap is low → Different warehouses, create new folders
                                    var baseName = DeriveBaseFolderName(repoUrl.TrimEnd('/'));
                                    var uniqueName = GenerateUniqueFolderName(baseName);
                                    var newRepoPath = Path.Combine(ReposPath, uniqueName);
                                    _logger.LogInformation("The directory structure overlap is {Ratio:P0}, it is determined that they are different warehouses, and a new folder is created: {Folder}", overlapRatio, uniqueName);
                                    Directory.Move(tempPath, newRepoPath);
                                    repoPath = newRepoPath;
                                    SaveFolderMapping(repoUrl.TrimEnd('/'), uniqueName);
                                }
                            }
                            catch (Exception moveEx)
                            {
                                _logger.LogError(moveEx, "Failed to process the temporary folder. Clean the temporary directory and retain the original warehouse.");
                                if (Directory.Exists(tempPath))
                                    DirectoryHelper.DeleteReadOnlyDirectory(tempPath);
                                cloneSucceeded = false; // move fails and is considered not updated
                            }
                        }

                        updated = cloneSucceeded;
                        return;
                    }

                    // Get the Commit SHA of the remote branch directly
                    var remoteReferences = repo.Network.ListReferences(repoUrl, CreateCredentialsHandler(), GitProxy.Create(AppProxy, repoUrl));
                    var remoteBranch = remoteReferences.FirstOrDefault(r => r.CanonicalName == "refs/heads/release");

                    if (remoteBranch == null)
                    {
                        throw new Exception("Remote release branch not found");
                    }

                    var remoteCommitSha = remoteBranch.TargetIdentifier;
                    var currentCommitSha = repo.Branches["release"]?.Tip?.Sha;

                    // Compare local and remote commits
                    if (currentCommitSha == remoteCommitSha)
                    {
                        _logger.LogInformation("The local repository is already the latest version and does not need to be updated.");
                        updated = false;
                    }
                    else
                    {
                        _logger.LogInformation($"Remote update detected: local{currentCommitSha?[..7] ?? "none"}->Remote{remoteCommitSha[..7]}");
                        repo?.Dispose();
                        repo = null;
                        CloneRepository(repoUrl, repoPath, "release", onCheckoutProgress);
                        updated = true;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Git repository update failed");
                UIDispatcherHelper.Invoke(() => Toast.Error("The script warehouse update is abnormal, delete it directly and then clone it again \n Reason:" + ex.Message));
                repo?.Dispose();
                repo = null;
                CloneRepository(repoUrl, repoPath, "release", onCheckoutProgress);
                updated = true;
            }
            finally
            {
                repo?.Dispose();
            }
        });

        // Mark updated nodes in new repo.json
        try
        {
            // Find the repo.json file
            var newRepoJsonPath = Directory.GetFiles(repoPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrEmpty(newRepoJsonPath))
            {
                var newRepoJsonContent = await File.ReadAllTextAsync(newRepoJsonPath);

                // Check if repo_updated.json exists and compare it directly with it if it exists
                var repoFolderName = GetRepoFolderName(repoUrl);
                var repoUpdateJsonPath = GetRepoUpdatedJsonPathForFolder(repoFolderName);
                string updatedContent;

                if (File.Exists(repoUpdateJsonPath))
                {
                    var repoUpdateContent = await File.ReadAllTextAsync(repoUpdateJsonPath);

                    // Check the directory structure overlap. If it is lower than the threshold, it will be judged as a different warehouse and the old update mark will not be inherited.
                    var overlapRatio = CalculateRepoOverlapRatio(repoUpdateContent, newRepoJsonContent);
                    if (overlapRatio < 0.5)
                    {
                        _logger.LogInformation("The warehouse directory structure overlap is low ({Ratio:P0}), it is determined to be a different warehouse, and the old update mark is not inherited.", overlapRatio);
                        updatedContent = newRepoJsonContent;
                    }
                    else
                    {
                        updatedContent = AddUpdateMarkersToNewRepo(repoUpdateContent, newRepoJsonContent);
                    }
                }
                else if (!string.IsNullOrEmpty(oldRepoJsonContent))
                {
                    // If there is no repo_updated.json, use the old backup content for comparison.
                    var overlapRatio = CalculateRepoOverlapRatio(oldRepoJsonContent, newRepoJsonContent);
                    if (overlapRatio < 0.5)
                    {
                        _logger.LogInformation("The warehouse directory structure overlap is low ({Ratio:P0}), it is determined to be a different warehouse, and the old update mark is not inherited.", overlapRatio);
                        updatedContent = newRepoJsonContent;
                    }
                    else
                    {
                        updatedContent = AddUpdateMarkersToNewRepo(oldRepoJsonContent, newRepoJsonContent);
                    }
                }
                else
                {
                    // Brand new warehouse, no old content to compare
                    updatedContent = newRepoJsonContent;
                }

                // Save to repo_updated files by repository
                var updatedRepoJsonPath = GetRepoUpdatedJsonPathForFolder(repoFolderName);
                await File.WriteAllTextAsync(updatedRepoJsonPath, updatedContent);
                _logger.LogInformation($"Updated nodes in repo.json marked and saved to: {updatedRepoJsonPath}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mark repo.json update node failed");
        }

        if (updated) ScriptRepositoryStore.Shared.NotifyUpdated(repoPath);
        return (repoPath, updated);
    }

    /// <summary>
    /// Calculate the overlap degree of the directory structure of two repo.json (based on the Overlap Coefficient of directory paths)
    /// Used to determine whether they are different versions of the same warehouse or a completely different warehouse
    /// </summary>
    /// <param name="oldContent">Old repo.json content</param>
    /// <param name="newContent">New version repo.json content</param>
    /// <returns>Coincidence 0.0 ~ 1.0, if the analysis fails, -1.0</returns> is returned
    private double CalculateRepoOverlapRatio(string oldContent, string newContent)
    {
        try
        {
            var oldJson = JObject.Parse(oldContent);
            var newJson = JObject.Parse(newContent);

            var oldPaths = new HashSet<string>();
            var newPaths = new HashSet<string>();

            CollectDirectoryPaths(oldJson["indexes"] as JArray, "", oldPaths);
            CollectDirectoryPaths(newJson["indexes"] as JArray, "", newPaths);

            if (oldPaths.Count == 0 && newPaths.Count == 0) return 1.0;
            if (oldPaths.Count == 0 || newPaths.Count == 0) return 0.0;

            var intersection = oldPaths.Intersect(newPaths).Count();
            var minCount = Math.Min(oldPaths.Count, newPaths.Count);

            // Use Overlap Coefficient: intersection / min(|A|, |B|)
            // Be more tolerant of the normal growth of the warehouse (the catalog will only increase but not decrease)
            var ratio = minCount > 0 ? (double)intersection / minCount : 0.0;
            _logger.LogDebug("Warehouse directory structure overlap: {Ratio:P0} (old {OldCount} directories, new {NewCount} directories, intersection {Intersection})",
                ratio, oldPaths.Count, newPaths.Count, intersection);
            return ratio;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to calculate warehouse coincidence degree (JSON parsing exception)");
            return -1.0;
        }
    }

    /// <summary>
    /// Recursively collect all directory node paths in indexes (only nodes with type == "directory")
    /// Only the directory structure is used to determine the overlap of the warehouse, and it is not affected by the addition or deletion of specific files.
    /// </summary>
    private void CollectDirectoryPaths(JArray? nodes, string prefix, HashSet<string> paths)
    {
        if (nodes == null) return;

        foreach (var node in nodes.OfType<JObject>())
        {
            var name = node["name"]?.ToString();
            if (string.IsNullOrEmpty(name)) continue;

            if (node["type"]?.ToString() != "directory") continue;

            var fullPath = string.IsNullOrEmpty(prefix) ? name : $"{prefix}/{name}";
            paths.Add(fullPath);

            if (node["children"] is JArray children && children.Count > 0)
            {
                CollectDirectoryPaths(children, fullPath, paths);
            }
        }
    }

    /// <summary>
    /// Add update tag in new repo.json
    /// </summary>
    /// <param name="oldContent">Old version repo.json content</param>
    /// <param name="newContent">New version repo.json content</param>
    /// <returns>Added new repo.json content with hasUpdate tag</returns>
    private string AddUpdateMarkersToNewRepo(string oldContent, string newContent)
    {
        try
        {
            var oldJson = JObject.Parse(oldContent);
            var newJson = JObject.Parse(newContent);

            if (oldJson["indexes"] is JArray oldIndexes && newJson["indexes"] is JArray newIndexes)
            {
                foreach (var newIndex in newIndexes)
                {
                    if (newIndex is JObject newIndexObj)
                    {
                        MarkNodeUpdates(newIndexObj, oldIndexes);
                    }
                }
            }

            return newJson.ToString(Newtonsoft.Json.Formatting.Indented);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mark repo.json update failed, return to the original content");
            return newContent;
        }
    }

    /// <summary>
    /// Mark updates directly on new version nodes
    /// </summary>
    /// <param name="newNode">New version node</param>
    /// <param name="oldNodes">Old version node array</param>
    /// <returns> Whether there is an update (node ​​itself or subtree) </returns>
    private bool MarkNodeUpdates(JObject newNode, JArray oldNodes)
    {
        var newName = newNode["name"]?.ToString();
        if (string.IsNullOrEmpty(newName))
            return false;

        // Find the corresponding node in the old version of the node
        var oldNode = oldNodes.FirstOrDefault(n => n is JObject obj && obj["name"]?.ToString() == newName) as JObject;

        bool hasDirectUpdate = false;
        bool hasChildUpdate = false;

        // Check if the node itself has been updated
        if (oldNode != null)
        {
            // If it has been marked in history, keep the mark
            if (IsTruthy(oldNode["hasUpdate"]))
            {
                newNode["hasUpdate"] = true;
                hasDirectUpdate = true;
            }

            // Compare timestamps
            var oldTime = ParseLastUpdated(oldNode["lastUpdated"]?.ToString());
            var newTime = ParseLastUpdated(newNode["lastUpdated"]?.ToString());

            if (newTime > oldTime)
            {
                newNode["hasUpdate"] = true;
                hasDirectUpdate = true;
            }
        }
        else
        {
            newNode["hasUpdate"] = true;
            hasDirectUpdate = true;
        }

        // Process child nodes
        if (newNode["children"] is JArray newChildren && newChildren.Count > 0)
        {
            var oldChildren = oldNode?["children"] as JArray ?? new JArray();

            // Traverse each child node of the new version
            foreach (var newChild in newChildren)
            {
                if (newChild is JObject newChildObj)
                {
                    bool childHasUpdate = MarkNodeUpdates(newChildObj, oldChildren);
                    if (childHasUpdate)
                    {
                        hasChildUpdate = true;

                        // If the leaf node is updated, the parent node is also marked for update.
                        var isLeafChild = newChildObj["children"] == null ||
                                          !((JArray?)newChildObj["children"])?.Any() == true;
                        if (isLeafChild && IsTruthy(newChildObj["hasUpdate"]))
                        {
                            var parentTime = ParseLastUpdated(newNode["lastUpdated"]?.ToString());
                            var childTime = ParseLastUpdated(newChildObj["lastUpdated"]?.ToString());

                            newNode["hasUpdate"] = true;
                            hasDirectUpdate = true;

                            if (childTime > parentTime && newChildObj["lastUpdated"] != null)
                            {
                                newNode["lastUpdated"] = newChildObj["lastUpdated"];
                            }
                        }
                    }
                }
            }
        }

        return hasDirectUpdate || hasChildUpdate;
    }


    /// <summary>
    /// Parse lastUpdated timestamp
    /// </summary>
    /// <param name="timeString">Time string</param>
    /// <returns>DateTime object</returns>
    private DateTime ParseLastUpdated(string? timeString)
    {
        if (string.IsNullOrEmpty(timeString))
            return DateTime.MinValue;

        try
        {
            if (DateTime.TryParse(timeString, out var result))
                return result;

            return DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private bool IsTruthy(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null) return false;
        if (token.Type == JTokenType.Boolean) return (bool)token;
        if (token.Type == JTokenType.String) return string.Equals(token.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static void SimpleCloneRepository(string repoUrl, string repoPath,
        CheckoutProgressHandler? onCheckoutProgress)
    {
        var options = new CloneOptions
        {
            BranchName = "release", // Specify branch
            Checkout = true,
            IsBare = false,
            RecurseSubmodules = false, // Don't clone submodules recursively
            OnCheckoutProgress = onCheckoutProgress
        };
        // options.FetchOptions.Depth = 1; // Shallow clone, only get the latest commit
        // Set up the credential handler
        options.FetchOptions.CredentialsProvider = Instance.CreateCredentialsHandler();
        GitProxy.Apply(options.FetchOptions.ProxyOptions, AppProxy, repoUrl);
        options.FetchOptions.OnTransferProgress = progress =>
        {
            onCheckoutProgress?.Invoke($"Pull objects{progress.ReceivedObjects}/{progress.TotalObjects}", progress.ReceivedObjects, progress.TotalObjects);
            return true;
        };
        // Clone repository
        Repository.Clone(repoUrl, repoPath, options);
    }

    /// <summary>
    /// Clone the Git repository (checkout only repo.json)
    /// Equivalent to Repository.Clone(repoUrl, repoPath, options);
    /// The proxy is determined by the "Network and Proxy" settings, and the default is direct connection (consistent with the original behavior of ignoring local proxies)
    /// </summary>
    /// <param name="repoUrl"></param>
    /// <param name="repoPath"></param>
    /// <param name="branchName"></param>
    /// <param name="onCheckoutProgress"></param>
    /// <exception cref="Exception"></exception>
    private void CloneRepository(string repoUrl, string repoPath, string branchName, CheckoutProgressHandler? onCheckoutProgress,
        CancellationToken ct = default)
    {
        DirectoryHelper.DeleteReadOnlyDirectory(repoPath);
        Directory.CreateDirectory(repoPath);
        Repository.Init(repoPath);

        var repo = new Repository(repoPath);

        try
        {
            ct.ThrowIfCancellationRequested();
            GitConfig(repo);

            // Add remote source
            Remote remote = repo.Network.Remotes.Add("origin", repoUrl);

            // Only pull the specified branch
            var fetchOptions = new FetchOptions
            {
                TagFetchMode = TagFetchMode.None,
                Depth = 1, // Shallow pull, only get the latest commit
                CredentialsProvider = CreateCredentialsHandler(), // Add credential handler
                OnTransferProgress = progress =>
                {
                    onCheckoutProgress?.Invoke($"Pull objects{progress.ReceivedObjects}/{progress.TotalObjects}", progress.ReceivedObjects, progress.TotalObjects);
                    return !ct.IsCancellationRequested;
                }
            };
            // The proxy is set according to "Network and Proxy": the default is direct connection, which is consistent with the original behavior of ignoring the local proxy; only when the proxy is customized, it is pulled through the proxy
            GitProxy.Apply(fetchOptions.ProxyOptions, AppProxy, repoUrl);
            string refSpec = $"+refs/heads/{branchName}:refs/remotes/origin/{branchName}";
            Commands.Fetch(repo, remote.Name, new[] { refSpec }, fetchOptions, "Initialize pull");
            ct.ThrowIfCancellationRequested();

            // Get remote branch
            var remoteBranch = repo.Branches[$"origin/{branchName}"];
            if (remoteBranch == null)
                throw new Exception($"Branch {branchName} not found in the remote repository");

            // Create a local branch
            var localBranch = repo.CreateBranch(branchName, remoteBranch.Tip);
            repo.Branches.Update(localBranch, b => b.TrackedBranch = remoteBranch.CanonicalName);

            // Manually checkout HEAD to a new branch
            repo.Refs.UpdateTarget(repo.Refs.Head, localBranch.CanonicalName);

            // Manually check out the repo.json file
            CheckoutRepoJson(repo, remoteBranch.Tip);
        }
        finally
        {
            repo?.Dispose();
        }
    }

    /// <summary>
    /// Check out the repo.json file from the Git repository to the working directory
    /// </summary>
    /// <param name="repo"></param>
    /// <param name="commit"></param>
    private void CheckoutRepoJson(Repository repo, Commit commit)
    {
        try
        {
            // Find the repo.json file
            var repoJsonEntry = commit.Tree.FirstOrDefault(e => e.Name == "repo.json");
            if (repoJsonEntry != null && repoJsonEntry.TargetType == TreeEntryTargetType.Blob)
            {
                var blob = (Blob)repoJsonEntry.Target;
                var repoJsonPath = Path.Combine(repo.Info.WorkingDirectory ?? repo.Info.Path, "repo.json");

                // Create directory (if needed)
                var dir = Path.GetDirectoryName(repoJsonPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                // write file
                using (var contentStream = blob.GetContentStream())
                using (var fileStream = File.Create(repoJsonPath))
                {
                    contentStream.CopyTo(fileStream);
                }
            }
            else
            {
                _logger.LogWarning("repo.json file not found in repository");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Checkout of repo.json failed");
        }
    }

    /// <summary>
    /// Check whether the specified path is a Git repository (non-file repository)
    /// </summary>
    /// <param name="repoPath">Warehouse path</param>
    /// <returns>If it is a Git warehouse, return true, otherwise return false</returns>
    private bool IsGitRepository(string repoPath)
    {
        return Repository.IsValid(repoPath) && !Directory.Exists(Path.Combine(repoPath, "repo"));
    }

    /// <summary>
    /// Get the tree object of the repo/ subdirectory in the warehouse
    /// </summary>
    private Tree GetRepoSubdirectoryTree(Repository repo)
    {
        var commit = repo.Head?.Tip;
        if (commit == null)
        {
            throw new Exception("Repository HEAD does not point to any commit");
        }

        // The script contents are all in the repo/ subdirectory
        var repoEntry = commit.Tree["repo"];
        if (repoEntry == null || repoEntry.TargetType != TreeEntryTargetType.Tree)
        {
            throw new Exception("仓库结构错误：未找到 repo/ 子目录");
        }

        return (Tree)repoEntry.Target;
    }

    /// <summary>
    /// Read file contents from central repository
    /// </summary>
    /// <param name="relPath">The path relative to the repository root directory</param>
    /// <returns>File content, if the file does not exist, return null</returns>
    public string? ReadFileFromCenterRepo(string relPath)
    {
        try
        {
            var repoPath = CenterRepoPath;

            // Determine whether it is a Git repository
            bool isGitRepo = IsGitRepository(repoPath);

            if (isGitRepo)
            {
                return ReadFileFromGitRepository(repoPath, relPath);
            }
            else
            {
                // File warehouse: reading from the file system
                var filePath = Path.Combine(repoPath, "repo", relPath);
                if (File.Exists(filePath))
                {
                    return File.ReadAllText(filePath);
                }
                return null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to read file from central repository: {relPath}");
            return null;
        }
    }

    /// <summary>
    /// Read binary files from central repository
    /// </summary>
    /// <param name="relPath">The path relative to the repository root directory</param>
    /// <returns>File byte array, if the file does not exist, return null</returns>
    public byte[]? ReadBinaryFileFromCenterRepo(string relPath)
    {
        try
        {
            var repoPath = CenterRepoPath;

            // Determine whether it is a Git repository
            bool isGitRepo = IsGitRepository(repoPath);

            if (isGitRepo)
            {
                return ReadBinaryFileFromGitRepository(repoPath, relPath);
            }
            else
            {
                // File warehouse: reading from the file system
                var filePath = Path.Combine(repoPath, "repo", relPath);
                if (File.Exists(filePath))
                {
                    return File.ReadAllBytes(filePath);
                }
                return null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to read binary file from central repository: {relPath}");
            return null;
        }
    }

    /// <summary>
    /// Read file contents from Git repository
    /// </summary>
    private string? ReadFileFromGitRepository(string repoPath, string filePath)
    {
        try
        {
            // Determine whether it is a Git repository
            bool isGitRepo = IsGitRepository(repoPath);
            if (!isGitRepo)
            {
                return null;
            }

            using var repo = new Repository(repoPath);

            var manifestPath = $"repo/{filePath}";
            var pathParts = manifestPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            Tree currentTree = repo.Head.Tip!.Tree;
            TreeEntry? entry = null;

            for (int i = 0; i < pathParts.Length; i++)
            {
                entry = currentTree[pathParts[i]];
                if (entry == null)
                {
                    return null;
                }

                if (i < pathParts.Length - 1)
                {
                    if (entry.TargetType != TreeEntryTargetType.Tree)
                    {
                        return null;
                    }
                    currentTree = (Tree)entry.Target;
                }
            }

            if (entry == null || entry.TargetType != TreeEntryTargetType.Blob)
            {
                return null;
            }

            var blob = (Blob)entry.Target;
            using var contentStream = blob.GetContentStream();
            using var reader = new StreamReader(contentStream);
            return reader.ReadToEnd();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to read file from Git repository: {filePath}");
            return null;
        }
    }

    /// <summary>
    /// Read binary file contents from Git repository
    /// </summary>
    private byte[]? ReadBinaryFileFromGitRepository(string repoPath, string filePath)
    {
        try
        {
            // Determine whether it is a Git repository
            bool isGitRepo = IsGitRepository(repoPath);
            if (!isGitRepo)
            {
                return null;
            }

            using var repo = new Repository(repoPath);

            var manifestPath = $"repo/{filePath}";
            var pathParts = manifestPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            Tree currentTree = repo.Head.Tip!.Tree;
            TreeEntry? entry = null;

            for (int i = 0; i < pathParts.Length; i++)
            {
                entry = currentTree[pathParts[i]];
                if (entry == null)
                {
                    return null;
                }

                if (i < pathParts.Length - 1)
                {
                    if (entry.TargetType != TreeEntryTargetType.Tree)
                    {
                        return null;
                    }
                    currentTree = (Tree)entry.Target;
                }
            }

            if (entry == null || entry.TargetType != TreeEntryTargetType.Blob)
            {
                return null;
            }

            var blob = (Blob)entry.Target;
            using var contentStream = blob.GetContentStream();
            using var memoryStream = new MemoryStream();
            contentStream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to read binary file from Git repository: {filePath}");
            return null;
        }
    }

    /// <summary>
    /// Check out the file or folder with the specified path from the warehouse to the target location
    /// </summary>
    /// <param name="repoPath">Warehouse path</param>
    /// <param name="sourcePath"> Relative path in warehouse </param>
    /// <param name="destPath">Target path</param>
    private void CheckoutPath(string repoPath, string sourcePath, string destPath)
    {
        // Determine the warehouse type: check whether it is a Git warehouse and there is no repo/ subdirectory
        bool isGitRepo = IsGitRepository(repoPath);

        if (isGitRepo)
        {
            // Checkout from Git repository
            using var repo = new Repository(repoPath);
            var commit = repo.Head.Tip;

            if (commit == null)
            {
                _logger.LogError($"Repository HEAD does not point to any commit. HEAD:{repo.Head?.CanonicalName ?? "null"}");
                throw new Exception("Repository HEAD does not point to any commit");
            }

            // Recursive search path
            TreeEntry? entry = null;
            var pathParts = sourcePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            Tree currentTree = GetRepoSubdirectoryTree(repo);

            for (int i = 0; i < pathParts.Length; i++)
            {
                entry = currentTree[pathParts[i]];
                if (entry == null)
                {
                    // Debug information: List all entries in the current tree
                    // var availableEntries = string.Join(", ", currentTree.Select(e => e.Name));
                    // _logger.LogError($"'{pathParts[i]}' not found in path '{string.Join("/", pathParts.Take(i))}'");
                    // _logger.LogError($"Available entries: {availableEntries}");
                    // throw new Exception($"The path does not exist in the warehouse: {sourcePath}");
                    return;
                }

                if (i < pathParts.Length - 1)
                {
                    if (entry.TargetType != TreeEntryTargetType.Tree)
                    {
                        throw new Exception($"The middle part of the path is not a directory:{string.Join("/", pathParts.Take(i + 1))}");
                    }
                    currentTree = (Tree)entry.Target;
                }
            }

            // Check out a file or directory
            if (entry == null)
            {
                // throw new Exception($"Path not found: {sourcePath}");
                return;
            }

            if (entry.TargetType == TreeEntryTargetType.Blob)
            {
                // Check out a single file
                var blob = (Blob)entry.Target;

                // Make sure the target directory exists
                var dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                using (var contentStream = blob.GetContentStream())
                using (var fileStream = File.Create(destPath))
                {
                    contentStream.CopyTo(fileStream);
                }
            }
            else if (entry.TargetType == TreeEntryTargetType.Tree)
            {
                // Check out directory
                var tree = (Tree)entry.Target;
                CheckoutTree(tree, destPath, sourcePath);
            }
        }
        else
        {
            // File-based repository: copy from file system
            var scriptPath = Path.Combine(repoPath, sourcePath);

            if (Directory.Exists(scriptPath))
            {
                // copy directory
                CopyDirectory(scriptPath, destPath);
            }
            else if (File.Exists(scriptPath))
            {
                // Copy files
                var dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.Copy(scriptPath, destPath, true);
            }
            else
            {
                throw new Exception($"Path does not exist in the warehouse: {sourcePath}");
            }
        }
    }

    /// <summary>
    /// Recursively check out tree objects
    /// </summary>
    private void CheckoutTree(Tree tree, string destPath, string currentPath)
    {
        if (!Directory.Exists(destPath))
        {
            Directory.CreateDirectory(destPath);
        }

        foreach (var entry in tree)
        {
            var entryDestPath = Path.Combine(destPath, entry.Name);
            var entrySourcePath = $"{currentPath}/{entry.Name}";

            if (entry.TargetType == TreeEntryTargetType.Blob)
            {
                var blob = (Blob)entry.Target;
                using var contentStream = blob.GetContentStream();
                using var fileStream = File.Create(entryDestPath);
                contentStream.CopyTo(fileStream);
            }
            else if (entry.TargetType == TreeEntryTargetType.Tree)
            {
                var subTree = (Tree)entry.Target;
                CheckoutTree(subTree, entryDestPath, entrySourcePath);
            }
        }
    }

    private void GitConfig(Repository repo)
    {
        // Set up Git configuration
        // 1. Set core.longpaths to true
        repo.Config.Set("core.longpaths", true);

        // 2. Add safe.directory *
        repo.Config.Set("safe.directory", "*");

        // 3. Remove http.proxy and https.proxy configurations
        repo.Config.Unset("http.proxy");
        repo.Config.Unset("https.proxy");
    }

    /// <summary>
    /// Create a credential handler (for private repository authentication)
    /// </summary>
    /// <returns>Credential Processor</returns>
    private CredentialsHandler? CreateCredentialsHandler()
    {
        // Read Git credentials from the credential manager
        var credential = CredentialManagerHelper.ReadCredential("BetterGenshinImpact.GitCredentials");


        // Return credential handler
        return (url, usernameFromUrl, types) =>
        {
            _logger.LogInformation($"Authenticate using configured Git credentials");
            return new UsernamePasswordCredentials
            {
                Username = credential?.UserName ?? "",
                Password = credential?.Password ?? ""
            };
        };
    }

    // [Obsolete]
    // public async Task<(string, bool)> UpdateCenterRepo()
    // {
    //     // Measure speed and obtain information
    //     var (fastUrl, jsonString) = await ProxySpeedTester.GetFastestUrlAsync(CenterRepoInfoUrls);
    //     if (string.IsNullOrEmpty(jsonString))
    //     {
    //         throw new Exception("Failed to download the latest warehouse information from the Internet");
    //     }
    //
    //     var (time, url, file) = ParseJson(jsonString);
    //
    //     var updated = false;
    //
    //     // Check if the warehouse exists, if not, download it
    //     var needDownload = false;
    //     if (Directory.Exists(CenterRepoPath))
    //     {
    //         var p = Directory.GetFiles(CenterRepoPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
    //         if (p is null)
    //         {
    //             needDownload = true;
    //         }
    //     }
    //     else
    //     {
    //         needDownload = true;
    //     }
    //
    //     if (needDownload)
    //     {
    //         await DownloadRepoAndUnzip(url);
    //         updated = true;
    //     }
    //
    //     // Search local repo.json
    //     var localRepoJsonPath = Directory.GetFiles(CenterRepoPath, file, SearchOption.AllDirectories).FirstOrDefault();
    //     if (localRepoJsonPath is null)
    //     {
    //         throw new Exception("The local repository is missing repo.json");
    //     }
    //
    //     var (time2, url2, file2) = ParseJson(await File.ReadAllTextAsync(localRepoJsonPath));
    //
    //     // Check if updates are needed
    //     if (long.Parse(time) > long.Parse(time2))
    //     {
    //         await DownloadRepoAndUnzip(url2);
    //         updated = true;
    //     }
    //
    //     // Get the folder path with the same name (without extension) as localRepoJsonPath
    //     var folderName = Path.GetFileNameWithoutExtension(localRepoJsonPath);
    //     var folderPath = Path.Combine(Path.GetDirectoryName(localRepoJsonPath)!, folderName);
    //     if (!Directory.Exists(folderPath))
    //     {
    //         throw new Exception("The local warehouse folder does not exist");
    //     }
    //
    //     return (folderPath, updated);
    // }

    public string FindCenterRepoPath()
    {
        // Find the repo.json file
        var repoJsonPath = Path.Combine(CenterRepoPath, "repo.json");
        string? repoJsonDir = null;

        if (File.Exists(repoJsonPath))
        {
            repoJsonDir = CenterRepoPath;
        }
        else
        {
            // Recursively search repo.json
            var localRepoJsonPath = Directory
                .GetFiles(CenterRepoPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
            if (localRepoJsonPath != null)
            {
                repoJsonDir = Path.GetDirectoryName(localRepoJsonPath);
            }
        }

        if (string.IsNullOrEmpty(repoJsonDir))
        {
            throw new Exception("The local repository is missing repo.json");
        }

        // Check whether the repo/ directory exists at the same level of repo.json to determine the warehouse type
        var repoSubDir = Path.Combine(repoJsonDir, "repo");
        if (Directory.Exists(repoSubDir))
        {
            // The repo/ directory exists, indicating that it is a file-based warehouse
            return repoSubDir;
        }
        else
        {
            // The repo/ directory does not exist, indicating that it is a Git warehouse
            return repoJsonDir;
        }
    }

    private (string time, string url, string file) ParseJson(string jsonString)
    {
        var json = JObject.Parse(jsonString);
        var time = json["time"]?.ToString();
        var url = json["url"]?.ToString();
        var file = json["file"]?.ToString();
        // Check if there is a null value
        if (time is null || url is null || file is null)
        {
            throw new Exception("repo.json parsing failed");
        }

        return (time, url, file);
    }

    /// <summary>
    /// Unified local zip import method
    /// Automatically identify the contents of the warehouse after decompression, and decide whether to overwrite the existing warehouse or create a new folder based on the overlap of the directory structure.
    /// and generate repo_updated.json update tag
    /// </summary>
    /// <param name="zipFilePath">Local zip file path</param>
    /// <param name="onProgress">Progress callback (0-100, description text)</param>
    /// <returns>The imported warehouse folder path</returns>
    public async Task<string> ImportLocalRepoZip(string zipFilePath, Action<int, string>? onProgress = null)
    {
        await _repoWriteLock.WaitAsync();
        try
        {
            // The target directory can only be determined after decompression and analysis. According to the source of the directory, the target is determined in Core and then obtained.
            return await ImportLocalRepoZipCore(zipFilePath, onProgress);
        }
        finally
        {
            _repoWriteLock.Release();
        }
    }

    private async Task<string> ImportLocalRepoZipCore(string zipFilePath, Action<int, string>? onProgress = null)
    {
        // Unzip to an exclusive temporary directory and delete in finally
        var importTemp = TempFiles.CreateScope(TempCategories.ScriptRepository);
        var tempUnzipDir = importTemp.DirectoryPath;
        string targetFolderName = CenterRepoFolderName;
        // The source lock of the target warehouse directory; obtained after the target is determined, held until the update notification is released, and only blocks the session reading the warehouse.
        FileStream? resourceAccess = null;

        try
        {
            // Stage 1: Preparation (0-10%)
            onProgress?.Invoke(0, "Preparing to import environment...");
            onProgress?.Invoke(10, "Ready to complete, start decompressing the file...");

            // Phase 2: Decompression (10-50%)
            await Task.Run(() => ZipFile.ExtractToDirectory(zipFilePath, tempUnzipDir, true));
            onProgress?.Invoke(50, "File decompression completed, verifying warehouse structure...");

            // Stage 3: Find repo.json (50-55%)
            var repoJsonPath = Directory.GetFiles(tempUnzipDir, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
            if (repoJsonPath == null)
            {
                throw new FileNotFoundException("The repo.json file was not found and is not a valid script warehouse compressed package.");
            }

            var repoDir = Path.GetDirectoryName(repoJsonPath)!;
            var newRepoJsonContent = await File.ReadAllTextAsync(repoJsonPath);
            onProgress?.Invoke(55, "Warehouse structure verification passed, warehouse content is being analyzed...");

            // Stage 4: Determine the target folder based on directory structure overlap (55-70%)
            string? bestMatchFolder = null;
            double bestOverlap = 0;

            // Scan existing warehouses and find the one with the highest directory structure overlap.
            if (Directory.Exists(ReposPath))
            {
                foreach (var existingDir in Directory.GetDirectories(ReposPath))
                {
                    try
                    {
                        var dirName = Path.GetFileName(existingDir);
                        // Pulonia is a container for multiple independent hosting warehouses and cannot be fully covered by the overlap of any one repo.json.
                        if (dirName is "Temp" or "Pulonia") continue;

                        // Try to read repo.json or repo_updated.json of an existing repository
                        var existingRepoUpdated = Path.Combine(existingDir, "repo_updated.json");
                        var existingRepoJson = Directory.GetFiles(existingDir, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
                        var existingContent = File.Exists(existingRepoUpdated)
                            ? await File.ReadAllTextAsync(existingRepoUpdated)
                            : (existingRepoJson != null ? await File.ReadAllTextAsync(existingRepoJson) : null);

                        if (!string.IsNullOrEmpty(existingContent))
                        {
                            var overlap = CalculateRepoOverlapRatio(existingContent, newRepoJsonContent);
                            if (overlap > bestOverlap)
                            {
                                bestOverlap = overlap;
                                bestMatchFolder = dirName;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Zip import: Error while scanning warehouse directory {Dir}, skipped", existingDir);
                    }
                }
            }

            onProgress?.Invoke(65, "Content analysis completed, determining target location...");

            string targetPath;
            string? oldRepoContent = null;

            if (bestOverlap >= 0.5 && bestMatchFolder != null)
            {
                // High overlap → covering existing warehouses
                targetFolderName = bestMatchFolder;
                targetPath = Path.Combine(ReposPath, targetFolderName);
                _logger.LogInformation("Zip import: directory structure overlap {Ratio:P0}, covering existing warehouse {Folder}", bestOverlap, targetFolderName);
                resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(targetPath);

                // Read the old repo_updated.json for generating update markers
                var oldUpdatedPath = Path.Combine(targetPath, "repo_updated.json");
                if (File.Exists(oldUpdatedPath))
                {
                    oldRepoContent = await File.ReadAllTextAsync(oldUpdatedPath);
                }
                else
                {
                    var oldRepoJson = Directory.GetFiles(targetPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
                    if (oldRepoJson != null)
                        oldRepoContent = await File.ReadAllTextAsync(oldRepoJson);
                }

                DirectoryHelper.DeleteReadOnlyDirectory(targetPath);
            }
            else if (bestOverlap < 0.5 && bestMatchFolder != null)
            {
                // Low overlap → Brand new warehouse, create new folder
                var baseName = CenterRepoFolderName;
                // If the default folder does not exist, use the default name
                if (!Directory.Exists(Path.Combine(ReposPath, baseName)))
                {
                    targetFolderName = baseName;
                }
                else
                {
                    targetFolderName = GenerateUniqueFolderName(baseName);
                }
                targetPath = Path.Combine(ReposPath, targetFolderName);
                _logger.LogInformation("Zip import: Directory structure overlap {Ratio:P0}, create new folder {Folder}", bestOverlap, targetFolderName);
                resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(targetPath);
            }
            else
            {
                // If there is no existing repository, use the default folder name.
                targetPath = Path.Combine(ReposPath, targetFolderName);
                resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(targetPath);
                if (Directory.Exists(targetPath))
                {
                    // Reading old content is used to generate update markers
                    var oldUpdatedPath = Path.Combine(targetPath, "repo_updated.json");
                    if (File.Exists(oldUpdatedPath))
                        oldRepoContent = await File.ReadAllTextAsync(oldUpdatedPath);

                    DirectoryHelper.DeleteReadOnlyDirectory(targetPath);
                }
            }

            onProgress?.Invoke(70, "Copying warehouse files...");

            // Stage 5: Copy the repository to the target location (70-90%)
            DirectoryHelper.CopyDirectory(repoDir, targetPath);
            onProgress?.Invoke(90, "Warehouse copy completed, update tag is being generated...");

            // Stage 6: Generate repo_updated.json (90-95%)
            try
            {
                var updatedJsonPath = Path.Combine(targetPath, "repo_updated.json");
                if (!string.IsNullOrEmpty(oldRepoContent))
                {
                    var overlapWithOld = CalculateRepoOverlapRatio(oldRepoContent, newRepoJsonContent);
                    if (overlapWithOld >= 0.5)
                    {
                        var updatedContent = AddUpdateMarkersToNewRepo(oldRepoContent, newRepoJsonContent);
                        await File.WriteAllTextAsync(updatedJsonPath, updatedContent);
                        _logger.LogInformation("Zip import: Update tag generated repo_updated.json");
                    }
                    else
                    {
                        // The directory structure is too different, use the new content directly
                        await File.WriteAllTextAsync(updatedJsonPath, newRepoJsonContent);
                    }
                }
                else
                {
                    // New import, use new content directly
                    await File.WriteAllTextAsync(updatedJsonPath, newRepoJsonContent);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Zip import: Failed to generate repo_updated.json");
            }

            // Publish a notification while still holding the source lock on the target directory: the rewritten repo_updated.json changes the file revision and clears the file hash cache of this instance.
            ScriptRepositoryStore.Shared.NotifyUpdated(targetPath);
            onProgress?.Invoke(95, "Cleaning temporary files...");
        }
        finally
        {
            resourceAccess?.Dispose();
            // Stage 7: Cleanup (95-100%): Delete temporary unzipped directory
            importTemp.Dispose();
        }

        onProgress?.Invoke(100, "Import completed");
        _logger.LogInformation("Zip import completed, target folder: {Folder}", targetFolderName);
        return Path.Combine(ReposPath, targetFolderName);
    }

    public async Task ImportScriptFromClipboard(string clipboardText)
    {
        // Get clipboard contents
        try
        {
            await ImportScriptFromUri(clipboardText, true);
        }
        catch (Exception e)
        {
            // Retrieval of clipboard content may fail
            Console.WriteLine(e);
        }
    }

    public async Task ImportScriptFromUri(string uri, bool formClipboard)
    {
        // Check if clipboard content matches a specific URL format
        if (!string.IsNullOrEmpty(uri) && uri.Trim().ToLower().StartsWith("bettergi://script?import="))
        {
            Debug.WriteLine($"Script order content:{uri}");
            // Perform related actions
            var pathJson = ParseUri(uri);
            if (!string.IsNullOrEmpty(pathJson))
            {
                var uiMessageBox = new Wpf.Ui.Controls.MessageBox
                {
                    Title = "Script subscription",
                    Content =
                        $"detected{(formClipboard ? "exists on clipboard" : "")}Script subscription link, the script that needs to be imported after parsing is:{pathJson}. \nDo you want to import and overwrite the scripts in this file or folder?",
                    CloseButtonText = "Close",
                    PrimaryButtonText = "Confirm import",
                    Owner = Application.Current.MainWindow,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                };
                uiMessageBox.SourceInitialized += (s, e) => WindowHelper.TryApplySystemBackdrop(uiMessageBox);
                WindowHelper.CenterOnVisibleOwner(uiMessageBox);

                var result = await uiMessageBox.ShowDialogAsync();
                if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
                {
                    await ImportScriptFromPathJson(pathJson);
                }

                // ContentDialog dialog = new()
                // {
                //     Title = "Script Subscription",
                //     Content = $"Detected {(formClipboard ? "剪切板上存在" : "")} script subscription link, the script that needs to be imported after parsing is: {pathJson}. \n Do you want to import and overwrite the script in this file or folder?",
                //     CloseButtonText = "Close",
                //     PrimaryButtonText = "Confirm import",
                // };
                //
                // var result = await dialog.ShowAsync();
                // if (result == ContentDialogResult.Primary)
                // {
                //     await ImportScriptFromPathJson(pathJson);
                // }
            }

            if (formClipboard)
            {
                // Clear clipboard contents
                Clipboard.Clear();
            }
        }
    }

    private string? ParseUri(string uriString)
    {
        var uri = new Uri(uriString);

        // Get query parameters
        string query = uri.Query;
        Debug.WriteLine($"Query: {query}");

        // Parse query parameters
        var queryParams = System.Web.HttpUtility.ParseQueryString(query);
        var import = queryParams["import"];
        if (string.IsNullOrEmpty(import))
        {
            Debug.WriteLine("import parameter not found");
            return null;
        }

        // Base64 decode and then use url decoding
        byte[] data = Convert.FromBase64String(import);
        return System.Web.HttpUtility.UrlDecode(System.Text.Encoding.UTF8.GetString(data));
    }

    public async Task ImportScriptFromPathJson(string pathJson)
    {
        await _repoWriteLock.WaitAsync();
        try
        {
            // Keep cross-process locks sharing the same directory with the warehouse version to avoid reading mixed sources during the update process; only lock the official warehouse directory.
            using var resourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(CenterRepoPath);
            await ImportScriptFromPathJsonCore(pathJson);
        }
        finally
        {
            _repoWriteLock.Release();
        }
    }

    private async Task ImportScriptFromPathJsonCore(string pathJson)
    {
        var paths = Newtonsoft.Json.JsonConvert.DeserializeObject<List<string>>(pathJson);
        if (paths is null || paths.Count == 0)
        {
            Toast.Warning("Subscription script path is empty");
            return;
        }

        // Subscription links come from external input such as the clipboard, reject absolute paths and .., and prevent files outside the script directory from being deleted or overwritten
        var unsafePaths = paths.Where(path => !SafePath.IsSafeRelativePath(path)).ToList();
        if (unsafePaths.Count > 0)
        {
            _logger.LogWarning("Subscription link contains unsafe script path, ignored: {Paths}", string.Join(", ", unsafePaths));
            Toast.Warning($"{unsafePaths.Count} unsafe script paths ignored");
            paths = paths.Except(unsafePaths).ToList();
            if (paths.Count == 0)
            {
                return;
            }
        }

        // Save subscription information (stored to file according to current warehouse)
        AddSubscribedPathsForCurrentRepo(paths);

        Toast.Information("Getting the latest warehouse information...");

        string repoPath;
        try
        {
            repoPath = FindCenterRepoPath();
        }
        catch
        {
            await ThemedMessageBox.ErrorAsync("There is no local warehouse information. Please successfully update the script warehouse information at least once!");
            return;
        }


        // // Collect files and folders that will be overwritten
        // var filesToOverwrite = new List<string>();
        // foreach (var path in paths)
        // {
        //     var first = GetFirstFolder(path);
        //     if (PathMapper.TryGetValue(first, out var userPath))
        //     {
        //         var scriptPath = Path.Combine(repoPath, path);
        //         var destPath = Path.Combine(userPath, path.Replace(first, ""));
        //         if (Directory.Exists(scriptPath))
        //         {
        //             if (Directory.Exists(destPath))
        //             {
        //                 filesToOverwrite.Add(destPath);
        //             }
        //         }
        //         else if (File.Exists(scriptPath))
        //         {
        //             if (File.Exists(destPath))
        //             {
        //                 filesToOverwrite.Add(destPath);
        //             }
        //         }
        //     }
        //     else
        //     {
        //         Toast.Warning($"Unknown script path:{path}");
        //     }
        // }
        //
        // // Prompt user for confirmation
        // if (filesToOverwrite.Count > 0)
        // {
        //     var message = "The following files and folders will be overwritten:\n" + string.Join("\n", filesToOverwrite) + "Does \n overwrite all files and folders?";
        //     var uiMessageBox = new Wpf.Ui.Controls.MessageBox
        //     {
        //         Title = "Confirm Coverage",
        //         Content = message,
        //         CloseButtonText = "Cancel",
        //         PrimaryButtonText = "Confirm override",
        //         WindowStartupLocation = WindowStartupLocation.CenterOwner,
        //         Owner = Application.Current.MainWindow,
        //     };
        //
        //     var result = await uiMessageBox.ShowDialogAsync();
        //     if (result != Wpf.Ui.Controls.MessageBoxResult.Primary)
        //     {
        //         return;
        //     }
        // }

        //When subscribing to the top-level directory, expand the top-level paths such as "pathing" to specific subdirectories.
        List<string> newPaths = ExpandTopLevelPaths(paths, repoPath);

        // Check out files from Git repository to user folder
        foreach (var path in newPaths)
        {
            var (first, remainingPath) = GetFirstFolderAndRemainingPath(path);
            if (PathMapper.TryGetValue(first, out var userPath))
            {
                var destPath = Path.Combine(userPath, remainingPath);

                // Back up files that need to be saved
                ScriptFileBackup? backup = null;
                if (first == "js") // Only back up JS scripts
                {
                    backup = BackupScriptFiles(path, repoPath);
                }

                // If the target path exists, delete it first
                if (Directory.Exists(destPath))
                {
                    DirectoryHelper.DeleteDirectoryWithReadOnlyCheck(destPath);
                }
                else if (File.Exists(destPath))
                {
                    File.Delete(destPath);
                }

                // Check out a file or directory from a Git repository
                CheckoutPath(repoPath, path, destPath);

                // Icon handling (directories only)
                if (Directory.Exists(destPath))
                {
                    DealWithIconFolder(destPath);
                }

                // Restore backed up files
                if (backup != null) // Only JS scripts will generate backups
                {
                    RestoreScriptFiles(backup, path, repoPath);
                }

                // Resolving dependencies for JS scripts
                if (first == "js")
                {
                    ResolveScriptDependencies(repoPath, destPath);
                }

                UpdateSubscribedScriptPaths();
                Toast.Success("Script subscription link import completed");
            }
            else
            {
                Toast.Warning($"Unknown script path: {path}");
            }
        }
    }

    // ========== File-level subscription path storage ==========
    // Subscription data is stored in User/subscriptions/{repoFolderName}.json, decoupled from the warehouse directory and main configuration

    /// <summary>
    /// Subscription file storage directory
    /// </summary>
    public static readonly string SubscriptionsPath = Global.Absolute(@"User\Subscriptions");

    /// <summary>
    /// Get the folder name of the currently active repository
    /// </summary>
    private static string GetCurrentRepoFolderName()
    {
        return Path.GetFileName(CenterRepoPath);
    }

    /// <summary>
    /// Get the subscription file path of the specified warehouse
    /// </summary>
    private static string GetSubscriptionFilePath(string repoFolderName)
    {
        return Path.Combine(SubscriptionsPath, $"{repoFolderName}.json");
    }

    /// <summary>
    /// Get the subscribed script path list of the current warehouse
    /// </summary>
    public static List<string> GetSubscribedPathsForCurrentRepo()
    {
        var filePath = GetSubscriptionFilePath(GetCurrentRepoFolderName());
        return ReadSubscriptionFile(filePath);
    }

    /// <summary>
    /// Set the subscribed script path list of the current warehouse
    /// </summary>
    private static void SetSubscribedPathsForCurrentRepo(List<string> paths)
    {
        var filePath = GetSubscriptionFilePath(GetCurrentRepoFolderName());
        WriteSubscriptionFile(filePath, paths);
    }

    /// <summary>
    /// Append new paths to the subscribed paths of the current warehouse (automatic deduplication).
    /// NOTE: The internal read-merge-write is not an atomic operation and the caller should hold a _repoWriteLock to avoid concurrent lost updates.
    /// </summary>
    private static void AddSubscribedPathsForCurrentRepo(List<string> paths)
    {
        var existing = GetSubscribedPathsForCurrentRepo();
        var merged = existing.Union(paths).ToList();
        SetSubscribedPathsForCurrentRepo(merged);
    }

    /// <summary>
    /// Subscribe to file read-write locks, allowing concurrent reads and mutually exclusive writes
    /// </summary>
    private static readonly ReaderWriterLockSlim _subscriptionRwLock = new();

    /// <summary>
    /// Read list of paths from subscription file
    /// </summary>
    private static List<string> ReadSubscriptionFile(string filePath)
    {
        _subscriptionRwLock.EnterReadLock();
        try
        {
            if (!File.Exists(filePath))
                return new List<string>();

            var json = File.ReadAllText(filePath);
            if (string.IsNullOrWhiteSpace(json))
                return new List<string>();

            return System.Text.Json.JsonSerializer.Deserialize<List<string>>(json, ConfigService.JsonOptions) ?? new List<string>();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ScriptRepoUpdater] Failed to read subscription file:{filePath}, the subscription data may be corrupted:{ex.Message}");
            return new List<string>();
        }
        finally
        {
            _subscriptionRwLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Write a list of paths to a subscription file
    /// </summary>
    private static void WriteSubscriptionFile(string filePath, List<string> paths)
    {
        _subscriptionRwLock.EnterWriteLock();
        try
        {
            if (!Directory.Exists(SubscriptionsPath))
                Directory.CreateDirectory(SubscriptionsPath);

            if (paths.Count == 0)
            {
                // Delete files when list is empty
                if (File.Exists(filePath))
                    File.Delete(filePath);
                return;
            }

            var json = System.Text.Json.JsonSerializer.Serialize(paths, ConfigService.JsonOptions);
            File.WriteAllText(filePath, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ScriptRepoUpdater] Failed to write subscription file:{filePath}: {ex.Message}");
            throw; // Propagate exceptions and let the caller decide how to handle them
        }
        finally
        {
            _subscriptionRwLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Migrate from subscribedScriptPaths in the old config.json to a standalone subscription file on startup.
    /// Read the old data through framework deserialization, and clear the configuration properties after migration to allow the framework to save it automatically.
    /// </summary>
    public void MigrateSubscribedPathsFromConfig()
    {
        try
        {
            // If the subscription directory already exists and is not empty, it means it has been migrated
            if (Directory.Exists(SubscriptionsPath) && Directory.GetFiles(SubscriptionsPath, "*.json").Length > 0)
                return;

            var scriptConfig = Config.ScriptConfig;
            var oldPaths = scriptConfig.SubscribedScriptPaths;
            if (oldPaths.Count == 0)
                return;

            // All are included in the current warehouse, and the ghost paths will be cleaned up by the subsequent UpdateAllSubscribedScriptsCore
            WriteSubscriptionFile(GetSubscriptionFilePath(GetCurrentRepoFolderName()), [.. oldPaths]);

            // Clear the configuration properties and the framework will be automatically saved.
            scriptConfig.SubscribedScriptPaths = new List<string>();
            _logger.LogInformation("Migration of subscription paths to independent files completed: {Count} paths", oldPaths.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to migrate subscription path from config.json to standalone file");
        }
    }

    // Update the subscription script path list and remove invalid paths (only processing subscriptions for the current warehouse)
    public void UpdateSubscribedScriptPaths()
    {
        var validRoots = PathMapper.Keys.ToHashSet();

        var allPaths = GetSubscribedPathsForCurrentRepo()
            .Distinct()
            .OrderBy(path => path)
            .ToList();

        var pathsToKeep = new HashSet<string>();

        foreach (var path in allPaths)
        {
            if (string.IsNullOrEmpty(path) || !path.Contains('/'))
                continue;

            var root = path.Split('/')[0];
            if (!validRoots.Contains(root))
                continue;

            var (_, remainingPath) = GetFirstFolderAndRemainingPath(path);
            var userPath = Path.Combine(PathMapper[root], remainingPath);
            if (!Directory.Exists(userPath) && !File.Exists(userPath))
                continue;

            // Check if it has been overridden by the parent path
            bool isCoveredByParent = pathsToKeep.Any(p =>
                path.StartsWith(p + "/") || path == p);

            if (!isCoveredByParent)
            {
                pathsToKeep.Add(path);
            }
        }

        // Add automatic subscription logic for parent nodes
        try
        {
            // Get all available paths
            var allAvailablePaths = new HashSet<string>();
            var repoJsonPath = Directory.GetFiles(CenterRepoPath, "repo.json", SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrEmpty(repoJsonPath))
            {
                var jsonContent = File.ReadAllText(repoJsonPath);
                var jsonObj = JObject.Parse(jsonContent);

                if (jsonObj["indexes"] is JArray indexes)
                {
                    // Collect all paths recursively
                    void CollectPaths(JArray nodes, string currentPath)
                    {
                        foreach (var node in nodes)
                        {
                            if (node is JObject nodeObj)
                            {
                                var name = nodeObj["name"]?.ToString();
                                if (!string.IsNullOrEmpty(name))
                                {
                                    var fullPath = string.IsNullOrEmpty(currentPath) ? name : $"{currentPath}/{name}";
                                    allAvailablePaths.Add(fullPath);

                                    if (nodeObj["children"] is JArray children)
                                    {
                                        CollectPaths(children, fullPath);
                                    }
                                }
                            }
                        }
                    }

                    CollectPaths(indexes, "");
                }
            }

            // If all direct child nodes of the parent node are already subscribed, add the parent node to the subscription as well.
            if (allAvailablePaths.Count > 0)
            {
                // Build a parent-child relationship mapping and only record direct child nodes
                var parentChildMap = new Dictionary<string, List<string>>();

                // Traverse all paths and find the parent node of each node
                foreach (var path in allAvailablePaths)
                {
                    var pathParts = path.Split('/');
                    if (pathParts.Length > 1)
                    {
                        var parentPath = string.Join("/", pathParts.Take(pathParts.Length - 1));
                        if (!parentChildMap.ContainsKey(parentPath))
                        {
                            parentChildMap[parentPath] = new List<string>();
                        }

                        if (!parentChildMap[parentPath].Contains(path))
                        {
                            parentChildMap[parentPath].Add(path);
                        }
                    }
                }

                // Check parent nodes recursively until no new parent nodes need to be added
                bool hasNewPaths;
                do
                {
                    hasNewPaths = false;
                    var pathsToAdd = new HashSet<string>();

                    // Check each parent node
                    foreach (var kvp in parentChildMap)
                    {
                        var parentPath = kvp.Key;
                        var directChildren = kvp.Value;

                        // Check if all direct children are subscribed
                        bool allDirectChildrenSubscribed = directChildren.All(child =>
                            pathsToKeep.Contains(child));

                        // If all direct children are subscribed and the parent itself is not subscribed, add the parent node
                        if (allDirectChildrenSubscribed && !pathsToKeep.Contains(parentPath))
                        {
                            pathsToAdd.Add(parentPath);
                            hasNewPaths = true;
                        }
                    }

                    // Add the parent node that needs to be added to the subscription list
                    foreach (var pathToAdd in pathsToAdd)
                    {
                        pathsToKeep.Add(pathToAdd);
                    }
                } while (hasNewPaths);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while adding a parent node");
        }

        SetSubscribedPathsForCurrentRepo(pathsToKeep
            .OrderBy(path => path)
            .ToList());
    }

    private void CopyDirectory(string sourceDir, string destDir)
    {
        // Create target directory
        Directory.CreateDirectory(destDir);

        // Copy files
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, true);
        }

        // copy subdirectory
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(destDir, Path.GetFileName(dir));
            CopyDirectory(dir, destSubDir);
            // Icon handling
            DealWithIconFolder(destSubDir);
        }
    }

    /// <summary>
    /// Parse and download script dependencies (packages)
    /// </summary>
    /// <param name="repoPath">Warehouse path</param>
    /// <param name="localScriptPath">Local script path</param>
    private void ResolveScriptDependencies(string repoPath, string localScriptPath)
    {
        try
        {
            var processedFiles = new HashSet<string>();
            var processingQueue = new Queue<string>();
            
            // Determine the root directory
            string baseDestDir;
            if (File.Exists(localScriptPath))
            {
                processingQueue.Enqueue(localScriptPath);
                baseDestDir = Path.GetDirectoryName(localScriptPath) ?? localScriptPath;
            }
            else if (Directory.Exists(localScriptPath))
            {
                baseDestDir = localScriptPath;
                // Initial addition of all JS files in the directory
                foreach (var f in Directory.GetFiles(localScriptPath, "*.js", SearchOption.AllDirectories))
                {
                    processingQueue.Enqueue(f);
                }
            }
            else
            {
                return;
            }

            // Clean packages
            var targetPackagesDir = Path.Combine(baseDestDir, "packages");
            if (Directory.Exists(targetPackagesDir))
            {
                try
                {
                    Directory.Delete(targetPackagesDir, true);
                    // _logger.LogInformation($"Cleaned old dependency directory: {targetPackagesDir}");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"Failed to clean up dependent directories: {ex.Message}");
                }
            }

            // Capture imported variable names
            var regex = new System.Text.RegularExpressions.Regex(
                @"(import\s+([\w\d_$]+)\s+from\s+['""]|import\s+(?:[\w\s{},*]*?from\s+)?['""]|export\s+(?:[\w\s{},*]*?from\s+)?['""]|import\s+['""]|require\s*\(\s*['""])([^'""\n]+)(['""])");

            while (processingQueue.Count > 0)
            {
                var currentFile = processingQueue.Dequeue();
                
                // Avoid duplication of processing
                if (processedFiles.Contains(currentFile)) continue;
                processedFiles.Add(currentFile);

                try
                {
                    if (!File.Exists(currentFile)) continue;

                    var content = File.ReadAllText(currentFile);
                    var matches = regex.Matches(content);

                    foreach (System.Text.RegularExpressions.Match match in matches)
                    {
                        var originalPath = match.Groups[3].Value;
                        string? packagePath = null;

                        // Identify whether it is a package reference
                        int packageIndex = originalPath.IndexOf("packages/", StringComparison.OrdinalIgnoreCase);
                        if (packageIndex >= 0)
                        {
                            packagePath = originalPath.Substring(packageIndex).Replace('\\', '/');
                        }
                        // Identify whether it is a relative reference within packages
                        else if (originalPath.StartsWith("."))
                        {
                            // Check if the current file is in the packages directory
                            var localPackagesDir = Path.Combine(baseDestDir, "packages");
                            if (currentFile.StartsWith(localPackagesDir, StringComparison.OrdinalIgnoreCase))
                            {
                                // Calculate the repo path corresponding to the current file
                                var relToScript = Path.GetRelativePath(baseDestDir, currentFile);
                                var relDir = Path.GetDirectoryName(relToScript); // e.g. packages/utils
                                
                                if (relDir != null)
                                {
                                    var depPackagePath = Path.Combine(relDir, originalPath).Replace('\\', '/');
                                    // normalized path
                                    depPackagePath = Path.GetFullPath(Path.Combine(baseDestDir, depPackagePath));
                                    depPackagePath = Path.GetRelativePath(baseDestDir, depPackagePath).Replace('\\', '/');

                                    if (depPackagePath.StartsWith("packages/", StringComparison.OrdinalIgnoreCase))
                                    {
                                        packagePath = depPackagePath;
                                    }
                                }
                            }
                        }

                        if (packagePath != null)
                        {
                            var destPath = Path.Combine(baseDestDir, packagePath);
                            bool isCode = packagePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase);

                            // If the file does not exist, download it
                            if (!File.Exists(destPath))
                            {
                                bool downloaded = false;
                                
                                // Try to download accurately
                                if (DownloadAndQueue(repoPath, packagePath, destPath, processingQueue)) 
                                {
                                    downloaded = true;
                                }
                                // try .js
                                else if (isCode || packagePath.IndexOf('.') == -1) 
                                {
                                    // Try adding .js
                                    if (DownloadAndQueue(repoPath, packagePath + ".js", destPath + ".js", processingQueue)) downloaded = true;
                                }

                                if (!downloaded)
                                {
                                     _logger.LogWarning($"Dependency not found: {packagePath} (in {Path.GetFileName(currentFile)})");
                                }
                            }
                            else
                            {
                                // File already exists
                                if (isCode)
                                {
                                    if (!processedFiles.Contains(destPath) && !processingQueue.Contains(destPath)) processingQueue.Enqueue(destPath);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"Error analyzing file dependencies: {currentFile}, {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse script dependent on main process");
        }
    }

    private bool DownloadAndQueue(string repoPath, string sourcePath, string destPath, Queue<string> queue)
    {
        if (CheckoutRepoRootPath(repoPath, sourcePath, destPath))
        {
            queue.Enqueue(destPath);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Check out the specified path from the repository root directory
    /// </summary>
    /// Whether <returns> successfully detected </returns>
    private bool CheckoutRepoRootPath(string repoPath, string sourcePath, string destPath)
    {
         bool isGitRepo = IsGitRepository(repoPath);

        if (isGitRepo)
        {
            using var repo = new Repository(repoPath);
            var commit = repo.Head.Tip;

            if (commit == null) throw new Exception("Repository HEAD does not point to any commit");

            TreeEntry? entry = null;
            var pathParts = sourcePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            Tree currentTree = commit.Tree; // Start from ROOT tree

            for (int i = 0; i < pathParts.Length; i++)
            {
                entry = currentTree[pathParts[i]];
                if (entry == null) return false; // Path not found

                if (i < pathParts.Length - 1)
                {
                    if (entry.TargetType != TreeEntryTargetType.Tree)
                         // The middle part of the path is not a directory, indicating that the path is wrong.
                         return false;
                    currentTree = (Tree)entry.Target;
                }
            }

            if (entry == null) return false;

            if (entry.TargetType == TreeEntryTargetType.Blob)
            {
                var blob = (Blob)entry.Target;
                var dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                using var contentStream = blob.GetContentStream();
                using var fileStream = File.Create(destPath);
                contentStream.CopyTo(fileStream);
                return true;
            }
            else if (entry.TargetType == TreeEntryTargetType.Tree)
            {
                var tree = (Tree)entry.Target;
                CheckoutTree(tree, destPath, sourcePath);
                return true;
            }
            return false;
        }
        else
        {
            var potentialRoot = Directory.GetParent(repoPath)?.FullName;
            if (potentialRoot != null)
            {
                var scriptPath = Path.Combine(potentialRoot, sourcePath);
                 if (Directory.Exists(scriptPath))
                {
                    CopyDirectory(scriptPath, destPath);
                    return true;
                }
                else if (File.Exists(scriptPath))
                {
                    var dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.Copy(scriptPath, destPath, true);
                    return true;
                }
            }
            return false;
        }
    }

    private static (string firstFolder, string remainingPath) GetFirstFolderAndRemainingPath(string path)
    {
        // Check if the path is empty or contains only some characters
        if (string.IsNullOrEmpty(path))
        {
            return (string.Empty, string.Empty);
        }

        // Split paths using path separators
        string[] parts = path.Split(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);

        // Return the first folder and remaining paths
        return parts.Length > 0
            ? (parts[0], string.Join(Path.DirectorySeparatorChar, parts.Skip(1)))
            : (string.Empty, string.Empty);
    }

    public void OpenLocalRepoInWebView()
    {
        UpdateSubscribedScriptPaths();
        if (_webWindow is not { IsVisible: true })
        {
            var scriptConfig = Config.ScriptConfig;

            // Calculate width and height (default 0.7 screen width and height)
            double width = scriptConfig.WebviewWidth == 0
                ? SystemParameters.WorkArea.Width * 0.7
                : scriptConfig.WebviewWidth;

            double height = scriptConfig.WebviewHeight == 0
                ? SystemParameters.WorkArea.Height * 0.7
                : scriptConfig.WebviewHeight;

            // Calculate position (default centered)
            double left = scriptConfig.WebviewLeft == 0
                ? (SystemParameters.WorkArea.Width - width) / 2
                : scriptConfig.WebviewLeft;

            double top = scriptConfig.WebviewTop == 0
                ? (SystemParameters.WorkArea.Height - height) / 2
                : scriptConfig.WebviewTop;
            
            WindowState state = scriptConfig.WebviewState;
            var screen = SystemParameters.WorkArea;
            bool isSmallScreen = screen.Width <= 1600 || screen.Height <= 900;
            // If it is not set or has an illegal value, it will default to Normal, and for small screens, it will be maximized directly.
            if (isSmallScreen)
            {
                state = WindowState.Maximized;
            }
            else if (!Enum.IsDefined(typeof(WindowState), scriptConfig.WebviewState))
            {
                state = WindowState.Normal;
            }
            else
            {
                state = scriptConfig.WebviewState;
            }
            
            _webWindow = new WebpageWindow
            {
                Title = "Genshin Copilot Scripts | BetterGI script local central repository",
                Width = width,
                Height = height,
                Left = left,
                Top = top,
                WindowStartupLocation = WindowStartupLocation.Manual,
                WindowState = state
            };
            // Save window position and size when closing
            _webWindow.Closed += (s, e) =>
            {
                if (_webWindow != null)
                {
                    scriptConfig.WebviewLeft = _webWindow.Left;
                    scriptConfig.WebviewTop = _webWindow.Top;
                    scriptConfig.WebviewWidth = _webWindow.Width;
                    scriptConfig.WebviewHeight = _webWindow.Height;
                    scriptConfig.WebviewState = _webWindow.WindowState;
                }

                _webWindow = null;
            };

            _webWindow.Panel!.DownloadFolderPath = MapPathingViewModel.PathJsonPath;
            // _webWindow.NavigateToFile(Global.Absolute(@"Assets\Web\ScriptRepo\index.html"));
            _webWindow.Panel!.OnWebViewInitializedAction = () =>
            {
                var assetsPath = Global.Absolute(@"Assets\Web\ScriptRepo");
                _webWindow.Panel!.WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "bettergi.local",
                    assetsPath,
                    CoreWebView2HostResourceAccessKind.Allow
                );

                // _webWindow.Panel!.WebView.CoreWebView2.Navigate("https://bettergi.local/index.html");

                _webWindow.Panel!.WebView.CoreWebView2.AddHostObjectToScript("repoWebBridge", new RepoWebBridge(Config));

                // Internal and external links are opened using the default browser: handled uniformly by WebViewSetup, and only http and https addresses are allowed.
            };

            _webWindow.NavigateToUri(new Uri("https://bettergi.local/index.html"));
            _webWindow.Show();
        }
        else
        {
            _webWindow.Activate();
        }
    }

    public void OpenScriptRepoWindow()
    {
        var scriptRepoWindow = new ScriptRepoWindow { Owner = Application.Current.MainWindow };
        scriptRepoWindow.ShowDialog();
    }

    /// <summary>
    /// Process folders with icon.ico and desktop.ini
    /// </summary>
    /// <param name="folderPath"></param>
    private void DealWithIconFolder(string folderPath)
    {
        if (Directory.Exists(folderPath)
            && File.Exists(Path.Combine(folderPath, "desktop.ini")))
        {
            // Set folder attributes using the SetFileAttributes function from the Vanara library
            if (Kernel32.SetFileAttributes(folderPath, FileFlagsAndAttributes.FILE_ATTRIBUTE_READONLY))
            {
                Debug.WriteLine($"Successfully set folder to read-only: {folderPath}");
            }
            else
            {
                Debug.WriteLine($"Unable to set folder read-only: {folderPath}");
            }
        }
    }

    /// <summary>
    /// Get a list of matching files based on wildcards or regular expressions
    /// </summary>
    /// <param name="basePath">Basic path</param>
    /// <param name="pattern">Wildcard pattern or regular expression </param>
    /// <returns> Matching file path list </returns>
    private List<string> GetMatchedFiles(string basePath, string pattern)
    {
        var matchedFiles = new List<string>();

        try
        {
            // Check if it is a regular expression (starts with ^ or contains special characters)
            bool isRegex = pattern.StartsWith("^") || pattern.Contains(".*") || pattern.Contains("\\d") || pattern.Contains("\\w");

            if (isRegex)
            {
                // Use regular expression matching
                var regex = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var allFiles = Directory.GetFiles(basePath, "*", SearchOption.AllDirectories);

                foreach (var file in allFiles)
                {
                    var relativePath = Path.GetRelativePath(basePath, file);
                    if (regex.IsMatch(relativePath))
                    {
                        matchedFiles.Add(file);
                    }
                }
            }
            else
            {
                // Use wildcard matching
                var searchPattern = Path.GetFileName(pattern);
                var searchDir = Path.GetDirectoryName(pattern);

                if (string.IsNullOrEmpty(searchDir))
                {
                    // Search only in current directory
                    var files = Directory.GetFiles(basePath, searchPattern);
                    matchedFiles.AddRange(files);
                }
                else
                {
                    // Search in specified subdirectory
                    var searchPath = Path.Combine(basePath, searchDir);
                    if (Directory.Exists(searchPath))
                    {
                        var files = Directory.GetFiles(searchPath, searchPattern);
                        matchedFiles.AddRange(files);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"An error occurred while retrieving matching files: {pattern}");
        }

        return matchedFiles;
    }

    /// <summary>
    /// Backup of user files before a script update
    /// </summary>
    /// <param name="SessionDirectory">The root directory of this backup will be deleted entirely after the recovery is completed</param>
    /// <param name="ScriptDirectory">The backup directory of the script, that is, the script path under SessionDirectory</param>
    /// <param name="Files">Backed up files or directories</param>
    private sealed record ScriptFileBackup(string SessionDirectory, string ScriptDirectory, List<string> Files);

    /// <summary>
    /// The files that need to be saved in the backup script are saved to <see cref="ScriptUpdateBackupPath"/>.
    /// Each backup uses a separate directory and will not overwrite the backup left after the last interruption.
    /// </summary>
    /// <param name="scriptPath">The path of the script in the central warehouse. The caller has verified that it is a safe relative path</param>
    /// <param name="repoPath">Central Warehouse Path</param>
    /// <returns>Backup information; null</returns> when there are no files that need to be backed up
    private ScriptFileBackup? BackupScriptFiles(string scriptPath, string repoPath)
    {
        var backupFiles = new List<string>();
        var sessionDir = Path.Combine(ScriptUpdateBackupPath, $"{DateTime.Now:yyyyMMdd-HHmmss}-{ShortId.Create(null, 8)}");
        // The backup directory is created when the files are actually copied, and no empty directory is left when there are no files that need to be backed up.
        var backupScriptDir = SafePath.Combine(sessionDir, scriptPath);
        try
        {
            // Get the contents of the manifest file of the script
            string? manifestContent = null;

            // Determine warehouse type
            bool isGitRepo = IsGitRepository(repoPath);

            if (isGitRepo)
            {
                // Read from Git repository
                manifestContent = ReadFileFromGitRepository(repoPath, $"{scriptPath}/manifest.json");
                if (manifestContent == null)
                {
                    _logger.LogWarning($"The script manifest file does not exist:{scriptPath}/manifest.json");
                    return null;
                }
            }
            else
            {
                // File warehouse: reading from the file system
                var scriptManifestPath = Path.Combine(repoPath, scriptPath, "manifest.json");
                if (!File.Exists(scriptManifestPath))
                {
                    _logger.LogWarning($"The script manifest file does not exist: {scriptManifestPath}");
                    return null;
                }
                manifestContent = File.ReadAllText(scriptManifestPath);
            }

            // Parse the manifest file to obtain savedFiles
            var manifest = Manifest.FromJson(manifestContent);

            if (manifest.SavedFiles == null || manifest.SavedFiles.Length == 0)
            {
                _logger.LogInformation($"Script {scriptPath} has no files to save");
                return null;
            }

            // Get the path of the script in the user directory
            var (first, remainingPath) = GetFirstFolderAndRemainingPath(scriptPath);
            if (!PathMapper.TryGetValue(first, out var userPath))
            {
                _logger.LogWarning($"Unknown script path mapping: {scriptPath}");
                return null;
            }

            var scriptUserPath = Path.Combine(userPath, remainingPath);

            // Back up every file that needs to be saved
            foreach (var savedFileRaw in manifest.SavedFiles)
            {
                // savedFiles comes from the manifest in the repository, rejecting paths beyond the script directory.
                if (!SafePath.IsSafeRelativePath(savedFileRaw?.TrimEnd('/', '\\')))
                {
                    _logger.LogWarning("Ignore unsafe savedFiles paths: {SavedFile}", savedFileRaw);
                    continue;
                }

                // Automatically complete all directory paths ending with /
                var savedFile = savedFileRaw!;
                var fullPath = Path.Combine(scriptUserPath, savedFile.TrimEnd('/', '\\'));
                bool isDir = savedFile.EndsWith("/") || Directory.Exists(fullPath);
                if (!savedFile.EndsWith("/") && Directory.Exists(fullPath))
                {
                    savedFile += "/";
                    isDir = true;
                }

                if (isDir)
                {
                    var dirPath = Path.Combine(scriptUserPath, savedFile.TrimEnd('/', '\\'));
                    if (Directory.Exists(dirPath))
                    {
                        var destDir = Path.Combine(backupScriptDir, savedFile.TrimEnd('/', '\\'));
                        CopyDirectory(dirPath, destDir);
                        backupFiles.Add(destDir);
                    }
                    else
                    {
                        _logger.LogWarning($"The folder to be backed up does not exist: {dirPath}");
                    }
                }
                else
                {
                    var matchedFiles = GetMatchedFiles(scriptUserPath, savedFile);
                    foreach (var matchedFile in matchedFiles)
                    {
                        var relativePath = Path.GetRelativePath(scriptUserPath, matchedFile);
                        var backupFilePath = Path.Combine(backupScriptDir, relativePath);
                        var backupFileDir = Path.GetDirectoryName(backupFilePath);
                        if (!string.IsNullOrEmpty(backupFileDir) && !Directory.Exists(backupFileDir))
                        {
                            Directory.CreateDirectory(backupFileDir);
                        }

                        try
                        {
                            File.Copy(matchedFile, backupFilePath, true);
                            backupFiles.Add(backupFilePath);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, $"Backup file failed: {matchedFile}");
                        }
                    }

                    if (matchedFiles.Count == 0)
                    {
                        _logger.LogWarning($"No matching file found: {savedFile}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"An error occurred while backing up script file: {scriptPath}");
        }

        // Even if some files fail to be backed up, the backed up parts will still be returned so that they can be restored after updates.
        return backupFiles.Count > 0 ? new ScriptFileBackup(sessionDir, backupScriptDir, backupFiles) : null;
    }

    /// <summary>
    /// Restore backed up files to the specified location. Delete the backup only after all restores are successful;
    /// In other cases, the backup will be retained and will be discovered by <see cref="FindUnrestoredBackups"/> and prompt the user the next time it is started.
    /// </summary>
    /// <param name="backup">Backup before update</param>
    /// <param name="scriptPath">The path of the script in the central repository</param>
    /// <param name="repoPath">Central Warehouse Path</param>
    private void RestoreScriptFiles(ScriptFileBackup backup, string scriptPath, string repoPath)
    {
        var backupScriptDir = backup.ScriptDirectory;
        var restoredAll = false;
        try
        {
            // Get the contents of the manifest file of the script
            string? manifestContent = null;

            // Determine warehouse type
            bool isGitRepo = IsGitRepository(repoPath);

            if (isGitRepo)
            {
                // Read from Git repository
                manifestContent = ReadFileFromGitRepository(repoPath, $"{scriptPath}/manifest.json");
                if (manifestContent == null)
                {
                    _logger.LogWarning($"The script manifest file does not exist:{scriptPath}/manifest.json");
                    return;
                }
            }
            else
            {
                // File warehouse: reading from the file system
                var scriptManifestPath = Path.Combine(repoPath, scriptPath, "manifest.json");
                if (!File.Exists(scriptManifestPath))
                {
                    _logger.LogWarning($"The script manifest file does not exist: {scriptManifestPath}");
                    return;
                }
                manifestContent = File.ReadAllText(scriptManifestPath);
            }

            // Parse the manifest file to obtain savedFiles
            var manifest = Manifest.FromJson(manifestContent);

            if (manifest.SavedFiles == null || manifest.SavedFiles.Length == 0)
            {
                _logger.LogInformation($"Script {scriptPath} has no files to restore");
                return;
            }

            // Get the path of the script in the user directory
            var (first, remainingPath) = GetFirstFolderAndRemainingPath(scriptPath);
            if (!PathMapper.TryGetValue(first, out var userPath))
            {
                _logger.LogWarning($"Unknown script path mapping: {scriptPath}");
                return;
            }

            var scriptUserPath = Path.Combine(userPath, remainingPath);

            // Restore all backup files
            if (Directory.Exists(backupScriptDir))
            {
                var failedCount = 0;
                foreach (var file in Directory.GetFiles(backupScriptDir, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(backupScriptDir, file);
                    var restorePath = Path.Combine(scriptUserPath, relativePath);
                    var restoreDir = Path.GetDirectoryName(restorePath);
                    if (!string.IsNullOrEmpty(restoreDir) && !Directory.Exists(restoreDir))
                    {
                        Directory.CreateDirectory(restoreDir);
                    }

                    try
                    {
                        File.Copy(file, restorePath, true);
                    }
                    catch (Exception ex)
                    {
                        failedCount++;
                        _logger.LogError(ex, $"Failed to restore files: {file} -> {restorePath}");
                    }
                }

                restoredAll = failedCount == 0;
            }
            else
            {
                _logger.LogWarning($"The backup directory does not exist: {backupScriptDir}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"An error occurred while restoring script file: {scriptPath}");
        }
        finally
        {
            // Clean up the backup of this script: delete it only after all restorations are successful, otherwise keep it to avoid user data being lost along with the backup.
            if (restoredAll)
            {
                var cleanup = StorageFileOperations.DeletePath(backup.SessionDirectory);
                if (cleanup.SkippedFiles > 0)
                {
                    _logger.LogWarning("Cleanup script backup directory failed: {Directory}", backup.SessionDirectory);
                }
            }
            else if (Directory.Exists(backup.SessionDirectory))
            {
                _logger.LogWarning("The data backup of script {ScriptPath} could not be fully restored and has been retained in {Directory}", scriptPath, backup.SessionDirectory);
            }
        }
    }

    /// <summary>
    /// Find the script data backup directory that was left before this process was started and has not yet been restored.
    /// Backups created after this process is started belong to ongoing updates and are not counted.
    /// </summary>
    /// <param name="startedAt">Startup time of this process</param>
    public static IReadOnlyList<string> FindUnrestoredBackups(DateTimeOffset startedAt)
    {
        try
        {
            if (!Directory.Exists(ScriptUpdateBackupPath))
            {
                return [];
            }

            return Directory.GetDirectories(ScriptUpdateBackupPath)
                .Where(directory => Directory.GetCreationTimeUtc(directory) < startedAt.UtcDateTime)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
