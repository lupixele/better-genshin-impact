using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Unified calculation of stable SHA-256 resource fingerprints for file, JS project, and directory references.
/// Local resources, warehouse fixed snapshots, task creation, run preparation, update check and continuation are all called here only;
/// The output is byte-for-byte consistent with the resource_version in the saved plan, and adjustments to the implementation cannot change the results.
/// </summary>
public static class PuloniaTaskResourceFingerprint
{
    /// <summary>The JS version is only determined by the two files in the root directory; the order is fixed to a stable order of relative paths. </summary>
    private static readonly string[] _javaScriptResourceFileNames = ["main.js", "manifest.json"];

    /// <summary>The upper limit of the number of resources that can be referenced by the warehouse directory and participate in fingerprinting. If it exceeds the limit, it will refuse to generate fingerprints for part of the list. </summary>
    private const int MaxRepositoryDirectoryResourceCount = 10000;

    /// <summary>Compute the fingerprint of the original content: SHA-256 lowercase hexadecimal. </summary>
    public static string ComputeContentVersion(byte[] content)
        => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>
    /// Compute stable fingerprints on normalized manifest text.
    /// </summary>
    public static string ComputeTextVersion(string value)
        => ComputeContentVersion(Encoding.UTF8.GetBytes(value));

    /// <summary>
    /// Calculate the fingerprint of the list: write each item as "relative path\0fingerprint\n" and then calculate the fingerprint as a whole.
    /// This format is shared by JS projects, directory references, and directory groupings in run preparations, and the caller is responsible for passing in a stable order.
    /// </summary>
    /// <param name="entries">Relative paths and corresponding fingerprints arranged in stable order</param>
    public static string ComputeManifestVersion(IEnumerable<(string RelativePath, string? Version)> entries)
    {
        var manifest = new StringBuilder();
        foreach (var (relativePath, version) in entries)
            manifest.Append(relativePath).Append('\0').Append(version).Append('\n');
        return ComputeTextVersion(manifest.ToString());
    }

    /// <summary>Only calculate the content fingerprint of manifest.json and main.js in the root directory; no other files are scanned or read. </summary>
    public static Task<string> ComputeJavaScriptVersionAsync(string directory, CancellationToken ct = default)
        => Task.Run(() => ComputeDirectoryVersionAsync(directory, GetJavaScriptResourceFiles(directory, ct), ct), ct);

    /// <summary>Locate the only two versions of JS files and retain reparse point protection; missing files cannot generate partial or empty versions. </summary>
    public static IReadOnlyList<string> GetJavaScriptResourceFiles(string directory, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(directory);
        var attributes = File.GetAttributes(root);
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("JS projects must be ordinary directories and cannot directly point to files or reparse points.");

        // Necessary files are read directly. Changes or reading failures in other scripts, assets, and running data are not involved in version determination.
        var files = new string[_javaScriptResourceFileNames.Length];
        for (var index = 0; index < files.Length; index++)
        {
            ct.ThrowIfCancellationRequested();
            var file = Path.Combine(root, _javaScriptResourceFileNames[index]);
            var fileAttributes = File.GetAttributes(file);
            if ((fileAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException($"JS version file{_javaScriptResourceFileNames[index]}Must be a normal file.");
            files[index] = file;
        }
        return files;
    }

    /// <summary>
    /// Calculate the content fingerprint of a single file.
    /// </summary>
    public static async Task<string> ComputeFileVersionAsync(string path, CancellationToken ct = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false))
            .ToLowerInvariant();
    }

    /// <summary>
    /// Calculate directory fingerprints based on stable relative paths and file contents.
    /// </summary>
    public static async Task<string> ComputeDirectoryVersionAsync(string directory,
        IEnumerable<string> orderedFiles, CancellationToken ct = default)
    {
        var entries = new List<(string RelativePath, string? Version)>();
        foreach (var file in orderedFiles)
        {
            ct.ThrowIfCancellationRequested();
            var hash = await ComputeFileVersionAsync(file, ct).ConfigureAwait(false);
            entries.Add((NormalizeRelativePath(directory, file), hash));
        }
        return ComputeManifestVersion(entries);
    }

    /// <summary>
    /// Resource fingerprints are calculated on fixed-version warehouse snapshots, using the same algorithm as local resources:
    /// JS only looks at main.js and manifest.json. The single file is the text fingerprint, and the directory is the JSON resource list fingerprint.
    /// </summary>
    /// <param name="snapshot"> Fixed version of read session </param>
    /// <param name="relativePath">Resource path relative to the warehouse repo/ content directory</param>
    /// <param name="taskType">Resource Capability Type</param>
    /// <param name="recursive">Whether the directory reference contains subdirectories</param>
    /// Whether <param name="directory"> is a directory reference </param>
    public static string ComputeRepositoryVersion(ScriptRepositorySnapshot snapshot, string relativePath, string taskType,
        bool recursive = true, bool directory = false)
    {
        relativePath = ScriptRepositorySnapshot.NormalizePath(relativePath);
        var root = "repo/" + relativePath;
        if (taskType == "javascript")
            return ComputeManifestVersion(_javaScriptResourceFileNames.Select(name =>
                (name, (string?)ComputeContentVersion(snapshot.ReadBytes(root + "/" + name)))));
        if (!directory) return ComputeContentVersion(snapshot.ReadBytes(root));
        var files = ScriptRepositoryStore.ListDirectoryResources(snapshot, relativePath, recursive);
        if (files.Count == 0 || files.Count > MaxRepositoryDirectoryResourceCount)
            throw new IOException("There are no resources in the directory or the number of resources exceeds the safe limit.");
        return ComputeManifestVersion(files.Select(file =>
            (file, (string?)ComputeContentVersion(snapshot.ReadBytes(root + "/" + file)))));
    }

    /// <summary>
    /// Unify relative path separators to ensure that fingerprints do not depend on the Windows path display format.
    /// </summary>
    public static string NormalizeRelativePath(string directory, string file)
        => Path.GetRelativePath(directory, file).Replace('\\', '/');
}
