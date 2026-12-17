namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Empty parameters used by tasks with no business parameters.
/// </summary>
public sealed class NoParam
{
    /// <summary>
    /// Shared empty parameter instance.
    /// </summary>
    public static NoParam Instance { get; } = new();
}
