using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Read and decompress the plug-in installation package. zip's plugin.json is located in the root directory or the only top-level directory; nupkg's plugin file is located in the plugin/ directory.
/// The paths in the installation package are always verified and decompression outside the target directory is refused.
/// </summary>
internal static class PluginPackageReader
{
    /// <summary>
    /// The maximum total size after decompression.
    /// </summary>
    private const long MaxTotalBytes = 1L << 30;

    /// <summary>
    /// Manifest file name.
    /// </summary>
    private const string ManifestFileName = "plugin.json";

    /// <summary>
    /// Check the installation package and read the manifest.
    /// </summary>
    /// <param name="filePath">Installation package path. </param>
    /// <exception cref="InvalidDataException"> is not a plug-in installation package, or the path in the package is unsafe or exceeds the upper limit of size. </exception>
    public static PluginPackage Read(string filePath)
    {
        using var archive = ZipFile.OpenRead(filePath);
        var entries = Index(archive);
        var root = FindRoot(entries, filePath);

        // Verify the path and total size of all plug-in files
        var relativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var (name, entry) in Files(entries, root))
        {
            var relative = name[root.Length..];
            if (!SafePath.IsSafeRelativePath(relative))
            {
                throw new InvalidDataException($"The path '{name}' in the installation package is unsafe.");
            }

            totalBytes += entry.Length;
            if (totalBytes > MaxTotalBytes)
            {
                throw new InvalidDataException("The installation package exceeds 1 GB after decompression.");
            }

            relativePaths.Add(relative);
        }

        PluginManifest manifest;
        try
        {
            using var stream = entries[root + ManifestFileName].Open();
            manifest = JsonSerializer.Deserialize<PluginManifest>(stream, Global.ManifestJsonOptions)
                       ?? throw new InvalidDataException("The plugin list is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Plug-in manifest format error: {e.Message}", e);
        }

        var error = PluginCompatibility.Check(manifest, path => relativePaths.Contains(Normalize(path)));
        return new PluginPackage(filePath, root, manifest, error, relativePaths.Count, totalBytes);
    }

    /// <summary>
    /// Extract the plug-in files in the installation package to the target directory.
    /// </summary>
    /// <param name="package">Checked installation package. </param>
    /// <param name="targetDirectory">Target directory, created if it does not exist. </param>
    public static void Extract(PluginPackage package, string targetDirectory)
    {
        using var archive = ZipFile.OpenRead(package.FilePath);
        Directory.CreateDirectory(targetDirectory);
        foreach (var (name, entry) in Files(Index(archive), package.Root))
        {
            // SafePath.Combine is verified again to prevent the installation package from being replaced after checking.
            var destination = SafePath.Combine(targetDirectory, name[package.Root.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: true);
        }
    }

    /// <summary>
    /// Index archive entries by uniform /-delimited names.
    /// </summary>
    private static Dictionary<string, ZipArchiveEntry> Index(ZipArchive archive)
    {
        var result = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            result[Normalize(entry.FullName)] = entry;
        }

        return result;
    }

    /// <summary>
    /// Find the root directory prefix of the plugin file.
    /// </summary>
    private static string FindRoot(Dictionary<string, ZipArchiveEntry> entries, string filePath)
    {
        if (filePath.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
        {
            return entries.ContainsKey("plugin/" + ManifestFileName)
                ? "plugin/"
                : throw new InvalidDataException("NuGet 包中没有 plugin/plugin.json，不是 BetterGI 插件。");
        }

        if (entries.ContainsKey(ManifestFileName))
        {
            return string.Empty;
        }

        var topDirectories = entries.Keys
            .Where(name => name.Contains('/'))
            .Select(name => name[..(name.IndexOf('/') + 1)])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (topDirectories.Count == 1 && entries.ContainsKey(topDirectories[0] + ManifestFileName))
        {
            return topDirectories[0];
        }

        throw new InvalidDataException("There is no plugin.json in the installation package, and it is not a BetterGI plug-in.");
    }

    /// <summary>
    /// File entries under the root directory prefix (directory entries are skipped).
    /// </summary>
    private static IEnumerable<(string Name, ZipArchiveEntry Entry)> Files(Dictionary<string, ZipArchiveEntry> entries,
        string root)
        => entries
            .Where(kv => kv.Key.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !kv.Key.EndsWith('/'))
            .Select(kv => (kv.Key, kv.Value));

    /// <summary>
    /// Always use / as the delimiter.
    /// </summary>
    private static string Normalize(string path) => path.Replace('\\', '/');
}
