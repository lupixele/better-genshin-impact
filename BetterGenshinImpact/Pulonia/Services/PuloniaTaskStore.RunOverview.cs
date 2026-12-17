using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Read-only access required for cross-instance display of execution records (Coordinated Design 6.5): <c>state.json</c> of other instances, modification tags of the shared history directory,
/// and finding runs in shared history by run ID. All read-only, no waiting for the storage gate, no access to <c>.writer.lock</c>:
/// The writer commits with atomic replacement, the reader opens with <see cref="FileShare.Read"/> | <see cref="FileShare.Delete"/>, and always reads the complete old or new version.
/// </summary>
public sealed partial class PuloniaTaskStore
{
    /// <summary>Run history directory name, relative to User/Pulonia. </summary>
    private const string HistoryDirectoryName = "history";

    /// <summary>
    /// The modification mark of the shared history directory: <c>history</c> The last writing time and number of historical files in the directory and the planned directories below it.
    /// Adding, deleting or replacing historical files will change the writing time of the directory, supplemented by the number of files; only the directory metadata is read, not the file content.
    /// </summary>
    /// <returns>Modify mark; if the history directory does not exist, it will be an empty string </returns>
    public string GetHistoryStamp()
    {
        var root = new DirectoryInfo(Path.Combine(RootDirectory, HistoryDirectoryName));
        if (!root.Exists)
            return string.Empty;
        var builder = new StringBuilder();
        builder.Append(root.LastWriteTimeUtc.Ticks);
        foreach (var directory in root.EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            builder.Append('|').Append(directory.Name)
                .Append(':').Append(directory.LastWriteTimeUtc.Ticks)
                .Append(':').Append(directory.EnumerateFiles("*.json").Count());
        }
        return builder.ToString();
    }

    /// <summary>
    /// List the existing <c>state.json</c> and their modification marks (file length and last writing time) in each instance directory except this instance, sorted by directory name.
    /// Only file metadata is read; the running status of this instance is provided in real time by the task service in memory and is not listed here.
    /// </summary>
    /// <param name="currentInstanceKey">The instance key of this instance</param>
    /// <returns>Running status files of other instances</returns>
    internal IReadOnlyList<PuloniaInstanceStateFile> ListOtherInstanceStateFiles(string currentInstanceKey)
    {
        var root = new DirectoryInfo(Path.Combine(RootDirectory, InstancesDirectoryName));
        if (!root.Exists)
            return [];
        var own = PuloniaInstanceKey.ToDirectoryName(currentInstanceKey);
        var files = new List<PuloniaInstanceStateFile>();
        foreach (var directory in root.EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if (string.Equals(directory.Name, own, StringComparison.OrdinalIgnoreCase))
                continue;
            // There may be only instance settings in the instance directory, and instances that have not been run have no running status.
            var file = new FileInfo(Path.Combine(directory.FullName, StateFileName));
            if (!file.Exists)
                continue;
            files.Add(new PuloniaInstanceStateFile(directory.Name, file.FullName,
                file.Length + ":" + file.LastWriteTimeUtc.Ticks));
        }
        return files;
    }

    /// <summary>
    /// Read-only reads the running status file of another instance: it does not wait for the storage gate, does not take the write lock, and does not restore from backup; if it cannot be read, the caller skips and explains.
    /// </summary>
    /// Full path to <param name="path">state.json</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Running status; null when the file no longer exists</returns>
    /// <exception cref="PuloniaTaskValidationException">Invalid file format</exception>
    internal static async Task<PuloniaTaskState?> ReadInstanceStateAsync(string path, CancellationToken ct)
        => await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json ? PuloniaTaskJson.ReadState(json) : null;

    /// <summary>
    /// Find a complete history (including snapshots) in the shared history by run ID only: runs archived by other instances after this instance was started are not in the task service's resident index.
    /// The continuation of this type of runtime is read accordingly. It only checks whether there is a file with the same name in each plan directory and does not wait for the write gate.
    /// </summary>
    /// <param name="runId">Run ID</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>History record; null if not available, throws </returns> if damaged
    public async Task<PuloniaTaskRunRecord?> FindHistoryRecordAsync(string runId, CancellationToken ct = default)
    {
        PuloniaTaskValidator.ValidateId(runId, "history/run_id");
        var root = Path.Combine(RootDirectory, HistoryDirectoryName);
        if (!Directory.Exists(root))
            return null;
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(directory, runId + ".json");
            if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json)
                return ReadHistoryJson(path, json);
        }
        return null;
    }
}
