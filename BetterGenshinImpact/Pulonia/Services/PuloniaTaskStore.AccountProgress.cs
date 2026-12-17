using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Account progress <c>accounts/&lt;Reading and writing of account ID&gt;/</c>: completion record <c>route-completions.json</c> and number of boss rewards <c>boss-rewards.json</c>.
/// Any instance can be written: writes are read, rewritten and replaced atomically within the storage gate and <c>.writer.lock</c> without losing the updates of other instances; reads do not wait for the write gate.
/// </summary>
public sealed partial class PuloniaTaskStore
{
    /// <summary>The parent directory name of the account progress directory, relative to User/Pulonia. </summary>
    internal const string AccountProgressDirectoryName = "accounts";

    /// <summary>Complete recording file name. </summary>
    internal const string RouteCompletionsFileName = "route-completions.json";

    /// <summary>The file name of the number of times the leader has received prizes. </summary>
    internal const string BossRewardsFileName = "boss-rewards.json";

    /// <summary>The maximum number of completed records saved per account. </summary>
    internal const int MaxRouteCompletions = 100000;

    /// <summary>The maximum number of saved boss prize entries per account. </summary>
    internal const int MaxBossRewardEntries = 10000;

    /// <summary>
    /// The progress directory of an account is <c>accounts/&lt;Account ID&gt;</c>; the account ID is format verified first and then participates in path calculation.
    /// </summary>
    /// <param name="root">Pulonia root directory</param>
    /// <param name="accountId">Account ID</param>
    internal static string GetAccountProgressDirectory(string root, string accountId)
    {
        PuloniaTaskValidator.ValidateId(accountId, "account/id");
        return Path.Combine(root, AccountProgressDirectoryName, accountId);
    }

    /// <summary>The completion record file path of an account. </summary>
    /// <param name="root">Pulonia root directory</param>
    /// <param name="accountId">Account ID</param>
    internal static string GetRouteCompletionsPath(string root, string accountId)
        => Path.Combine(GetAccountProgressDirectory(root, accountId), RouteCompletionsFileName);

    /// <summary>The file path of the number of times an account’s leader has claimed prizes. </summary>
    /// <param name="root">Pulonia root directory</param>
    /// <param name="accountId">Account ID</param>
    internal static string GetBossRewardsPath(string root, string accountId)
        => Path.Combine(GetAccountProgressDirectory(root, accountId), BossRewardsFileName);

    /// <summary>
    /// Complete the modification mark of the recorded file (last write time and length); empty if the file does not exist. The account service determines whether the cache needs to be reread based on this.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    public PuloniaFileStamp? GetRouteCompletionsStamp(string accountId)
    {
        var file = new FileInfo(GetRouteCompletionsPath(RootDirectory, accountId));
        return file.Exists ? new PuloniaFileStamp(file.LastWriteTimeUtc.Ticks, file.Length) : null;
    }

    /// <summary>
    /// Read the completion record of an account; if the file does not exist, it will be an empty list, and if it is damaged, an error will occur. Without waiting for the write gate, atomic replacement guarantees a complete version is read.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    public async Task<IReadOnlyList<PuloniaRouteCompletion>> ReadRouteCompletionsAsync(string accountId, CancellationToken ct = default)
        => (await ReadRouteCompletionFileAsync(GetRouteCompletionsPath(RootDirectory, accountId), ct).ConfigureAwait(false))
            .Completions.AsReadOnly();

