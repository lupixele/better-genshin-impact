namespace BetterGenshinImpact.GameTask.Common.Reward;

/// <summary>
/// Bonus items
/// </summary>
public class RewardItem
{
    /// <summary>
    /// Item name
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Rarity level (-1 means unknown or unsupported)
    /// </summary>
    public int QualityLevel { get; set; } = -1;

    /// <summary>
    /// Quantity (-1 means the quantity is not recognized)
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// The position index of the card when it is recognized (used for debugging and deduplication)
    /// </summary>
    public int PositionIndex { get; set; }

    public RewardItem()
    {
    }

    public RewardItem(string name, int qualityLevel, int quantity, int positionIndex = -1)
    {
        Name = name;
        QualityLevel = qualityLevel;
        Quantity = quantity;
        PositionIndex = positionIndex;
    }

    public override string ToString()
    {
        return $"{Name} x{Quantity}";
    }
}
