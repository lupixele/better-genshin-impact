namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// Multiple recognition of the character's result context
/// </summary>
public class AvatarActiveCheckContext
{
    /// <summary>
    /// Statistics on the number of battle logo recognition results
    /// </summary>
    public int[] ActiveIndexByArrowCount { get; set; } = new int[4];
    
    /// <summary>
    /// Cumulative number of failed identifications
    /// </summary>
    public int TotalCheckFailedCount { get; set; } = 0;
}