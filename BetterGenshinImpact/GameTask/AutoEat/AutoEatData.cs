namespace BetterGenshinImpact.GameTask.AutoEat;

/// <summary>
/// Result data of automatic medication taking task
/// </summary>
public sealed class AutoEatData
{
    /// <summary>
    /// The quantity remaining after eating the specified food: -1 means the food was not found, -2 means the quantity cannot be identified;
    /// null when using portable nutrition bag mode
    /// </summary>
    public int? Count { get; set; }
}
