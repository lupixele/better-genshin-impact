using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Helpers;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>
/// Confirm to reserve resources and prepare an isolated JS-writable directory.
/// The route and keyboard and mouse read the text directly from the retained archive without generating an extraction cache; the resource fingerprint is calculated uniformly by Pulonia's PuloniaTaskResourceFingerprint.
/// </summary>
public sealed partial class ScriptRepositoryStore
{
    /// <summary>
    /// Lists the JSON resources in a repository directory reference, returning paths relative to the directory using forward slashes, sorted by case-ignoring ordinal numbers.
    /// Directory fingerprints, run preparation and creation tasks share this list and sequence to ensure that the same directory gets the same fingerprint.
    /// </summary>
    /// <param name="snapshot"> Fixed version of read session </param>
    /// <param name="relativePath">Directory path relative to the warehouse repo/ content directory</param>
    /// Whether <param name="recursive"> contains subdirectory </param>
    public static IReadOnlyList<string> ListDirectoryResources(ScriptRepositorySnapshot snapshot, string relativePath,
        bool recursive)
    {
        var root = "repo/" + ScriptRepositorySnapshot.NormalizePath(relativePath);
        return snapshot.EnumerateFiles(root).Where(e => e.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Path[(root.Length + 1)..]).Where(p => recursive || !p.Contains('/'))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Ensure that the resource has been retained in the archive; verify the content when retaining it for the first time. If the verification fails, no task reference will be generated.
    /// Afterwards, the route and keyboard and mouse read the text from <see cref="OpenApprovedAsync"/>, and JS prepares the directory from <see cref="AcquireWorkspaceAsync"/>.
    /// </summary>
    public async Task RetainAsync(ScriptResourceReference reference, string taskType, CancellationToken ct = default)
    {
        reference.Validate();
        await EnsureResourceRetainedAsync(reference, taskType, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Write a range of files in the fixed snapshot to the target directory and return the number of files written.
    /// When keepPrefix is ​​false, the range prefix is ​​removed; when it is true, the complete relative path to the warehouse is retained.
    /// </summary>
    private static int ExtractFiles(ScriptRepositorySnapshot snapshot, string sourceRoot, string targetRoot,
        bool keepPrefix, CancellationToken ct)
    {
        var count = 0;
        foreach (var entry in snapshot.EnumerateFiles(sourceRoot))
        {
            ct.ThrowIfCancellationRequested();
            var path = SafeCombine(targetRoot, keepPrefix ? entry.Path : entry.Path[(sourceRoot.Length + 1)..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var input = snapshot.OpenRead(entry.Path))
            using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                input.CopyTo(output);
            count++;
        }
        return count;
    }

    /// <summary>Verify the decompressed JS project: manifest, entry, library and saved_files, and declared settings files. </summary>
    /// <param name="content">Project root directory</param>
    /// <returns>Parsed project list</returns>
    private static Manifest ValidateJavaScriptProject(string content)
    {
        try
        {
            var manifest = Manifest.FromJson(File.ReadAllText(Path.Combine(content, "manifest.json")));
            SafeCombine(content, manifest.Main);
            manifest.Validate(content);
            if (manifest.Library is null || manifest.SavedFiles is null)
                throw new IOException("library and saved_files cannot be null.");
            // The settings definition is verified along with the complete code, and an item that cannot open the settings form cannot be confirmed.
            if (!string.IsNullOrWhiteSpace(manifest.SettingsUi)
                && !File.Exists(SafeCombine(content, manifest.SettingsUi)))
                throw new FileNotFoundException("The settings file specified by manifest does not exist.");
            manifest.LoadSettingItems(content);
            // The HTML settings page also checks the entry and directory limit when confirming, and can be extracted according to the same rules when opening the settings.
            if (!string.IsNullOrWhiteSpace(manifest.SettingsHtml))
            {
                var page = ScriptSettingsHtmlPage.Resolve(content, manifest);
                ScriptSettingsHtmlPage.CheckLimits(Directory
                    .EnumerateFiles(page.PageDirectory, "*", SearchOption.AllDirectories)
                    .Select(file => new FileInfo(file).Length).ToArray());
            }
            return manifest;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { throw new IOException("JS project verification failed:" + ex.Message, ex); }
    }

    /// <summary>
    /// Locate files within the controlled root directory: normalize externally given relative paths (repository paths, manifest statements, saved_files) and refuse to go beyond the root directory.
    /// The root directory is a temporary, preview or working directory created by the program. There will be no links, so re-parsing points are no longer checked step by step.
    /// </summary>
    internal static string SafeCombine(string root, string relative)
    {
        relative = ScriptRepositorySnapshot.NormalizePath(relative);
        var path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsWithin(root, path)) throw new IOException("The resource path escapes outside the root directory.");
        return path;
    }

    /// <summary>
    /// Delete the program's temporary directory in the resource area; only retain the "located in the resource area" boundary check and no longer pre-enumerate all files.
    /// When recursive deletion encounters a directory link, it only deletes the link itself and does not enter the link target.
    /// </summary>
    private void DeleteOwnedDirectory(string path)
    {
        path = Path.GetFullPath(path);
        if (!IsWithin(RootDirectory, path) || path.Equals(RootDirectory, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Refuse to delete directories outside the resource area.");
        Directory.Delete(path, true);
    }

    /// <summary>Try your best to delete the temporary directory in the resource area; if the directory does not exist or the deletion fails, the remainder will be retained and the original exception will not be overwritten. </summary>
    private void TryDeleteOwnedDirectory(string path)
    {
        try { if (Directory.Exists(path)) DeleteOwnedDirectory(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// JS working directory mirror warehouse relative path: <c>Workspaces\&lt;Warehouse ID&gt;\&lt;Resource relative path &gt;</c>,
    /// Users can directly find the script's saved_files data.
    /// Not supported yet: Nested JS projects in the warehouse, or two project paths that differ only in upper and lower case, will fall into the same directory.
    /// </summary>
    private string GetWorkspaceDirectory(ScriptResourceReference reference)
        => SafeCombine(Path.Combine(RootDirectory, "Workspaces", reference.RepositoryId), reference.RelativePath);

    /// <summary>
    /// Obtain the working directory shared by the warehouse and script, and keep it exclusive across processes until the execution exits.
    /// The working directory lock is the same level as <c>&lt;Directory name&gt;.lock</c>. It will not be affected when the directory is replaced. It will be retained for reuse next time.
    /// When another run (perhaps from another BetterGI instance) is using the same script, wait for <see cref="WorkspaceLockTimeout"/> before explicitly reporting an error.
    /// </summary>
    public async Task<ScriptWorkspaceLease> AcquireWorkspaceAsync(ScriptResourceReference reference, CancellationToken ct = default)
    {
        await RetainAsync(reference, "javascript", ct).ConfigureAwait(false);
        var directory = GetWorkspaceDirectory(reference);
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
        var gate = await AcquireFileLockAsync(directory + ".lock", ct, WorkspaceLockTimeout,
            $"Another run (perhaps from another BetterGI instance) is using the working directory of script '{reference.RelativePath}',"
            + $"Still not released after waiting {WorkspaceLockTimeout.TotalSeconds:0} seconds. Please wait for it to finish before running again.").ConfigureAwait(false);
        try
        {
            using var snapshot = await OpenApprovedAsync(reference, ct).ConfigureAwait(false);
            await Task.Run(() => PrepareWorkspace(directory, snapshot, reference.RelativePath, ct), ct).ConfigureAwait(false);
            return new ScriptWorkspaceLease(directory, gate);
        }
        catch { gate.Dispose(); throw; }
    }

    /// <summary>
    /// Prepare a writable copy from a preserved archive and restore claimed user data; archive contents always remain immutable.
    /// The temporary directory and the old directory backup are placed at the same level. The name has nothing to do with the project name and is shorter than the official directory.
    /// </summary>
    private void PrepareWorkspace(string directory, ScriptRepositorySnapshot snapshot, string relativePath, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(directory)!;
        var temporary = Path.Combine(parent, ShortId.NewTemporaryName());
        var backup = Path.Combine(parent, ShortId.NewTemporaryName(".old"));
        try
        {
            Directory.CreateDirectory(temporary);
            // The repo/<相对路径> prefix is ​​​​removed from the project file; the public packages submitted under the same submission retain the packages/ prefix, and dynamic import cannot read the updated packages.
            if (ExtractFiles(snapshot, "repo/" + relativePath, temporary, false, ct) == 0)
                throw new IOException("The resource directory is empty and empty projects cannot be prepared.");
            if (snapshot.DirectoryExists("packages"))
                ExtractFiles(snapshot, "packages", temporary, true, ct);
            var manifest = ValidateJavaScriptProject(temporary);
            if (Directory.Exists(directory))
            {
                // The progress is saved as the union of the old and new lists, and the data declared in the old version will not be lost when switching versions.
                var previous = Manifest.FromJson(File.ReadAllText(Path.Combine(directory, "manifest.json")));
                var patterns = previous.SavedFiles.Concat(manifest.SavedFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                foreach (var source in EnumerateSourceFiles(directory, ct))
                {
                    var relative = Path.GetRelativePath(directory, source).Replace('\\', '/');
                    if (relative is "manifest.json" or "main.js" || !patterns.Any(pattern => MatchesSavedFile(pattern, relative))) continue;
                    var target = SafeCombine(temporary, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(source, target, true);
                }
            }
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(directory)) Directory.Move(directory, backup);
            try { Directory.Move(temporary, directory); }
            catch { if (Directory.Exists(backup)) Directory.Move(backup, directory); throw; }
            if (Directory.Exists(backup)) DeleteOwnedDirectory(backup);
        }
        finally { if (Directory.Exists(temporary)) DeleteOwnedDirectory(temporary); }
    }

    /// <summary>Follow the directory and wildcard semantics of saved_files and prevent the save path from jumping out of the project. </summary>
    private static bool MatchesSavedFile(string pattern, string relative)
    {
        pattern = pattern.Replace('\\', '/');
        while (pattern.StartsWith("./", StringComparison.Ordinal)) pattern = pattern[2..];
        if (pattern.StartsWith('/') || pattern.Contains(':') || pattern.Split('/').Any(p => p == ".."))
            throw new IOException("saved_files contains unsafe paths.");
        return relative.StartsWith(pattern.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)
               || FileSystemName.MatchesSimpleExpression(pattern, relative, true);
    }
}
