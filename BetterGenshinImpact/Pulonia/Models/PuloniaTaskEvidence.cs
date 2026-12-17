using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// A structured piece of evidence is completed, retaining the source of the observation and the time it occurred.
/// </summary>
public sealed class PuloniaTaskEvidence
{
    /// <summary>
    /// Evidence type, such as visual, counter, executor, or manual.
    /// </summary>
    [JsonProperty("kind", Required = Required.Always)]
    public string Kind { get; set; } = "executor";

    /// <summary>
    /// Ability, scripts or manual entry to generate evidence.
    /// </summary>
    [JsonProperty("source", Required = Required.Always)]
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// The evidence corresponds to the UTC time of the event.
    /// </summary>
    [JsonProperty("occurred_at", Required = Required.Always)]
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Structured additional data for evidence.
    /// </summary>
    [JsonProperty("data", Required = Required.DisallowNull)]
    public JObject Data { get; set; } = new();
}
