namespace BetterGenshinImpact.Service.Tavern.Model;

public sealed class MarkerItemLinkVo
{
    /// <summary>
    /// Associated item ID
    /// BetterGenshinImpact.Service.Tavern.Model.ItemTypeVo.Id
    /// </summary>
    public long? ItemId { get; set; }

    public int? Count { get; set; }

    public long? IconId { get; set; }
}