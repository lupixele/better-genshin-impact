using System;
using System.IO;
using System.Threading;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Cross-instance occupation files (overall design 4.5, 4.6): Account occupation <c>accounts/&lt;Account ID&gt;/run.lock</c> and online tag <c>instances/&lt;Directory name&gt;/online.lock</c>.
/// The holder opens the file and writes the holder information in a way of "allowing others to read, not allowing others to write". The handle is kept during the existence; it is released by the system when the process exits, and no occupation will be left after a crash.
/// If other instances fail to open in writing mode, they are considered occupied, and the file content is read to obtain the holder. Does not go through IPC and does not take <c>.writer.lock</c>.
/// </summary>
/// <remarks>
/// When determining whether it is occupied, the file will be opened briefly in writing mode. This moment will cause the party that obtains the occupation to fail at the same time, so it will be retried several times to obtain the occupation.
/// </remarks>
public sealed partial class PuloniaTaskStore
{
    /// <summary>Account occupation file name, located in the account progress directory. </summary>
    private const string AccountRunLockFileName = "run.lock";

    /// <summary>Online mark file name, located in the instance directory. </summary>
    private const string InstanceOnlineLockFileName = "online.lock";

    // The judgment of sharing conflicts reuses the IsSharingViolation of the write lock in PuloniaTaskStore.cs.

    /// <summary>The number of attempts to obtain occupancy; a brief opening when other instances determine occupancy may cause a failure. </summary>
    private const int LockAcquireAttempts = 5;

    /// <summary>Wait in milliseconds between attempts. </summary>
    private const int LockRetryDelayMilliseconds = 60;

    /// <summary>
    /// Try to obtain account occupation: The same account can only be occupied by one run at the same time, no matter which instance it is on.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="owner">Write the owner information of the occupied file</param>
    /// <param name="occupant">The current owner when acquisition fails; null</param> when the file content cannot be read.
    /// <returns> holds the occupied handle, and releases it when released; it is null</returns> when it is occupied by other holders.
    /// <exception cref="IOException">The occupied file cannot be created or written (non-sharing conflict) </exception>
    public IDisposable? TryAcquireAccountOccupancy(string accountId, PuloniaLockOwner owner, out PuloniaLockOwner? occupant)
    {
        var path = Path.Combine(GetAccountProgressDirectory(RootDirectory, accountId), AccountRunLockFileName);
        var stream = TryAcquireLock(path, owner);
        occupant = stream is null ? TryReadLockOwner(path) : null;
        return stream;
    }

    /// <summary>
    /// Read the current occupier of the account: if the occupied file exists and the handle is still held, the holder in the file is returned; if it is not occupied, it is null.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <returns>Occupant; when the file content cannot be read but is indeed occupied, an occupier containing only an empty instance key is returned </returns>
    public PuloniaLockOwner? GetAccountOccupant(string accountId)
    {
        var path = Path.Combine(GetAccountProgressDirectory(RootDirectory, accountId), AccountRunLockFileName);
        return GetLockOwner(path);
    }

    /// <summary>
    /// Obtain the online mark of this instance and keep it during the existence of the instance.
    /// </summary>
    /// <param name="owner">holder information, the instance key is this instance </param>
    /// <returns>Holds the handle of the online mark; when the same instance key is already held by a process, it is null</returns>
    /// <exception cref="IOException">The online tag file cannot be created or written (non-sharing conflict) </exception>
    public IDisposable? TryAcquireInstancePresence(PuloniaLockOwner owner)
        => TryAcquireLock(Path.Combine(GetInstanceDirectory(owner.InstanceKey), InstanceOnlineLockFileName), owner);

    /// <summary>
    /// Whether the other instance is online: its online flag file exists and the handle is still held. If the file does not exist, it is considered offline.
    /// </summary>
    /// <param name="instanceKey">Instance Key</param>
    public bool IsInstanceOnline(string instanceKey)
        => GetLockOwner(Path.Combine(GetInstanceDirectory(instanceKey), InstanceOnlineLockFileName)) is not null;

    /// <summary>
    /// Open the occupied file in the "allow others to read but not allow others to write" mode, truncate it, write the holder information and flush it to the disk;
    /// If there is a sharing conflict, try again briefly. If the conflict still occurs, null will be returned.
    /// </summary>
    /// <param name="path">occupies the file path </param>
    /// <param name="owner">Owner information</param>
    private static FileStream? TryAcquireLock(string path, PuloniaLockOwner owner)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = Utf8WithoutBom.GetBytes(PuloniaTaskJson.Write(owner));
        for (var attempt = 1; ; attempt++)
        {
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                if (attempt >= LockAcquireAttempts)
                    return null;
                Thread.Sleep(LockRetryDelayMilliseconds * attempt);
                continue;
            }
            try
            {
                stream.SetLength(0);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// The holder of the occupied file: first read the content without restrictions (it does not affect the holder or the party who obtained the occupation),
    /// When the content is empty or the file does not exist, it is regarded as not occupied; when there is content, it is judged whether the handle is still held, and the content is returned only if it is held.
    /// </summary>
    /// <param name="path">occupies the file path </param>
    private static PuloniaLockOwner? GetLockOwner(string path)
    {
        if (!File.Exists(path))
            return null;
        var owner = TryReadLockOwner(path);
        if (owner is null && new FileInfo(path).Length == 0)
            return null;
        return IsLockHeld(path) ? owner ?? new PuloniaLockOwner() : null;
    }

    /// <summary>
    /// Read the owner information as read-only, allowing others to read, write, and delete; it is null when the file does not exist, is empty, or the content cannot be read.
    /// </summary>
    /// <param name="path">occupies the file path </param>
    private static PuloniaLockOwner? TryReadLockOwner(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8WithoutBom, detectEncodingFromByteOrderMarks: true);
            var json = reader.ReadToEnd();
            return json.Length == 0 ? null : PuloniaTaskJson.Read<PuloniaLockOwner>(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException
                                       or System.Text.DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Briefly open the occupied file in writing mode to determine whether the handle is still held: a sharing conflict means it is held, and it will be closed immediately if the opening is successful.
    /// </summary>
    /// <param name="path">occupies the file path </param>
    private static bool IsLockHeld(string path)
    {
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            return false;
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file has been deleted or has no permission to write: it cannot be proved that it is held, and it will be treated as not occupied.
            return false;
        }
    }
}