    /// <summary>
    /// Write a completion record: Only this latest record is retained for the same route; the same run, node, and attempt will not be written repeatedly.
    /// Read, modify, and replace in the write lock and replace it atomically. After returning, it has been permanently flushed to the disk.
    /// </summary>
    /// <remarks>The new success always happens just now, and is replaced by "Last written is the latest", and the reverse time sequence caused by the system clock dialing back is not processed. </remarks>
    /// <param name="accountId">Run Account ID</param>
    /// <param name="completion">The route completed this time</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Whether a new record is written; false for idempotent repetition</returns>
    /// <exception cref="InvalidOperationException">Exceeds the record limit for each account</exception>
    public async Task<bool> PutRouteCompletionAsync(string accountId, PuloniaRouteCompletion completion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(completion);
        ValidateRouteCompletion(completion, "route_completion");
        var path = GetRouteCompletionsPath(RootDirectory, accountId);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var file = await ReadRouteCompletionFileAsync(path, ct).ConfigureAwait(false);
            // 1. Idempotent: the same run, node, attempt has been written
            if (file.Completions.Any(item => item.IsSameAttempt(completion)))
                return false;
            // 2. Only the latest one is retained for each route.
            file.Completions.RemoveAll(item => item.Route == completion.Route);
            if (file.Completions.Count >= MaxRouteCompletions)
                throw new InvalidOperationException($"The account's completion records exceed the upper limit of {MaxRouteCompletions}. Please clear the records you no longer need on the account page first.");
            file.Completions.Add(completion);
            await WriteAtomicallyAsync(path, PuloniaTaskJson.Write(file), ct).ConfigureAwait(false);
            return true;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Delete the completion record of the specified route in an account, read and modify it within the write lock, and do not overwrite the records just written by other instances; the running history will not be affected.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="routes">Route identity to be deleted</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Number of items deleted</returns>
    public async Task<int> RemoveRouteCompletionsAsync(string accountId, IReadOnlyCollection<string> routes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var path = GetRouteCompletionsPath(RootDirectory, accountId);
        if (routes.Count == 0)
            return 0;
        var targets = routes.ToHashSet(StringComparer.Ordinal);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var file = await ReadRouteCompletionFileAsync(path, ct).ConfigureAwait(false);
            var removed = file.Completions.RemoveAll(item => targets.Contains(item.Route));
            if (removed > 0)
                await WriteAtomicallyAsync(path, PuloniaTaskJson.Write(file), ct).ConfigureAwait(false);
            return removed;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Read the cumulative number of successful reward claims for an account in the current reset batch of a boss crusade node; if there is no record, it will be 0.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="planId">Plan ID</param>
    /// <param name="taskId">Node ID</param>
    /// <param name="resetId">Reset batch </param>
    /// <param name="ct">Cancel token</param>
    public async Task<int> ReadBossRewardCountAsync(string accountId, string planId, string taskId, string resetId,
        CancellationToken ct = default)
    {
        var file = await ReadBossRewardFileAsync(GetBossRewardsPath(RootDirectory, accountId), ct).ConfigureAwait(false);
        var key = GetBossRewardKey(planId, taskId, resetId);
        return file.Rewards.FirstOrDefault(item => item.Key == key)?.Count ?? 0;
    }

    /// <summary>
    /// An account records the number of entries (plan, node, reset batch) for the number of times a leader has received rewards (greater than 0); it is 0 when the file does not exist. Please note the data that will be deleted before deleting your account.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="ct">Cancel token</param>
    public async Task<int> CountBossRewardEntriesAsync(string accountId, CancellationToken ct = default)
        => (await ReadBossRewardFileAsync(GetBossRewardsPath(RootDirectory, accountId), ct).ConfigureAwait(false))
            .Rewards.Count(entry => entry.Count > 0);

    /// <summary>
    /// Each time the reward is confirmed to be successfully received, the cumulative number of runs of the account is increased by 1 and placed on the disk; reading and writing are performed in the write lock, and the task is prevented from continuing to consume resin when it fails.
    /// </summary>
    /// <param name="accountId">Run Account ID</param>
    /// <param name="planId">Plan ID</param>
    /// <param name="taskId">Node ID</param>
    /// <param name="resetId">Reset batch </param>
    /// <param name="ct">Cancel token</param>
    /// The cumulative number of times after adding 1 to <returns></returns>
    public async Task<int> IncrementBossRewardCountAsync(string accountId, string planId, string taskId, string resetId,
        CancellationToken ct = default)
    {
        var path = GetBossRewardsPath(RootDirectory, accountId);
        var key = GetBossRewardKey(planId, taskId, resetId);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var file = await ReadBossRewardFileAsync(path, ct).ConfigureAwait(false);
            var entry = file.Rewards.FirstOrDefault(item => item.Key == key);
            if (entry is null)
            {
                if (file.Rewards.Count >= MaxBossRewardEntries)
                    throw new InvalidOperationException($"The account’s leader reward collection record exceeds the upper limit of {MaxBossRewardEntries}.");
                entry = new PuloniaBossRewardEntry { Key = key };
                file.Rewards.Add(entry);
            }
            entry.Count = checked(entry.Count + 1);
            // The readable identity is completed when new writing is made, and the old entries are migrated to obtain plans, nodes and batches.
            entry.PlanId = planId;
            entry.TaskId = taskId;
            entry.ResetId = resetId;
            await WriteAtomicallyAsync(path, PuloniaTaskJson.Write(file), ct).ConfigureAwait(false);
            return entry.Count;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// The JSON array of the keys of the number of times the leader has received rewards: (plan ID, node ID, reset batch) calculates SHA-256 in UTF-8 and outputs uppercase hexadecimal.
    /// The file name algorithm of the old <c>boss-rewards/&lt;hash&gt;.json</c> is the same, and the migration directly uses the file name as the key.
    /// </summary>
    /// <param name="planId">Plan ID</param>
    /// <param name="taskId">Node ID</param>
    /// <param name="resetId">Reset batch </param>
    public static string GetBossRewardKey(string planId, string taskId, string resetId)
    {
        var identity = new JArray(planId, taskId, resetId).ToString(Newtonsoft.Json.Formatting.None);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    /// <summary> Read the completed record file; return an empty file if it does not exist, and report an error if it is damaged to avoid repeating the unknown progress as if there is no record. </summary>
    /// <param name="path">File path</param>
    /// <param name="ct">Cancel token</param>
    internal static async Task<PuloniaRouteCompletionFile> ReadRouteCompletionFileAsync(string path, CancellationToken ct)
    {
        if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is not { } json)
            return new PuloniaRouteCompletionFile();
        var file = PuloniaTaskJson.Read<PuloniaRouteCompletionFile>(json);
        ValidateRouteCompletionFile(file, path);
        return file;
    }

    /// <summary>
    /// Verify completion record files: format version, upper limit, fields per record, and route identity and (run, node, attempt) are not duplicated.
    /// </summary>
    /// <param name="file">File content to be verified</param>
    /// <param name="path">File path, used for error location </param>
    internal static void ValidateRouteCompletionFile(PuloniaRouteCompletionFile file, string path)
    {
        if (file.SchemaVersion != PuloniaRouteCompletionFile.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException(path, $"Completion record format version {file.SchemaVersion} is not supported.");
        if (file.Completions is null || file.Completions.Count > MaxRouteCompletions)
            throw new PuloniaTaskValidationException(path, "Completed records are missing or exceed the maximum number.");
        var routes = new HashSet<string>(StringComparer.Ordinal);
        var attempts = new HashSet<(string, string, int)>();
        foreach (var completion in file.Completions)
        {
            ValidateRouteCompletion(completion, path);
            if (!routes.Add(completion.Route) || !attempts.Add((completion.RunId, completion.TaskAddress, completion.Attempt)))
                throw new PuloniaTaskValidationException(path, "Complete a route in a record or (run, node, attempt) repeat.");
        }
    }

    /// <summary>
    /// Verify the fields of a completion record; the completion record file is shared with the "route completed this time" of the run record.
    /// </summary>
    /// <param name="completion">Complete record</param>
    /// <param name="path">Error positioning</param>
    internal static void ValidateRouteCompletion(PuloniaRouteCompletion? completion, string path)
    {
        if (completion is null || string.IsNullOrWhiteSpace(completion.Route) || string.IsNullOrWhiteSpace(completion.TaskAddress)
            || completion.Attempt <= 0 || string.IsNullOrWhiteSpace(completion.Instance) || completion.Rule is null
            || completion.CompletedAt == default || !Enum.IsDefined(completion.Rule.Mode)
            || completion.Rule.Mode == PuloniaRouteRefreshMode.Auto || !Enum.IsDefined(completion.Rule.Source))
            throw new PuloniaTaskValidationException(path, "The completion record field is invalid.");
        PuloniaTaskValidator.ValidateId(completion.RunId, path + "/run_id");
    }

    /// <summary>Read the leader’s reward count file; if it does not exist, an empty file will be returned. Negative values ​​or damaged content will report an error to avoid re-fetching the unknown total as zero. </summary>
    /// <param name="path">File path</param>
    /// <param name="ct">Cancel token</param>
    internal static async Task<PuloniaBossRewardFile> ReadBossRewardFileAsync(string path, CancellationToken ct)
    {
        if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is not { } json)
            return new PuloniaBossRewardFile();
        var file = PuloniaTaskJson.Read<PuloniaBossRewardFile>(json);
        ValidateBossRewardFile(file, path);
        return file;
    }

    /// <summary>Verify the number of times the leader has received rewards file: format version, upper limit, keys are not repeated and are 64-digit hexadecimal, and the times are not negative. </summary>
    /// <param name="file">File content to be verified</param>
    /// <param name="path">File path, used for error location </param>
    internal static void ValidateBossRewardFile(PuloniaBossRewardFile file, string path)
    {
        if (file.SchemaVersion != PuloniaBossRewardFile.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException(path, $"The format version {file.SchemaVersion} of the leader’s number of times of receiving rewards is not supported.");
        if (file.Rewards is null || file.Rewards.Count > MaxBossRewardEntries)
            throw new PuloniaTaskValidationException(path, "The number of times the leader has received rewards is missing or exceeds the upper limit.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in file.Rewards)
        {
            if (entry is null || entry.Key.Length != 64 || !entry.Key.All(Uri.IsHexDigit) || !keys.Add(entry.Key))
                throw new PuloniaTaskValidationException(path, "The key for the number of times the leader has received rewards is invalid or duplicated.");
            if (entry.Count < 0)
                throw new PuloniaTaskValidationException(path, "The cumulative number of times a leader has received rewards cannot be a negative number.");
        }
    }

    /// <summary>
    /// After the account directory is successfully saved, try your best to delete the progress directory of the removed account <c>accounts/&lt;Account ID&gt;/</c> (completion records, number of times the leader has received rewards, etc.).
    /// Failure to delete will not affect the saving results, and the remaining directories will not be read by other accounts.
    /// </summary>
    /// <param name="previous">Durable directory before saving</param>
    /// <param name="saved">The directory just saved</param>
    private void DeleteRemovedAccountProgress(PuloniaGenshinAccountSettings previous, PuloniaGenshinAccountSettings saved)
    {
        var savedIds = saved.Accounts.Select(account => account.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var account in previous.Accounts.Where(account => !savedIds.Contains(account.Id)))
        {
            try
            {
                var directory = GetAccountProgressDirectory(RootDirectory, account.Id);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PuloniaTaskValidationException) { }
        }
    }
}

/// <summary>
/// The file's modification markers: last written time (UTC tick) and length. If the two tags are the same, the content is deemed unchanged.
/// </summary>
/// <remarks>Two external writes of the same length within the same clock tick are indistinguishable; the write by this process will directly invalidate the cache without relying on marking. </remarks>
/// <param name="LastWriteTicks">The UTC tick of the last written time. </param>
/// <param name="Length">File length (bytes). </param>
public readonly record struct PuloniaFileStamp(long LastWriteTicks, long Length);
