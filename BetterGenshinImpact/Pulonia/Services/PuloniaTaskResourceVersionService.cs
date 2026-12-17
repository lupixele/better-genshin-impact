using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Repositories;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The current resource version of the edit tree is uniformly read without executing scripts or modifying resources or plans.
/// The caller calls the same instance serially (the task schedule page is serialized by _resourceCheckGate), so the cache uses a normal dictionary.
/// </summary>
public sealed class PuloniaTaskResourceVersionService
{
    /// <summary>Resource scanning portal with quantity, level and reparse point protection. </summary>
    private readonly PuloniaTaskResourceCatalog _catalog;

    /// <summary>The resource fingerprint is only read once within the same warehouse version, and the regular check will not read the text repeatedly. </summary>
    private readonly Dictionary<(string Repository, string Revision, string Path, string Type, bool Recursive, bool Directory), string> _versions = new();

    /// <summary>The declared version of the same fixed version is only parsed once; an empty string means that the text does not declare a version number that can be displayed. </summary>
    private readonly Dictionary<(string Repository, string Revision, string Path, string Type), string> _declaredVersions = new();

    /// <summary>Reuse the page resource directory service to ensure that the same file list is used for checking and user confirmation. </summary>
    public PuloniaTaskResourceVersionService(PuloniaTaskResourceCatalog catalog) => _catalog = catalog;

    /// <summary>Read the current fingerprint of the resource; ordinary grouping and pure tasks have no external resources and return null. </summary>
    public async Task<string?> ReadCurrentVersionAsync(PuloniaTask task,
        IReadOnlyList<PuloniaTaskDefinition> definitions, CancellationToken ct = default)
        => (await ReadCurrentStateAsync(task, definitions, ct).ConfigureAwait(false)).CurrentContentVersion;

    /// <summary>A fixed source read returns resource fingerprints, warehouse revisions and declared versions at the same time. The confirmation operation must not accept unreviewed dependent versions. </summary>
    public async Task<PuloniaTaskResourceVersionState> ReadCurrentStateAsync(PuloniaTask task,
        IReadOnlyList<PuloniaTaskDefinition> definitions, CancellationToken ct = default)
    {
        if (GetReference(task) is not { } reference)
            return await ReadLocalStateAsync(task, definitions, ct).ConfigureAwait(false);
        using var snapshot = await _catalog.Repositories.OpenCurrentAsync(reference.RepositoryId, ct).ConfigureAwait(false);
        return await ReadRepositoryStateAsync(task, reference, snapshot, null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Check multiple tasks in one round: each warehouse only opens the current snapshot once, and the same confirmed version opens the archive at most once.
    /// The declared version checks the cache before opening the archive. A single read failure is only recorded in the result and does not affect other tasks.
    /// </summary>
    /// <param name="tasks">The task copy to be checked will not be modified by the interface during reading </param>
    /// <param name="definitions">Definition of capabilities required for local resource resolution paths</param>
    /// <param name="ct">Cancel token</param>
    /// Check result </returns> corresponding to <returns> and <paramref name="tasks"/>
    public async Task<IReadOnlyList<PuloniaTaskResourceCheckResult>> ReadCurrentStatesAsync(IReadOnlyList<PuloniaTask> tasks,
        IReadOnlyList<PuloniaTaskDefinition> definitions, CancellationToken ct = default)
    {
        var results = new PuloniaTaskResourceCheckResult[tasks.Count];
        var repositoryTasks = new List<(int Index, ScriptResourceReference Reference)>();

        // Local path resources are read item by item; warehouse resources are collected first, and then grouped by warehouse to share the reading session.
        for (var index = 0; index < tasks.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            if (GetReference(tasks[index]) is { } reference)
            {
                repositoryTasks.Add((index, reference));
                continue;
            }
            try { results[index] = new PuloniaTaskResourceCheckResult(await ReadLocalStateAsync(tasks[index], definitions, ct).ConfigureAwait(false)); }
            catch (Exception ex) when (IsResourceReadError(ex)) { results[index] = new PuloniaTaskResourceCheckResult(ex); }
        }

        foreach (var group in repositoryTasks.GroupBy(item => item.Reference.RepositoryId, StringComparer.Ordinal))
        {
            ScriptRepositorySnapshot snapshot;
            try { snapshot = await _catalog.Repositories.OpenCurrentAsync(group.Key, ct).ConfigureAwait(false); }
            catch (Exception ex) when (IsResourceReadError(ex))
            {
                // When the source is unreadable, all tasks in this warehouse share the same error.
                foreach (var item in group) results[item.Index] = new PuloniaTaskResourceCheckResult(ex);
                continue;
            }
            // In this round, the archive reading session is reused according to the confirmed revision; the opening failure is recorded as null, and there will be no retry in this round.
            var approvedSnapshots = new Dictionary<string, ScriptRepositorySnapshot?>(StringComparer.Ordinal);
            try
            {
                foreach (var (index, reference) in group)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        results[index] = new PuloniaTaskResourceCheckResult(await ReadRepositoryStateAsync(tasks[index], reference,
                            snapshot, approvedSnapshots, ct).ConfigureAwait(false));
                    }
                    catch (Exception ex) when (IsResourceReadError(ex)) { results[index] = new PuloniaTaskResourceCheckResult(ex); }
                }
            }
            finally
            {
                snapshot.Dispose();
                foreach (var approved in approvedSnapshots.Values) approved?.Dispose();
            }
        }
        return results;
    }

