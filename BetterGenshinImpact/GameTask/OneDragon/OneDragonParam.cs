namespace BetterGenshinImpact.GameTask.OneDragon;

/// <summary>
/// One-stop task parameters. Task content is read by the target instance from the shared User\OneDragon directory by configuration name
/// </summary>
public class OneDragonParam
{
    /// <summary>
    /// The name of the one-stop configuration to be executed; when empty, the currently selected one-stop configuration in the configuration root is used.
    /// </summary>
    public string ConfigName { get; set; } = string.Empty;

    /// <summary>
    /// Start execution from this task ID ("Execute from this" mark, cleared after being read by the initiator); empty means starting from the beginning
    /// </summary>
    public string? StartTaskId { get; set; }
}
