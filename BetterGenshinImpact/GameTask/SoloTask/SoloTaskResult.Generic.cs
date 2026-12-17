namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// The strongly typed result returned by the task.
/// </summary>
/// <typeparam name="TData">Additional data type. </typeparam>
/// <param name="Kind">Result type. </param>
/// <param name="Message">User-facing reason or summary. </param>
/// <param name="ReasonCode">Machine-readable reason code. </param>
/// <param name="Data">Additional data. </param>
public sealed record SoloTaskResult<TData>(SoloTaskResultKind Kind, string Message, string? ReasonCode, TData? Data)
    : ISoloTaskResult where TData : class
{
    /// <inheritdoc />
    object? ISoloTaskResult.Data => Data;

    /// <summary>
    /// Results without data can be returned directly as the result of any TData.
    /// </summary>
    /// <param name="result">The result without data. </param>
    public static implicit operator SoloTaskResult<TData>(SoloTaskResult result)
        => new(result.Kind, result.Message, result.ReasonCode, null);
}
