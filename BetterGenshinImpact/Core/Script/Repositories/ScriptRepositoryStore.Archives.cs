using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Helpers;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>
/// Keep resource archives by actual reference. One copy for each warehouse <c>Snapshots\&lt;Warehouse ID&gt;\retained.json</c> index,
/// The archive block file is <c>Snapshots\&lt;Repository ID&gt;\blk_xxxx.zip</c>; source revision and content identity are only recorded in the index.
/// </summary>
public sealed partial class ScriptRepositoryStore
{
    /// The archive directory of <summary>warehouse: <c>Snapshots\&lt;Warehouse ID&gt;</c>. </summary>
    private string GetSnapshotDirectory(string repositoryId) => Path.Combine(RootDirectory, "Snapshots", repositoryId);

    /// <summary>Read the reserved archive index of the warehouse; return an empty index when no resources have been reserved, and the damaged index cannot be overwritten as an empty index. </summary>
    /// <param name="snapshotDirectory">Warehouse archive directory</param>
    internal static ScriptRetainedIndex ReadRetainedIndex(string snapshotDirectory)
    {
        var path = Path.Combine(snapshotDirectory, "retained.json");
        if (!File.Exists(path)) return new ScriptRetainedIndex();
        // The read does not take the retain lock; the writer releases the new index with atomic replacement, and the replacement during the read will only read the complete old version.
        var index = JsonConvert.DeserializeObject<ScriptRetainedIndex>(ReadText(path))
                    ?? throw new IOException("Resource archive index is empty.");
        if (index.Blocks is null || index.Revisions is null || index.Revisions.Values.Any(scopes => scopes is null))
            throw new IOException("The resource archive index format is invalid.");
        return index;
    }

    /// <summary> Check whether the resource has been reserved for this revision in the index, and the ancestor directory range can cover subsequent leaf references. </summary>
    private static bool HasRetainedResource(ScriptRetainedIndex index, string revision, string resourcePath)
        => index.Revisions.TryGetValue(revision, out var scopes)
           && scopes.Keys.Any(root => root == resourcePath || resourcePath.StartsWith(root + "/", StringComparison.Ordinal));

    /// <summary> Checks whether the resource has been reserved for the specified revision, for preview to decide whether to read the reserved archive or the current source. </summary>
    private bool HasRetainedResource(string repositoryId, string revision, string resourcePath)
        => HasRetainedResource(ReadRetainedIndex(GetSnapshotDirectory(repositoryId)), revision, resourcePath);

