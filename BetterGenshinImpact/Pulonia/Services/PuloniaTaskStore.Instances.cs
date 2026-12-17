using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Instance settings <c>instances/&lt;Instance directory name&gt;/settings.json</c> Read and write: Save the current account of the instance.
/// Atomic replacement writes, last writer overwrites; shares memory gates and <c>.writer.lock</c> with other Pulonia writes.
/// The running status <c>state.json</c> in the same instance directory is only written by this instance. For reading and writing, see <see cref="LoadStateAsync"/> and <see cref="SaveStateAsync"/>.
/// </summary>
public sealed partial class PuloniaTaskStore
{
    /// <summary>The parent directory name of the instance directory, relative to User/Pulonia. </summary>
    private const string InstancesDirectoryName = "instances";
    /// <summary>Instance settings file name. </summary>
    private const string InstanceSettingsFileName = "settings.json";
    /// <summary>Instance running status file name, which is in the same instance directory as the instance settings. </summary>
    internal const string StateFileName = "state.json";

    /// <summary>
    /// Read instance settings. When the file does not exist (the instance is used for the first time), the current account is set as the first account in the account list and written immediately;
    /// If the account directory does not exist, create a directory containing only "My Account".
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Separate copy of instance settings </returns>
    public async Task<PuloniaInstanceSettings> LoadInstanceSettingsAsync(string instanceKey, CancellationToken ct = default)
    {
        var path = GetInstanceSettingsPath(instanceKey);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json)
                return ReadInstanceSettings(path, json);
            // First use: Recheck within the write lock to avoid overwriting each other when two processes are initialized at the same time.
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } raced)
                return ReadInstanceSettings(path, raced);
            var accounts = await EnsureAccountSettingsCoreAsync(ct).ConfigureAwait(false);
            var settings = new PuloniaInstanceSettings { CurrentAccountId = accounts.Accounts[0].Id };
            await WriteAtomicallyAsync(path, PuloniaTaskJson.Write(settings), ct).ConfigureAwait(false);
            return settings;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Atomic replacement saves the current account of the instance; subsequent writers overwrite it. The account ID must be an existing account in the account directory when it is not empty.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <param name="currentAccountId">New current account ID; empty means "undetermined" </param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="InvalidOperationException">Account does not exist</exception>
    public async Task SaveInstanceCurrentAccountAsync(string instanceKey, string? currentAccountId, CancellationToken ct = default)
    {
        var path = GetInstanceSettingsPath(instanceKey);
        if (currentAccountId is not null)
            PuloniaTaskValidator.ValidateId(currentAccountId, "instance/current_account_id");
        var json = PuloniaTaskJson.Write(new PuloniaInstanceSettings { CurrentAccountId = currentAccountId });
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            // Verify references in the same write lock core as the account directory to avoid writing deleted accounts.
            if (currentAccountId is not null)
            {
                var accounts = await EnsureAccountSettingsCoreAsync(ct).ConfigureAwait(false);
                if (accounts.Accounts.All(account => account.Id != currentAccountId))
                    throw new InvalidOperationException("The account to be set as the current account no longer exists, please select again.");
            }
            await WriteAtomicallyAsync(path, json, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// List the readable instance settings in <c>instances/*/settings.json</c>; files that cannot be read will fail to be recorded and the files will remain unchanged.
    /// Used to check "whether it is the current account of an instance" before deleting the account.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Settings of each instance directory and files that failed to read</returns>
    public async Task<PuloniaTaskFileListResult<PuloniaInstanceSettingsEntry>> ListInstanceSettingsAsync(CancellationToken ct = default)
    {
        var root = Path.Combine(RootDirectory, InstancesDirectoryName);
        if (!Directory.Exists(root))
            return PuloniaTaskFileListResult<PuloniaInstanceSettingsEntry>.Empty;
        var items = new List<PuloniaInstanceSettingsEntry>();
        var failures = new List<PuloniaTaskFileLoadFailure>();
        foreach (var directory in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(directory, InstanceSettingsFileName);
            try
            {
                // There may be only other files such as running status in the instance directory. If there are no settings files, they will be skipped.
                if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json)
                    items.Add(new PuloniaInstanceSettingsEntry(Path.GetFileName(directory), ReadInstanceSettings(path, json)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(new PuloniaTaskFileLoadFailure(path, null, ex.Message));
            }
        }
        return new PuloniaTaskFileListResult<PuloniaInstanceSettingsEntry>(items.AsReadOnly(), failures.AsReadOnly());
    }

    /// <summary>Instance setting file path; the instance key is format verified first and then participates in path calculation. </summary>
    /// <param name="instanceKey">Instance Key</param>
    private string GetInstanceSettingsPath(string instanceKey)
        => Path.Combine(GetInstanceDirectory(instanceKey), InstanceSettingsFileName);

    /// <summary>
    /// The instance running status file path is <c>instances/&lt;Instance directory name&gt;/state.json</c>, and the backup is <c>state.json.bak</c> in the same directory.
    /// Instance keys are format verified before participating in path calculation.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    /// <returns>Full path</returns>
    internal string GetStatePath(string instanceKey)
        => Path.Combine(GetInstanceDirectory(instanceKey), StateFileName);

    /// <summary>Instance directory <c>instances/&lt;Instance directory name &gt;</c>; the instance key is format verified first and then participates in path calculation. </summary>
    /// <param name="instanceKey">Instance Key</param>
    private string GetInstanceDirectory(string instanceKey)
        => Path.Combine(RootDirectory, InstancesDirectoryName, PuloniaInstanceKey.ToDirectoryName(instanceKey));

    /// <summary>Strictly read and verify instance settings. </summary>
    /// <param name="path">File path, used for error location </param>
    /// <param name="json">File content</param>
    private static PuloniaInstanceSettings ReadInstanceSettings(string path, string json)
    {
        var settings = PuloniaTaskJson.Read<PuloniaInstanceSettings>(json);
        if (settings.SchemaVersion != PuloniaInstanceSettings.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException(path, $"Instance settings format version {settings.SchemaVersion} is not supported.");
        if (settings.CurrentAccountId is not null)
            PuloniaTaskValidator.ValidateId(settings.CurrentAccountId, path);
        return settings;
    }
}
