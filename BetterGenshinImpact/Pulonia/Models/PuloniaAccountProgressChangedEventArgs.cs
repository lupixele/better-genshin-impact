using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Event parameters released after this process writes or clears an account's account progress (completion records or number of leader rewards).
/// </summary>
/// <param name="accountId">Account ID</param> whose progress has changed
public sealed class PuloniaAccountProgressChangedEventArgs(string accountId) : EventArgs
{
    /// <summary>Account ID whose progress has changed. </summary>
    public string AccountId { get; } = accountId;
}
