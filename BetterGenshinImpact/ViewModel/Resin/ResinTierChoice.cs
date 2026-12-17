using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Original resin level options. </summary>
/// <param name="Tier">Gear value. </param>
/// <param name="DisplayName">Interface display name. </param>
public sealed record ResinTierChoice(OriginalResinTier Tier, string DisplayName);