    /// <summary>
    /// Only the selected resources will retain the content; the content will be verified before being retained for the first time. If the verification fails, no archive will be generated.
    /// JS retains the same version of the public package and pathing subtree at the same time. Dynamic dependencies and routing interfaces can only read this fixed source.
    /// </summary>
    private async Task EnsureResourceRetainedAsync(ScriptResourceReference reference, string taskType, CancellationToken ct)
    {
        var directory = GetSnapshotDirectory(reference.RepositoryId);
        using var gate = await AcquireLockAsync("retain." + reference.RepositoryId, ct).ConfigureAwait(false);
        if (HasRetainedResource(ReadRetainedIndex(directory), reference.ApprovedRevision, "repo/" + reference.RelativePath)) return;
        var registration = GetRegistration(reference.RepositoryId);
        using var snapshot = await OpenSourceAsync(registration, reference.ApprovedRevision, ct).ConfigureAwait(false);
        await Task.Run(() => RetainFromSnapshot(directory, snapshot, reference, taskType, ct), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The current version of the fixed source is checked by the caller in the same read session, and then the resource is retained and a new reference pointing to that version is returned.
    /// Checking and retaining read the same fixed content without first releasing the source lock and then reopening it; unreviewed versions will not be retained when the source is updated during the validation period.
    /// The lock order is consistent with the first retention: retain → sources.
    /// </summary>
    /// <param name="reference">The current reference of the task; only use the warehouse and relative path </param>
    /// <param name="taskType">Resource capability type, determines the retention scope and content verification</param>
    /// <param name="verify">Check the revision and content fingerprint on the fixed snapshot, throw an exception and give up the retention if they are not consistent</param>
    /// <param name="ct">Cancel token</param>
    public async Task<ScriptResourceReference> RetainCurrentAsync(ScriptResourceReference reference, string taskType,
        Action<ScriptRepositorySnapshot> verify, CancellationToken ct = default)
    {
        reference.Validate();
        var directory = GetSnapshotDirectory(reference.RepositoryId);
        using var gate = await AcquireLockAsync("retain." + reference.RepositoryId, ct).ConfigureAwait(false);
        var registration = GetRegistration(reference.RepositoryId);
        using var snapshot = await OpenSourceAsync(registration, null, ct).ConfigureAwait(false);
        var updated = reference.WithRevision(snapshot.Revision);
        await Task.Run(() =>
        {
            verify(snapshot);
            RetainFromSnapshot(directory, snapshot, updated, taskType, ct);
        }, ct).ConfigureAwait(false);
        return updated;
    }

    /// <summary>
    /// Reserves a resource range from a pinned source session; no duplication is written when the resource has been overwritten by the revision. The caller holds the retain lock.
    /// </summary>
    /// <param name="directory">Warehouse archive directory</param>
    /// <param name="snapshot">Source read session </param> consistent with reference revision
    /// <param name="reference">Resource reference to retain</param>
    /// <param name="taskType">Resource Capability Type</param>
    /// <param name="ct">Cancel token</param>
    private void RetainFromSnapshot(string directory, ScriptRepositorySnapshot snapshot, ScriptResourceReference reference,
        string taskType, CancellationToken ct)
    {
        var sourcePath = "repo/" + reference.RelativePath;
        var index = ReadRetainedIndex(directory);
        if (HasRetainedResource(index, reference.ApprovedRevision, sourcePath)) return;
        // It will not go here when the resource is already covered by other scopes of the same revision, for example, the JS shared repo/pathing already contains this route;
        // At this time, the route text is verified when parsed by the executor.
        ValidateResourceContent(snapshot, sourcePath, taskType, ct);
        if (!index.Revisions.TryGetValue(reference.ApprovedRevision, out var scopes))
            index.Revisions[reference.ApprovedRevision] = scopes = new Dictionary<string, string>(StringComparer.Ordinal);
        Directory.CreateDirectory(directory);
        if (taskType == "javascript")
        {
            // Dynamic calls and directory queries cannot pre-list routing dependencies, so the entire pathing subtree is shared per version.
            foreach (var common in new[] { "packages", "repo/pathing" })
                if (snapshot.DirectoryExists(common) && !scopes.ContainsKey(common))
                    scopes[common] = WriteResourceArchive(index, directory, snapshot, common, ct);
        }
        scopes[sourcePath] = WriteResourceArchive(index, directory, snapshot, sourcePath, ct);
        ct.ThrowIfCancellationRequested();
        // The archive block is released in full first, and finally the index is replaced atomically; failure does not expose half of the approved version.
        // A crash when the block has been written and the index has not been updated will leave orphan blocks, which is consistent with "Do not automatically clean up the retained version" and will not be cleaned up yet.
        WriteJson(Path.Combine(directory, "retained.json"), index);
    }

    /// <summary>
    /// Verify resources before retaining for the first time: route and keyboard and mouse verification JSON syntax, JS verification list, entry and declared settings file.
    /// An exception is thrown when the verification fails, and the caller will not generate a task reference.
    /// </summary>
    private void ValidateResourceContent(ScriptRepositorySnapshot snapshot, string sourcePath, string taskType,
        CancellationToken ct)
    {
        var isDirectory = snapshot.DirectoryExists(sourcePath);
        if (!isDirectory && !snapshot.FileExists(sourcePath))
            throw new FileNotFoundException("Resource does not exist in source version:" + sourcePath["repo/".Length..]);
        if (taskType == "javascript")
        {
            if (!isDirectory) throw new IOException("JS project verification failed: The selected resource is not a directory.");
            // Manifest verification requires a real directory, which needs to be decompressed to a short temporary directory under the root of the resource area and deleted after verification.
            var temporary = Path.Combine(RootDirectory, ShortId.NewTemporaryName());
            try
            {
                if (ExtractFiles(snapshot, sourcePath, temporary, false, ct) == 0)
                    throw new IOException("The resource directory is empty and empty projects cannot be confirmed.");
                ValidateJavaScriptProject(temporary);
            }
            finally { TryDeleteOwnedDirectory(temporary); }
            return;
        }
        // Only the JSON syntax of the route body is verified, and the specific task protocol continues to be interpreted by each capability executor.
        var files = isDirectory ? snapshot.EnumerateFiles(sourcePath).Select(entry => entry.Path).ToArray() : [sourcePath];
        if (files.Length == 0) throw new IOException("The resource directory is empty and empty resources cannot be confirmed.");
        foreach (var file in files.Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            Newtonsoft.Json.Linq.JToken.Parse(snapshot.ReadText(file));
        }
    }

    /// <summary>
    /// Resource ranges are written as archive blocks and registered in the index; ranges with the same content identity reuse existing blocks across revisions.
    /// The caller holds the retain lock; the block file first writes a temporary file of the same level, and then renames it to <c>blk_xxxx.zip</c> after it is complete.
    /// </summary>
    private static string WriteResourceArchive(ScriptRetainedIndex index, string directory,
        ScriptRepositorySnapshot snapshot, string sourcePath, CancellationToken ct)
    {
        var identity = Hash(sourcePath + "\0" + snapshot.GetContentIdentity(sourcePath));
        foreach (var block in index.Blocks)
            if (block.Value == identity && File.Exists(Path.Combine(directory, block.Key + ".zip")))
                return block.Key;
        string blockId;
        do blockId = ShortId.Create("blk");
        while (index.Blocks.ContainsKey(blockId) || File.Exists(Path.Combine(directory, blockId + ".zip")));
        var destination = Path.Combine(directory, blockId + ".zip");
        var temporary = Path.Combine(directory, ShortId.NewTemporaryName());
        try
        {
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var isDirectory = snapshot.DirectoryExists(sourcePath);
                if (isDirectory) archive.CreateEntry(sourcePath + "/");
                var files = isDirectory ? snapshot.EnumerateFiles(sourcePath)
                    : [new ScriptRepositoryEntry(sourcePath, 0, snapshot.LastWriteTime)];
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = archive.CreateEntry(file.Path, CompressionLevel.Fastest);
                    var date = file.LastWriteTime;
                    entry.LastWriteTime = date.Year is >= 1980 and <= 2107 ? new DateTimeOffset(date) : new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var input = snapshot.OpenRead(file.Path);
                    using var output = entry.Open();
                    input.CopyTo(output);
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
            index.Blocks[blockId] = identity;
            return blockId;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>
    /// Preview only extracts the manifest, settings and README to the throwaway directory <c>Previews\pv_xxxxxxxx</c>, without preserving the source version or extracting the full project.
    /// When opening the HTML settings page, extract the entire settings page directory and check the number of files and the maximum size limit.
    /// The caller holds the returned lease until the interface no longer reads the README or settings page; the preview directory left by the process crash will not be cleared yet.
    /// </summary>
    public async Task<ScriptPreviewLease> PreparePreviewAsync(ScriptResourceReference reference, CancellationToken ct = default,
        bool includeSettingsPage = false)
    {
        reference.Validate();
        using var snapshot = await OpenResourceReadAsync(reference, ct).ConfigureAwait(false);
        var root = "repo/" + reference.RelativePath;
        // Each preview uses an independent directory, and the old lease is released separately when switching selections, and no preview lock is required.
        var directory = Path.Combine(RootDirectory, "Previews", ShortId.Create("pv", 8));
        return await Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(directory);
                WritePreview("manifest.json");
                var manifest = Project.Manifest.FromJson(File.ReadAllText(Path.Combine(directory, "manifest.json")));
                if (!string.IsNullOrWhiteSpace(manifest.SettingsUi)) WritePreview(manifest.SettingsUi);
                if (snapshot.FileExists(root + "/README.md")) WritePreview("README.md");
                if (includeSettingsPage && !string.IsNullOrWhiteSpace(manifest.SettingsHtml))
                {
                    var entry = ScriptSettingsHtmlPage.NormalizeEntry(manifest.SettingsHtml);
                    var slash = entry.LastIndexOf('/');
                    var files = snapshot.EnumerateFiles(slash < 0 ? root : root + "/" + entry[..slash]);
                    ScriptSettingsHtmlPage.CheckLimits(files.Select(file => file.Length).ToArray());
                    foreach (var file in files) WritePreview(file.Path[(root.Length + 1)..]);
                }
                ct.ThrowIfCancellationRequested();
                return new ScriptPreviewLease(directory, () => TryDeleteOwnedDirectory(directory));
            }
            catch
            {
                TryDeleteOwnedDirectory(directory);
                throw;
            }

            // Only write the files required for this form. The complete entry, modules and pictures will be retained until the addition is confirmed.
            void WritePreview(string relative)
            {
                ct.ThrowIfCancellationRequested();
                var path = SafeCombine(directory, relative);
                var bytes = snapshot.ReadBytes(root + "/" + ScriptRepositorySnapshot.NormalizePath(relative));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
        }, ct).ConfigureAwait(false);
    }
}
