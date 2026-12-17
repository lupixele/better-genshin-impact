namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>The partial refresh method after manual operation does not represent persistence or permissions strategies. </summary>
internal enum AccountRecordsRefreshKind
{
    /// <summary>Update content, preserving row order and images. </summary>
    Content,
    /// <summary>Reload images after content is updated. </summary>
    Icons,
    /// <summary>Only the top group is reassigned, and the remaining sort keys remain unchanged. </summary>
    Prior
}
