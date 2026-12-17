using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Resin type, the declaration order is the fixed usage order. </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResinKind>))]
public enum ResinKind
{
    /// <summary>Concentrated resin. </summary>
    Condensed,
    /// <summary>Original resin. </summary>
    Original,
    /// <summary>Resin for a moment. </summary>
    Transient,
    /// <summary>Fragile resin. </summary>
    Fragile
}

/// <summary>Target control method for resin usage. </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResinUsageMode>))]
public enum ResinUsageMode
{
    /// <summary>Brush until the allowed resin is exhausted. </summary>
    Exhaust,
    /// <summary>Specify the number of times you have successfully claimed the prize. </summary>
    RunCount,
    /// <summary>Specify the number of times to receive prizes by resin. </summary>
    PerType
}

/// <summary>Original Resin’s award winning position strategy. </summary>
[JsonConverter(typeof(JsonStringEnumConverter<OriginalResinTier>))]
public enum OriginalResinTier
{
    /// <summary>Inherit the default gear rules of the task. </summary>
    Default,
    /// <summary>Consume 40 points first, and use 20 points when insufficient. </summary>
    Prefer40,
    /// <summary>Only uses the 20-point scale. </summary>
    Only20
}

/// <summary>The mission uses a certain type of resin. </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResinKindSupport>))]
public enum ResinKindSupport
{
    /// <summary>The mission does not support this type of resin. </summary>
    Unsupported,
    /// <summary>Use directly when claiming the prize. </summary>
    Direct,
    /// <summary>Replenished before the war with pure resin. </summary>
    Replenish
}

/// <summary>The reason for ending the prize collection due to resin rules. </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResinStopReason>))]
public enum ResinStopReason
{
    /// <summary>The specified goal has been reached. </summary>
    TargetReached,
    /// <summary>The allowed resin is no longer enough to continue claiming the prize. </summary>
    ResinExhausted,
    /// <summary>The interface does not provide available resin options. </summary>
    NoUsableOption
}
