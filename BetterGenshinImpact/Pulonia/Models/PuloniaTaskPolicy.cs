using Newtonsoft.Json;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Execution strategy inherited by field; empty field means not overridden.
/// </summary>
public sealed class PuloniaTaskPolicy
{
    /// <summary>
    /// Node time limit, in seconds, must be greater than 0.
    /// </summary>
    [JsonProperty("timeout_seconds")]
    public double? TimeoutSeconds { get; set; }

    /// <summary>
    /// Behavior after failure: stop_plan, skip_group or continue.
    /// </summary>
    [JsonProperty("failure_behavior")]
    public string? FailureBehavior { get; set; }

    /// <summary>
    /// Limited number of retries; 0 means no retries.
    /// </summary>
    [JsonProperty("max_retries")]
    public int? MaxRetries { get; set; }

    /// <summary>
    /// Retry interval, in seconds, allowed to be explicitly set to 0.
    /// </summary>
    [JsonProperty("retry_delay_seconds")]
    public double? RetryDelaySeconds { get; set; }

    /// <summary>
    /// Copies all fields; the running node uses it to save the frozen copy and expose only the copy to the outside world.
    /// </summary>
    public PuloniaTaskPolicy Clone() => new()
    {
        TimeoutSeconds = TimeoutSeconds,
        FailureBehavior = FailureBehavior,
        MaxRetries = MaxRetries,
        RetryDelaySeconds = RetryDelaySeconds
    };
}
