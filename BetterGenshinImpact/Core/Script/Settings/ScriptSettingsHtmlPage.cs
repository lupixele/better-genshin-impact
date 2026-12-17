using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Core.Script.Repositories;

namespace BetterGenshinImpact.Core.Script.Settings;

/// <summary>
/// The script declares the HTML settings page via manifest.settings_html.
/// The directory where the entrance is located is the root directory of the page website. Only files in this directory with extensions in the whitelist will be provided to the page.
/// </summary>
public sealed class ScriptSettingsHtmlPage
{
    /// <summary>The maximum size of a single file. </summary>
    public const long MaxFileBytes = 10L * 1024 * 1024;

    /// <summary>The upper limit of the number of files in the warehouse resource setting page directory. </summary>
    public const int MaxFileCount = 500;

    /// <summary>The upper limit of the total size of the warehouse resource settings page directory. </summary>
    public const long MaxTotalBytes = 20L * 1024 * 1024;

    /// <summary>The directory name of the address is reserved. Files in subdirectories with the same name in the page directory will not be provided to the page. </summary>
    public const string ReservedDirectory = "__bgi";

    /// <summary>Extensions that can be provided to the page and its Content-Type. </summary>
    internal static readonly IReadOnlyDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".html"] = "text/html; charset=utf-8",
            [".htm"] = "text/html; charset=utf-8",
            [".js"] = "text/javascript; charset=utf-8",
            [".mjs"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8",
            [".json"] = "application/json; charset=utf-8",
            [".map"] = "application/json; charset=utf-8",
            [".txt"] = "text/plain; charset=utf-8",
            [".svg"] = "image/svg+xml",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".ico"] = "image/x-icon",
            [".woff"] = "font/woff",
            [".woff2"] = "font/woff2",
            [".ttf"] = "font/ttf",
            [".otf"] = "font/otf",
            [".wasm"] = "application/wasm",
            [".mp3"] = "audio/mpeg",
            [".ogg"] = "audio/ogg",
            [".wav"] = "audio/wav",
            [".mp4"] = "video/mp4",
            [".webm"] = "video/webm",
        };

    /// <summary>Set the full path of the page directory (the directory where the entry is located). </summary>
    public string PageDirectory { get; }

    /// <summary>Entry file name, located in the settings page directory. </summary>
    public string EntryFile { get; }

    /// <summary>The virtual host name used by the page; it is the same every time the same project is opened, and the web page storage is isolated according to it. </summary>
    public string HostName { get; }

    /// <summary>The name of the script in the manifest. </summary>
    public string ScriptName { get; }

    /// <summary>Script version in manifest. </summary>
    public string ScriptVersion { get; }

    /// <summary>Inlet address. </summary>
    public Uri EntryUri => new($"https://{HostName}/{Uri.EscapeDataString(EntryFile)}");

    private ScriptSettingsHtmlPage(string pageDirectory, string entryFile, string hostName, string scriptName,
        string scriptVersion)
    {
        PageDirectory = pageDirectory;
        EntryFile = entryFile;
        HostName = hostName;
        ScriptName = scriptName;
        ScriptVersion = scriptVersion;
    }

    /// <summary>
    /// Parse the settings page by manifest, check that the entry exists and there are no links on the path.
    /// </summary>
    /// <param name="projectDirectory">JS project directory; the warehouse resource is the preview directory of the settings page extracted. </param>
    /// <param name="manifest">Project list, SettingsHtml cannot be empty. </param>
    /// <param name="identity">Determines the project identity of the hostname; when empty, the project directory is used. </param>
    /// <exception cref="ArgumentException">settings_html path is invalid. </exception>
    /// <exception cref="IOException">The entry does not exist or there is a link on the path. </exception>
    public static ScriptSettingsHtmlPage Resolve(string projectDirectory, Manifest manifest, string? identity = null)
    {
        var root = Path.GetFullPath(projectDirectory);
        var entry = NormalizeEntry(manifest.SettingsHtml);
        if (HasReparsePoint(root, entry))
            throw new IOException("The settings page path cannot contain links:" + manifest.SettingsHtml);
        if (!File.Exists(Path.Combine(root, entry)))
            throw new FileNotFoundException("The settings page specified by manifest does not exist:" + manifest.SettingsHtml);

        var slash = entry.LastIndexOf('/');
        var directory = slash < 0 ? root : Path.Combine(root, entry[..slash]);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes((identity ?? "local:" + root).ToUpperInvariant()));
        var hostName = $"ss-{Convert.ToHexString(hash, 0, 8).ToLowerInvariant()}.bettergi.local";
        return new ScriptSettingsHtmlPage(directory, entry[(slash + 1)..], hostName, manifest.Name, manifest.Version);
    }

    /// <summary>
    /// Specification settings_html: relative path within the project, excluding .., with an extension of .html or .htm.
    /// </summary>
    /// <returns> Relative paths separated by /. </returns>
    /// <exception cref="ArgumentException">The path is illegal. </exception>
    public static string NormalizeEntry(string settingsHtml)
    {
        try
        {
            var entry = ScriptRepositorySnapshot.NormalizePath(settingsHtml);
            if (entry.Length > 0 && Path.GetExtension(entry).ToLowerInvariant() is ".html" or ".htm")
                return entry;
        }
        catch (ArgumentException)
        {
            // Uniform reporting of errors below
        }

        throw new ArgumentException("settings_html must be a relative path to a .html or .htm file within the project:" + settingsHtml);
    }

    /// <summary>
    /// Check the number and size of files in the directory on the warehouse resource settings page; the local directory is read directly and is not subject to this restriction.
    /// </summary>
    /// <param name="fileSizes">Number of bytes for each file in the directory. </param>
    /// <exception cref="IOException">Exceeds the upper limit. </exception>
    public static void CheckLimits(IReadOnlyCollection<long> fileSizes)
    {
        if (fileSizes.Count > MaxFileCount)
            throw new IOException($"The settings page directory can contain at most {MaxFileCount} files, currently {fileSizes.Count}.");
        if (fileSizes.Any(size => size > MaxFileBytes))
            throw new IOException("A single file in the settings page directory cannot exceed 10 MB.");
        if (fileSizes.Sum() > MaxTotalBytes)
            throw new IOException("The total size of the settings page directory cannot exceed 20 MB.");
    }

    /// <summary>
    /// Resolve the address path requested by the page to the file in the settings page directory.
    /// Returns null if it is out of bounds, in a reserved directory, the extension is not in the whitelist, there is a link on the path, or the upper size limit is exceeded.
    /// </summary>
    /// <param name="urlPath">Decoded address path, such as /css/style.css; / represents the entry. </param>
    /// <returns>Full path to the file. </returns>
    public string? ResolveFile(string urlPath)
    {
        string relative;
        try
        {
            var path = urlPath.TrimStart('/');
            relative = ScriptRepositorySnapshot.NormalizePath(path.Length == 0 ? EntryFile : path);
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (relative.Split('/')[0].Equals(ReservedDirectory, StringComparison.OrdinalIgnoreCase)
            || !ContentTypes.ContainsKey(Path.GetExtension(relative))
            || HasReparsePoint(PageDirectory, relative))
            return null;

        var file = new FileInfo(Path.Combine(PageDirectory, relative));
        return file.Exists && file.Length <= MaxFileBytes ? file.FullName : null;
    }

    /// <summary>
    /// Check whether directories and files on relative paths are links step by step to prevent content outside the directory from being read through links.
    /// </summary>
    private static bool HasReparsePoint(string root, string relative)
    {
        var path = root;
        foreach (var segment in relative.Split('/'))
        {
            path = Path.Combine(path, segment);
            if (Path.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                return true;
        }

        return false;
    }
}
