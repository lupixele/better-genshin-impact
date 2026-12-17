using System.Windows.Controls;

namespace BetterGenshinImpact.View.Pages.SoloTaskSettings;

/// <summary>Receive the exclusive settings card for daily reward tasks and bind it to ClaimDailyRewardsSettingsViewModel. </summary>
public partial class ClaimDailyRewardsSettingsView : UserControl
{
    /// <summary>Establish an independent interface, and the DataContext is injected by the host according to the current task. </summary>
    public ClaimDailyRewardsSettingsView() => InitializeComponent();
}
