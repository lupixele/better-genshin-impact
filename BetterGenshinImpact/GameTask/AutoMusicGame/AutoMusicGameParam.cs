using BetterGenshinImpact.GameTask.Model;

namespace BetterGenshinImpact.GameTask.AutoMusicGame;

/// <summary>
/// There are currently no business fields for the task parameters of automatic music games and automatic album playing, and settings such as difficulty still come from the global configuration.
/// </summary>
public class AutoMusicGameParam : BaseTaskParam
{
    /// <summary>
    /// Create default parameters for use by JSON deserialization and default parameters
    /// </summary>
    public AutoMusicGameParam() : base(null)
    {
    }
}
