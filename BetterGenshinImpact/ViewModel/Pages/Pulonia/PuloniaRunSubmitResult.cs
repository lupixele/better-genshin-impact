namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// "Run on" submits the results of a run on an instance-by-instance basis.
/// </summary>
/// <param name="InstanceName">Instance display name</param>
/// <param name="IsLocal"> Whether to submit </param> locally in this instance
/// <param name="RunId">New run ID; empty if submission fails</param>
/// <param name="Error"> Reason for failure; empty when submitted successfully </param>
public sealed record PuloniaRunSubmitResult(string InstanceName, bool IsLocal, string? RunId, string? Error)
{
    /// <summary> Whether it has been submitted (this instance has been enqueued, or the sub-instance has been accepted). </summary>
    public bool IsSuccess => RunId is not null;
}
