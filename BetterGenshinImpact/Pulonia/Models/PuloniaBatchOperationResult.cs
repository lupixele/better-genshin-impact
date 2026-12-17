using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Simple batch results of warehouse synchronization or task resource update; failure reasons are retained according to actual processing items.
/// </summary>
public sealed class PuloniaBatchOperationResult
{
    /// <summary>The number of warehouse or task resources successfully processed. </summary>
    public int Succeeded { get; }

    /// <summary>The number of warehouse or task resources that failed to be processed. </summary>
    public int Failed => FailureReasons.Count;

    /// <summary>The reasons for each failure for final summary display. </summary>
    public IReadOnlyList<string> FailureReasons { get; }

    /// <summary>Create an immutable copy of batch processing results. </summary>
    public PuloniaBatchOperationResult(int succeeded, IReadOnlyList<string> failureReasons)
    {
        Succeeded = succeeded;
        FailureReasons = failureReasons;
    }
}
