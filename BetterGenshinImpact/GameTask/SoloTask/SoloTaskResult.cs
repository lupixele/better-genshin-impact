namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Task results without data, and factory methods to create results. Implicitly convertible to any <see cref="SoloTaskResult{TData}"/>.
/// </summary>
/// <param name="Kind">Result type. </param>
/// <param name="Message">User-facing reason or summary. </param>
/// <param name="ReasonCode">Machine-readable reason code. </param>
public sealed record SoloTaskResult(SoloTaskResultKind Kind, string Message, string? ReasonCode)
{
    /// <summary>
    /// Successful and confirmed.
    /// </summary>
    /// <param name="message">Summary of results. </param>
    public static SoloTaskResult Success(string message = "") => new(SoloTaskResultKind.Succeeded, message, null);

    /// <summary>
    /// Successful with data.
    /// </summary>
    /// <param name="data">Additional data. </param>
    /// <param name="message">Summary of results. </param>
    public static SoloTaskResult<T> Success<T>(T data, string message = "") where T : class
        => new(SoloTaskResultKind.Succeeded, message, null, data);

    /// <summary>
    /// The process ended normally and side effects were not confirmed.
    /// </summary>
    /// <param name="message">Summary of results. </param>
    public static SoloTaskResult Unverified(string message = "") => new(SoloTaskResultKind.Unverified, message, null);

    /// <summary>
    /// The process ends normally, side effects are unconfirmed, and data is attached.
    /// </summary>
    /// <param name="data">Additional data. </param>
    /// <param name="message">Summary of results. </param>
    public static SoloTaskResult<T> Unverified<T>(T data, string message = "") where T : class
        => new(SoloTaskResultKind.Unverified, message, null, data);

    /// <summary>
    /// Only some side effects have been confirmed.
    /// </summary>
    /// <param name="reasonCode">The reason code for the incomplete part. </param>
    /// <param name="message">Summary of results. </param>
    public static SoloTaskResult Partial(string reasonCode, string message)
        => new(SoloTaskResultKind.Partial, message, reasonCode);

    /// <summary>
    /// Business failed.
    /// </summary>
    /// <param name="reasonCode">Machine-readable failure reason code. </param>
    /// <param name="message">User-facing failure reasons. </param>
    public static SoloTaskResult Failed(string reasonCode, string message)
        => new(SoloTaskResultKind.Failed, message, reasonCode);

    /// <summary>
    /// The condition is not met and it is not executed.
    /// </summary>
    /// <param name="reasonCode">Machine-readable skip reason code. </param>
    /// <param name="message">User-facing skip reasons. </param>
    public static SoloTaskResult Skipped(string reasonCode, string message)
        => new(SoloTaskResultKind.Skipped, message, reasonCode);
}