    /// <summary>
    /// Exceptions such as missing resources, unreadable resources, invalid paths or configurations, etc. can be displayed as node check errors; other exceptions are program errors and continue to be thrown upward.
    /// </summary>
    private static bool IsResourceReadError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or LibGit2Sharp.LibGit2SharpException;

    /// <summary>The warehouse resource referenced by the task; the local path resource returns null. </summary>
    private static ScriptResourceReference? GetReference(PuloniaTask task) => task.Resource ?? task.Source?.Resource;

    /// <summary>Read the warehouse resource status on the current snapshot that has been opened; the fingerprint is cached by warehouse revision, and the declared version is only for display. </summary>
    /// <param name="task">Task copy to be checked</param>
    /// <param name="reference">The warehouse resource referenced by the task</param>
    /// <param name="snapshot">The current snapshot of this warehouse</param>
    /// <param name="approvedSnapshots">The confirmed version reading session reused in this round; if it is null, open it separately on demand</param>
    /// <param name="ct">Cancel token</param>
    private async Task<PuloniaTaskResourceVersionState> ReadRepositoryStateAsync(PuloniaTask task,
        ScriptResourceReference reference, ScriptRepositorySnapshot snapshot,
        Dictionary<string, ScriptRepositorySnapshot?>? approvedSnapshots, CancellationToken ct)
    {
        var type = task.Source?.TaskType ?? task.TaskType;
        var recursive = task.Source?.Recursive ?? true;
        var directory = task.Source?.Kind == "directory";
        var key = (reference.RepositoryId, snapshot.Revision, reference.RelativePath, type, recursive, directory);
        if (!_versions.TryGetValue(key, out var version))
        {
            version = await Task.Run(() => PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot,
                reference.RelativePath, type, recursive, directory), ct).ConfigureAwait(false);
            _versions[key] = version;
        }
        var currentDeclaredVersion = ReadDeclaredVersion(snapshot, reference.RelativePath, type, directory);
        // Old versions are retained by the snapshot store, and the prompt cache only retains the current source version to avoid accumulating fingerprints with each update.
        foreach (var old in _versions.Keys.Where(k => k.Repository == reference.RepositoryId && k.Revision != snapshot.Revision).ToArray())
            _versions.Remove(old);
        var approvedDeclaredVersion = await TryReadApprovedDeclaredVersionAsync(reference, type, directory,
            approvedSnapshots, ct).ConfigureAwait(false);
        return new PuloniaTaskResourceVersionState(version, snapshot.Revision, approvedDeclaredVersion, currentDeclaredVersion);
    }

    /// <summary>Read the current fingerprints referenced by local path resources and local directories; without going through the warehouse storage. </summary>
    private async Task<PuloniaTaskResourceVersionState> ReadLocalStateAsync(PuloniaTask task,
        IReadOnlyList<PuloniaTaskDefinition> definitions, CancellationToken ct)
    {
        if (task is { TaskType: "group", Source.Kind: "directory" })
        {
            var directory = ResolvePath(task.Source.Path, null);
            var files = await _catalog.GetDirectoryFilesAsync(directory, "*.json", task.Source.Recursive, ct).ConfigureAwait(false);
            if (files.Count == 0)
                throw new IOException("There is no runnable JSON resource in the referenced directory, and an empty version cannot be confirmed.");
            return new PuloniaTaskResourceVersionState(
                await PuloniaTaskResourceFingerprint.ComputeDirectoryVersionAsync(directory, files, ct).ConfigureAwait(false),
                null, null, null);
        }
        if (task.TaskType is not ("javascript" or "pathing" or "keymouse"))
            return new PuloniaTaskResourceVersionState(null, null, null, null);
        var definition = definitions.FirstOrDefault(item => item.TaskType == task.TaskType && item.ResourceId == task.ResourceKey)
                         ?? definitions.FirstOrDefault(item => item.TaskType == task.TaskType && item.ResourceId is null)
                         ?? throw new InvalidOperationException($"Task type {task.TaskType} is not registered.");
        var path = ResolvePath(task.Path, definition.ResourceBaseDirectory);
        if (task.TaskType == "javascript")
        {
            var version = await PuloniaTaskResourceFingerprint.ComputeJavaScriptVersionAsync(path, ct).ConfigureAwait(false);
            var declared = await Task.Run(() => TryReadDeclaredVersion(() => Manifest.FromJson(
                File.ReadAllText(Path.Combine(path, "manifest.json"))).Version), ct).ConfigureAwait(false);
            return new PuloniaTaskResourceVersionState(version, null, null, declared);
        }
        var fileVersion = await PuloniaTaskResourceFingerprint.ComputeFileVersionAsync(path, ct).ConfigureAwait(false);
        var currentDeclared = task.TaskType == "pathing"
            ? await Task.Run(() => TryReadDeclaredVersion(() => JObject.Parse(File.ReadAllText(path))["info"]?["version"]?.Value<string>()), ct)
                .ConfigureAwait(false)
            : null;
        return new PuloniaTaskResourceVersionState(fileVersion, null, null, currentDeclared);
    }

    /// <summary>
    /// Read the statement version from the exact version that the task has retained; missing presentation information cannot affect content update checks.
    /// The text of the confirmed version is immutable, the cache is checked first, and the retained archive will no longer be opened when it hits.
    /// </summary>
    private async Task<string?> TryReadApprovedDeclaredVersionAsync(ScriptResourceReference reference, string taskType,
        bool directory, Dictionary<string, ScriptRepositorySnapshot?>? approvedSnapshots, CancellationToken ct)
    {
        if (directory) return null;
        if (_declaredVersions.TryGetValue((reference.RepositoryId, reference.ApprovedRevision, reference.RelativePath, taskType),
                out var cached))
            return cached.Length == 0 ? null : cached;
        ScriptRepositorySnapshot? owned = null;
        try
        {
            ScriptRepositorySnapshot? snapshot;
            if (approvedSnapshots is null)
                snapshot = owned = await _catalog.Repositories.OpenApprovedAsync(reference, ct).ConfigureAwait(false);
            else if (!approvedSnapshots.TryGetValue(reference.ApprovedRevision, out snapshot))
            {
                try { snapshot = await _catalog.Repositories.OpenApprovedAsync(reference, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { snapshot = null; }
                approvedSnapshots[reference.ApprovedRevision] = snapshot;
            }
            return snapshot is null ? null : ReadDeclaredVersion(snapshot, reference.RelativePath, taskType, directory);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Declared versions are for display only, missing old snapshots or corrupted metadata cannot obscure content fingerprinting results.
            return null;
        }
        finally
        {
            owned?.Dispose();
        }
    }

    /// <summary>Read the declaration version from the actual run text; the directory reference does not have a unique version number, so just null is returned. </summary>
    private string? ReadDeclaredVersion(ScriptRepositorySnapshot snapshot, string relativePath, string taskType,
        bool directory)
    {
        if (directory) return null;
        var key = (snapshot.Registration.Id, snapshot.Revision, relativePath, taskType);
        if (_declaredVersions.TryGetValue(key, out var cached)) return cached.Length == 0 ? null : cached;
        // The text of the fixed version remains unchanged, and the null obtained by the damaged text is also cached, and the scheduled check will not be parsed repeatedly.
        var value = TryReadDeclaredVersion(() => taskType switch
        {
            "javascript" => Manifest.FromJson(snapshot.ReadText("repo/" + relativePath + "/manifest.json")).Version,
            "pathing" => JObject.Parse(snapshot.ReadText("repo/" + relativePath))["info"]?["version"]?.Value<string>(),
            _ => null
        });
        _declaredVersions[key] = value ?? string.Empty;
        return value;
    }

    /// <summary>
    /// Reads the presentation-only version of the declaration; returns null if the body is not valid JSON or cannot be read,
    /// You cannot allow a corrupted manifest or route to obscure the content fingerprint check results and then be rejected by content verification when the update is confirmed.
    /// </summary>
    private static string? TryReadDeclaredVersion(Func<string?> read)
    {
        try { return NormalizeDeclaredVersion(read()); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    /// <summary>Limit the display length of declaration versions and clean up line breaks to prevent warehouse metadata from destroying the compact task tree layout. </summary>
    private static string? NormalizeDeclaredVersion(string? value)
    {
        value = value?.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Length <= 64 ? value : value[..64];
    }

    /// <summary> Use a complete check result to confirm the new version, and the caller does not need to re-split the content fingerprint and warehouse revision. </summary>
    public Task<ScriptResourceReference?> PrepareUpdateAsync(PuloniaTask task,
        PuloniaTaskResourceVersionState expectedState, CancellationToken ct = default)
    {
        var expectedVersion = expectedState.CurrentContentVersion
                              ?? throw new InvalidOperationException("There is no updateable resource version for the current task.");
        return PrepareUpdateAsync(task, expectedVersion, ct, expectedState.CurrentRepositoryRevision);
    }

    /// <summary>
    /// Pin the latest source and complete the retention before confirming; the caller must not modify the plan reference on failure.
    /// Revisions, fingerprint verification, and content verification are completed on the same fixed source, and there is no need to release the source lock and then reopen it.
    /// </summary>
    public async Task<ScriptResourceReference?> PrepareUpdateAsync(PuloniaTask task, string expectedVersion,
        CancellationToken ct = default, string? expectedRevision = null)
    {
        if (GetReference(task) is not { } reference) return null;
        var type = task.Source?.TaskType ?? task.TaskType;
        var recursive = task.Source?.Recursive ?? true;
        var directory = task.Source?.Kind == "directory";
        return await _catalog.Repositories.RetainCurrentAsync(reference, type, snapshot =>
        {
            if (expectedRevision is not null && snapshot.Revision != expectedRevision)
                throw new InvalidOperationException("The warehouse version changed again during the confirmation period, please check again.");
            var actual = PuloniaTaskResourceFingerprint.ComputeRepositoryVersion(snapshot, reference.RelativePath,
                type, recursive, directory);
            if (actual != expectedVersion) throw new InvalidOperationException("The resources changed again during the confirmation period, please check again.");
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Reject unresolved variables and empty paths, and do not use wrong paths to generate fingerprints for confirmation. </summary>
    private static string ResolvePath(string? path, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('{') || path.Contains('}'))
            throw new InvalidOperationException("The resource path is empty or contains unresolved variables, please check the node configuration first.");
        return Path.GetFullPath(path, Path.GetFullPath(baseDirectory ?? AppContext.BaseDirectory));
    }
}
