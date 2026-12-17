using BetterGenshinImpact.ViewModel.Pages;

namespace BetterGenshinImpact.ViewModel.Message;

/// <summary>
/// Request the settings page to expand and locate the specified group in the mask style (such as jumping from the trigger settings page to the plot summary style)
/// </summary>
/// <param name="Kind">Target Group</param>
public sealed record OverlaySettingsFocusMessage(OverlayStyleSettingGroupKind Kind);
