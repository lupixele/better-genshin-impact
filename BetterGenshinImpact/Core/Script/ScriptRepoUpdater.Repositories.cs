using BetterGenshinImpact.Infrastructure.Network;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Helpers;
using LibGit2Sharp;
using LibGit2Sharp.Handlers;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Core.Script;

/// <summary>Update the fixed directory according to the warehouse identity, and all remote switches maintain the same local copy. </summary>
public partial class ScriptRepoUpdater
{
    /// <summary>The old official entrance and automatic updates share a fixed directory; the caller already holds update and source locks. </summary>
    private async Task<(string, bool)> UpdateCenterRepoByGitCore(string repoUrl, CheckoutProgressHandler? onCheckoutProgress)
    {
        await ScriptRepositoryStore.Shared.EnsureOfficialRepositoryAsync().ConfigureAwait(false);
        return await UpdateRepositoryAtPathCoreAsync(repoUrl, CenterRepoPath, "release", onCheckoutProgress, default)
            .ConfigureAwait(false);
    }

    /// <summary>Clearly specify the common update entry of the source directory and branch, and reuse the mutual exclusion of in-process and cross-instance updates. </summary>
    public async Task<(string Directory, bool Updated)> UpdateRepositoryByGitAsync(string repoUrl, string directory,
        string branch, CheckoutProgressHandler? progress = null, CancellationToken ct = default)
    {
        ScriptRepositoryStore.ValidateRemote(repoUrl, branch);
        directory = ValidateManagedRepositoryDirectory(directory);
        await _repoWriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // The source lock only covers the directory updated this time. When synchronizing this warehouse, other warehouses can still browse and read.
            using var sourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(directory, ct).ConfigureAwait(false);
            return await UpdateRepositoryAtPathCoreAsync(repoUrl.Trim(), directory, branch.Trim(), progress, ct).ConfigureAwait(false);
        }
        finally { _repoWriteLock.Release(); }
    }

    /// <summary>Reset only cleans the managed clone directory and does not remove registrations and any confirmed resource caches. </summary>
    public async Task ResetRepositoryAsync(string directory, CancellationToken ct = default)
    {
        directory = ValidateManagedRepositoryDirectory(directory);
        await _repoWriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var sourceAccess = await ScriptRepositoryStore.Shared.EnterSourceAccessAsync(directory, ct).ConfigureAwait(false);
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                VerifySourceDirectory(directory);
                DirectoryHelper.DeleteReadOnlyDirectory(directory);
            }, ct).ConfigureAwait(false);
        }
        finally { _repoWriteLock.Release(); }
    }

    /// <summary>Only fixed official directories or third-party directories assigned by warehouse ID are accepted. Operation of local development sources is prohibited. </summary>
    private static string ValidateManagedRepositoryDirectory(string directory)
    {
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var official = Path.GetFullPath(CenterRepoPath);
        var remoteRoot = Path.GetFullPath(Path.Combine(ReposPath, "Pulonia"));
        var name = Path.GetFileName(directory);
        if (!directory.Equals(official, StringComparison.OrdinalIgnoreCase)
            && !(string.Equals(Path.GetDirectoryName(directory), remoteRoot, StringComparison.OrdinalIgnoreCase)
                 && ShortId.IsMatch(name, "rep")))
            throw new IOException("Only fixed clone directories assigned by repository management can be updated or reset.");
        VerifySourceDirectory(directory);
        return directory;
    }

    /// <summary> Check that the source and its children are not linked, and deletions or moves cannot cross Repos boundaries. </summary>
    private static void VerifySourceDirectory(string directory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ReposPath));
        var absolute = Path.GetFullPath(directory);
        if (!absolute.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Repository operations extend beyond the Repos directory.");
        for (var current = absolute; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((Directory.Exists(current) || File.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The warehouse directory cannot contain reparse points.");
            if (current.Equals(root, StringComparison.OrdinalIgnoreCase)) break;
        }
        if (!Directory.Exists(absolute)) return;
        var pending = new System.Collections.Generic.Stack<string>();
        pending.Push(absolute);
        while (pending.TryPop(out var item))
            foreach (var entry in Directory.EnumerateFileSystemEntries(item))
            {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Warehouse operations cannot traverse links.");
                if (Directory.Exists(entry)) pending.Push(entry);
            }
    }

    /// <summary>Complete shallow pull and index verification in the temporary directory, and notify tasks that reference the source after complete release. </summary>
    private async Task<(string, bool)> UpdateRepositoryAtPathCoreAsync(string url, string directory, string branch,
        CheckoutProgressHandler? progress, CancellationToken ct)
    {
        ScriptRepositoryStore.ValidateRemote(url, branch);
        directory = ValidateManagedRepositoryDirectory(directory);
        // The temporary directory is placed at the same level as the backup, and its name has nothing to do with the warehouse directory name to avoid superimposing random suffixes after long directory names.
        var parent = Path.GetDirectoryName(directory)!;
        var temporary = Path.Combine(parent, ShortId.NewTemporaryName(".update"));
        var backup = Path.Combine(parent, ShortId.NewTemporaryName(".backup"));
        var updated = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            GlobalSettings.SetOwnerValidation(false);
            if (Repository.IsValid(directory))
            {
                using var repository = new Repository(directory);
                var remote = repository.Network.Remotes["origin"];
                if (remote?.Url == url && repository.Head.FriendlyName == branch && File.Exists(Path.Combine(directory, "repo.json")))
                {
                    // When the version and the remote end are consistent, only the branch SHA is queried and the same content is not downloaded repeatedly.
                    var current = repository.Head.Tip?.Sha;
                    var next = repository.Network.ListReferences(url, CreateCredentialsHandler(), GitProxy.Create(AppProxy, url))
                        .FirstOrDefault(r => r.CanonicalName == "refs/heads/" + branch)?.TargetIdentifier;
                    ct.ThrowIfCancellationRequested();
                    if (next is null) throw new IOException("The remote branch does not exist:" + branch);
                    if (current == next) return false;
                }
            }
            try
            {
                // Failed pulls do not touch existing directories; mirror changes no longer assign new locations based on directory similarity.
                Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
                CloneRepository(url, temporary, branch, progress, ct);
                ct.ThrowIfCancellationRequested();
                using (var repository = new Repository(temporary))
                {
                    var entry = repository.Head.Tip?.Tree["repo.json"];
                    if (entry?.Mode == Mode.SymbolicLink || entry?.Target is not Blob blob
                        || JObject.Parse(blob.GetContentText())["indexes"] is not JArray
                        || !File.Exists(Path.Combine(temporary, "repo.json")))
                        throw new IOException("The pulled repository lacks a valid repo.json resource index.");
                }
                var previousIndex = Path.Combine(directory, "repo_updated.json");
                var previous = File.Exists(previousIndex) ? File.ReadAllText(previousIndex)
                    : File.Exists(Path.Combine(directory, "repo.json")) ? File.ReadAllText(Path.Combine(directory, "repo.json")) : null;
                var nextIndex = File.ReadAllText(Path.Combine(temporary, "repo.json"));
                var marked = previous is not null && CalculateRepoOverlapRatio(previous, nextIndex) >= 0.5
                    ? AddUpdateMarkersToNewRepo(previous, nextIndex) : nextIndex;
                File.WriteAllText(Path.Combine(temporary, "repo_updated.json"), marked, new UTF8Encoding(false));
                ct.ThrowIfCancellationRequested();
                VerifySourceDirectory(directory);
                VerifySourceDirectory(temporary);
                if (Directory.Exists(directory)) Directory.Move(directory, backup);
                try { Directory.Move(temporary, directory); }
                catch
                {
                    if (Directory.Exists(backup)) Directory.Move(backup, directory);
                    throw;
                }
                // Clean the backup after the replacement is successful; if the cleanup fails, the new content that has been published should not be mistakenly reported as a pull failure.
                TryDeleteUpdateDirectory(backup);
                return true;
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
            finally { TryDeleteUpdateDirectory(temporary); }
        }, ct).ConfigureAwait(false);
        if (updated) ScriptRepositoryStore.Shared.NotifyUpdated(directory);
        return (directory, updated);
    }

    /// <summary>Clean up the temporary or backup directory for this operation and retain the failure diagnosis without overwriting the release results. </summary>
    private void TryDeleteUpdateDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            VerifySourceDirectory(directory);
            DirectoryHelper.DeleteReadOnlyDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Cleanup of temporary directory for repository operation failed: {Directory}", directory);
        }
    }
}
