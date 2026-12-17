using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using LibGit2Sharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>Registration operations of warehouse management, official protection and fixed directory constraints are performed at the service layer at the same time. </summary>
public sealed partial class ScriptRepositoryStore
{
    /// <summary>The reserved official warehouse identity will always remain unchanged when resetting or switching mirrors; it is also used as the resource directory name. </summary>
    public const string OfficialRepositoryId = "official";

    /// <summary>A fixed clone directory shared with the original official warehouse pop-up window. </summary>
    public string OfficialDirectory => Path.Combine(_repositoriesDirectory, "bettergi-scripts-list");

    /// <summary> Obtain the unique third-party clone location according to the stable identity, and the configuration cannot be redirected to another warehouse. </summary>
    public string GetManagedRemoteDirectory(string repositoryId)
    {
        // The official repository uses the fixed bettergi-scripts-list directory, and only the third-party rep_ directory is allocated here.
        if (!ShortId.IsMatch(repositoryId, "rep"))
            throw new ArgumentException("Invalid warehouse ID.");
        return Path.Combine(_repositoriesDirectory, "Pulonia", repositoryId);
    }

    /// <summary> Constructs built-in official records that can be displayed in the selector even if they haven't been downloaded yet. </summary>
    private ScriptRepositoryRegistration CreateOfficialRegistration() => new()
    {
        Id = OfficialRepositoryId, Name = "Official script repository", Kind = "official", Directory = OfficialDirectory,
        Remotes = ScriptRepoUpdater.RepoChannels.Select(pair => new ScriptRepositoryRemote
            { Id = pair.Key, Name = pair.Key, Url = pair.Value }).ToArray(), Branch = "release"
    };

    /// <summary>
    /// Fill in the only official record, do not create a clone directory, and do not download content when opening the management window.
    /// When the official record already exists, only the registration is read and the lock is not taken; when it is missing, it is re-read and filled in the registry lock.
    /// </summary>
    public async Task<ScriptRepositoryRegistration> EnsureOfficialRepositoryAsync(CancellationToken ct = default)
    {
        if (FindValidOfficial(ReadRegistrations()) is { } existing) return existing;
        using var gate = await AcquireLockAsync("registry", ct).ConfigureAwait(false);
        var registrations = ReadRegistrations();
        if (FindValidOfficial(registrations) is { } official) return official;
        official = CreateOfficialRegistration();
        registrations.Add(official);
        WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
        return official;
    }

