using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// How node result fields are interpreted; the interface chooses to display text accordingly and does not output missing values ​​as false, 0, or null.
/// </summary>
public enum PuloniaTaskResultEntryKind
{
    /// <summary>Display according to the original value returned by the executor. </summary>
    Value,

    /// <summary>The key field declared by the executor is not returned and may fail or cancel before the result is generated. </summary>
    NotReturned,

    /// <summary>The executor does not count this item. </summary>
    NotCounted,

    /// <summary>Executor confirmation is successful and there is no reason for failure. </summary>
    NoFailure,

    /// <summary>Execution failed, but the executor did not provide a reason for the failure. </summary>
    FailureNotProvided,

    /// <summary>Reward summary: The value is an array with name and optional count for each item. An empty array indicates that no reward has been recognized. </summary>
    Rewards,

    /// <summary>Route pickup statistics: Object with value "item name → quantity". An empty object means that it has been counted but not picked up. </summary>
    CollectedItems
}

/// <summary>
/// A field interpreted from node results by task type.
/// </summary>
/// <param name="Label">Chinese label. </param>
/// <param name="Kind">How to explain. </param>
/// <param name="Value">Original value; only carried by <see cref="PuloniaTaskResultEntryKind.Value"/>, Rewards and CollectedItems. </param>
public sealed record PuloniaTaskResultEntry(string Label, PuloniaTaskResultEntryKind Kind, JToken? Value = null);
