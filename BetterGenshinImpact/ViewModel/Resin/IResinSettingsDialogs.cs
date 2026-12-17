using BetterGenshinImpact.GameTask.Common.Resin;

namespace BetterGenshinImpact.ViewModel.Resin;

/// <summary>Resin setting pop-up window entrance; implemented by the view layer, the caller only receives the new value after confirmation. </summary>
public interface IResinSettingsDialogs
{
    /// <summary>Copy and edit resin usage settings; returns null on cancel. </summary>
    ResinUsage? EditResinUsage(string taskName, ResinUsageCapability capability, ResinUsage current);

    /// <summary>The amount retained after editing the synthesis; returning 0 indicates the default synthesis, and returns null when canceling. </summary>
    int? EditCraftResin(int minResinToKeep);
}
