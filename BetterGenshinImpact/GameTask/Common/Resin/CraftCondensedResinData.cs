namespace BetterGenshinImpact.GameTask.Common.Resin;

/// <summary>Result data for synthetic concentrated resin. </summary>
public sealed class CraftCondensedResinData
{
    /// <summary>The number of synthesis copies; it is null when it is synthesized according to the default quantity and the quantity cannot be recognized. </summary>
    public int? CraftedCount { get; set; }
}
