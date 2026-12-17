using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service;
using LibGit2Sharp.Handlers;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Coordinate Pulonia warehouse configuration and Git operations, resource selection and management windows use the same source identity. </summary>
public sealed class PuloniaRepositoryManagementService
{
    /// <summary>Warehouse registration and confirmed resource storage. </summary>
    public ScriptRepositoryStore Repositories { get; }

    /// <summary>
    /// Channel configuration shared with existing official pop-ups to avoid saving a second official selection.
    /// This service is also directly new by windows and pages (the structure only receives warehouse storage), there is no injection entry, and the configuration root is temporarily read (see task-context-removal.md Section 5)
    /// </summary>
    public ScriptConfig OfficialConfig => ConfigService.Config!.ScriptConfig;

    /// <summary>Reuse the caller's storage, and all Git operations still go through the mutual exclusion of the unified updater. </summary>
    public PuloniaRepositoryManagementService(ScriptRepositoryStore repositories) => Repositories = repositories;

    /// <summary>Get the current remote, official custom address synchronized with the old official update window. </summary>
    public string GetRemoteUrl(ScriptRepositoryRegistration repository)
    {
        if (repository.IsOfficial)
        {
            var channel = OfficialConfig.SelectedChannelName;
            if (channel == "Custom") return OfficialConfig.CustomRepoUrl;
            return ScriptRepoUpdater.RepoChannels.GetValueOrDefault(channel ?? string.Empty)
                   ?? ScriptRepoUpdater.RepoChannels["CNB"];
        }
        return (repository.Remotes.FirstOrDefault(r => r.Id == repository.ActiveRemoteId)
                ?? repository.Remotes.FirstOrDefault())?.Url ?? string.Empty;
    }

    /// <summary>Edit the current address of the third party, and keep other remote ends configured at the bottom as they are. </summary>
    public async Task<ScriptRepositoryRegistration> SaveRemoteAsync(string id, string name, string url, string branch,
        CancellationToken ct = default)
    {
        var current = await Repositories.GetRepositoryAsync(id, ct).ConfigureAwait(false);
        if (current.IsOfficial) throw new InvalidOperationException("Official channels use shared official settings.");
        var active = current.Remotes.FirstOrDefault(r => r.Id == current.ActiveRemoteId) ?? current.Remotes.FirstOrDefault()
                     ?? throw new IOException("The warehouse does not have a remote configured.");
        var remotes = current.Remotes.Select(r => r.Id == active.Id
            ? new ScriptRepositoryRemote { Id = r.Id, Name = r.Name, Url = url.Trim() } : r).ToArray();
        return await Repositories.SaveRemoteRepositoryAsync(id, name, remotes, active.Id, branch, ct).ConfigureAwait(false);
    }

    /// <summary>Update the fixed directory according to the saved remote and branches. Local references cannot be overwritten by the program. </summary>
    public async Task<bool> UpdateAsync(string id, CheckoutProgressHandler? progress, CancellationToken ct = default)
    {
        var repository = await Repositories.GetRepositoryAsync(id, ct).ConfigureAwait(false);
        ValidateManagedSource(repository);
        var url = GetRemoteUrl(repository);
        if (url == "https://example.com/custom-repo") throw new ArgumentException("Please fill in a valid custom mirror address.");
        var (_, updated) = await ScriptRepoUpdater.Instance.UpdateRepositoryByGitAsync(url, repository.Directory,
            repository.IsOfficial ? "release" : repository.Branch, progress, ct).ConfigureAwait(false);
        if (repository.IsOfficial) OfficialConfig.LastUpdateScriptRepoTime = DateTime.Now;
        return updated;
    }

    /// <summary>Reset only works on hosted remote sources and does not remove official records and fixed source versions. </summary>
    public async Task ResetAsync(string id, CancellationToken ct = default)
    {
        var repository = await Repositories.GetRepositoryAsync(id, ct).ConfigureAwait(false);
        ValidateManagedSource(repository);
        await ScriptRepoUpdater.Instance.ResetRepositoryAsync(repository.Directory, ct).ConfigureAwait(false);
    }

    /// <summary>Refresh the local warehouse directory maintained by the user without accessing the remote end or modifying the version used by the task. </summary>
    public Task RefreshLocalAsync(string id, CancellationToken ct = default)
        => Repositories.RefreshLocalRepositoryAsync(id, ct);

    /// <summary>Identifies individual local sources, rejecting shortcuts, links, ordinary files, or non-existent paths. </summary>
    public static PuloniaLocalRepositorySourceKind ClassifyLocalSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Please select a repository directory or ZIP archive.");
        path = Path.GetFullPath(path);
        if (!Directory.Exists(path) && !File.Exists(path))
            throw new IOException("The selected directory or ZIP file does not exist.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Please select the actual warehouse directory or ZIP file, links are not supported.");
        if (Directory.Exists(path)) return PuloniaLocalRepositorySourceKind.Directory;
        if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            return PuloniaLocalRepositorySourceKind.Zip;
        throw new IOException("Only warehouse directories or ZIP archives are supported, ordinary files and shortcuts are not supported.");
    }

    /// <summary> Handle selectors and drag-and-drop sources in a unified manner, first identify the type, and then follow their respective index verification and registration processes. </summary>
    public Task<ScriptRepositoryRegistration> AddLocalSourceAsync(string path,
        Action<int, string>? progress = null, CancellationToken ct = default)
    {
        var kind = ClassifyLocalSource(path);
        path = Path.GetFullPath(path);
        if (kind == PuloniaLocalRepositorySourceKind.Zip) return ImportLocalZipAsync(path, progress, ct);
        progress?.Invoke(0, "Verifying repo.json in directory…");
        return Repositories.AddRepositoryAsync(path, ct);
    }

    /// <summary>Verify the offline package first, then reuse the old configuration group importer to extract it to the shared Repos directory and register it with Pulonia. </summary>
    public async Task<ScriptRepositoryRegistration> ImportLocalZipAsync(string zipFilePath,
        Action<int, string>? progress = null, CancellationToken ct = default)
    {
        progress?.Invoke(0, "Verifying repo.json in ZIP…");
        await Repositories.ValidateRepositoryZipAsync(zipFilePath, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var directory = await ScriptRepoUpdater.Instance.ImportLocalRepoZip(zipFilePath, progress).ConfigureAwait(false);
        // The old importer completes the registration as soon as it starts writing, avoiding closing the window and leaving a semi-finished product with only disk content and no Pulonia identity.
        var registration = await Repositories.AddRepositoryAsync(directory, CancellationToken.None).ConfigureAwait(false);
        Repositories.NotifyUpdated(directory);
        return registration;
    }

    /// <summary>Prevent hosted directory operations from local or removed sources. </summary>
    private void ValidateManagedSource(ScriptRepositoryRegistration repository)
    {
        if (!repository.IsEnabled || !repository.IsRemote)
            throw new InvalidOperationException("Locally referenced or removed repositories cannot be pulled or reset.");
        var expectedDirectory = repository.IsOfficial ? Repositories.OfficialDirectory : Repositories.GetManagedRemoteDirectory(repository.Id);
        if (!string.Equals(Path.GetFullPath(repository.Directory), Path.GetFullPath(expectedDirectory), StringComparison.OrdinalIgnoreCase))
            throw new IOException("The warehouse clone directory does not match the fixed identity and cannot be updated or reset.");
    }
}
