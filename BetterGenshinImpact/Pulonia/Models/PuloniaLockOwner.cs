using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The holder written in the occupation file: Account occupation <c>accounts/&lt;Account ID&gt;/run.lock</c> records the run using this account,
/// Online tag <c>instances/&lt;Directory name&gt;/online.lock</c> records the running instance process.
/// The content of the file is only used to prompt "who is occupying it"; whether it is occupied depends on whether the handle is still held. After the process exits, it will be released by the system, and the file content will become invalid.
/// </summary>
public sealed class PuloniaLockOwner
{
    /// <summary>The instance key of the instance where the holder is located. </summary>
    public string InstanceKey { get; init; } = string.Empty;

    /// <summary>The running ID of the occupied account; the occupation of online markup and account page "Test Switch" does not have a running ID and is null. </summary>
    public string? RunId { get; init; }

    /// <summary>The holder process ID for easy troubleshooting. </summary>
    public int ProcessId { get; init; }

    /// <summary>Get the occupied time (UTC). </summary>
    public DateTimeOffset StartedAt { get; init; }
}
