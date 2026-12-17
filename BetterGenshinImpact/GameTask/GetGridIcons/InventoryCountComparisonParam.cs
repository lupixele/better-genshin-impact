namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// Parameters for the number of OCR comparison tasks.
/// </summary>
public class InventoryCountComparisonParam
{
    /// <summary>
    /// Category to open and scan, or indicates the current page without navigation.
    /// </summary>
    public InventoryCountComparisonTarget Target { get; set; } = InventoryCountComparisonTarget.CharacterDevelopmentItems;
}
