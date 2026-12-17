using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Event parameters published after this process modifies the current account of an instance.
/// </summary>
/// <param name="instanceKey">Modified instance key </param>
/// <param name="accountId">New current account ID; empty means "undetermined" </param>
public sealed class PuloniaCurrentAccountChangedEventArgs(string instanceKey, string? accountId) : EventArgs
{
    /// <summary>The modified instance key. </summary>
    public string InstanceKey { get; } = instanceKey;

    /// <summary>New current account ID; empty means "undetermined". </summary>
    public string? AccountId { get; } = accountId;
}
