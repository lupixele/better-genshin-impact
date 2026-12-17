using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The result of a single task in a round of batch resource checking: <see cref="State"/> has a value when the read is successful, and <see cref="Error"/> has a value when the resource read fails.
/// </summary>
public sealed class PuloniaTaskResourceCheckResult
{
    /// <summary>The resource status when the read is successful; null when it fails. </summary>
    public PuloniaTaskResourceVersionState? State { get; }

    /// <summary>The reason why resource reading failed; null if successful. </summary>
    public Exception? Error { get; }

    /// <summary>Build a successful outcome. </summary>
    public PuloniaTaskResourceCheckResult(PuloniaTaskResourceVersionState state) => State = state;

    /// <summary>Create a failure result. </summary>
    public PuloniaTaskResourceCheckResult(Exception error) => Error = error;
}