    /// <summary>Return the official record in the registration list and verify its fixed configuration; return null if it has not been filled in yet. </summary>
    private ScriptRepositoryRegistration? FindValidOfficial(IEnumerable<ScriptRepositoryRegistration> registrations)
    {
        var official = registrations.FirstOrDefault(r => r.IsOfficial);
        if (official is not null && (!official.IsEnabled || official.Kind != "official" || official.Branch != "release"
                || !string.Equals(official.Directory, OfficialDirectory, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("The official repository configuration is invalid and the official source cannot be disabled, branched or relocated.");
        return official;
    }

    /// <summary>Read a registered source, and management operations can identify undownloaded and removed records. </summary>
    public Task<ScriptRepositoryRegistration> GetRepositoryAsync(string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(GetRegistration(id));
    }

    /// <summary>Reread the local repository maintained by the user and publish the current version; it will not access the remote end or modify any task references. </summary>
    public async Task RefreshLocalRepositoryAsync(string id, CancellationToken ct = default)
    {
        var registration = GetRegistration(id);
        if (!registration.IsEnabled || registration.IsRemote)
            throw new InvalidOperationException("Only enabled local repositories can refresh directories.");
        using var sourceAccess = await EnterSourceAccessAsync(registration.Directory, ct).ConfigureAwait(false);
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (Repository.IsValid(registration.Directory))
            {
                using var repository = new Repository(registration.Directory);
                if (repository.Head.Tip?.Tree["repo.json"]?.Target is not Blob)
                    throw new IOException("The current commit of the local Git repository does not have a repo.json index.");
            }
            else
            {
                _ = ReadFileSourceInventory(registration.Directory, ct);
            }
        }, ct).ConfigureAwait(false);
        NotifyUpdated(registration.Directory);
    }

    /// <summary>Verify the unique warehouse root, repo directory and repo.json index protocol in the ZIP before importing, and do not write any warehouse directory. </summary>
    public async Task ValidateRepositoryZipAsync(string zipFilePath, CancellationToken ct = default)
    {
        zipFilePath = Path.GetFullPath(zipFilePath);
        if (!File.Exists(zipFilePath))
            throw new FileNotFoundException("The selected ZIP file does not exist.", zipFilePath);
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var archive = ZipFile.OpenRead(zipFilePath);
            if (archive.Entries.Count == 0)
                throw new IOException("The ZIP archive is empty and is not a valid script repository.");
            var entries = archive.Entries.Select(entry => (Entry: entry, Path: ValidateZipEntryPath(entry))).ToArray();
            var indexes = entries.Where(item => item.Path.Equals("repo.json", StringComparison.OrdinalIgnoreCase)
                                                || item.Path.EndsWith("/repo.json", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (indexes.Length == 0)
                throw new IOException("repo.json was not found in the ZIP and is not a valid script repository.");
            if (indexes.Length > 1)
                throw new IOException("There are multiple repo.jsons in the ZIP and the unique repository root directory cannot be determined.");

            var indexPath = indexes[0].Path;
            var rootPrefix = indexPath[..^"repo.json".Length];
            var repositoryPrefix = rootPrefix + "repo/";
            if (!entries.Any(item => item.Path.Equals(repositoryPrefix, StringComparison.OrdinalIgnoreCase)
                                     || item.Path.StartsWith(repositoryPrefix, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("The repo.json sibling must contain the repo folder.");
            try
            {
                using var reader = new StreamReader(indexes[0].Entry.Open(), detectEncodingFromByteOrderMarks: true);
                if (JObject.Parse(reader.ReadToEnd())["indexes"] is not JArray)
                    throw new IOException("repo.json is missing the indexes resource list.");
            }
            catch (JsonException ex)
            {
                throw new IOException("repo.json is not a valid JSON file.", ex);
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Reject ZIP path traversal and symbolic links; subsequent old importers can only handle ordinary relative files. </summary>
    private static string ValidateZipEntryPath(ZipArchiveEntry entry)
    {
        var path = entry.FullName.Replace('\\', '/');
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\0')
            || segments.Length == 0 || segments.Any(segment => segment is "." or ".." || segment.Contains(':'))
            || unixFileType == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
            throw new IOException($"ZIP contains an unsafe path or link: {entry.FullName}");
        return string.Join('/', segments) + (path.EndsWith('/') ? "/" : string.Empty);
    }

    /// <summary>The new remote source saves the configuration first. The fixed directory is assigned by the warehouse ID and does not change with the name or URL. </summary>
    public async Task<ScriptRepositoryRegistration> AddRemoteRepositoryAsync(string name, string url,
        string branch = "release", CancellationToken ct = default)
    {
        ValidateRemote(url, branch);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Warehouse name cannot be empty.");
        using var gate = await AcquireLockAsync("registry", ct).ConfigureAwait(false);
        var registrations = ReadRegistrations();
        var id = NewRepositoryId(registrations);
        var remoteId = ShortId.Create("rem");
        var registration = new ScriptRepositoryRegistration
        {
            Id = id, Name = name.Trim(), Kind = "remote", Directory = GetManagedRemoteDirectory(id),
            Remotes = [new ScriptRepositoryRemote { Id = remoteId, Name = "Default", Url = url.Trim() }],
            ActiveRemoteId = remoteId, Branch = branch.Trim()
        };
        registrations.Add(registration);
        WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
        return registration;
    }

    /// <summary>The bottom layer saves the complete remote collection. The third-party interface only modifies the current item and does not discard other remote sites that are not displayed. </summary>
    public async Task<ScriptRepositoryRegistration> SaveRemoteRepositoryAsync(string id, string name,
        IReadOnlyList<ScriptRepositoryRemote> remotes, string activeRemoteId, string branch, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || remotes.Count == 0
            || remotes.Any(r => string.IsNullOrWhiteSpace(r.Id)) || remotes.Select(r => r.Id).Distinct().Count() != remotes.Count
            || !remotes.Any(r => r.Id == activeRemoteId))
            throw new ArgumentException("Invalid repository name or remote selection.");
        foreach (var remote in remotes) ValidateRemote(remote.Url, branch);
        using var gate = await AcquireLockAsync("registry", ct).ConfigureAwait(false);
        var registrations = ReadRegistrations();
        var index = registrations.FindIndex(r => r.Id == id);
        if (index < 0) throw new IOException("The warehouse does not exist.");
        var existing = registrations[index];
        if (existing.IsOfficial) throw new InvalidOperationException("For official warehouse channels, please use the shared official update settings.");
        if (existing.Kind != "remote" || !existing.IsEnabled) throw new InvalidOperationException("This source cannot edit the remote configuration.");
        var updated = new ScriptRepositoryRegistration
        {
            Id = existing.Id, Name = name.Trim(), Directory = existing.Directory, Kind = existing.Kind,
            IsEnabled = existing.IsEnabled, Remotes = remotes.ToArray(), ActiveRemoteId = activeRemoteId, Branch = branch.Trim()
        };
        registrations[index] = updated;
        WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
        return updated;
    }

    /// <summary>Verify Git addresses and branches, and reject illegal reference names before path splicing. </summary>
    public static void ValidateRemote(string url, string branch)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http" or "ssh"))
            throw new ArgumentException("Please enter a valid HTTPS, HTTP, or SSH Git address.");
        if (string.IsNullOrWhiteSpace(branch) || !Reference.IsValidName("refs/heads/" + branch.Trim()))
            throw new ArgumentException("Please enter a valid Git branch name.");
    }
}
