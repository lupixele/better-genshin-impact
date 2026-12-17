namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Untyped results view used when dynamically calling by task ID.
/// </summary>
public interface ISoloTaskResult
{
    /// <summary>
    /// Result type.
    /// </summary>
    SoloTaskResultKind Kind { get; }

    /// <summary>
    /// User-facing reason or summary.
    /// </summary>
    string Message { get; }

    /// <summary>
    /// Machine-readable reason code, usually empty on success.
    /// </summary>
    string? ReasonCode { get; }

    /// <summary>
    /// Additional data; null or <see cref="NoData"/> if none.
    /// </summary>
    object? Data { get; }
}
