using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

/// <summary>
/// The immutable execution result of a map trace; the completion status and current statistics are passed through the return value, and the executor legacy status is not read.
/// </summary>
public sealed class PathingResult
{
    /// <summary>Whether the entire route file was successfully executed; false if any path segment is not completed. </summary>
    [JsonProperty("is_success")]
    public bool IsSuccess { get; }

    /// <summary>The number of confirmed successful battles in this route is not equal to the actual number of kills. </summary>
    [JsonProperty("success_fight_count")]
    public int SuccessFightCount { get; }

    /// <summary> Known reason for failure or early termination; empty when successful, unhandled exceptions are still propagated through the original exception channel. </summary>
    [JsonProperty("error_message", NullValueHandling = NullValueHandling.Include)]
    public string? ErrorMessage { get; }

    /// <summary>The number of resurrections this time; it is null when complete statistics are not connected, and it is 0 when statistics have been collected and there are no resurrections. </summary>
    [JsonProperty("revive_count", NullValueHandling = NullValueHandling.Include)]
    public int? ReviveCount { get; }

    /// <summary>The names and quantities of items picked up this time have been confirmed; null means that they have not been counted, and an empty set means that they have been counted but not picked up. </summary>
    [JsonProperty("collected_items", NullValueHandling = NullValueHandling.Include)]
    public IReadOnlyDictionary<string, int>? CollectedItems { get; }

    /// <summary>Fix the completion status and statistical copy of an execution. Subsequent executions or source set changes will not pollute the existing results. </summary>
    [JsonConstructor]
    public PathingResult(bool isSuccess, int successFightCount = 0, string? errorMessage = null,
        int? reviveCount = null, IReadOnlyDictionary<string, int>? collectedItems = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(successFightCount);
        if (reviveCount is < 0) throw new ArgumentOutOfRangeException(nameof(reviveCount));
        if (isSuccess && !string.IsNullOrWhiteSpace(errorMessage))
            throw new ArgumentException("A successful result cannot also contain failure information.", nameof(errorMessage));
        IsSuccess = isSuccess;
        SuccessFightCount = successFightCount;
        ErrorMessage = errorMessage;
        ReviveCount = reviveCount;
        if (collectedItems is not null)
        {
            // When accessing statistics, the difference between the unknown and empty sets is still retained, and the caller is prevented from continuing to modify the results.
            if (collectedItems.Any(item => string.IsNullOrWhiteSpace(item.Key) || item.Value < 0))
                throw new ArgumentException("The name of the picked item cannot be empty, and the quantity cannot be negative.", nameof(collectedItems));
            CollectedItems = new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(collectedItems, StringComparer.Ordinal));
        }
    }
}
